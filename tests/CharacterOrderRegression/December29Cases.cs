using FreshRoot;
using System.Text.Json.Nodes;

internal static class December29Cases
{
    internal static void Rules(Action<bool,string> check)
    {
        var row=new CharRow(1,"test",0,"test",100,0,"{}");
        CharRow Inventory(params long[][] slots) => row with {
            StateJson=new JsonObject{["inventory"]=System.Text.Json.JsonSerializer.SerializeToNode(slots)}.ToJsonString()
        };
        const long light=490023249;
        var broken=Inventory([87,light,3],[121,light,2]);
        var migrated=broken with {StateJson=CharStore.PlanMythLight(broken)!};
        check(CharStore.GetInventory(migrated).Single()==(121,light,5) && CharStore.PlanMythLight(migrated)==null,
            "myth material migration and idempotent merge");
        var full=Inventory(Enumerable.Range(121,32).Select(x=>new long[]{x,3038,1}).Append([87,light,1]).ToArray());
        check(CharStore.PlanMythLight(full)==null,"full material bag preserves old stack");
        check(CharStore.AllowedBagPosition(row,light,140) && !CharStore.AllowedBagPosition(row,light,87),
            "myth material range");
        check(CharStore.GmMailChunk(row,490709073)==32 && CharStore.PlaceInBag(row,new(),490709073,2,out _),
            "fatigue mail still batches by available positions");
        var bag=new List<(int Slot,long ItemId,long Count)>();
        check(CharStore.PlaceInBag(row,bag,490709073,2,out _) && bag.Count==2 && bag.All(x=>x.Count==1),
            "fatigue potion remains non-stackable");
        check(new long[]{490710858,490711115,490711030}.All(i=>AccountCargoPolicy.Allows(i,false)) &&
              !AccountCargoPolicy.Allows(490709073,false) && !AccountCargoPolicy.Allows(499999999,false),
              "only audited missing bindings can enter shared cargo");
        var cargo=Packets.AccountCargoItems13(row,JsonNode.Parse("""{"Capacity":16,"Gold":0,"Items":[[0,490710858,1]]}""")!.AsObject());
        check(cargo[0]==12 && BitConverter.ToUInt16(cargo,1)==16 && BitConverter.ToUInt16(cargo,7)==1 &&
              BitConverter.ToUInt16(cargo,9)==0 && BitConverter.ToUInt32(cargo,11)==490710858,
              "shared cargo encodes first item in slot zero after expansion");
        foreach(ushort op in new ushort[]{267,268,705,706})
        {
            check(GameServer.ReadProtection(op,[0,9,0],out var slot) && slot==9 &&
                GameServer.ReadProtection(op,[0,9,0,..new byte[op==268?13:5]],out _) &&
                !GameServer.ReadProtection(op,[1,9,0],out _) && !GameServer.ReadProtection(op,[0,9,0,1,0,0,0,0],out _),
                $"protection C{op} compact and padded requests");
        }
        var gear=Inventory([9,100050949,1]);
        var temporary=JsonNode.Parse(gear.StateJson)!.AsObject();
        temporary["equipment_craft"]=new JsonObject{["9"]=new JsonObject{
            ["Item"]=100050949,["NoDisassembly"]=true,["GrowthUntil"]=DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()}};
        var relic=gear with {StateJson=temporary.ToJsonString()};
        check(CharStore.TryPrepareSale(relic,[(0,9,1)],out var sold,out var gold,out _) && gold==0 &&
            CharStore.GetInventory(relic with {StateJson=sold}).Count==0 &&
            !CharStore.TryPrepareSale(gear,[(0,9,1)],out _,out _,out _),"sale at zero limited to temporary gift relic");
        var locked=gear with {StateJson=CharStore.PlanProtection(gear,267,9)!};
        var both=locked with {StateJson=CharStore.PlanProtection(locked,705,9)!};
        var pin=both with {StateJson=CharStore.PlanProtection(both,268,9)!};
        var clear=pin with {StateJson=CharStore.PlanProtection(pin,706,9)!};
        check(CharStore.LockedInBag(locked,9) && CharStore.LockedInBag(pin,9) && !CharStore.LockedInBag(clear,9)
            && !CharStore.TryPrepareSale(locked,[(0,9,1)],out _,out _,out _),"equipment and position lock independence");
        check(GameServer.ProtectionState(9,true).SequenceEqual(new byte[]{1,0,0,9,0,1,0,0}) &&
            GameServer.ProtectionReply(9).SequenceEqual(new byte[]{1,0,9,0,0,0,0,0}),"N251 and protection reply shape");
        var edit=new CharStore.AuctionEdit(row,row);
        foreach(long contract in new long[]{31,44,10000388,2660409})
        {
            var added=CharStore.TryPlaceJarReward(edit,contract,1);
            check(added!=null && CharStore.GetInventory(added.After).Single().ItemId==contract &&
                CharStore.IsJarContract(contract) && PremiumContracts.Rules[contract].Seconds==259200,
                $"three-day contract {contract} delivered to bag");
        }
        var noSpace=Inventory(Enumerable.Range(65,32).Concat(Enumerable.Range(3,6)).Select(x=>new long[]{x,490709073,1}).ToArray());
        check(CharStore.TryPlaceJarReward(new(noSpace,noSpace),31,1)==null,"full bag falls back to mail");
        long normal=UniqueAvatarRules.Product(1,0,7,false),clone=UniqueAvatarRules.Product(1,0,7,true);
        var copied=row with {StateJson=CharStore.ExchangeCloneVisual(row,"{}",7,clone,normal)};
        check(CharStore.CloneVisual(copied,7,clone)==normal && CharStore.CloneVisual(copied,7,normal)==0,
            "artifact clone inherits same-slot normal look");
        var next=copied with {StateJson=CharStore.ExchangeCloneVisual(copied,copied.StateJson,7,42613,clone)};
        check(CharStore.CloneVisual(next,7,42613)==normal && CharStore.CloneVisual(next,6,42613)==0,
            "rare clone inherits existing clone appearance without crossing parts");
        foreach(uint map in new uint[]{100000222,100000491,100000492,100000493})
        {
            uint actor=Packets.WisdomRewardActor(map);
            check(actor!=0 && Packets.WisdomPhase(map,(ushort)actor)==8 &&
                Packets.WisdomPhase(map,(ushort)(actor-1))!=8,$"Wisdom {map} pillar separate from enemy");
        }
    }
}
