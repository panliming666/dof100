#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    internal const long PresetVoucher=490704493;
    internal const int InitialPresets=2, MaximumPresets=6;
    private const string PresetSlots="avatar_preset_slots", PresetCooldown="avatar_preset_ready_ms";

    internal static int AvatarPresetSlots(CharRow row) =>
        JsonNode.Parse(row.StateJson)?[PresetSlots] is JsonValue n && n.TryGetValue<int>(out int count)
            ? Math.Clamp(count,InitialPresets,MaximumPresets) : InitialPresets;

    // Inactive pages reference real items. They are never an extra source of assets.
    internal sealed record PresetPiece(int Part,long Item,int Period,long Started,int Ability,ushort Color,uint Look);
    internal sealed record PresetBook(int Active,Dictionary<int,PresetPiece[]> Pages);
    private const string PresetKey="avatar_presets_v1";

    internal static PresetBook? ReadPresets(CharRow row)
    {
        var data=JsonNode.Parse(row.StateJson)?[PresetKey];
        if(data==null)return new(0,new());
        int count=AvatarPresetSlots(row);
        try
        {
            var book=data.Deserialize<PresetBook>();
            if(book?.Pages==null || book.Active<0 || book.Active>=count)return null;
            foreach(var (index,items) in book.Pages)
                if(index<0 || index>=count || index==book.Active || items==null || items.Length>12 ||
                   items.Any(p=>p==null || p.Item is <=0 or >=uint.MaxValue ||
                       p.Part is not (>=0 and <=10 or 24) || p.Period is <1 or >3 ||
                       (AvatarWornSlot(p.Item)!=p.Part && !(p.Part==24 && AvatarWornSlot(p.Item)==9))) ||
                   items.DistinctBy(p=>p.Part).Count()!=items.Length)return null;
            return book;
        }
        catch(JsonException){return null;}
    }

    internal CharRow? SwitchPreset(CharRow row,byte target,out string reason)
    {
        reason="请重新选择已开启的装扮预设。";
        var book=ReadPresets(row);
        if(book==null || target>=AvatarPresetSlots(row))return null;
        if(target==book.Active)return row;
        var incoming=book.Pages.GetValueOrDefault(target) ?? [];
        var worn=GetWornAvatars(row);
        var tints=AvatarTints(row);
        var current=new List<PresetPiece>();
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        reason="请先检查装扮栏中的物品与穿戴状态。";
        foreach(var (part,id) in GetEquipment(row).Where(e=>e.EquipSlot is >=0 and <=10 or 24))
        {
            var item=worn.FirstOrDefault(w=>w.Slot==part);
            if(item.ItemId!=0 && item.ItemId!=id)return null;
            current.Add(new(part,id,item.ItemId==0?3:item.Period,item.ItemId==0?now:item.PurchasedAt,
                item.Ability,tints.GetValueOrDefault(WornTint+part)?.Color??0,CloneVisual(row,part,id)));
        }
        if(current.DistinctBy(p=>p.Part).Count()!=current.Count ||
           worn.Any(w=>!current.Any(p=>p.Part==w.Slot && p.Item==w.ItemId)))return null;
        var staged=row;
        var unchanged=current.Intersect(incoming).ToHashSet();
        // Equip first so swaps can reuse bag positions, even in a full inventory.
        foreach(var piece in incoming.Except(unchanged))
        {
            var match=GetAvatarInventory(staged).Where(i=>i.ItemId==piece.Item && i.Period==piece.Period &&
                i.PurchasedAt==piece.Started && i.Ability==piece.Ability && i.Count>0 &&
                (AvatarTints(staged).GetValueOrDefault(i.Slot)?.Color??0)==piece.Color).ToArray();
            reason="预设中的装扮缺失、已变更或已过期，已保留当前穿戴。";
            if(match.Length!=1 || match[0].Slot is <0 or >511)return null;
            var prior=current.FirstOrDefault(p=>p.Part==piece.Part);
            var plan=PlanAvatarMove(staged,1,(ushort)match[0].Slot,(uint)piece.Item,3,
                (ushort)ActorSlotForEquipSlot(piece.Part),(uint)(prior?.Item??0),1);
            if(plan==null)return null;
            staged=plan.Row;
        }
        foreach(var piece in current.Where(p=>!incoming.Any(x=>x.Part==p.Part)))
        {
            reason="装扮栏空间不足或装扮无法取下，已保留当前穿戴。";
            var plan=PlanAvatarMove(staged,3,(ushort)ActorSlotForEquipSlot(piece.Part),
                (uint)piece.Item,1,ushort.MaxValue,0,1);
            if(plan==null)return null;
            staged=plan.Row;
        }
        var state=JsonNode.Parse(staged.StateJson)!.AsObject();
        var visuals=new JsonObject();
        foreach(var p in incoming.Where(p=>p.Look!=0 && ClonePart(row.Job,p.Part,p.Item) && DonorPart(row.Job,p.Part,p.Look)))
            visuals[p.Part.ToString()]=new JsonArray(p.Item,p.Look);
        if(visuals.Count>0)state[CloneVisuals]=visuals;else state.Remove(CloneVisuals);
        book.Pages[book.Active]=current.ToArray();
        book.Pages.Remove(target);
        state[PresetKey]=JsonSerializer.SerializeToNode(new PresetBook(target,book.Pages));
        reason="装扮状态已更新，请重新选择预设。";
        return CommitCharacterState(row,state.ToJsonString());
    }

    internal CharRow? ExpandAvatarPreset(CharRow row,ushort slot,long now,out string reason)
    {
        reason="装扮预设扩展失败，请检查扩展券及物品锁。";
        if(row.Level<1 || !AllowedBagPosition(row,PresetVoucher,slot))return null;
        var root=PrepareBagRemoval(row,[(0u,slot,PresetVoucher,1L)],out var bag);
        if(root==null)return null;
        int count=InitialPresets;
        if(root[PresetSlots]!=null && (root[PresetSlots] is not JsonValue v ||
            !v.TryGetValue<int>(out count) || count<InitialPresets || count>MaximumPresets))return null;
        if(count==MaximumPresets){reason="装扮预设橱窗已达到6个，扩展券已保留。";return null;}
        if(root[PresetCooldown] is JsonValue timer && timer.TryGetValue<long>(out long until) && now<until)
        {reason="装扮预设扩展券冷却中，请稍后再试。";return null;}
        root[PresetSlots]=count+1;
        root[PresetCooldown]=now+5000;
        return CommitCharacterState(row,WithInventory(root.ToJsonString(),bag));
    }
}

public static partial class Packets
{
    // N1585 uses the live actor for the active page. Inactive previews have
    // a byte part index, two IDs, dye pair, visual field and 30 bytes of detail.
    internal static byte[] AvatarPresets1585(CharRow row)
    {
        int count=CharStore.AvatarPresetSlots(row);
        var book=CharStore.ReadPresets(row);
        using var buffer=new MemoryStream();
        using var writer=new BinaryWriter(buffer);
        writer.Write((byte)(book?.Active??0));
        writer.Write((byte)count);
        for(int i=0;i<count;i++)
        {
            var pieces=book?.Pages.GetValueOrDefault(i)??[];
            writer.Write((byte)i);
            writer.Write(0); // default name
            writer.Write((byte)pieces.Length);
            foreach(var p in pieces)
            {
                writer.Write((byte)CharStore.ActorSlotForEquipSlot(p.Part));
                writer.Write((uint)p.Item);
                writer.Write(p.Look);
                writer.Write(p.Color);
                writer.Write((ushort)0);
                writer.Write(0u);
                writer.Write(new byte[30]);
            }
        }
        return buffer.ToArray();
    }
}

public sealed partial class GameServer
{
    private async Task SwitchAvatarPresetAsync(Stream stream,GameSession s,byte[] body)
    {
        string reason="请在普通城镇选择已开启的装扮预设。";
        var before=s.Selected;
        var saved=body.Length==1 && before!=null && CurrentPlayer(s) && s.Phase=="Town" && !DuelChannel(s)
            ? _store.SwitchPreset(before,body[0],out reason) : null;
        if(saved==null)
        {
            await SendAsync(stream,s,1,1586,Packets.Fail(20),"preset-denied1586");
            if(before!=null && CurrentPlayer(s))
            {
                await SendAsync(stream,s,0,1585,Packets.AvatarPresets1585(before),"preset-reset1585");
                await ActivityFeedbackAsync(stream,s,reason);
            }
            return;
        }
        ApplyTicketRow(s,saved);
        await SendAsync(stream,s,1,1586,new byte[]{1,body[0]},"preset-applied1586");
        if(before!=saved)
        {
            DiscardChangedBeast(s);
            await SendAvatarInventoryAsync(stream,s);
            var bag=CharStore.GetAvatarInventory(saved);
            foreach(var old in CharStore.GetAvatarInventory(before!).Where(v=>!bag.Any(i=>i.Slot==v.Slot)))
                await SendAsync(stream,s,0,14,Packets.AvatarRow168(old.Slot,0,3,0,0,0),"preset-cleared14");
            await SendAsync(stream,s,0,2,UserInfo637For(s,2),"preset-summary");
            await SendAsync(stream,s,0,2,TownUserInfo549For(s),"preset-actor");
            await NotifyBeastPeersAsync(s);
        }
        await SendAsync(stream,s,0,1585,Packets.AvatarPresets1585(saved),"preset-current1585");
    }

    private async Task UsePresetVoucherAsync(Stream stream,GameSession s,ushort slot,byte[] body,bool action)
    {
        string reason="请在普通城镇使用装扮预设橱窗扩展券。";
        CharRow? after=null;
        if(CurrentPlayer(s) && s.Selected is {} row && s.Phase=="Town" && !DuelChannel(s))
        {
            reason="请重新选择装扮预设橱窗扩展券。";
            if(!action || (body[2]==0 && BitConverter.ToUInt32(body,3)==0 && BitConverter.ToUInt64(body,11)==0))
                after=_store.ExpandAvatarPreset(row,slot,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),out reason);
        }
        if(after==null)
        {
            if(action)await SendTicket507FailAsync(stream,s,slot,220);
            else await SendAsync(stream,s,1,44,Packets.Fail(20),"preset-rejected44");
            if(CurrentPlayer(s))await ActivityFeedbackAsync(stream,s,reason);
            return;
        }
        ApplyTicketRow(s,after);
        if(action)
            await SendAsync(stream,s,1,507,new byte[]{1,(byte)slot,(byte)(slot>>8),0,220,0,0,0},"preset-expanded507");
        else await SendGrowthUseAckAsync(stream,s,slot,CharStore.PresetVoucher,body);
        await SendGrowthSupplyAsync(stream,s,slot,CharStore.PresetVoucher);
        await SendAsync(stream,s,0,1585,Packets.AvatarPresets1585(after),"preset-expanded1585");
        await ActivityFeedbackAsync(stream,s,$"装扮预设橱窗已扩展至{CharStore.AvatarPresetSlots(after)}个。");
    }
}
