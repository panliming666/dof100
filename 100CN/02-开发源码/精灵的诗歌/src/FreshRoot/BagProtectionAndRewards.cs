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

    // Native right click needs a booster, not the underlying CERA entitlement.
    internal static (long Box,int Units) JarContractBox(long item)=>item switch
    {
        // The 10088649..51 boosters have unresolved name/explain keys in CN100.
        // These localized boosters have identical one-day benefits and trade flags.
        30 or 10088649=>(490700043,1),43 or 10088650=>(490700040,1),
        2660703 or 10088651=>(490700037,1),10000391=>(10150919,1),
        31=>(10150916,1),44=>(10150917,1),2660409=>(10150918,1),
        10000388=>(10150919,3), // the native crystal booster grants one day
        _=>(item,1)
    };
    internal static bool IsJarContract(long item)=>PremiumContracts.Rules.ContainsKey(item) && JarContractBox(item).Box!=item;

    internal static string? PlanJarContracts(CharRow row)
    {
        var bag=GetInventory(row);
        if(!bag.Any(i=>JarContractBox(i.ItemId).Box!=i.ItemId))return null;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        bool changed=false;
        for(int i=0;i<bag.Count;i++)
        {
            var (slot,item,count)=bag[i];
            var (box,units)=JarContractBox(item);
            if(box==item || count<=0 || count>StackCapacity(box)/units ||
               bag.Count(x=>x.Slot==slot)!=1 || !AllowedBagPosition(row,item,slot) ||
               !AllowedBagPosition(row,box,slot) || LockedForCraft(root,slot,false))continue;
            if(root[PositionProtection] is JsonObject pins && pins[slot.ToString()]!=null)
            {
                if(pins[slot.ToString()] is not JsonValue pin || !pin.TryGetValue<long>(out var id) || id!=item)continue;
                pins[slot.ToString()]=box;
            }
            else if(root[PositionProtection]!=null && root[PositionProtection] is not JsonObject)continue;
            bag[i]=(slot,box,count*units);
            changed=true;
        }
        return changed ? WriteReceivedItems(row,root.ToJsonString(),bag) : null;
    }

    internal CharRow? NormalizeJarContracts(CharRow row)=>
        PlanJarContracts(row) is {} state ? CommitCharacterState(row,state) : null;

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

    internal static string? PlanCargoPin(CharRow row,ushort op,ushort slot,int capacity)
    {
        if(op is not (705 or 706) || slot>=capacity)return null;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if(root[PositionProtection]!=null && root[PositionProtection] is not JsonObject)return null;
        var pins=root[PositionProtection] as JsonObject ?? new JsonObject();
        string key=(131072+slot).ToString();
        if(op==705)
        {
            var items=GetPersonalCargo(row).Where(x=>x.Slot==slot).ToArray();
            if(items.Length!=1 || items[0].Count<1)return null;
            if(root[PositionProtection]==null)root[PositionProtection]=pins;
            pins[key]=items[0].ItemId;
        }
        else if(pins.Remove(key) && pins.Count==0)root.Remove(PositionProtection);
        return root.ToJsonString();
    }

    internal CharRow? SetProtection(CharRow row,ushort op,ushort slot,byte list=0)
    {
        if(list==2)
        {
            var plan=PlanCargoPin(row,op,slot,GetCargoCapacity(row));
            return plan==null?null:plan==row.StateJson?row:CommitCharacterState(row,plan);
        }
        if(list==12)
        {
            var snapshot=AccountCargoSnapshot(row.AccountId);
            var projected=AccountCargoVirtual(row,snapshot);
            var plan=PlanCargoPin(projected,op,slot,snapshot["Capacity"]?.GetValue<int>()??0);
            if(plan==null)return null;
            if(plan==projected.StateJson)return row;
            var updated=snapshot.DeepClone().AsObject();
            var attrs=(updated["Attributes"]??=new JsonObject()).AsObject();
            var saved=JsonNode.Parse(plan)![PositionProtection] as JsonObject;
            var pins=new JsonObject();
            if(saved!=null)foreach(var pair in saved)
                if(int.TryParse(pair.Key,out int key)&&key is >=131072 and <196608)pins[pair.Key]=pair.Value?.DeepClone();
            attrs[PositionProtection]=pins;
            return CommitAccountCargoItems(row,row.StateJson,snapshot,updated);
        }
        if(list!=0)return null;
        var next=PlanProtection(row,op,slot);
        return next==null ? null : next==row.StateJson ? row : CommitCharacterState(row,next);
    }
}

public sealed partial class GameServer
{
    // Some CN100 contract templates do not issue C44 when right-clicked.
    // Normal town chat offers explicit one-item redemption of existing stock.
    private async Task<bool> TryJarContractChatAsync(Stream stream,GameSession s,byte[] body)
    {
        if(s.Phase!="Town" || s.Selected is not {} before || !CurrentPlayer(s) ||
           NativeChat.Read(body) is not {Mode:0 or 2 or 3,Text:var text})return false;
        long item=text switch {
            "使用霸王契约"=>31, "使用达人契约"=>44, "使用成长契约"=>2660409, "使用晶之契约"=>10000388, _=>0
        };
        if(item==0)return false;
        var entry=CharStore.GetInventory(before).FirstOrDefault(i=>i.ItemId==item && i.Count>0 &&
            CharStore.AllowedBagPosition(before,item,i.Slot) && !CharStore.LockedInBag(before,i.Slot));
        if(entry.ItemId==0 || _store.UseJarContract(before,(ushort)entry.Slot,item) is not {} after)
        {
            await ActivityFeedbackAsync(stream,s,"未使用契约，请检查背包中的3天契约和物品锁。");
            return true;
        }
        ApplyTicketRow(s,after);
        await SendCraftChangesAsync(stream,s,before);
        await SendPremiumContractsAsync(stream,s);
        await ActivityFeedbackAsync(stream,s,$"已{text[2..]}，有效期增加3天。");
        return true;
    }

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
           (body[0]!=0 && !(body[0] is 2 or 12 && op is 705 or 706)) || body.AsSpan(3).IndexOfAnyExcept((byte)0)>=0)return false;
        slot=BitConverter.ToUInt16(body,1);
        return true;
    }

    internal static byte[] ProtectionReply(ushort slot,byte list=0)=>[1,list,(byte)slot,(byte)(slot>>8),0,0,0,0];
    internal static byte[] ProtectionState(ushort slot,bool locked)=>
        [1,0,0,(byte)slot,(byte)(slot>>8),locked?(byte)1:(byte)0,0,0];

    private async Task HandleBagProtectionAsync(Stream stream,GameSession s,ushort op,byte[] body)
    {
        if(!CurrentPlayer(s) || s.Phase!="Town" || !ReadProtection(op,body,out var slot) ||
           _store.SetProtection(s.Selected!,op,slot,body[0]) is not {} after)
        {
            await SendAsync(stream,s,1,op,Packets.Fail(20),"bag-protection-reject");
            return;
        }
        ApplyTicketRow(s,after);
        await SendAsync(stream,s,1,op,ProtectionReply(slot,body[0]),"bag-protection");
        if(op is 267 or 268)await SendAsync(stream,s,0,251,ProtectionState(slot,op==267),"equipment-lock251");
    }

    private async Task PublishMovedPinsAsync(GameSession viewer,byte list,ushort a,ushort b,JsonObject? pins)
    {
        bool first=pins?[(131072+a).ToString()]!=null,second=pins?[(131072+b).ToString()]!=null;
        if(first!=second)
            await SendToSessionAsync(viewer,1,706,ProtectionReply(first?b:a,list),"cargo-pin-moved706");
        if(pins is {Count:>0} && viewer.Stream is {} stream && CurrentPlayer(viewer))
            await ReplayBagProtectionAsync(stream,viewer,list);
    }

    private async Task ReplayCargoPinsAsync(Stream stream,GameSession s,byte list,JsonObject pins,
        System.Collections.Generic.List<(int Slot,long ItemId,long Count)> items)
    {
        foreach(var item in items)
            if(item.Slot is >=0 and <=65535 && pins[(131072+item.Slot).ToString()] is JsonValue v &&
                v.TryGetValue<long>(out var template) && template==item.ItemId)
                await SendAsync(stream,s,1,705,ProtectionReply((ushort)item.Slot,list),"cargo-position-restore705");
    }

    private async Task ReplayBagProtectionAsync(Stream stream,GameSession s,byte? onlyList=null)
    {
        var row=s.Selected!;
        if(onlyList is null or 12)
        {
            var account=_store.AccountCargoSnapshot(row.AccountId);
            if(account["Attributes"]?[CharStore.PositionProtection] is JsonObject shared)
                await ReplayCargoPinsAsync(stream,s,12,shared,CharStore.GetPersonalCargo(CharStore.AccountCargoVirtual(row,account)));
            if(onlyList==12)return;
        }
        if(!row.StateJson.Contains(CharStore.EquipmentProtection,StringComparison.Ordinal) &&
           !row.StateJson.Contains(CharStore.PositionProtection,StringComparison.Ordinal))return;
        var state=JsonNode.Parse(row.StateJson)!;
        foreach(var key in new[]{CharStore.EquipmentProtection,CharStore.PositionProtection})
        {
            if(state[key] is not JsonObject locks)continue;
            if(key==CharStore.PositionProtection && onlyList is null or 2)
                await ReplayCargoPinsAsync(stream,s,2,locks,CharStore.GetPersonalCargo(row));
            if(onlyList==2)continue;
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
