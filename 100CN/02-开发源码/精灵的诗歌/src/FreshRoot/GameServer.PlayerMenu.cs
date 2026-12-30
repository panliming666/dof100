using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
namespace FreshRoot;
public sealed partial class GameServer
{
    private async Task HandleTownProfileAsync(Stream stream, GameSession viewer, byte[] body)
    {
        if (body.Length is not (3 or 7) || body[2]!=3 || viewer.Phase!="Town" || !CurrentPlayer(viewer))
            return;
        ushort id=BitConverter.ToUInt16(body,0);
        bool Visible(GameSession peer) => CurrentPlayer(peer) && peer.Selected?.Id==id &&
            (peer==viewer || SharesTown(viewer,peer));
        if (_online.TryGetValue(id,out var target) && target.Selected is {} actor && Visible(target))
        {
            // Use a single immutable row. Do not run another session's login or town refresh hooks.
            var skills=_store.DisplaySkills(actor).OrderBy(p=>p.Key).Select(p=>(p.Key,p.Value.Level)).ToList();
            int level=_store.PostgresUp ? 1 : Math.Max(1,(int)_store.AdventureFor(actor.AccountId).Level);
            var profile=TownInspectionProfile(actor,skills,level);
            FillUserChannel(profile,viewer);
            if (Visible(target) && ReferenceEquals(actor,target.Selected))
            {
                await SendAsync(stream,viewer,0,2,profile,$"town-profile3 target={id}");
                return;
            }
        }
        await ActivityFeedbackAsync(stream,viewer,"对方已离开当前区域，无法查看个人信息。");
    }

    internal static byte[] TownInspectionProfile(CharRow actor,IReadOnlyList<(int Skill,int Level)> skills,int adventureLevel)
    {
        var detail=SelectedActorProfile(actor,skills,adventureLevel);
        WriteActorNameTag(detail,skills.Count,actor);
        detail=PetInventory.Actor(detail,actor);
        detail=InjectTalismansAndRunesIntoMode1(detail,actor);
        detail=AvatarTintRows.Actor(detail,actor);

        // Mode1Dynamic ends in a counted skill page followed by 22 bytes.
        // Work back from there so sockets, dyes, pets and runes can vary in length.
        int page=detail.Length-22-1-3*skills.Count;
        const int commonStatus=17+1; // name tag block and skill style
        int rowsEnd=page-commonStatus-3; // three Mode1-only bytes after the runes
        if (rowsEnd<134+5 || detail[page]!=skills.Count)
            throw new InvalidDataException("Invalid public actor detail layout");
        var result=new List<byte>(detail.Length+32){3,1,0,detail[3],detail[4]};
        Wire.PutU32(result,(uint)Math.Max(1,adventureLevel));
        result.AddRange(new byte[7]);
        result.Add(detail[24]);
        result.AddRange(new byte[15]);
        Wire.PutU16(result,checked((ushort)actor.Id));
        result.AddRange(detail.AsSpan(28,8).ToArray());
        // CN100 inspection reads the common 89-byte stat prefix, then the slot mask.
        Wire.PutU32(result,89);
        result.AddRange(detail.AsSpan(40,89).ToArray());
        result.AddRange(detail.AsSpan(132,rowsEnd-132).ToArray());
        result.AddRange(detail.AsSpan(rowsEnd+3,detail.Length-22-(rowsEnd+3)).ToArray());
        result.Add(0); // no second skill page
        result.Add(PetInventory.Read(actor).FirstOrDefault(p=>p.Slot==1000)?.Level??0);
        result.AddRange(new byte[35]); // empty optional inspection sections
        return result.ToArray();
    }

    private async Task RestoreTownPartyMembershipAsync(GameSession session)
    {
        if(session.PartyId==0)return;
        await RefreshPartyEndpointsAsync(session,includeHosts:false);
        var members=_parties.Members(session.PartyId);
        if(CurrentPlayer(session)){
            await SendToSessionAsync(session,0,9,NativePartyInfo(session,refresh:true),"appearance-party-restore9");
            session.LastUdpHostSlot=byte.MaxValue;
            await SendPartyHostAsync(session,members);
        }
    }
    private Task RefusePlayerMenuAsync(Stream stream, GameSession session, byte[] body)
    {
        // 0301FE89 一定读菜单号，0302004C 和 03020055 只有 4、13 另读一个 U32。
        byte kind=body.Length>=3 ? body[2] : (byte)0;
        byte[] result=kind is 4 or 13 ? [..Packets.Fail(18),kind,0,0,0,0] : [..Packets.Fail(18),kind];
        return SendAsync(stream,session,1,10,result,"player-menu-rejected10");
    }

    private async Task HandlePlayerMenuAsync(Stream stream, GameSession session, byte[] body)
    {
        // Native46A19B0: target U16, kind U8=15, ten reserved zero bytes.
        // NOTI7 handler3090480 reads target U16/kind U8/context U32/party U16.
        // kind15 then calls469F420 ->4696BA0 to open the pending player menu.
        Task Deny()=>RefusePlayerMenuAsync(stream,session,body);
        if (body.Length!=13 || !CurrentPlayer(session) || session.Phase!="Town") {await Deny();return;}
        if (body[2]==0) {await HandlePartyInviteAsync(session,body);return;}
        if (body[2]==10) {await HandleRaidInviteAsync(session,body);return;}
        if (body[2]!=15 || body.AsSpan(3).IndexOfAnyExcept((byte)0)>=0) {await Deny();return;}
        ushort targetId=BitConverter.ToUInt16(body,0);
        if (!_online.TryGetValue(targetId,out var target) || !CurrentPlayer(target)) {await Deny();return;}
        bool partyMember=SameActiveParty(session,target);
        if ((!SharesTown(session,target) && !partyMember) || target.PartyId>=ushort.MaxValue)
        {await Deny();return;}
        // N2 appearance refresh can rebuild actors and drop their party pointer.
        // Rebind native membership before opening the existing teammate menu.
        if(partyMember)await RestoreTownPartyMembershipAsync(session);
        var reply = new List<byte>();
        Wire.PutU16(reply, targetId);
        reply.Add(15);
        Wire.PutU32(reply, 0);
        Wire.PutU16(reply, target.PartyId == 0 ? ushort.MaxValue : (ushort)target.PartyId);
        await SendAsync(stream, session, 0, 7, reply.ToArray(), $"player-menu7 target={targetId}");
        await SendAsync(stream,session,1,10,Packets.Ack(),"player-menu10");
    }
}
