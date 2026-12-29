using FreshRoot;
using System.Reflection;
using System.Text.Json.Nodes;

internal static class PlayerReportCases
{
    private static void Airship(Action<bool,string> check)
    {
        int profiles=0;
        var sample=new CharRow(1,"test",0,"test",100,0,"{}");
        for(int job=0;job<16;job++)
        for(int branch=0;branch<=5;branch++)
        {
            var profile=AwakeningProfiles.Get(job,branch,3);
            if(profile==null)continue;
            byte grow=(byte)(48+branch);
            var row=sample with{Job=job,StateJson=CharStore.NewState(job,100,grow)};
            var root=JsonNode.Parse(row.StateJson)!.AsObject();
            if(CharStore.SyncThirdAwakening(row with{Level=99},root,job,grow) ||
               CharStore.SyncThirdAwakening(row,root,job,(byte)(grow-16)) ||
               !CharStore.SyncThirdAwakening(row,root,job,grow) ||
               CharStore.SyncThirdAwakening(row,root,job,grow))throw new Exception($"Invalid awakening transition {job}/{branch}");
            var after=row with{StateJson=root.ToJsonString()};
            if(!AwakeningSp.Enabled(after)||AwakeningProfiles.CompletedTerminal(after,profile)!=6423 ||
               CharStore.GetCompletedQuests(after).Contains(12313u))throw new Exception($"Invalid skill flags {job}/{branch}");
            profiles++;
        }
        check(profiles==63,$"third awakening level, stage, skill flags and idempotency across {profiles} profiles");
        int routes=0,ai=0,boss=0;
        for(uint id=100000003;id<=100000150;id++)
        {
            var route=StormLane.Find(id);
            if(route==null)continue;
            routes++;
            int stone=0,ticket=0;
            foreach(var rm in route.Rooms)
            foreach(var m in Packets.BaseRoomMonsters(rm.Id).Where(m=>m.Item5!=1))
            foreach(var drop in StormMaterials.Roll(id,rm.Id,m.Item2,m.Item4,_=>0))
                if(drop.Item==10312876)stone++;else if(drop.Item==10312874)ticket++;
            if(stone>0)ai++;
            if(ticket>0)boss++;
        }
        check(routes==144 && ai==routes && boss==routes,"all 144 Storm layouts have eligible ore and time stone kills");
        foreach(byte diff in new byte[]{0,1})
        {
            DungeonRewards.WisdomPlan PillarAt(long ticket)
            {
                bool first=true;
                return DungeonRewards.PrepareWisdom(diff,n=>{
                    if(!first)return n-1;
                    first=false;
                    return ticket;
                });
            }
            check(PillarAt(24999).PillarType==6 && PillarAt(25000).PillarType==3 &&
                  PillarAt(34999).PillarType==3 && PillarAt(35000).PillarType==0,
                  $"Wisdom {diff} rainbow 25% and gold 10% exact boundaries");
            var rng=new Random(1418);int hit=0,stones=0,mythics=0;
            for(int i=0;i<10000;i++)
            {
                var plan=DungeonRewards.PrepareWisdom(diff,b=>rng.NextInt64(b));
                if(!plan.Rewards.Any(x=>x.Item==10313459))throw new Exception("Missing wisdom crystal fragments");
                if(plan.Rewards.Any(x=>x.Item==10312874))stones++;
                if(plan.NativeType==6)mythics++;
                if(plan.Rewards.Count(x=>x.Item>=100000000)>(plan.NativeType==6?1:0))hit++;
            }
            check(mythics is >=2350 and <=2650,$"Wisdom {diff} mythic hits {mythics}/10000");
            check(hit is >=4850 and <=5150 && stones is >=2300 and <=2700 && DungeonRewards.WisdomPieceCount(diff)==diff+1,
                $"Wisdom {diff} epic hits {hit}/10000, stones {stones}, separate catalog pieces");
            DungeonRewards.PrepareWisdom(diff,b=>b-1,true,2);
        }
        check(!WatcherDungeons.GuardianMaterials(12176,_=>0).Any() && DungeonRewards.WisdomPieceCount(2)==0,
            "exclude unrelated maps and unsupported difficulties");
        foreach(var group in WatcherDungeons.Routes.GroupBy(r=>r.Layout.Dungeon))
        {
            var best=WatcherDungeons.GuardianMaterials(group.Key,_=>0).ToArray();
            check(best.Any(x=>x.Item==490022671)&&best.Any(x=>x.Item==10313659)&&
                best.Any(x=>x.Item==10313459)==(group.Key==CharStore.WatcherDungeon) &&
                WatcherDungeons.GuardianMaterials(group.Key,n=>n-1).All(x=>x.Item==10313459&&x.Count==11),
                $"guardian hit and miss boundaries for {group.Key}");
            foreach(var path in group)
            {
                var l=path.Layout;
                var run=new WatcherDungeons.Run(1,Guid.NewGuid(),l);
                var state=System.Text.Json.JsonSerializer.Serialize(new{watcher_visit=new{token=run.Token.ToString("N"),dungeon=l.Dungeon,maze=l.Maze}});
                var s=new GameSession{Account="test",Selected=sample with {StateJson=state},DungeonId=l.Dungeon,MapId=l.Boss,ActiveDungeonRoute=l,WatcherRun=run};
                var drops=Packets.BaseRoomMonsters(l.Boss).SelectMany(m=>WatcherDungeons.GroundDrops(s,m.Item1)).ToList();
                if(!drops.Any(d=>d.Item==490020105) || drops.Any(d=>d.Item==10313459)!=(group.Key==CharStore.WatcherDungeon))
                    throw new Exception($"Guardian reward {l.Dungeon}/{l.Maze}");
            }
        }
    }

    private static void StoryLayers(Action<bool,string> check)
    {
        int links=0, routes=0, shared=0;
        foreach(var route in SirocoQuestChain.Layouts.Value.Where(l=>l.Quest!=0 && l.Rooms.Any(r=>r.Layer)))
        {
            routes++;
            foreach(var tile in route.Rooms.GroupBy(r=>(r.X,r.Y)).Where(g=>g.Any(r=>r.Layer)))
            {
                var surface=tile.Single(r=>!r.Layer);
                var here=surface;
                var move=new byte[64];move[0]=surface.X;move[1]=surface.Y;move[10]=1;
                GameSession Member()=>new(){Phase="Dungeon",DungeonId=route.Dungeon,MapId=here.Id,
                    Room=Array.IndexOf(route.Rooms,here),SirocoChainQuest=route.Quest,ActiveDungeonRoute=route};
                foreach(var dest in tile.Where(r=>r.Layer).Append(surface))
                {
                    var leader=Member();var other=Member();
                    if(GameServer.StoryLayerTarget(leader,move)!=dest || !StoryRouteDoors.CanMove(leader,route,dest))
                        throw new InvalidOperationException($"story layer {route.Quest}/{route.Dungeon}: {here.Id}->{dest.Id}");
                    if(dest.Layer)links++;
                    if(GameServer.CanShareStoryLayer(leader,[leader,other],move,dest))
                    {
                        shared++;
                        other.PlayerDead=true;
                        if(GameServer.CanShareStoryLayer(leader,[leader,other],move,dest) ||
                           GameServer.CanShareStoryLayer(other,[leader,other],move,dest))
                            throw new InvalidOperationException("dead member or non-leader changed the party layer");
                    }
                    move[10]=0;
                    if(GameServer.StoryLayerTarget(leader,move)!=(here.Layer?surface:null))
                        throw new InvalidOperationException("explicit origin and surface replay must differ");
                    move[10]=1;
                    here=dest;
                }
            }
        }
        check(routes>=144 && links>=237 && shared>=237,$"story routes={routes} layered rooms={links} shared transitions={shared}");
    }

    internal static void Rules(Action<bool,string> check)
    {
        Airship(check);
        StoryLayers(check);
        var row=new CharRow(1,"test",0,"test",100,0,"{}");
        var equipped=row with {StateJson="""
            {"equipment":[[11,101010950]],"equipment_craft":{"65547":{"Item":101010950,"Type":3,"Upgrade":12}},"durability":{"65547":45}}
            """};
        var entry=GameServer.SelectedActorProfile(equipped,[(40,10)],7);
        check(entry[133]==1 && entry[134]==12 && BitConverter.ToUInt32(entry,135)==101010950 &&
            entry[143]==12 && BitConverter.ToUInt16(entry,144)==45 && entry[161]==3 &&
            entry[275]==1 && BitConverter.ToUInt16(entry,276)==40 && entry[278]==10,
            "first selection Mode1 includes the real +12 weapon, durability and skills before Seria entry");
        var empty=GameServer.SelectedActorProfile(row with {StateJson="""{"equipment":[],"inventory":[[9,101010950,1]]}"""},[],0);
        var visual=GameServer.SelectedActorProfile(row with {StateJson="""{"equipment":[[10,101600018]]}"""},[],0);
        check(empty[133]==0 && empty.Length==183 && visual[133]==1 && visual[134]!=12,
            "reselection clears the main hand when only a bag weapon or cosmetic remains");
        var past=PastQuests.Plan(row);
        check(past.Contains(4740u) && !past.Any(id=>id is >=4741 and <=4745) &&
            !PastQuests.Plan(row with {Level=35}).Contains(4740u) && LevelStory.ExcludedFromSkip(4740),
            "manual past quests allow only overlevel 4740 without changing auto-completion");
        check(GameServer.PlannedRank(7,20,false,1,10,true)==10 &&
            GameServer.PlannedRank(7,20,true,1,10,true)==1 &&
            GameServer.PlannedRank(0,20,true,1,10,true)==0 &&
            GameServer.PlannedRank(13,20,false,1,10,true)==13 &&
            GameServer.PlannedRank(7,20,false,1,10,false)==null &&
            GameServer.PlannedRank(7,20,true,1,10,false)==null,
            "preset limits never create free ranks or reverse direction, manual limits remain strict");

        var view=new SkillSwitchCN.Loadout(40,[new SkillSwitchCN.Part(3,1,7,401500091)]);
        var full=GameServer.SwitchPacket(view);
        check(full.Length==193 && BitConverter.ToUInt16(full)==40 && full[2]==38 &&
            Enumerable.Range(0,38).All(i=>full.AsSpan(3+5*i,5).SequenceEqual(i==3?
                new byte[]{1,3,1,7,0}:new byte[]{0,(byte)i,49,255,255})),
            "N1361 restores skill and occupied part while explicitly clearing 37 stale slots");
        check(GameServer.SwitchPacket(view with {Skill=0}).AsSpan(2).SequenceEqual(full.AsSpan(2)) &&
            GameServer.SwitchPacket(SkillSwitchCN.Empty,view).SequenceEqual(new byte[]{1,0,3,49,255,255}),
            "clear before selection preserves parts and N1360 removal remains a delta");

        byte[] open=[0,67,0,..BitConverter.GetBytes(490711013),127,0,..BitConverter.GetBytes(490711014),3,0];
        check(GameServer.ReadNotebook(open)==((ushort)67,(ushort)127,(ushort)3) &&
            GameServer.ReadNotebook(open[..14])==null && GameServer.ReadNotebook([..open[..13],101,0])==null &&
            GameServer.ReadNotebook([..open[..7],67,..open[8..]])==null &&
            GameServer.ReadNotebook([..open[..9],0,0,0,0,3,0])==null,"C1122 validates both inputs and count");
        var ack=GameServer.NotebookResult(67,127,3,68);
        check(ack.Length==168 && ack[0]==1 && BitConverter.ToUInt16(ack,3)==3 &&
            BitConverter.ToUInt32(ack,13)==490711015 && BitConverter.ToUInt32(ack,17)==3,
            "C1122 reports incremental gain separately from the bag");
        var actor=Packets.Mode1WithEquipment([(11,101010950u)],S100LogBytes.TownUserInfo549,null,null,
            new(){[65547]=new(101010950,3,0,12)});
        int at=actor.AsSpan().IndexOf(BitConverter.GetBytes(101010950))-1;
        check(at>=0 && actor[at]==12 && actor[at+9]==12 && actor[at+27]==3 && actor[at+18]==3 &&
            Packets.AmplifiedWorn14(row)==null,"actor slot 12 preserves amplification with zero value and +12 level");
    }

    internal static void Persistence(CharStore store,Action<bool,string> check)
    {
        string suffix=Guid.NewGuid().ToString("N")[..7],account="report_"+suffix;
        store.EnsureAccount(account);
        var row=store.CreateCharacter(account,"P"+suffix,0,0)!;
        var commit=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,
            null,[typeof(CharRow),typeof(string)],null)!;
        var state=JsonNode.Parse(row.StateJson)!.AsObject();
        ushort book=(ushort)CharStore.BagRange(row,490711013).Start;
        ushort key=(ushort)Math.Max(book+1,CharStore.BagRange(row,490711014).Start);
        state["inventory"]=new JsonArray(new JsonArray(book,490711013,3),new JsonArray(key,490711014,3));
        string staged=PetInventory.Write(state.ToJsonString(),[new(0,63022,123),new(1,100330837,124)]);
        row=(CharRow)commit.Invoke(store,[row,staged])!;
        check(store.UnpackDanjin(row,book,490711013,key+1)==null &&
            store.UnpackDanjin(row,book,490711013,key,4)==null,"wrong key slot or insufficient stock refuses notebook");
        var full=JsonNode.Parse(row.StateJson)!.AsObject();
        var range=CharStore.BagRange(row,490711015);
        // Consumables can spill into unused quick slots after their own tab fills.
        for(int i=3;i<=8;i++)full["inventory"]!.AsArray().Add(new JsonArray(i,490711013,3));
        for(int i=range.Start;i<=range.End;i++)
            if(i!=book && i!=key)full["inventory"]!.AsArray().Add(new JsonArray(i,490711013,3));
        row=(CharRow)commit.Invoke(store,[row,full.ToJsonString()])!;
        check(store.UnpackDanjin(row,book,490711013,key)==null,"full output bag refuses the exchange");
        // A successful optimistic commit against the same snapshot also proves no debit.
        row=(CharRow)commit.Invoke(store,[row,staged])!;
        var first=store.UnpackDanjin(row,book,490711013,key)!;
        var batch=store.UnpackDanjin(first.Row,book,490711013,key,2)!;
        row=batch.Row;
        check(CharStore.GetInventory(row).Single(x=>x.ItemId==490711015).Count==3 &&
            CharStore.GetInventory(row).All(x=>x.ItemId is not (490711013 or 490711014)) &&
            store.UnpackDanjin(row,book,490711013,key)==null,"single then batch consume exactly three pairs and reject repeats");
        check(store.MovePet(row,7,0,63022,3,26,0,1)==null,"an egg cannot be worn");
        row=store.HatchPet(row,0,63022)!;
        check(store.HatchPet(row,0,63022)==null,"repeated hatch refused");
        row=store.HatchPet(row,1,100330837)!;
        row=store.MovePet(row,7,0,63023,3,26,0,1)!.Row;
        check(PetInventory.Read(row).Any(p=>p.Slot==1000 && p.Item==63023) &&
            PetInventory.Read(row).Any(p=>p.Slot==1 && p.Item==100330838),
            "both Bobbie eggs hatch and the resulting pet equips in slot 26");
    }
}
