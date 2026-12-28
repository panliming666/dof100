#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    internal int UniqueGauge(CharRow row)
    {
        lock(_gate)return AdventureData(row.AccountId).UniqueGauge;
    }

    internal sealed record UniqueResult(CharRow Row,bool Upgraded,uint Product,int Value,int Gauge);

    // Roll is supplied by the host, never by the request. All changes are
    // staged on detached snapshots until both inventories and the account fit.
    internal UniqueResult? UpgradeAvatar(CharRow row,byte[] body,int roll)
    {
        if(body.Length!=45 || row.Job is <0 or >=16 || row.Level<1 || roll is <0 or >=10000)return null;
        int Read(int i)=>BitConverter.ToInt32(body,13+4*i);
        int mode=Read(0),material=Read(1),first=Read(2),second=Read(3),target=Read(4);
        int product=Read(5),ability=Read(6),season=Read(7);
        if(mode is <0 or >2 || ability is <0 or >=255 || season is <1 or >2 ||
            product<=0 || new[]{material,first,second,target}.Any(i=>i is <-1 or >479) ||
            mode==1 && material!=-1 || mode!=0 && first==second)return null;
        if(mode==2)target=first;
        var avatars=GetAvatarInventory(row);
        int last=LastAvatarSlot(row);
        var tints=AvatarTints(row);
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if(root["avatar_inventory"] is not JsonArray original || original.Count!=avatars.Count ||
            avatars.Select(a=>a.Slot).Distinct().Count()!=avatars.Count ||
            root["avatar_emblems"]!=null || root["avatar_sockets"]!=null)return null;

        AvatarCraftCatalog.Entry? Input(int slot,int grade)
        {
            var a=avatars.FirstOrDefault(x=>x.Slot==slot);
            if(slot<0 || slot>last || a.Count!=1 || a.Period!=3 || AvatarCraftLocked(root,slot) ||
                MayRewardsCN.PandaOutfit(a.ItemId) ||
                tints.TryGetValue(slot,out var tint) && (tint==null || tint.Item!=a.ItemId ||
                    tint.Started!=a.PurchasedAt || tint.Period!=a.Period))return null;
            var entry=grade==2 ? AvatarServices.Material(row.Job,a.ItemId) : AvatarCraftCatalog.Find(row.Job,a.ItemId);
            if(entry==null || entry.Grade!=grade || entry.Part is <0 or >7 ||
                grade==3 && !UniqueAvatarRules.Allowed(season,a.ItemId))return null;
            return entry;
        }
        if(Input(target,3) is not {} primary)return null;
        bool clone=primary.CloneItem==0;
        if(mode==2)
        {
            if(Input(second,3) is not {} other || primary.Part!=other.Part)return null;
            clone|=other.CloneItem==0;
        }
        if(mode==1 && (target==first || target==second || Input(first,2)==null || Input(second,2)==null))return null;
        if(product!=UniqueAvatarRules.Product(season,row.Job,primary.Part,clone) ||
            AvatarCraftCatalog.Find(row.Job,product)?.Grade!=4 || !AvatarOptionRules.CanPurchase(row,product,ability) ||
            !AvatarOptionRules.TryDefinition(product,out _) &&
            AvatarCraftCatalog.For(row.Job,primary.Part)?.Abilities.Contains(ability)!=true)return null;
        var bag=GetInventory(row);
        if(mode!=1)
        {
            if(!PalaceSource(row,material,490706388) ||
                PrepareBagRemoval(row,[(0u,material,490706388L,mode==2?12L:1L)],out bag) is not {} after)return null;
            root=after;
        }
        lock(_gate)
        {
            var account=AdventureData(row.AccountId);
            int gauge=account.UniqueGauge;
            if(gauge is <0 or >4)return null;
            bool upgraded=mode==2 || roll<(gauge==4?1000:500);
            if(mode!=2)gauge=upgraded || gauge==4?0:gauge+1;
            void Remove(int slot)
            {
                avatars.RemoveAll(x=>x.Slot==slot);
                tints.Remove(slot);
            }
            if(mode!=0){Remove(first);Remove(second);}
            uint result=(uint)product;
            int value=ability;
            if(upgraded)
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if(mode!=2)
                {
                    avatars.RemoveAll(x=>x.Slot==target);
                    if(tints.TryGetValue(target,out var tint))
                        tints[target]=tint with {Item=product,Started=now};
                }
                avatars.Add((target,product,3,now,1,ability));
            }
            else
            {
                (result,value)=UniqueAvatarRules.Reward(mode);
                if(!PlaceInBag(row,bag,result,value,out var grant,emblem:mode==1) ||
                    LockedInBag(row,grant.Slot))return null;
            }
            var state=WriteReceivedItems(row,root.ToJsonString(),bag);
            if(state==null)return null;
            state=WriteTints(WithAvatarInventory(PersistAvatarCapacity(state,last),avatars),tints);
            if(!GetAvatarInventory(row with {StateJson=state}).OrderBy(a=>a.Slot)
                .SequenceEqual(avatars.OrderBy(a=>a.Slot)))return null;
            var saved=CommitTeamAndCharacter(row,account with {UniqueGauge=gauge},state,row.Level);
            return saved==null ? null : new(saved,upgraded,result,value,gauge);
        }
    }
}

public sealed partial class GameServer
{
    private async Task HandleUniqueAvatarAsync(Stream stream,GameSession s,byte[] body)
    {
        if(!CurrentPlayer(s) || s.Phase!="Town" || s.SpecialRunKind!=0 || s.SpecialRunPartyId!=0 ||
            IsAnyRaidChannel(s) || _store.UpgradeAvatar(s.Selected!,body,RandomNumberGenerator.GetInt32(10000)) is not {} result)
        {
            await SendAsync(stream,s,1,1787,[0,0,0],"avatar-rejected1787");
            return;
        }
        ApplyTicketRow(s,result.Row);
        var ack=new List<byte>{1,(byte)(result.Upgraded?1:0)};
        Wire.PutU32(ack,result.Product);
        Wire.PutU32(ack,(uint)result.Value);
        await SendAsync(stream,s,1,1787,ack.ToArray(),"avatar-result1787");
        await SendAsync(stream,s,0,1929,BitConverter.GetBytes(result.Gauge),"avatar-gauge1929");
        await SendItemMain13Async(stream,s);
        await SendAvatarInventoryAsync(stream,s);
        int mode=BitConverter.ToInt32(body,13);
        string cost=mode switch {0=>"玄晶×1",1=>"高级装扮×2（不消耗玄晶）",_=>"稀有装扮×2、玄晶×12"};
        string outcome=result.Upgraded?"成功":"未升级";
        _log.Write($"DIAG avatar1787 id={result.Row.Id} mode={mode} upgraded={result.Upgraded} product={result.Product} gauge={result.Gauge}");
        await ActivityTextAsync(stream,s,$"神器装扮{outcome}，消耗{cost}。能量 {result.Gauge}/4，下次升级概率 {(result.Gauge==4?10:5)}%。");
    }
}
