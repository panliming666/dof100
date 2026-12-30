using FreshRoot;
using System.Text.Json.Nodes;

internal static class December30Cases
{
    internal static void Rules(Action<bool,string> check,string output)
    {
        var row=new CharRow(1,"test",0,"test",100,0,"{}");
        var activities=new ActivityControl(output);
        var batch=row with {StateJson="""{"inventory":[[65,3038,1],[9,100050949,1]]}"""};
        check(!CharStore.TryPrepareSale(batch,[(0,65,1),(0,9,1)],out _,out _,out var reason) &&
            reason.Contains("第2件") && reason.Contains("100050949") && reason.Contains("售价") &&
            CharStore.GetInventory(batch).Count==2,"sale identifies the rejected item in a mixed batch");
        foreach(int bits in new[]{0,1,2,16,19})
        {
            var role=row with {StateJson=new JsonObject{["ex_equip_slot_stat"]=bits}.ToJsonString()};
            var offers=QuestCatalog.Available(role,activities);
            foreach(var (bit,first,second,follow) in new[]{(1,674u,649u,676u),(2,675u,650u,677u),(16,2635u,2636u,2711u)})
            {
                bool open=(bits&bit)!=0;
                check(offers.Contains(first)!=open && QuestCatalog.CanAccept(role,first,activities)!=open &&
                    !QuestCatalog.CanAccept(role,second,activities) && offers.Contains(follow)==open &&
                    QuestCatalog.CanAccept(role,follow,activities)==open,"slot offers "+bits+"/"+first);
            }
        }
        check(Enumerable.Range(0,16).All(j=>AvatarOptionRules.CanWear(row with {Job=j},401590149,0)),"pass aura all jobs");
        var q=EquipmentAdjustments.Data.Value.Quality[490711025];
        check(q.MinimumPercent==80 && q.MaximumPercent==99 && q.ExcludedRarities.Contains(7),"silver box range and exclusions");
        byte[] body=new byte[19];body[0]=71;BitConverter.GetBytes(294u).CopyTo(body,7);
        check(GameServer.WatcherAction(body,490022949) && !GameServer.WatcherAction(body,31),"watcher action validates item");
        body[18]=1;
        check(!GameServer.WatcherAction(body,490022949),"watcher rejects extra data");
        foreach(byte list in new byte[]{2,12})
            check(GameServer.ReadProtection(705,[list,0,0],out var slot) && slot==0 &&
                  GameServer.ProtectionReply(0,list)[1]==list && !GameServer.ReadProtection(267,[list,0,0],out _),
                  "cargo pin reply and equipment separation "+list);
        var storage=row with {StateJson="""{"personal_cargo_items":[[0,100180675,1],[4,3027,1]]}"""};
        var pinned=storage with {StateJson=CharStore.PlanCargoPin(storage,705,0,8)!};
        var swapped=pinned with {StateJson=CharStore.PlanCargoSwap(pinned,8,0,4,100180675,3027,1)!};
        check(CharStore.GetPersonalCargo(swapped).Contains((4,100180675L,1L)) && CharStore.LockedInBag(swapped,131076) &&
            CharStore.GetPersonalCargo(swapped).Contains((0,3027L,1L)),"two occupied cargo slots exchange with pin");
        var safe=JsonNode.Parse(pinned.StateJson)!.AsObject();
        safe["equipment_lock"]=new JsonObject{["131072"]=100180675};
        check(CharStore.PlanCargoSwap(pinned with {StateJson=safe.ToJsonString()},8,0,4,100180675,3027,1)==null,
            "manual cargo drag still respects equipment lock");
        var sorted=pinned with {StateJson=CharStore.PlanCargoSort(pinned,8)};
        check(CharStore.GetPersonalCargo(sorted).Contains((0,100180675L,1L)) &&
            CharStore.GetPersonalCargo(sorted).Contains((1,3027L,1L)) &&
            CharStore.PlanCargoPin(storage,705,8,8)==null && CharStore.PlanCargoPin(storage,705,1,8)==null,
            "cargo sort preserves first pinned slot and rejects empty/out-of-range pins");
        var owl=new GameSession{Selected=row with {StateJson="""{"inventory":[[65,2660234,1]]}"""},Phase="Dungeon",DungeonId=123};
        check(GameServer.OwlDeposit(owl,0,2) && !GameServer.OwlDeposit(owl,2,0) && !GameServer.OwlDeposit(owl,0,12),
            "unlimited owl only permits personal deposits");
        owl.Selected=row;
        check(!GameServer.OwlDeposit(owl,0,2),"no dungeon cargo without owl");
    }
}
