#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    internal const long MythLight=490023249;
    internal static string? PlanMythLight(CharRow row)
    {
        var bag=GetInventory(row);
        if(!bag.Any(x=>x.ItemId==MythLight && x.Slot is >=3 and <=120))return null;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        bool changed=false;
        foreach(var old in bag.Where(x=>x.ItemId==MythLight && x.Slot is >=3 and <=120).ToArray())
        {
            if(LockedForCraft(root,old.Slot))continue;
            var staged=bag.ToList();
            staged.Remove(old);
            if(!PlaceInBag(row,staged,MythLight,old.Count,out _))continue;
            bag=staged;
            changed=true;
        }
        return changed ? WriteReceivedItems(row,row.StateJson,bag) : null;
    }

    internal CharRow? RepairMythLight(CharRow row) =>
        PlanMythLight(row) is {} state ? CommitCharacterState(row,state) : null;

    internal static bool IsJarContract(long item)=>item is 31 or 44 or 2660409 or 10000388;

    internal CharRow? UseJarContract(CharRow row,ushort slot,long item)
    {
        if(!IsJarContract(item) || !PremiumContracts.Rules.ContainsKey(item) ||
           !AllowedBagPosition(row,item,slot))return null;
        var root=PrepareBagRemoval(row,[(0u,slot,item,1L)],out var bag);
        return root==null ? null : CommitPremiumGift(row,WithInventory(root.ToJsonString(),bag),
            [new GiftCatalog.Reward(item,1,"premium")]);
    }

    // A paid draw is committed together with the debit. Roll back the whole
    // in-memory placement for a reward that does not fit and mail that reward.
    internal static AuctionEdit? TryPlaceJarReward(AuctionEdit edit,long item,int count)
    {
        var row=edit.After;
        if(count<=0 || CategoryRange(item).Start is not (65 or 121 or 289) ||
           PetProgress.Known(item) && !IsJarContract(item) || AvatarWornSlot(item)>=0 ||
           SharedStone(item) || IsRune(item) || IsTalisman(item))return null;
        var bag=GetInventory(row);
        if(!PlaceInBag(row,bag,item,count,out _))return null;
        var state=WriteReceivedItems(row,row.StateJson,bag);
        return state==null ? null : edit with { After=row with { StateJson=state } };
    }

    internal const string EquipmentProtection="equipment_lock", PositionProtection="sort_lock";
    internal static string? PlanProtection(CharRow row,ushort op,ushort slot)
    {
        if(op is not (267 or 268 or 705 or 706) || slot is <3 or >360)return null;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        string name=op is 267 or 268 ? EquipmentProtection : PositionProtection;
        if(root[name]!=null && root[name] is not JsonObject)return null;
        var map=root[name] as JsonObject ?? new JsonObject();
        var key=slot.ToString();
        if(op is 267 or 705)
        {
            var found=GetInventory(row).Where(x=>x.Slot==slot).ToArray();
            if(found.Length!=1 || !AllowedBagPosition(row,found[0].ItemId,slot) ||
               op==267 && CategoryRange(found[0].ItemId).Start!=9)return null;
            if(map.ContainsKey(key))return row.StateJson;
            map[key]=found[0].ItemId;
            if(root[name]==null)root[name]=map;
        }
        else
        {
            if(!map.Remove(key))return row.StateJson;
            if(map.Count==0)root.Remove(name);
        }
        return root.ToJsonString();
    }

    internal CharRow? SetProtection(CharRow row,ushort op,ushort slot)
    {
        var next=PlanProtection(row,op,slot);
        return next==null ? null : next==row.StateJson ? row : CommitCharacterState(row,next);
    }
}

public sealed partial class GameServer
{
    private async Task ActivateJarContractAsync(Stream stream,GameSession s,ushort slot,uint instance,long item)
    {
        var before=s.Selected!;
        var after=s.Phase=="Town" ? _store.UseJarContract(before,slot,item) : null;
        if(after==null)
        {
            await SendAsync(stream,s,1,44,Packets.Fail(20),"jar-contract-denied44");
            await ActivityFeedbackAsync(stream,s,"请在城镇使用，并检查契约所在栏位和道具锁。");
            return;
        }
        ApplyTicketRow(s,after);
        var ack=new List<byte>{1};
        Wire.PutU16(ack,slot);ack.Add(0);Wire.PutU32(ack,instance);Wire.PutU32(ack,(uint)item);
        await SendAsync(stream,s,1,44,ack.ToArray(),"jar-contract44");
        await SendCraftChangesAsync(stream,s,before);
        await SendPremiumContractsAsync(stream,s);
    }

    internal static bool ReadProtection(ushort op,byte[] body,out ushort slot)
    {
        slot=0;
        if(op is not (267 or 268 or 705 or 706) || (body.Length!=3 && body.Length!=(op==268?16:8)) ||
           body[0]!=0 || body.AsSpan(3).IndexOfAnyExcept((byte)0)>=0)return false;
        slot=BitConverter.ToUInt16(body,1);
        return true;
    }

    internal static byte[] ProtectionReply(ushort slot)=>[1,0,(byte)slot,(byte)(slot>>8),0,0,0,0];
    internal static byte[] ProtectionState(ushort slot,bool locked)=>
        [1,0,0,(byte)slot,(byte)(slot>>8),locked?(byte)1:(byte)0,0,0];

    private async Task HandleBagProtectionAsync(Stream stream,GameSession s,ushort op,byte[] body)
    {
        if(!CurrentPlayer(s) || s.Phase!="Town" || !ReadProtection(op,body,out var slot) ||
           _store.SetProtection(s.Selected!,op,slot) is not {} after)
        {
            await SendAsync(stream,s,1,op,Packets.Fail(20),"bag-protection-reject");
            return;
        }
        ApplyTicketRow(s,after);
        await SendAsync(stream,s,1,op,ProtectionReply(slot),"bag-protection");
        if(op is 267 or 268)await SendAsync(stream,s,0,251,ProtectionState(slot,op==267),"equipment-lock251");
    }

    private async Task ReplayBagProtectionAsync(Stream stream,GameSession s)
    {
        var row=s.Selected!;
        if(!row.StateJson.Contains(CharStore.EquipmentProtection,StringComparison.Ordinal) &&
           !row.StateJson.Contains(CharStore.PositionProtection,StringComparison.Ordinal))return;
        var state=JsonNode.Parse(row.StateJson)!;
        foreach(var key in new[]{CharStore.EquipmentProtection,CharStore.PositionProtection})
        {
            if(state[key] is not JsonObject locks)continue;
            foreach(var entry in locks)
            {
                if(!ushort.TryParse(entry.Key,out var slot) || slot is <3 or >360)continue;
                if(key==CharStore.EquipmentProtection)
                    await SendAsync(stream,s,0,251,ProtectionState(slot,true),"equipment-lock-restore251");
                else await SendAsync(stream,s,1,705,ProtectionReply(slot),"position-lock-restore705");
            }
        }
    }
}
