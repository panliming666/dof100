using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;
using MySqlConnector;

internal static class ServiceRepairCases
{
    private sealed class HighestRandom:Random
    {
        public override int Next(int maxValue)=>maxValue-1;
        public override int Next(int minValue,int maxValue)=>maxValue-1;
    }
    internal static void Rules(Action<bool,string> check)
    {
        UpstreamFollowupCases.Rules(check);
        FreeDuelCases.Rules(check);
        var row=new CharRow(17,"synthetic",0,"Role",100,0,"{}");
        var s=new GameSession{Selected=row,Phase="Town",Town=38,Area=1,X=450,Y=235};
        var start=Convert.FromHexString("C201EB00026E00030000000000");
        var motion=SeriaDoorMotion.Read(s,start,1000);
        check(motion!=null && !motion.Reached(s,1500) && motion.Reached(s,2000),"held-down start reaches the Seria portal without a key-up packet");
        check(!motion!.Reached(s,6000),"a stale movement cannot cause a later unsolicited town transition");
        check(!motion.Reached(s,1557) && motion.Reached(s,1558) && motion.WaitMilliseconds(s,1500)==58,
            "captured S100 vertical walk wakes at the doorway deadline instead of the next half-second poll");
        s.Y=269;
        var shortWalk=SeriaDoorMotion.Read(s,Convert.FromHexString("C2010D01026E00030000000000"),1000)!;
        check(!shortWalk.Reached(s,1351) && shortWalk.Reached(s,1352),
            "the repeated y269 doorway walk uses the same 165px/s scale as the observed street samples");
        s.Y=235;
        check(SeriaDoorMotion.Read(s,Convert.FromHexString("8D017301056E00000000000000"),2000)==null,"native key-up cancels held doorway prediction");
        var up=(byte[])start.Clone();up[4]=8;
        check(SeriaDoorMotion.Read(s,up,1000)==null,"walking upwards cannot activate the bottom portal");
        s.Area=0;check(SeriaDoorMotion.Read(s,start,1000)==null,"door prediction never runs in a public street");s.Area=1;
        s.X=900;check(!motion.Reached(s,2000),"moving outside the doorway corridor invalidates a prior held key");
        var dock=Convert.FromHexString("FEFFFFFFFE00000000");
        check(TownTransition.IsUnselectedDockExit(dock) && !TownTransition.IsUnselectedDockExit(dock[..8]),"dock placeholder is recognized only with its complete zero-coordinate shape");
        var ordinary=(byte[])dock.Clone();ordinary[5]=1;
        check(!TownTransition.IsUnselectedDockExit(ordinary),"a nonzero destination is not mistaken for the dock placeholder");
        var shop=ExpertShop.Read(Convert.FromHexString("00010000000101000000F0003501FFFF"));
        check(shop is {Kind:0,Grade:1,Fee:1,X:240,Y:309},"captured disassembler open request retains its actual grade, fee and coordinates");
        check((shop! with{Town=40,Area=1}).Notice(17).SequenceEqual(Convert.FromHexString("00110001000000012800000001000000F00035010100000000")),
            "native N525 create-machine fixture includes raw rank and two four-byte scene identifiers");
        check(shop.Enter(300).SequenceEqual(Convert.FromHexString("010001010000002C010000")),
            "native ACK591 mode-zero fixture retains grade, fee and durability");
        check(ExpertShop.Read(new byte[16])==null && ExpertShop.Read(new byte[3])==null,"malformed shop requests reach rejection rather than a permanent modal wait");
        var blank=AltarRewardPlan.Draw(false,50,new HighestRandom(),(_,_)=>0);
        check(blank.Cards.Length==1 && blank.Cards[0].Item==0 && blank.Cards[0].Count>0,"all-blank altar draws retain a real gold reward so the native reward page can finish");
        var prize=blank.Packet(15);
        check(prize.Length==14 && prize[0]==15 && prize[1]==15 && prize[2]==1 && prize[^3..].SequenceEqual(new byte[3]),"altar reward wire includes the player's nonempty group and all three empty teammate groups");
        check(LoopExchange.Roll(10000,100,new HighestRandom())==100 && LoopExchange.Roll(1,100,new HighestRandom())==0,"certain and failed recycling batches preserve their exact success counts");
        check(LoopExchange.Window("daily",DateTimeOffset.Parse("2026-12-27T05:59:00+08:00"))=="20261226" &&
            LoopExchange.Window("daily",DateTimeOffset.Parse("2026-12-27T06:00:00+08:00"))=="20261227","shop daily limits switch at the game's six-o'clock boundary");
        byte[] Name(string text)=>[..BitConverter.GetBytes(CharacterRenameRequest.Codec.GetByteCount(text)),..CharacterRenameRequest.Codec.GetBytes(text)];
        byte[] request=[0,..Name("Role"),..Name("新名字"),1];
        check(CharacterRenameRequest.Read(request) is {NewName:"新名字",OldName:"Role",Index:0},"native rename parses Chinese names using the roster's encoding");
        check(CharacterRenameRequest.Read(request[..^1])==null && !CharacterRenameRequest.ValidName("有 空格"),"incomplete or invalid rename input is rejected without consuming entitlement");
        check(CharacterRenameRequest.Imported("123_旧名") && !CharacterRenameRequest.Imported("普通_名字"),"free forced rename is restricted to imported numeric-prefix characters");
        long gear=DungeonRewards.Card(60);
        var withBag=typeof(CharStore).GetMethod("WithInventory",BindingFlags.Static|BindingFlags.NonPublic)!;
        string bag=(string)withBag.Invoke(null,["{}",new List<(int Slot,long ItemId,long Count)>{(9,gear,1)}])!;
        var linked=GameServer.PickupPacket(new("角色",gear,1,"测试装备","{player} 获得了 {item}",true),0,2,row with {StateJson=bag});
        int nameSize=BinaryPrimitives.ReadInt32LittleEndian(linked.Body.AsSpan(6));
        int textAt=10+nameSize,textSize=BinaryPrimitives.ReadInt32LittleEndian(linked.Body.AsSpan(textAt));
        int linksAt=textAt+4+textSize;
        check(linked.Opcode==358 && linked.Body[linksAt]==1 && BinaryPrimitives.ReadUInt32LittleEndian(linked.Body.AsSpan(linksAt+5))==gear,
            "system pickup link uses the native one-entry 206-byte item layout and the actual item identifier");
        var plain=GameServer.PickupPacket(new("角色",gear,1,"测试装备","{player} 获得了 {item}",false),0,2,row with {StateJson=bag});
        check(plain.Opcode==118 && BinaryPrimitives.ReadUInt16LittleEndian(plain.Body.AsSpan(4))==65534,
            "plain system pickup broadcast cannot consume the player's own megaphone");
    }

    internal static async Task MySql(AppConfig cfg,CharStore store,FileLog log,string output,Action<bool,string> check)
    {
        string suffix=Guid.NewGuid().ToString("N")[..6],account="svc_"+suffix;
        store.EnsureAccount(account);
        var created=store.CreateCharacter(account,"Svc"+suffix,0,0)!;
        var role=store.SetLevel(account,created.Id,100)!;
        var game=new GameServer(cfg,store,log);
        using var memory=new MemoryStream();
        var s=new GameSession{Authed=true,Account=account,Selected=role,Roster=store.ListCharacters(account),Stream=memory,
            Phase="Town",Town=38,Area=1,X=450,Y=235,BackpackInitSent=true,GamePort=cfg.GamePort};
        ((ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!).TryAdd(role.Id,s);
        var dispatch=typeof(GameServer).GetMethod("DispatchAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var commit=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,null,[typeof(CharRow),typeof(string)],null)!;
        async Task Send(ushort opcode,byte[] bytes){memory.SetLength(0);await (Task)dispatch.Invoke(game,[memory,s,"127.0.0.1",opcode,bytes])!;}
        List<(byte Class,ushort Op,byte[] Body)> Frames()
        {
            memory.Position=0;var rows=new List<(byte,ushort,byte[])>();
            while(memory.Position<memory.Length){var frame=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();rows.Add((frame[0],BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(1)),frame[16..]));}
            return rows;
        }
        bool Ack(ushort opcode)=>Frames().Last(f=>f.Class==1 && f.Op==opcode).Body[0]==1;
        void Refresh(){s.Selected=store.FindCharacter(role.Id)!;s.Roster=store.ListCharacters(account);}
        void Seed(Action<JsonObject> edit)
        {
            Refresh();var root=JsonNode.Parse(s.Selected!.StateJson)!.AsObject();edit(root);
            s.Selected=(CharRow)commit.Invoke(store,[s.Selected,root.ToJsonString()])!;
            if(s.Selected==null)throw new InvalidOperationException("Synthetic service state was not committed");s.Roster=store.ListCharacters(account);
        }
        async Task Invoke(string method,params object[] arguments)=>await (Task)typeof(GameServer).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(game,arguments)!;
        void Sql(string sql){using var db=new MySqlConnection(MySqlNativeStorage.Connection(cfg));db.Open();using var cmd=new MySqlCommand(sql,db);cmd.ExecuteNonQuery();}
        Seed(root=>{root["tutorial_finished"]=true;root["gold"]=10000;root["cera"]=10000;root["expert_job"]=new JsonObject{["id"]=3,["level"]=1,["exp"]=0,["machine_level"]=1,["durability"]=300};});
        var war=new GameSession{SpecialRunKind=5,Evildom=new EvildomRun(0,DateTimeOffset.UtcNow)};
        check(new uint[]{5440,5437,5439,5438}.All(id=>{war.DungeonId=id;return GameServer.EvildomIntermediate(war);}) &&
            new uint[]{5416,5422,5436,100002670}.All(id=>{war.DungeonId=id;return !GameServer.EvildomIntermediate(war);}),
            "Evildom elite sectors bypass ordinary cards, all final sectors keep rewards");
        Seed(root=>root["accepted_quests"]=new JsonArray(8734));
        s.AcceptedQuests=[8734u];s.Area=0;
        await Invoke("MeetWeeklyDirectorAsync",memory,s,true);
        check(!AwakeningDialogue.Ready(s.Selected!,8734),"weekly meeting stays pending outside inn");
        s.Area=1;
        await Invoke("MeetWeeklyDirectorAsync",memory,s,true);
        check(AwakeningDialogue.Ready(store.FindCharacter(role.Id)!,8734) && Frames().Any(x=>x.Op==561),
            "weekly meeting recorded at inn for an active commission");
        memory.SetLength(0);
        await Invoke("MeetWeeklyDirectorAsync",memory,s,true);
        check(memory.Length==0,"weekly meeting is idempotent");
        await Send(34,[34,0,..BitConverter.GetBytes((ushort)8734),255,255]);
        check(Ack(34) && CharStore.GetCompletedQuests(store.FindCharacter(role.Id)!).Contains(8734u),
            "weekly commission still requires a successful C34 hand-in");
        foreach(int box in new[]{490710873,490710874,490710867})
        {
            Seed(root=>root["inventory"]=new JsonArray(new JsonArray(65,box,1)));
            int startFruit=store.AdventureMaterials(account).Count(ForestFestival.Fruit);
            await Send(160,[65,0,1,0,0,0]);
            var wallet=store.AdventureMaterials(account);
            check(wallet.Count(ForestFestival.Fruit)==startFruit+(box==490710867 ? 2 : 1) && Frames().Any(x=>x.Op==13 &&
                x.Body.SequenceEqual(Packets.AradInventory(wallet))),"world tree account fruit and N13 after box "+box+" total="+wallet.Count(ForestFestival.Fruit));
        }
        var switches=game.Activities.Read();
        game.Activities.Update(switches.Revision,true,[new(2520,"阿拉德探险记",true)]);
        var pass=store.GetBattlePass(account);pass.Level=5;
        var consumable=CharStore.BagRange(s.Selected!,15);
        Seed(root=>{
            var full=new JsonArray();
            for(int slot=3;slot<=8;slot++) full.Add(new JsonArray(slot,490709073,1));
            for(int slot=consumable.Start;slot<=consumable.End;slot++)
                full.Add(new JsonArray(slot,slot==consumable.Start ? 15 : 490709073,1));
            root["inventory"]=full;
        });
        s.Selected=store.SaveBattlePass(s.Selected!,pass)!;Refresh();
        await Send(1768,[..new byte[13],1,0,5,0,0,0]);
        check(Ack(1768) && store.GetBattlePass(account).Claimed[0]==16 &&
            CharStore.GetInventory(store.FindCharacter(role.Id)!).Single(i=>i.ItemId==15).Count==2,
            "partial bulk keeps blocked levels and grants the last stackable tier");
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(consumable.Start,15,2)));
        await Send(1768,[..new byte[13],1,0,5,0,0,0]);
        var bulk=Frames();
        check(Ack(1768) && bulk.FindIndex(f=>f.Op==1768)<bulk.FindIndex(f=>f.Op==13) &&
            store.GetBattlePass(account).Claimed[0]==21 &&
            CharStore.GetInventory(store.FindCharacter(role.Id)!).Single(i=>i.ItemId==15).Count==2,
            "battle pass retry delivers other unlocked rows after ack, no duplicate");
        await Send(1768,[..new byte[13],0,0,1,0,0,0]);
        check(Frames().Any(f=>f.Op==1768 && f.Body.SequenceEqual(new byte[]{0,1,0})),
            "duplicate single claim returns native rejection");
        pass=store.GetBattlePass(account);pass.Level=86;pass.Premium=true;
        s.Selected=store.SaveBattlePass(s.Selected!,pass)!;Refresh();
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(65,490710305,1)));
        await Send(1768,[..new byte[13],0,1,86,0,0,0]);
        check(Ack(1768) && CharStore.GetInventory(store.FindCharacter(role.Id)!).Where(i=>i.ItemId==490710305).Sum(i=>i.Count)==2,
            "claim premium +10 ticket while carrying the same ticket");
        game.Activities.Update(game.Activities.Read().Revision,switches.MasterEnabled,switches.Events);
        Seed(root=>root["inventory"]=new JsonArray());
        async Task CheckSector()
        {
            var original=s;
            var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer)
                .GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!;
            var hub=(PartyHub)typeof(GameServer).GetField("_parties",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!;
            var id=hub.Join(0,account,(uint)role.Id).PartyId;
            var run=new EvildomRun(2,DateTimeOffset.UtcNow);
            s=new GameSession{Authed=true,Account=account,Selected=original.Selected,Roster=store.ListCharacters(account),Stream=memory,
                Phase="Dungeon",Town=67,Area=2,BackpackInitSent=true,GamePort=cfg.GamePort,PartyId=id,
                SpecialRunKind=5,SpecialRunMembers=1,SpecialRunPartyId=id,Evildom=run,DungeonId=5440,
                MapId=SpecialDungeons.Find(5440)!.Boss,SettlementStarted=true,DungeonEnteredAt=DateTimeOffset.UtcNow};
            online[role.Id]=s;
            try
            {
                Seed(root=>{root["evildom_entry_id"]=run.StartedAt.UtcTicks;root["evildom_mode"]=2;});
                run.Cleared.Add(5440);
                s.KilledByMap[s.MapId]=Packets.BaseRoomMonsters(s.MapId).Select(m=>(uint)m.Item1).ToHashSet();
                await Send(46,[]);
                check(s.SettlementPublished && s.FreeCardClaimed && s.CardEquipment==0 &&
                    Frames().Any(f=>f.Op==37) && !Frames().Any(f=>f.Op is 34 or 35),
                    "elite C46 keeps EXP but opens neither ordinary result nor flip board");
                await Invoke("MaybeAutomaticCardAsync",memory,s,DateTimeOffset.UtcNow.AddSeconds(3));
                check(s.Phase=="Town" && s.DungeonId==0 && s.Evildom==run && run.Cleared.Contains(5440) &&
                    Frames().Any(f=>f.Op==1659),"elite returns to lobby retaining the next sector selection");
            }
            finally
            {
                hub.Leave(id,account);
                s=original;online[role.Id]=s;
                Refresh();
                Seed(root=>{root.Remove("evildom_entry_id");root.Remove("evildom_mode");});
            }
        }
        await CheckSector();
        async Task CheckMiangEntry(int dungeon)
        {
            var original=s.Selected!;
            var originalSession=s;
            var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer)
                .GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!;
            var events=game.Activities.Read();
            game.Activities.Update(events.Revision,true,[events.Events.Single(e=>e.Id==2535) with{Enabled=true}]);
            s=new GameSession{Authed=true,Account=account,Selected=original,Roster=store.ListCharacters(account),Stream=memory,
                Phase="Town",Town=126,Area=2,X=450,Y=235,BackpackInitSent=true,GamePort=cfg.GamePort};
            online[role.Id]=s;
            try
            {
                var catalog=MiangCatalog.Current;
                var ticket=catalog.CompassesByItemId.Values.First(c=>c.DungeonId==dungeon && !c.Party && !c.Damaged);
                var raw=catalog.CreateCompassRaw(ticket.ItemId,new Random(22));
                var reserve=catalog.CreateCompassRaw(ticket.ItemId,new Random(45));
                const int blue=400410183;
                var jade=catalog.CreateOddRaw(blue,1,new Random(57));
                jade[13]=0;
                BinaryPrimitives.WriteUInt16LittleEndian(jade,204);
                Seed(root=>{
                    root["fatigue"]=100;
                    root["jade_inventory"]=JsonSerializer.SerializeToNode(new[]{new JadeItem(204,blue,jade)});
                    root["miang_compasses"]=JsonSerializer.SerializeToNode(new[]{new JadeItem(4,ticket.ItemId,raw),new JadeItem(6,ticket.ItemId,reserve)});
                });
                byte[] Action1782(byte action,int slot)
                {
                    var frame=new byte[18];frame[13]=action;
                    BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(14),slot);
                    return frame;
                }
                await Send(132,[]);
                check(Frames().Any(f=>f.Op==23) && Frames().Any(f=>f.Op==24) && s.Phase=="Town",
                    "ordinary uncommitted selector cancel still restores town");
                byte[] projection=[1,204,..BitConverter.GetBytes(blue),..jade[128..144]];
                bool HasPower(byte[] actor)=>actor.AsSpan().IndexOf(projection)>=0;
                foreach(var method in new[]{"SelectedUserInfo549For","TownUserInfo549For"})
                {
                    var profile=typeof(GameServer).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!;
                    check(HasPower((byte[])profile.Invoke(game,[s])!),$"{method} retains the equipped jade before opening the gate");
                }
                var initial=s.Selected!;
                await Send(1782,Action1782(2,4));
                check(Frames().Single(f=>f.Op==1782).Body[1]!=0 && store.FindCharacter(role.Id)!.StateJson==initial.StateJson,
                    "Miang C1782 cannot enter without selecting a real ticket");
                await Send(1782,Action1782(0,4));
                var preview=Frames();
                var state=preview.Single(f=>f.Op==1926).Body;
                check(preview.TakeLast(3).Select(f=>f.Op).SequenceEqual(new ushort[]{1927,1926,1782}) &&
                    preview.Single(f=>f.Op==1927).Body is {Length:160} selection && BitConverter.ToUInt16(selection,1)==4 &&
                    state.Length==24 && state[8]==raw[137] && state[9]==raw[136] && state[10]==1 &&
                    store.FindCharacter(role.Id)!.StateJson==initial.StateJson,"Miang preview publishes native population and never consumes");
                await Send(1782,Action1782(2,4));
                var entry=Frames();
                var entryOps=entry.SkipWhile(f=>f.Op!=27).Select(f=>f.Op).ToArray();
                check(entryOps.SequenceEqual(new ushort[]{27,14,1926,5,2,2,28,29,36,120,14,13,1782,1330}),
                    "Miang one-player entry sequence without premature selector reset or sample party: "+string.Join(",",entryOps));
                byte[] Frame(ushort op)=>entry.Single(f=>f.Op==op).Body;
                var permission=Frame(5);
                var start=Frame(29);
                var compassDelta=entry.First(f=>f.Op==14).Body;
                check(permission.Length==7 && permission[6]==1 && BitConverter.ToUInt32(permission,2)==dungeon &&
                    BitConverter.ToUInt32(Frame(28),0)==dungeon && BitConverter.ToUInt32(start,14)==s.MapId &&
                    start[13]==1 && Frame(1926).SequenceEqual(state) && Frame(1782) is {Length:16} ack &&
                    ack[0]==1 && ack[1]==0 && ack[5]==2 && BitConverter.ToUInt32(ack,6)==4,
                    "Miang N5 authorizes actual N28 dungeon, N29 starts its first map and C1782 identifies slot 4");
                check(JadeInventory.WornVirtualPower(initial)>0 &&
                    entry.Any(f=>f.Op==2 && HasPower(f.Body)),"Miang first scene sends worn blue power in mode 1");
                var charged=store.FindCharacter(role.Id)!;
                check(compassDelta[0]==48 && BitConverter.ToUInt16(compassDelta,3)==4 &&
                    BitConverter.ToUInt32(compassDelta,5)==uint.MaxValue && JadeInventory.ReadCompasses(charged).Single().Slot==6 &&
                    s.Phase=="DungeonSelect" && s.MiangRun!=null && !s.MiangRun.Active(s),
                    "only committed ticket is removed, combat waits for C37");
                var admitted=s.MiangRun!;
                var firstMap=s.MapId;
                await Send(132,[]);
                check(!Frames().Any(f=>f.Op is 23 or 24 or 132) && s.Phase=="DungeonSelect" && s.MiangRun==admitted,
                    "late C132 after C1782 must not send town before first C37");
                await Send(35,[26,0,79,1,5,0,0]);
                check(s.Phase=="DungeonSelect" && s.MapId==firstMap && s.MiangRun==admitted,
                    "town movement queued behind C132 leaves the paid room intact");
                await Send(1782,Action1782(0,6));
                await Send(1782,Action1782(2,4));
                check(store.FindCharacter(role.Id)!.StateJson==charged.StateJson && !Frames().Any(f=>f.Op==29),
                    "retries while loading cannot debit another compass or fatigue");
                s.DungeonEnteredAt=DateTimeOffset.UtcNow.AddSeconds(-11);
                await Send(1782,Action1782(0,6));
                var resumed=Frames();
                check(resumed.Single(f=>f.Op==1782).Body[1]!=0 && !resumed.Any(f=>f.Op is 23 or 24 or 27 or 14 or 36) &&
                    resumed.Single(f=>f.Op==5).Body.SequenceEqual(permission) &&
                    resumed.Single(f=>f.Op==28).Body.SequenceEqual(Frame(28)) &&
                    resumed.Single(f=>f.Op==29).Body.SequenceEqual(start) && s.MiangRun==admitted &&
                    store.FindCharacter(role.Id)!.StateJson==charged.StateJson,
                    "retry after selector close restores identical scene without opening another selector or charging");
                await Send(1782,Action1782(0,6));
                check(!Frames().Any(f=>f.Op==29) && store.FindCharacter(role.Id)!.StateJson==charged.StateJson,
                    "rapid repeated place cannot restart the loading scene or spend another ticket");
                await Send(37,[]);
                check(Ack(37) && Frames().Any(f=>f.Op==30) && s.MiangRun!.Active(s),
                    "Miang C37 confirms admission and activates first room");
                await Send(132,[]);
                check(admitted.Active(s) && !Frames().Any(f=>f.Op is 23 or 24 or 132),
                    "stale selector cancellation cannot leave an active Miang room");
                if(dungeon==400000194)
                {
                    foreach(var (real,expectedSlot) in new[]{(false,100),(true,0),(false,101)})
                    {
                        var gem=catalog.Data.OddDefinitions.Values.First(o=>o.Real==real);
                        var payload=catalog.CreateOddRaw(gem.ItemId,1,new Random(107));
                        uint key=admitted.NextDropKey++;
                        admitted.DropRoom[key]=s.Room;
                        s.GroundDrops[key]=new DungeonGroundDrop(key,admitted.NextDropScene++,gem.ItemId,1,s.MapId,Raw:payload);
                        await Send(43,BitConverter.GetBytes(key));
                        var saved=store.FindCharacter(role.Id)!;
                        var inventory=JadeInventory.Read(saved);
                        check(Ack(43) && s.GroundDrops[key].Slot==expectedSlot &&
                            inventory.Any(i=>i.Slot==expectedSlot && i.ItemId==gem.ItemId &&
                                BitConverter.ToUInt16(i.Raw)==expectedSlot && i.Raw.Skip(2).SequenceEqual(payload.Skip(2))) &&
                            Frames().Any(f=>f.Op==13 && f.Body.SequenceEqual(JadeInventory.Bag(saved))),
                            $"Miang C43 real={real} expected slot {expectedSlot}, got {s.GroundDrops[key].Slot}");
                        await Send(43,BitConverter.GetBytes(key));
                        check(JadeInventory.Read(store.FindCharacter(role.Id)!).Count==inventory.Count,
                            "retry of the same Miang pickup cannot duplicate jade");
                    }
                    // The reported tier-one route starts at (0,1) and turns north in room 3.
                    async Task<byte[]> Walk(byte x,byte y)
                    {
                        await Send(45,[x,y,..new byte[98]]);
                        var map=Frames().Single(f=>f.Op==29).Body;
                        check(Ack(45) && map[0]==x && map[1]==y && BitConverter.ToUInt32(map,14)==s.MapId,
                            $"Miang room {x},{y} is reachable");
                        await Send(37,new byte[8]);
                        return map;
                    }
                    var second=await Walk(1,1);
                    check(s.MapId==400000747 && second.Length==111 && second[18]==4 &&
                        Enumerable.Range(0,4).All(i=>BitConverter.ToUInt32(second,21+22*i)==10000u+i &&
                            BitConverter.ToUInt32(second,36+22*i)==100u),
                        "Miang second room spawns four enemies at 10000..10003, first="+BitConverter.ToUInt32(second,21));
                    await Send(45,[1,0,..new byte[98]]);
                    check(!Frames().Any(f=>f.Op==29) && s.Room==3,"Miang gates require real kills");
                    foreach(var (x,y) in new (byte,byte)[]{(1,0),(2,0),(2,1),(3,1)})
                    {
                        foreach(var monster in admitted.RoomMonsters[s.Room])
                        {
                            await Send(39,Kill(monster.Actor));
                            check(Frames().Any(f=>f.Op==38) && s.KilledByMap[s.MapId].Contains(monster.Actor),
                                $"Miang counts kill {monster.Actor} in room {s.Room}");
                        }
                        var next=await Walk(x,y);
                        if(x==3)check(next[18]==1 && BitConverter.ToUInt32(next,21)==0 && next[32]==3,
                            "Miang boss uses its fixed map placement");
                    }
                    await Send(39,Kill(admitted.RoomMonsters[s.Room].Single().Actor));
                    check(admitted.Won(s) && admitted.Cleared,"Miang C39 on the final boss clears the instance");
                    await Send(1782,Action1782(0,6));
                    check(s.MiangPreview==null,"no next compass before settlement");
                    await Send(46,new byte[53]);
                    await Send(69,[]);
                    await Send(70,[]);
                    check(s.SettlementPublished && s.MiangRun==admitted,"Miang result board is live");
                    var paid=store.FindCharacter(role.Id)!.StateJson;
                    await Send(1782,Action1782(0,6));
                    check(Frames().TakeLast(3).Select(f=>f.Op).SequenceEqual(new ushort[]{1927,1926,1782}) &&
                        s.MiangPreviewRun==admitted.Admission,"preview on the result board is tied to this run");
                    await Send(1782,Action1782(1,4));
                    check(s.MiangPlacedSlot==6,"wrong slot cannot clear the preview");
                    await Send(1782,Action1782(1,6));
                    check(s.MiangPreview==null,"can remove preview on the result board");
                    await Send(1782,Action1782(0,6));
                    await Send(1782,Action1782(2,6));
                    check(Frames().Single(f=>f.Op==1782).Body[1]!=0 && store.FindCharacter(role.Id)!.StateJson==paid,
                        "selection and premature enter never charge a second ticket or fatigue");
                    await Send(72,[1,2,1]);
                    check(s.Phase=="Town" && s.MiangRun==null && s.MiangPlacedSlot==6 &&
                        s.MiangPreviewRun==null && Frames().Any(f=>f.Op==2 && HasPower(f.Body)),
                        "C72 returns with virtual power and the next ticket selected");
                    await Send(1782,Action1782(2,6));
                    check(s.MiangRun!=null && s.MiangRun!=admitted && Frames().Any(f=>f.Op==29) &&
                        !JadeInventory.ReadCompasses(store.FindCharacter(role.Id)!).Any(c=>c.Slot==6),
                        "revalidated C1782 starts the next paid run");
                    var nextPaid=store.FindCharacter(role.Id)!.StateJson;
                    await Send(1782,Action1782(2,6));
                    check(!Frames().Any(f=>f.Op==29) && store.FindCharacter(role.Id)!.StateJson==nextPaid,
                        "repeated next entry cannot double charge");
                }
                await Send(42,[]);
                check(Ack(42) && s.Phase=="Town" && s.MiangRun==null && Frames().Any(f=>f.Op==24),
                    $"explicit C42 can still leave paid Miang dungeon {dungeon}");
                check(catalog.CompassesByItemId.Values.All(c=>BitConverter.ToUInt32(Packets.DungeonPermission5((uint)c.DungeonId),2)==c.DungeonId)
                    && Packets.DungeonPermission5(7115).SequenceEqual(S100LogBytes.DungeonOp5),
                    "permission projection covers all compass tiers and retains normal 7115 bytes");
            }
            finally
            {
                game.Activities.Update(game.Activities.Read().Revision,events.MasterEnabled,events.Events);
                s=originalSession;online[role.Id]=s;
                s.Selected=(CharRow)commit.Invoke(store,[store.FindCharacter(role.Id)!,original.StateJson])!;
                Refresh();
            }
        }
        void CheckLegacyJades()
        {
            var catalog=MiangCatalog.Current;
            int real=catalog.Data.OddDefinitions.Values.First(o=>o.Real).ItemId;
            int virtualId=catalog.Data.OddDefinitions.Values.First(o=>!o.Real &&
                catalog.CompleteOdd(catalog.CreateOddRaw(o.ItemId,1,new Random(57)))).ItemId;
            JadeItem Old(int slot,int id)
            {
                var raw=catalog.CreateOddRaw(id,1,new Random(57));
                BitConverter.GetBytes((ushort)slot).CopyTo(raw,0);
                return new(slot,id,raw);
            }
            var legacy=new[]{Old(0,virtualId),Old(1,virtualId),Old(3,real),Old(103,real),Old(200,real)};
            Seed(root=>root["jade_inventory"]=JsonSerializer.SerializeToNode(legacy));
            var old=s.Selected!;
            check(store.NormalizeJadeSlots(old)!=null,"legacy jades can migrate on selection");
            Refresh();
            var migrated=JadeInventory.Read(s.Selected!);
            check(migrated.Count==legacy.Length && migrated.Zip(legacy).All(pair=>
                pair.First.ItemId==pair.Second.ItemId && pair.First.Raw.Skip(2).SequenceEqual(pair.Second.Raw.Skip(2)) &&
                BitConverter.ToUInt16(pair.First.Raw)==pair.First.Slot &&
                (pair.Second.Slot is 3 or 200 ? pair.First.Slot==pair.Second.Slot :
                    JadeInventory.FitsBag(pair.First.ItemId,pair.First.Slot))) &&
                store.NormalizeJadeSlots(s.Selected!)==null,"legacy migration preserves affixes, seals, equipped and correct slots and is idempotent");
            check(store.MoveOddItem(s.Selected!,100,4).Row==null && store.MoveOddItem(s.Selected!,3,100).Row==null,
                "reject cross-tab moves and swaps");
            var worn=store.MoveOddItem(s.Selected!,100,ushort.MaxValue);
            check(worn.Row!=null && worn.DstSlot is >=201 and <=208 &&
                store.MoveOddItem(worn.Row,worn.DstSlot,ushort.MaxValue) is {Row:not null,DstSlot:100},
                "automatic unequip returns jade to its own tab");
            var full=Enumerable.Range(100,100).Select(i=>Old(i,virtualId)).ToList();
            full.Add(Old(7,virtualId));
            Seed(root=>root["jade_inventory"]=JsonSerializer.SerializeToNode(full));
            check(JadeInventory.FreeSlot(s.Selected!,virtualId)==-1 && JadeInventory.FreeSlot(s.Selected!,real)==0 &&
                store.NormalizeJadeSlots(s.Selected!)==null && JadeInventory.Read(store.FindCharacter(role.Id)!).Count==101,
                "full virtual tab protects legacy overflow without allocating new cross-tab slots");
            full.RemoveAt(99);
            Seed(root=>root["jade_inventory"]=JsonSerializer.SerializeToNode(full));
            check(store.NormalizeJadeSlots(s.Selected!) is {} fixedRow && JadeInventory.Read(fixedRow).All(i=>i.Slot is >=100 and <200),
                "legacy overflow moves when space is available");
            Seed(root=>root.Remove("jade_inventory"));
        }
        CheckLegacyJades();
        await CheckMiangEntry(400000199);
        await CheckMiangEntry(400000189);
        await CheckMiangEntry(400000194);
        var contractDraws=FestivalRules.Goods.Concat(FestivalRules.Lucky.SelectMany(g=>g.Items))
            .Where(g=>PremiumContracts.Rules.ContainsKey(g.Item)).ToArray();
        check(contractDraws.Length==8 && contractDraws.All(g=>GameServer.BoxJarContract(g).Item!=g.Item),
            "all contract rewards in both native jar pools are boxed");
        var preJar=s.Selected!.StateJson;
        Seed(root=>{
            root["inventory"]=new JsonArray(new JsonArray(65,31,2),new JsonArray(66,44,1),
                new JsonArray(67,2660409,1),new JsonArray(68,10000388,2),new JsonArray(69,10000388,1),
                new JsonArray(70,30,2),new JsonArray(71,43,12),new JsonArray(72,2660703,3),new JsonArray(73,10000391,4),
                new JsonArray(74,10088649,3),new JsonArray(75,10088650,2),new JsonArray(76,10088651,1));
            root["sort_lock"]=new JsonObject{["68"]=10000388};
            root["inventory_locks"]=new JsonObject{["69"]=10000388};
        });
        var unboxed=s.Selected!;
        check(store.NormalizeJarContracts(unboxed)!=null && store.NormalizeJarContracts(unboxed)==null,"old contract conversion compares original row");
        Refresh();
        var converted=CharStore.GetInventory(s.Selected!).OrderBy(x=>x.Slot).ToArray();
        check(converted.SequenceEqual(new (int,long,long)[]{(65,10150916,2),(66,10150917,1),(67,10150918,1),
            (68,10150919,6),(69,10000388,1),(70,490700043,2),(71,490700040,12),(72,490700037,3),(73,10150919,4),
            (74,490700043,3),(75,490700040,2),(76,490700037,1)}) && CharStore.PlanJarContracts(s.Selected!)==null &&
            JsonNode.Parse(s.Selected!.StateJson)!["sort_lock"]!["68"]!.GetValue<long>()==10150919,
            "legacy boosters preserve quantities, position pins and safety locks across reload");
        s.Selected=(CharRow)commit.Invoke(store,[s.Selected,preJar])!;
        Refresh();
        foreach(var (box,benefit,n) in new[]{(10150916,31,1),(10150917,44,1),(10150918,2660409,1),(10150919,10000391,3),
            (490700043,30,1),(490700040,43,1),(490700037,2660703,1),(10150919,10000391,1)})
        {
            var drop=GameServer.BoxJarContract(new FestivalRules.Loot(n==3?10000388:benefit,1,5000));
            check(drop.Item==box && drop.Count==n && drop.Weight==5000 &&
                CharStore.TryPlaceJarReward(new(s.Selected!,s.Selected!),drop.Item,drop.Count)!=null,
                "native booster fits bag without changing draw weight "+box);
            var premium=PremiumContracts.Rules[benefit];
            var baseline=Math.Max(DateTimeOffset.UtcNow.ToUnixTimeSeconds(),store.PremiumExpirations(account).GetValueOrDefault(premium.Type));
            Seed(root=>root["inventory"]=new JsonArray(new JsonArray(65,box,n)));
            await Send(160,[65,0,(byte)n,0,0,0,0,0]);
            check(Ack(160) && CharStore.GetInventory(store.FindCharacter(role.Id)!).Count==0 &&
                  store.PremiumExpirations(account).GetValueOrDefault(premium.Type)>=baseline+premium.Seconds*n,
                  "right click booster credits original duration once "+box);
            long until=store.PremiumExpirations(account)[premium.Type];
            await Send(160,[65,0,(byte)n,0,0,0,0,0]);
            check(!Ack(160)&&store.PremiumExpirations(account)[premium.Type]==until,"empty booster slot replay "+box);
        }
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(71,490704493,1)));
        var preset=new byte[19];preset[0]=71;BitConverter.GetBytes(220u).CopyTo(preset,7);
        check(Packets.AvatarPresets1585(s.Selected!).SequenceEqual(S100LogBytes.Select1585),"stock N1585 two empty presets");
        preset[11]=1;
        await Send(507,preset);
        check(!Ack(507) && CharStore.GetInventory(store.FindCharacter(role.Id)!).Single()==(71,490704493L,1L),
            "malformed preset action retains voucher");
        preset[11]=0;
        await Send(507,preset);
        Refresh();
        check(Ack(507) && Frames().Any(f=>f.Op==14) &&
            Frames().Single(f=>f.Op==1585).Body.SequenceEqual(Convert.FromHexString("0003000000000000010000000000020000000000")) &&
            CharStore.AvatarPresetSlots(s.Selected!)==3 && CharStore.GetInventory(s.Selected!).Count==0,
            "one voucher grants exactly one persisted preset and pushes N1585");
        await Send(507,preset);
        check(!Ack(507) && !Frames().Any(f=>f.Op==1585),"replay cannot grant a second preset");
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(71,490704493,4)));
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        check(store.ExpandAvatarPreset(s.Selected!,71,now-500,out _)==null,"preset cooldown across reload");
        var usePreset=new byte[15];usePreset[0]=71;usePreset[3]=1;BitConverter.GetBytes(490704493u).CopyTo(usePreset,7);
        Seed(root=>root.Remove("avatar_preset_ready_ms"));
        await Send(44,usePreset);
        Refresh();
        check(Ack(44) && CharStore.AvatarPresetSlots(s.Selected!)==4 && CharStore.GetInventory(s.Selected!).Single().Count==3,
            "alternate preset use shares the same persisted counter");
        for(int i=1;i<=2;i++)
        {
            var prior=s.Selected!;
            check(store.ExpandAvatarPreset(prior,71,now+10000*i,out _)!=null &&
                store.ExpandAvatarPreset(prior,71,now+10000*i,out _)==null,"stale preset write rejected "+i);
            Refresh();
        }
        await Send(507,preset);
        check(!Ack(507) && CharStore.GetInventory(store.FindCharacter(role.Id)!).Single().Count==1 &&
            CharStore.AvatarPresetSlots(s.Selected!)==6 && !Frames().Any(f=>f.Op==1585),"preset limit six retains spare voucher");
        memory.SetLength(0);
        var again=new GameSession{Authed=true,Account=account,Selected=store.FindCharacter(role.Id)!,Roster=store.ListCharacters(account),
            Stream=memory,Phase="CharacterList",GamePort=cfg.GamePort};
        await Invoke("SelectBurstAsync",memory,again);
        check(Frames().Single(f=>f.Op==1585).Body is {Length:38} slots && slots[1]==6 && slots[32]==5,
            "fresh selection restores all six preset slots");
        var preSwitch=s.Selected!.StateJson;
        long beltA=UniqueAvatarRules.Product(1,0,7,false),beltB=UniqueAvatarRules.Product(2,0,7,false);
        Seed(root=>{
            root["equipment"]=new JsonArray(new JsonArray(7,beltA));
            root["worn_avatars"]=new JsonArray(new JsonArray(7,beltA,3,567,6));
            root["avatar_inventory"]=new JsonArray(new JsonArray(4,beltB,3,789,1,7));
            root["avatar_dyes"]=new JsonObject{["65543"]=new JsonObject{["Item"]=beltA,["Period"]=3,["Started"]=567,["Color"]=15}};
        });
        var stalePreset=s.Selected!;
        await Send(1586,[2]);
        Refresh();
        check(Ack(1586) && Frames().Single(f=>f.Op==1586).Body.SequenceEqual(new byte[]{1,2}) &&
            Frames().Single(f=>f.Op==1585).Body is {Length:85} pages && pages[0]==2 && pages[7]==1 && pages[8]==7 &&
            BitConverter.ToUInt32(pages,9)==beltA && CharStore.GetWornAvatars(s.Selected!).Count==0 &&
            CharStore.GetAvatarInventory(s.Selected!).Count==2, "C1586 empty third preset stores preview and returns actual clothes to bag");
        check(store.SwitchPreset(stalePreset,1,out _)==null,"stale preset snapshot rejects concurrent change");
        var savedPreset=s.Selected!;
        await Send(1586,[2]);
        check(Ack(1586) && store.FindCharacter(role.Id)!.StateJson==savedPreset.StateJson,"preset replay is idempotent");
        foreach(var invalid in new byte[][]{[],[6],[0,1]})
        {
            await Send(1586,invalid);
            check(!Ack(1586) && store.FindCharacter(role.Id)!.StateJson==savedPreset.StateJson,"invalid preset body leaves inventory untouched");
        }
        check(store.MoveAvatar(savedPreset,1,4,(uint)beltB,3,7,0,1)!=null,"equip second preset through ordinary inventory");
        Refresh();
        foreach(byte page in new byte[]{0,2,0})
        {
            await Send(1586,[page]);Refresh();
            var expectedBelt=page==0?beltA:beltB;
            check(Ack(1586) && CharStore.GetWornAvatars(s.Selected!).Single().ItemId==expectedBelt &&
                CharStore.GetAvatarInventory(s.Selected!).Single().ItemId==(page==0?beltB:beltA) &&
                Packets.AvatarPresets1585(s.Selected!)[0]==page &&
                (page!=0 || CharStore.AvatarTints(s.Selected!)[65543].Color==15),"preset roundtrip restores gear and dyes after reload "+page);
        }
        Seed(root=>root["avatar_inventory"]=new JsonArray());
        await Send(1586,[2]);
        check(!Ack(1586) && CharStore.GetWornAvatars(store.FindCharacter(role.Id)!).Single().ItemId==beltA,
            "missing inactive item never recreated from preview");
        Seed(root=>{
            var full=new JsonArray();
            for(int j=0;j<=CharStore.LastAvatarSlot(s.Selected!);j++)full.Add(new JsonArray(j,beltB,3,900+j,1,7));
            root["avatar_inventory"]=full;
        });
        var noRoom=s.Selected!;
        await Send(1586,[1]);
        check(!Ack(1586) && store.FindCharacter(role.Id)!.StateJson==noRoom.StateJson,"full inventory preserves active page and clothes");
        var outfit=Enumerable.Range(0,8).Select(i=>(long)UniqueAvatarRules.Product(1,0,i,false)).ToArray();
        Seed(root=>{
            root.Remove("avatar_presets_v1");root.Remove("avatar_dyes");
            var eq=new JsonArray();var wornSet=new JsonArray();
            for(int j=0;j<outfit.Length;j++)
            {
                eq.Add(new JsonArray(j,outfit[j]));
                wornSet.Add(new JsonArray(j,outfit[j],3,452+j,AvatarOptionRules.Default(outfit[j])));
            }
            root["equipment"]=eq;root["worn_avatars"]=wornSet;
            var almostFull=new JsonArray();
            for(int j=0;j<CharStore.LastAvatarSlot(s.Selected!)-5;j++)
                almostFull.Add(new JsonArray(j,beltB,3,900+j,1,7));
            root["avatar_inventory"]=almostFull;
        });
        var partial=s.Selected!;
        await Send(1586,[1]);
        check(!Ack(1586) && store.FindCharacter(role.Id)!.StateJson==partial.StateJson,
            "eight-piece switch aborts atomically when only six bag positions are free");
        Seed(root=>root["avatar_inventory"]=new JsonArray());
        await Send(1586,[1]);Refresh();
        check(Ack(1586) && CharStore.GetAvatarInventory(s.Selected!).Count==8 &&
            CharStore.GetWornAvatars(s.Selected!).Count==0,"eight-piece page unequips as a single change");
        memory.SetLength(0);
        again.Selected=store.FindCharacter(role.Id)!;
        await Invoke("SelectBurstAsync",memory,again);
        check(Frames().Single(f=>f.Op==1585).Body is {Length:414} restored && restored[0]==1 && restored[7]==8,
            "select restores active page and eight inactive preview records");
        Refresh();
        await Send(1586,[0]);Refresh();
        check(Ack(1586) && CharStore.GetAvatarInventory(s.Selected!).Count==0 &&
            CharStore.GetWornAvatars(s.Selected!).OrderBy(w=>w.Slot).Select(w=>w.ItemId).SequenceEqual(outfit),
            "original eight-piece outfit can be restored after selection");
        s.Selected=(CharRow)commit.Invoke(store,[s.Selected,preSwitch])!;
        Refresh();
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(71,490022949,1)));
        var charge=new byte[19];charge[0]=71;BitConverter.GetBytes(294u).CopyTo(charge,7);
        await Send(507,charge);
        check(Ack(507) && Frames().Any(x=>x.Op==2086) && CharStore.WatcherGauge(store.FindCharacter(role.Id)!)==30000 &&
              CharStore.GetInventory(s.Selected!).Count==0,"watcher native 507 credits once and consumes box");
        await Send(507,charge);
        check(!Ack(507) && CharStore.WatcherGauge(store.FindCharacter(role.Id)!)==30000,"watcher stale slot replay");
        Seed(root=>{root["watcher_gauge"]=280000;root["inventory"]=new JsonArray(new JsonArray(71,490022949,1));});
        await Send(507,charge);
        check(!Ack(507) && CharStore.WatcherGauge(store.FindCharacter(role.Id)!)==280000 &&
            CharStore.GetInventory(s.Selected!).Single().Count==1,"watcher overflow keeps box");
        Seed(root=>{root["inventory_expansion_stage"]=1;root["inventory"]=new JsonArray(new JsonArray(42,100180675,1));});
        await Send(705,[0,42,0]);
        check(Ack(705),"expanded equipment position can be pinned");
        await Send(267,[0,42,0]);
        check(Ack(267),"expanded equipment position can be security locked");
        await Send(19,Drag(0,41,42,100180675));
        check(!Ack(19) && CharStore.LockedInBag(s.Selected!,42),"security lock still blocks dragging pinned gear");
        check(store.MovePersonalCargo(s.Selected!,true,42,0,1,100180675).Row==null,"equipment safety lock still blocks deposit");
        await Send(268,[0,42,0]);
        await Send(19,Drag(0,41,42,100180675));
        Refresh();
        check(Ack(19) && CharStore.LockedInBag(s.Selected!,41) && !CharStore.LockedInBag(s.Selected!,42) &&
            Frames().Any(f=>f.Op==706&&f.Body[1]==0&&f.Body[2]==42) && Frames().Any(f=>f.Op==705&&f.Body[1]==0&&f.Body[2]==41),
            "pin moves with equipment after security unlock, clears old pin and survives reload");
        await Send(19,Drag(0,42,41,100180675));
        check(Ack(19),"pinned gear reverse drag restores original position");
        var deposited=store.MovePersonalCargo(s.Selected!,true,42,0,1,100180675).Row;
        check(deposited!=null && !CharStore.LockedInBag(deposited,42),"transfer releases only source sort pin");
        Refresh();
        await Send(705,[2,0,0]);
        check(Ack(705) && CharStore.LockedInBag(store.FindCharacter(role.Id)!,131072),"personal storage pin persists");
        await Send(706,[2,0,0]);
        check(Ack(706) && !CharStore.LockedInBag(store.FindCharacter(role.Id)!,131072),"personal storage unpin");
        s.Selected=(CharRow)commit.Invoke(store,[s.Selected,preJar])!;
        Refresh();
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(9,100050949,1),new JsonArray(65,31,2)));
        await Send(267,[0,9,0]);
        check(Ack(267) && Frames().Any(f=>f.Op==251) && CharStore.LockedInBag(store.FindCharacter(role.Id)!,9),
              "lock dispatch persists equipment protection");
        await Send(268,[0,9,0]);
        check(Ack(268) && !CharStore.LockedInBag(store.FindCharacter(role.Id)!,9),"unlock dispatch");
        await Send(705,[0,65,0]);
        check(Ack(705) && CharStore.LockedInBag(store.FindCharacter(role.Id)!,65),"pin dispatch");
        static byte[] SortList(byte list,byte category)=>[6,0,0,0,16,list,24,category,32,0];
        await Send(19,Drag(0,72,65,31));
        check(Ack(19) && CharStore.GetInventory(s.Selected!).Contains((72,31L,2L)),"reverse drag of pinned consumable");
        await Send(20,SortList(0,2));
        Refresh();
        check(Ack(20) && CharStore.GetInventory(s.Selected!).Contains((72,31L,2L)) && CharStore.LockedInBag(s.Selected!,72),
            "pinned consumable stays at its new slot on sort");
        await Send(19,Drag(0,65,72,31));
        check(Ack(19),"reverse drag pinned consumable back");
        await Send(706,[0,65,0]);
        check(Ack(706) && !CharStore.LockedInBag(store.FindCharacter(role.Id)!,65),"unpin dispatch");
        var useContract=new byte[15]; useContract[0]=65;useContract[3]=1;useContract[7]=31;
        await Send(44,useContract);
        check(Ack(44) && CharStore.GetInventory(store.FindCharacter(role.Id)!).Any(x=>x.ItemId==31 && x.Count==1) &&
            store.PremiumExpirations(account).GetValueOrDefault((byte)22)>DateTimeOffset.UtcNow.AddDays(2).ToUnixTimeSeconds(),
            "bag contract consumes one and persists entitlement");
        s.Selected=(CharRow)commit.Invoke(store,[s.Selected,preJar])!;
        Refresh();
        foreach(var (contract,name) in new[]{(31,"使用霸王契约"),(44,"使用达人契约"),(2660409,"使用成长契约"),(10000388,"使用晶之契约")})
        {
            Seed(root=>root["inventory"]=new JsonArray(new JsonArray(65,contract,2)));
            var entitlement=PremiumContracts.Rules[contract];
            var baseline=Math.Max(DateTimeOffset.UtcNow.ToUnixTimeSeconds(),store.PremiumExpirations(account).GetValueOrDefault(entitlement.Type));
            using var msg=new MemoryStream();
            using var writer=new BinaryWriter(msg);
            writer.Write(new byte[]{2,0,0,0,0,0,0});
            NativeSocialText.Write(writer,name,12);
            await Send(17,msg.ToArray());
            check(CharStore.GetInventory(store.FindCharacter(role.Id)!).Single().Count==1 &&
                store.PremiumExpirations(account).GetValueOrDefault(entitlement.Type)>=baseline+259200,
                "town redemption consumes one and extends three days "+contract);
        }
        Seed(root=>{
            root["inventory"]=new JsonArray(new JsonArray(65,490710858,1));
            root["gold"]=3000000;
            root["personal_cargo_items"]=new JsonArray(new JsonArray(0,100180675,1));
        });
        s.Selected=store.CreateAccountCargo(s.Selected!)!;Refresh();
        s.Selected=store.UpgradeAccountCargo(s.Selected!)!;Refresh();
        check(store.AccountCargoCapacity(account)==8,"open synthetic shared cargo");
        memory.SetLength(0);
        await Invoke("BuyAccountCargoAsync",memory,s,100534u,1,new CashShopCatalog.Offer(0,1,100));
        Refresh();
        var layoutFrames=Frames();
        int resize=layoutFrames.FindIndex(x=>x.Class==1&&x.Op==306&&x.Body.SequenceEqual(new byte[]{1}));
        check(resize>0 && layoutFrames[0].Op==64 && layoutFrames.Count(x=>x.Op==306)==1 &&
            layoutFrames.FindIndex(x=>x.Class==0&&x.Op==13&&x.Body[0]==12&&BitConverter.ToUInt16(x.Body,1)==16)>resize,
            "paid account upgrade relayout precedes absolute slot count");
        check(store.AccountCargoCapacity(account)==16,"expand synthetic shared cargo to 16");
        var preUpgrade=s.Selected!.StateJson;
        await Send(306,[]);
        check(Frames().Any(x=>x.Op==306 && x.Class==1 && x.Body.SequenceEqual(Packets.Fail(1))) &&
            store.AccountCargoCapacity(account)==16 && store.FindCharacter(role.Id)!.StateJson==preUpgrade,
            "missing 4000 cubes rejects without robot code, charge or resize");
        check(Enumerable.Range(490710887,6).All(i=>AccountCargoPolicy.Allows(i,false)) &&
            !AccountCargoPolicy.Allows(999999999,false),"trade-once spring rewards may enter cargo without permitting unknown IDs");
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(65,490710858,1),new JsonArray(87,490710887,1)));
        var depositedTicket=store.MoveAccountCargo(s.Selected!,true,87,14,1,490710887);
        check(depositedTicket.Row!=null && depositedTicket.Slot==14,"spring +12 ticket deposits at slot 14");
        Refresh();
        check(store.MoveAccountCargo(s.Selected!,false,14,87,1,490710887).Row!=null,
            "spring +12 ticket withdraws from account cargo");
        Refresh();
        Seed(root=>root["inventory"]=new JsonArray(new JsonArray(65,490710858,1)));
        await Send(705,[2,0,0]);
        check(Ack(705),"personal first pin before shared move");
        s.Selected=store.MoveAccountCargo(s.Selected!,true,65,0,1,490710858).Row;Refresh();
        await Send(705,[12,0,0]);
        check(Ack(705) && Frames().Any(f=>f.Op==705 && f.Body[1]==12) &&
            CharStore.LockedInBag(CharStore.AccountCargoVirtual(s.Selected!,store.AccountCargoSnapshot(account)),131072),
            "shared pin persisted on list 12");
        static byte[] Drag(byte list,ushort empty,ushort occupied,uint id)
        {
            var drag=new byte[28];drag[0]=drag[11]=list;
            BitConverter.GetBytes(empty).CopyTo(drag,1);
            BitConverter.GetBytes(occupied).CopyTo(drag,12);
            BitConverter.GetBytes(id).CopyTo(drag,14);
            BitConverter.GetBytes(uint.MaxValue).CopyTo(drag,22);
            return drag;
        }
        await Send(19,Drag(12,15,0,490710858));
        var sharedAfter=CharStore.AccountCargoVirtual(store.FindCharacter(role.Id)!,store.AccountCargoSnapshot(account));
        check(Ack(19) && Frames().Any(f=>f.Op==705&&f.Body[1]==12&&f.Body[2]==15) &&
            CharStore.GetPersonalCargo(sharedAfter).Single()==(15,490710858,1) &&
            CharStore.LockedInBag(sharedAfter,131087) && !CharStore.LockedInBag(sharedAfter,131072) &&
            CharStore.LockedInBag(s.Selected!,131072),"account reverse drag moves sort pin, preserves personal vault");
        await Send(19,Drag(12,15,0,490710858));
        check(!Ack(19),"account replay of old source refused");
        await Send(19,Drag(12,16,15,490710858));
        check(!Ack(19),"account out-of-range destination refused");
        async Task CheckSortedPins(byte list,byte slot)
        {
            await Send(20,SortList(list,0));Refresh();
            var frames=Frames();
            int ack=frames.FindIndex(f=>f.Class==1&&f.Op==20&&f.Body[0]==1);
            check(ack>0 && frames.Take(ack).Any(f=>f.Op==13 && f.Body[0]==list) &&
                frames.Skip(ack+1).Any(f=>f.Op==705&&f.Body[1]==list&&f.Body[2]==slot) &&
                frames.All(f=>f.Op!=706 && (f.Op!=705||f.Body[1]==list)),
                "vault sort replays only that list's pins after refresh and acknowledgement: "+list);
        }
        await CheckSortedPins(12,15);
        await CheckSortedPins(12,15);
        check(CharStore.GetPersonalCargo(CharStore.AccountCargoVirtual(s.Selected!,store.AccountCargoSnapshot(account))).Single().Slot==15,
            "account manual pin survives sort and reload");
        await Send(19,Drag(12,0,15,490710858));
        check(Ack(19),"shared pinned drag back to slot zero");
        await Send(19,Drag(2,5,0,100180675));
        check(Ack(19) && CharStore.LockedInBag(s.Selected!,131077) && !CharStore.LockedInBag(s.Selected!,131072),
            "personal pin follows manual drag");
        await CheckSortedPins(2,5);
        await Send(19,Drag(2,0,5,100180675));
        check(Ack(19),"personal pinned drag back to zero");
        await Send(706,[12,0,0]);
        check(Ack(706) && CharStore.LockedInBag(s.Selected!,131072) &&
            !CharStore.LockedInBag(CharStore.AccountCargoVirtual(s.Selected!,store.AccountCargoSnapshot(account)),131072),
            "personal and shared pin isolation");
        Refresh();
        var firstCargo=store.MoveAccountCargo(s.Selected!,false,0,65,1,490710858);
        check(firstCargo.Row!=null && CharStore.GetInventory(firstCargo.Row).Contains((65,490710858L,1L)),
            "shared cargo first slot withdraw after 16-slot expansion and reload");
        store.AddInventoryItem(account,role.Id,3037,8000);Refresh();
        await Send(306,[]);
        await Send(306,[]);
        check(Ack(306) && store.AccountCargoCapacity(account)==32,"material upgrades stop at 32");
        memory.SetLength(0);
        await Invoke("BuyAccountCargoAsync",memory,s,102045u,1,new CashShopCatalog.Offer(0,1,100));
        check(store.AccountCargoCapacity(account)==40 && Frames().Any(x=>x.Op==306) &&
            Frames().Any(x=>x.Op==13 && x.Body[0]==12 && BitConverter.ToUInt16(x.Body,1)==40),
            "32 to 40 cash expansion redraws the open account vault");
        Refresh();
        Seed(root=>{
            root["inventory"]=new JsonArray(new JsonArray(65,490710143,1),new JsonArray(66,490710144,1),new JsonArray(67,490710145,1));
            root["accepted_quests"]=new JsonArray(674,675,2635);
            root["completed_quests"]=new JsonArray();
            root["ex_equip_slot_stat"]=0;
        });
        s.AcceptedQuests=CharStore.GetAcceptedQuests(s.Selected!);
        foreach(byte pos in new byte[]{65,66,67})
        {
            s.LastTicketUse=DateTimeOffset.MinValue;
            var body=new byte[19];body[0]=pos;body[7]=130;
            await Send(507,body);
            check(Ack(507) && Frames().Any(x=>x.Op==21) && Frames().Any(x=>x.Op==342),
                "slot ticket sends updated offer list and completions "+pos);
        }
        Refresh();
        check(CharStore.GetEquipSlotStat(s.Selected!)==19 &&
            new uint[]{674,649,675,650,2635,2636}.All(CharStore.GetCompletedQuests(s.Selected!).Contains) &&
            CharStore.GetAcceptedQuests(s.Selected!).Count==0,"all three unlock chains survive reload");
        Seed(root=>{
            root["accepted_quests"]=new JsonArray(8736,8737,8738,8739,8740,8741,8742,8743);
            root["completed_quests"]=new JsonArray(12312);
        });
        s.AcceptedQuests=CharStore.GetAcceptedQuests(s.Selected!);
        foreach(ushort quest in Enumerable.Range(8736,8).Select(i=>(ushort)i))
        {
            string saved=s.Selected!.StateJson;
            await Send(31,[0,0,(byte)quest,(byte)(quest>>8)]);
            var receipt=Frames().Single(x=>x.Op==31);
            check(receipt.Body[0]==1 && CharStore.TryQuestRemainingWire(s.Selected!,quest,out var remaining) &&
                BitConverter.ToUInt32(receipt.Body,3)==remaining && Frames().All(x=>x.Op!=561),
                "trial auto-accept confirms progress once "+quest);
            await Send(31,[0,0,(byte)quest,(byte)(quest>>8)]);
            check(Frames().All(x=>x.Op is not (31 or 561)) && saved==store.FindCharacter(role.Id)!.StateJson,
                "trial echo suppressed without a new quest snapshot "+quest);
        }
        s.Selected=(CharRow)commit.Invoke(store,[s.Selected,preJar])!;
        Refresh();
        s.AcceptedQuests=CharStore.GetAcceptedQuests(s.Selected!);
        foreach(var (method,token,kind) in new[]{("StartSiroccoRaidAsync",10316036,10),("StartOzmaRaidAsync",490021188,8)})
        {
            Seed(root=>root["inventory"]=new JsonArray(new JsonArray(65,token,1)));
            s.Anton=new AntonRaid{Id=101,CharacterId=role.Id,RaidType=(byte)kind};
            memory.SetLength(0);
            await Invoke(method,memory,s,Array.Empty<byte>(),(ushort)658);
            var sequence=Frames();
            check(Ack(658) && sequence.Where(f=>f.Op is 658 or 578 or 574 or 581 or 583 or 584)
                .Select(f=>(int)f.Op).SequenceEqual(new[]{658,578,574,581,583,584}) &&
                BitConverter.ToUInt32(sequence.Single(f=>f.Op==584).Body,1)>0 &&
                CharStore.GetInventory(store.FindCharacter(role.Id)!).Single().ItemId==token,
                "solo raid publishes state before countdown and defers payment "+kind);
            s.Anton=null;s.Ozma=null;s.Sirocco=null;s.SpecialRunKind=0;s.SpecialRunPartyId=0;
            s.PartyId=0;
        }
        s.Selected=(CharRow)commit.Invoke(store,[s.Selected,preJar])!;
        Refresh();
        var beforeShop=s.Selected!.StateJson;
        await Send(65,[]);
        var refused=Frames().Single(f=>f.Class==1 && f.Op==65);
        check(refused.Body.SequenceEqual(new byte[]{0,0,0}) && s.Selected.StateJson==beforeShop,
            "C65 empty shop request receives a silent rejection without state changes");
        await Send(590,Convert.FromHexString("00010000000101000000F0003501FFFF"));
        var opened=Frames();
        check(Ack(590) && s.ExpertShop is {Fee:1,Grade:1} && opened.Any(f=>f.Class==0 && f.Op==525) &&
            opened.FindIndex(f=>f.Op==525)<opened.FindIndex(f=>f.Class==1 && f.Op==590),
            "actual open dispatch creates the machine before releasing the native modal wait");
        await Send(591,BitConverter.GetBytes((ushort)role.Id));
        check(Ack(591) && Frames().Single(f=>f.Op==591).Body.SequenceEqual(Convert.FromHexString("010001010000002C010000")),
            "clicking one's live machine opens the native disassembly dialog with the committed durability");
        await Send(591,BitConverter.GetBytes((ushort)(role.Id+1)));check(!Ack(591),"a different machine cannot quote an unsupported paid service");
        await Send(592,[]);check(s.ExpertShop==null && Frames() is [{Class:0,Op:526}] &&
            Frames()[0].Body.SequenceEqual(BitConverter.GetBytes((ushort)role.Id)),
            "native close removes the machine object without an unsolicited command ACK");
        await Send(591,BitConverter.GetBytes((ushort)role.Id));check(!Ack(591),"a closed machine cannot reopen a stale service dialog");
        await Send(590,[1]);check(!Ack(590) && s.ExpertShop==null,"bad disassembler request receives a failure ACK and leaves no modal service state");
        var location=(s.Town,s.Area,s.X,s.Y);await Send(36,Convert.FromHexString("FEFFFFFFFE00000000"));
        check(!Ack(36) && location==(s.Town,s.Area,s.X,s.Y) && s.Selected!=null,"dock placeholder rejection preserves the authenticated scene and connection");
        s.SeriaMotion=SeriaDoorMotion.Read(s,Convert.FromHexString("C201EB00026E00030000000000"),Environment.TickCount64-2000);
        await Invoke("CheckHeldSeriaDoorAsync",memory,s);
        check(s.Town==38 && s.Area==0 && s.SeriaMotion==null && Frames().Any(f=>f.Op==23),"held-down key reaches the real server transition without a release packet");

        await Send(1418,[]);
        check(Ack(1418) && Frames().All(f=>f.Op!=23),"late room exit completes without a second transition");
        await Send(707,BitConverter.GetBytes(26));
        check(Ack(707) && Frames().Single(f=>f.Op==707).Body.Length==17,"ordinary NPC query dispatches the four limit groups");
        await Send(1787,new byte[45]);
        check(!Ack(1787),"invalid unique attempt exits the pending interface with a rejection");
        await Send(498,[1,17,48,0,0]);await Send(1417,[31,0]);
        check(Frames().All(f=>f.Op!=1417 && f.Op!=498) &&
            store.ReadNativeOptions(account).Character(role.Id).TrackedQuests.Single()==12305,
            "one-way preference updates use character storage without a synthetic acknowledgement");
        Seed(root=>root["cera"]=110000);
        byte[] line=[0,0,0,..BitConverter.GetBytes(105737),..new byte[8]];
        await Send(64,[0,0,5,0,..line,..line,..line,..line,..line]);
        var replies=Frames().Where(f=>f.Class==1 && f.Op==64).ToArray();
        check(replies.Length==5 && replies.Select((f,i)=>f.Body[0]==1 && BitConverter.ToUInt32(f.Body,10)==i &&
            BitConverter.ToUInt32(f.Body,14)==4).All(ok=>ok) && CharStore.GetCera(s.Selected!)==10000 &&
            CharStore.GetInventory(s.Selected!).Where(i=>i.ItemId==490706388).Sum(i=>i.Count)==25,
            "five crystal lines settle once, grant 25 crystals and acknowledge 0/4 through 4/4");

        // Exercise real card consumption, rename failure rollback and selector projection.
        var added=store.AddInventoryItem(account,role.Id,2660698,1);Refresh();
        await Send(501,BitConverter.GetBytes((ushort)added.Slot));
        check(Ack(501) && CharacterRenameRequest.State(s.Selected!).Source==2660698 && !CharStore.GetInventory(s.Selected!).Any(i=>i.ItemId==2660698),"rename activation atomically consumes one card and saves its pending entitlement");
        var pending=Packets.Roster(s.Roster);int nameBytes=BinaryPrimitives.ReadInt32LittleEndian(pending.AsSpan(17));
        check(pending[21+nameBytes]==1 && pending[22+nameBytes]==0,"N2 exposes pending bag-card rename in the native selector flags");
        byte[] Name(string text)=>[..BitConverter.GetBytes(CharacterRenameRequest.Codec.GetByteCount(text)),..CharacterRenameRequest.Codec.GetBytes(text)];
        string old=s.Selected!.Name,denied="No"+suffix,newName="New"+suffix;
        s.Selected=null;s.Phase="CharacterList";
        string constraint="deny_rename_"+suffix;
        Sql($"ALTER TABLE cn100_characters ADD CONSTRAINT `{constraint}` CHECK (character_id<>{role.Id} OR character_name<>'{denied}')");
        try
        {
            await Send(135,[0,..Name(old),..Name(denied),1]);
            check(!Ack(135) && store.FindCharacter(role.Id)!.Name==old && CharacterRenameRequest.State(store.FindCharacter(role.Id)!).Source==2660698,"a real database rename rejection retains the original name and paid entitlement");
        }
        finally{Sql($"ALTER TABLE cn100_characters DROP CHECK `{constraint}`");}
        byte[] rename=[0,..Name(old),..Name(newName),1];await Send(135,rename);
        check(Ack(135) && store.FindCharacter(role.Id)!.Name==newName && CharacterRenameRequest.State(store.FindCharacter(role.Id)!).Source==0,"selector rename commits the name and consumes entitlement together");
        await Send(135,rename);check(Ack(135) && store.FindCharacter(role.Id)!.Name==newName,"replayed successful rename acknowledges the original result without another mutation");
        check(!store.IsCharacterNameAvailable(old),"the previous name remains reserved after successful rename");
        Refresh();s.Phase="Town";
        check(store.ActivateCharacterRename(s.Selected!,null,8800,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==null,"the rename cooldown prevents purchasing another entitlement immediately");

        // Configurations and account limits use the actual temporary MySQL store.
        var initial=store.OperatingRules(true);
        var rule=new PickupRule(1,true,3037,0,1,7,[new(3033,1)],true,false,"无色小晶块","{player} 获得 {item} ×{count}");
        var offer=new LoopOffer(17,0,true,"合成测试","测试",ushort.MaxValue,[new("item",3037,2)],new(10,3,[new(3033,1)]),10000,"daily",3,false);
        var config=store.SaveOperatingRules(new(initial.Revision,[rule],[offer]));
        check(config.Offers.Single().Version>0 && new CharStore(cfg,log,output).OperatingRules(true).Revision==config.Revision,"operating configuration and quote versions survive a fresh MySQL store");
        bool conflict=false;try{store.SaveOperatingRules(new(initial.Revision,[],[]));}catch(InvalidDataException){conflict=true;}
        check(conflict,"stale GM configuration revisions cannot overwrite newer rules");
        store.AddInventoryItem(account,role.Id,3037,20);Refresh();var before=s.Selected!;
        var exchange=store.ExchangeLoop(before,17,config.Offers[0].Version,2,"synthetic-exchange",2,DateTimeOffset.UtcNow);
        check(exchange.Row!=null && CharStore.GetGold(exchange.Row)==CharStore.GetGold(before)+20 && CharStore.GetCera(exchange.Row)==CharStore.GetCera(before)+6 &&
            CharStore.GetInventory(exchange.Row).Where(i=>i.ItemId==3037).Sum(i=>i.Count)==16,"shop exchange atomically consumes materials and grants wallet and item rewards");
        var replayed=store.ExchangeLoop(exchange.Row!,17,config.Offers[0].Version,2,"synthetic-exchange",2,DateTimeOffset.UtcNow);
        check(replayed.Result is {Replayed:true} && replayed.Row==exchange.Row,"same exchange receipt cannot deduct or award twice");
        var limited=store.ExchangeLoop(exchange.Row!,17,config.Offers[0].Version,2,"over-daily-limit",2,DateTimeOffset.UtcNow);
        check(limited.Row==null && store.FindCharacter(role.Id)==exchange.Row,"account limit rejects the whole exchange before consuming materials");
        var recipe=new LoopOffer(18,0,true,"概率回收","测试",ushort.MaxValue,[new("item",3037,1),new("item",3033,1)],new(0,9,[]),5000,"none",0,true);
        config=store.SaveOperatingRules(config with {Offers=[config.Offers[0],recipe]});
        Refresh();before=s.Selected!;
        var stale=store.ExchangeLoop(before,17,config.Offers[0].Version-1,1,"stale-quote",1,DateTimeOffset.UtcNow);
        check(stale.Row==null && store.FindCharacter(role.Id)==before,"changed shop quotes cannot charge the new price through an old listing");
        var failed=store.ExchangeLoop(before,18,config.Offers.Single(o=>o.Id==18).Version,1,"failed-recipe",0,DateTimeOffset.UtcNow);
        check(failed.Row!=null && failed.Result!.Successes==0 && CharStore.GetCera(failed.Row)==CharStore.GetCera(before) &&
            CharStore.GetInventory(failed.Row).Where(i=>i.ItemId==3037).Sum(i=>i.Count)==15 &&
            CharStore.GetInventory(failed.Row).Where(i=>i.ItemId==3033).Sum(i=>i.Count)==1,"unsuccessful probabilistic recycling consumes every recipe input exactly once and gives no reward");

        Refresh();before=s.Selected!;string pickup="pickup:synthetic:"+suffix;
        var picked=store.GrantDungeonLoot(before,pickup,[(3037,1)],pickupDungeon:1)!;
        check(picked!=null && CharStore.GetCera(picked)==CharStore.GetCera(before)+7 && picked.StateJson.Contains(CharStore.OperatingMailQueue),"actual pickup commit also persists its extra points and reward-mail outbox");
        var pickupReplay=store.GrantDungeonLoot(picked!,pickup,[(3037,1)],pickupDungeon:1);
        check(pickupReplay==picked,"repeated pickup receipt cannot create a second bonus or announcement");
        Refresh();await Invoke("DeliverOperatingMailAsync",s);
        byte[] delivered=store.ReadNativeDocument("auction-mailbox")!;
        check(!s.Selected!.StateJson.Contains(CharStore.OperatingMailQueue) && delivered.Length>0,"saved pickup mail is delivered and confirmed through the native mailbox owner");
        await Invoke("DeliverOperatingMailAsync",s);
        check(store.ReadNativeDocument("auction-mailbox")!.SequenceEqual(delivered),"repeated outbox delivery preserves the exact mailbox without duplicated attachments");
        await Invoke("PublishPickupAnnouncementsAsync",memory,s);
        check(!s.Selected!.StateJson.Contains("pending_pickup_announcements"),"pickup announcement completion is independent of the already committed asset reward");

        // Native altar ranking/reward packets and delayed return, not a generic card screen.
        Refresh();s.Phase="Dungeon";s.DungeonId=11006;s.DungeonEnteredAt=DateTimeOffset.UtcNow.AddMinutes(-1);
        var altar=new BloodAltar(role.Id,11006){Loaded=true,WeightedKills=50};
        typeof(BloodAltar).GetProperty("Round",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(altar,altar.MaxRounds);
        s.Altar=altar;s.MapId=altar.Map;memory.SetLength(0);int goldBefore=CharStore.GetGold(s.Selected!);
        await Invoke("FinishAltarAsync",memory,s,Array.Empty<byte>());
        check(s.SettlementPublished && altar.Prizes!=null && CharStore.GetGold(s.Selected!)==goldBefore+altar.Prizes.Reward.Gold &&
            Frames().Any(f=>f.Class==0&&f.Op==208) && !Frames().Any(f=>f.Op==261),"altar clear commits rewards before publishing ranking and does not immediately eject the player");
        string settled=store.FindCharacter(role.Id)!.StateJson;await Invoke("FinishAltarAsync",memory,s,Array.Empty<byte>());
        check(store.FindCharacter(role.Id)!.StateJson==settled,"repeated altar settlement cannot award the clear twice");
        memory.SetLength(0);await Invoke("PublishAltarResultAsync",memory,s,altar.CompletedAt+8000L);
        check(Frames().Count(f=>f.Op==209)==1 && Frames().Single(f=>f.Op==209).Body[2]>0,"native altar reward page receives a nonempty own reward group after ranking");
        await Invoke("PublishAltarResultAsync",memory,s,altar.CompletedAt+9000L);check(Frames().Count(f=>f.Op==209)==1,"timer retries do not republish the altar prize page");
        await Invoke("PublishAltarResultAsync",memory,s,altar.CompletedAt+22000L);check(Frames().Count(f=>f.Op==261)==1,"altar returns to town only after the reward presentation window");

        Refresh();s.Phase="Town";s.Altar=null!;before=s.Selected!;
        long quote=config.Offers.Single(o=>o.Id==17).Version;
        constraint="deny_exchange_"+suffix;
        Sql($"ALTER TABLE cn100_characters ADD CONSTRAINT `{constraint}` CHECK (character_id<>{role.Id} OR LOCATE('rollback-probe',snapshot_json)=0)");
        try
        {
            var rejected=store.ExchangeLoop(before,17,quote,1,"rollback-probe",1,DateTimeOffset.UtcNow);
            check(rejected.Row==null && new CharStore(cfg,log,output).FindCharacter(role.Id)!.StateJson==before.StateJson,
                "real database exchange failure rolls back materials, balances, output items and receipts");
        }
        finally{Sql($"ALTER TABLE cn100_characters DROP CHECK `{constraint}`");}
        var recovered=store.ExchangeLoop(before,17,quote,1,"rollback-probe",1,DateTimeOffset.UtcNow);
        check(recovered.Row!=null && CharStore.GetCera(recovered.Row)==CharStore.GetCera(before)+3,
            "same exchange retries successfully after database recovery without a prematurely consumed limit");
        var alt=store.CreateCharacter(account,"Alt"+suffix,0,1)!;
        store.AddInventoryItem(account,alt.Id,3037,2);alt=store.FindCharacter(alt.Id)!;
        var sharedLimit=store.ExchangeLoop(alt,17,quote,1,"other-character-limit",1,DateTimeOffset.UtcNow);
        check(sharedLimit.Row==null && store.FindCharacter(alt.Id)==alt,"daily purchase limits are shared by different characters on the same account");

        Refresh();before=s.Selected!;constraint="deny_pickup_"+suffix;
        Sql($"ALTER TABLE cn100_characters ADD CONSTRAINT `{constraint}` CHECK (character_id<>{role.Id} OR LOCATE('pickup:denied',snapshot_json)=0)");
        try
        {
            var rejected=store.GrantDungeonLoot(before,"pickup:denied",[(3037,1)],pickupDungeon:1);
            check(rejected==null && new CharStore(cfg,log,output).FindCharacter(role.Id)!.StateJson==before.StateJson,
                "pickup database failure also rolls back bonus points, announcement and mail intents");
        }
        finally{Sql($"ALTER TABLE cn100_characters DROP CHECK `{constraint}`");}
        var restoredPickup=store.GrantDungeonLoot(before,"pickup:denied",[(3037,1)],pickupDungeon:1);
        check(restoredPickup!=null && CharStore.GetCera(restoredPickup)==CharStore.GetCera(before)+7,"retry after failed pickup commits exactly one bonus");

        var imported=store.CreateCharacter(account,"123_"+suffix,0,2)!;
        bool forced=store.RenameCharacter(account,store.ListCharacters(account),new(2,imported.Name,"Imp"+suffix,2),DateTimeOffset.UtcNow.ToUnixTimeSeconds(),out _);
        check(forced && store.FindCharacter(imported.Id)!.Name=="Imp"+suffix,"an imported numeric-prefix character can use native forced rename without a card");
        alt=store.FindCharacter(alt.Id)!;int cashBefore=CharStore.GetCera(alt);
        var purchased=store.ActivateCharacterRename(alt,null,8800,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        check(purchased!=null && CharacterRenameRequest.State(purchased).Source==2682290 && CharStore.GetCera(purchased)==cashBefore-8800,
            "purchased rename saves its entitlement and account-wide point deduction together");
        check(store.ActivateCharacterRename(purchased!,null,8800,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==null &&
            CharStore.GetCera(store.FindCharacter(alt.Id)!)==cashBefore-8800,"pending rename cannot be purchased or charged twice");

        // A removed identifier must not reuse its old quote version on re-listing.
        var oldOffer=config.Offers.Single(o=>o.Id==17);
        config=store.SaveOperatingRules(config with {Offers=config.Offers.Where(o=>o.Id!=17).ToArray()});
        config=store.SaveOperatingRules(config with {Offers=[..config.Offers,oldOffer]});
        check(config.Offers.Single(o=>o.Id==17).Version>oldOffer.Version,"removing and re-listing an offer cannot revive an old price quote");
        // Exercise the actual selection burst before TownBurst can mask an empty actor.

        var login=store.FindCharacter(role.Id)!;
        var loginState=JsonNode.Parse(login.StateJson)!.AsObject();
        loginState["equipment"]=JsonNode.Parse("[[10,101600018],[11,101010950]]");
        loginState["durability"]=JsonNode.Parse("""{"65547":45}""");
        loginState["equipment_craft"]=JsonNode.Parse("""{"65547":{"Item":101010950,"Type":3,"Upgrade":12}}""");
        login=(CharRow)commit.Invoke(store,[login,loginState.ToJsonString()])!;
        var selecting=new GameSession{Authed=true,Account=account,Selected=login,Roster=store.ListCharacters(account),
            Stream=memory,Phase="CharacterList",GamePort=cfg.GamePort};
        memory.SetLength(0);
        await Invoke("SelectBurstAsync",memory,selecting);
        var burst=Frames();
        var first=burst.First(f=>f.Class==0 && f.Op==2 && f.Body[0]==1).Body;
        int hand=134+Packets.Mode1RowLength(10);
        check(first[133]==2 && first[134]==10 && first[hand]==12 && BitConverter.ToUInt32(first,hand+1)==101010950 &&
            first[hand+9]==12 && BitConverter.ToUInt16(first,hand+10)==45 && !burst.Any(f=>f.Class==0 && f.Op==23),
            "selection sends the saved main weapon beside its cosmetic before the initial area transition");

        check(burst.Count(f=>f.Class==0 && f.Op==345)==1,"initialize the title list once on selection");
        s=selecting;
        ((ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!)[role.Id]=s;
        s.Phase="Town";s.Town=78;s.Area=0;
        Seed(root=>{root["completed_quests"]=JsonNode.Parse("[12170]");root["accepted_quests"]=new JsonArray();});
        bool QuestSyncOnly()=>Frames().All(f=>f.Op!=345) &&
            Frames().Where(f=>f.Class==0 && f.Op is 561 or 342 or 21).Select(f=>(int)f.Op).SequenceEqual([561,342,21]);
        await Send(31,[31,0,0x8a,0x2f]);
        check(!Ack(31) && QuestSyncOnly(),"already completed quest resyncs without resetting titles");
        await Send(31,[31,0,0x8b,0x2f]);
        check(Ack(31) && QuestSyncOnly() && CharStore.GetAcceptedQuests(store.FindCharacter(role.Id)!).Contains(12171u),
            "accept storm episode with immediate ordered quest updates and no title reset");

        s.Phase="Dungeon";s.DungeonId=100000196;s.MapId=100000487;s.Room=1;
        var layer=new byte[100];layer[0]=1;layer[10]=1;
        bool Changed(uint map,byte transition)=>s.MapId==map && Ack(45) &&
            Frames().Any(f=>f.Class==0 && f.Op==29 && f.Body[2]==transition && BitConverter.ToUInt32(f.Body,14)==map);
        await Send(45,layer);
        check(s.MapId==100000487 && s.PendingStoryLayerSource==s.MapId && Frames().All(f=>f.Op is not (29 or 45)),
            "waiting for the final storm kill neither acknowledges nor loads the second layer");
        byte[] Kill(uint actor)
        {
            var report=new byte[88];
            BitConverter.GetBytes(actor).CopyTo(report,0);BitConverter.GetBytes((ushort)role.Id).CopyTo(report,4);
            report[30]=1;
            return report;
        }
        s.KilledByMap[s.MapId]=[4101,4102,4103,4104];
        await Send(45,[1,0,..new byte[98]]);
        check(Ack(45) && Frames().All(f=>f.Op!=29),"ordinary same-cell replay still emits no new room");
        await Send(45,layer);
        await Send(39,Kill(4100));
        check(Changed(100000488,1) && s.PendingStoryLayerSource==0 && !s.KilledByMap.ContainsKey(100000488),
            "storm 12171 drains the queued move exactly once after the last surface kill");
        s.Phase="Dungeon";s.KilledByMap[s.MapId]=Packets.BaseRoomMonsters(s.MapId).Select(m=>(uint)m.Item1).ToHashSet();
        await Send(45,layer[..64]);
        check(Changed(100000487,2),"storm layer returns to the cleared surface");
        s.Phase="Dungeon";
        await Send(45,[2,0,..new byte[98]]);
        check(Changed(100000548,0),"storm boss room is reachable via the right exit");

        // Native 12176: C45 requests the story layer before C39 for actor 402.
        // Map 100000656 has a different actor with the same room-local index.
        s.Phase="Dungeon";s.DungeonId=100000197;s.MapId=100000485;s.Room=2;
        s.KilledByMap.Clear();s.RoomKills.Clear();s.DungeonEnteredAt=DateTimeOffset.UtcNow;
        layer[0]=2;
        await Send(45,layer);
        check(!Ack(45) && !s.PendingWisdomLayer && s.MapId==100000485,"reject unaccepted Wisdom scene");
        Seed(root=>{root["completed_quests"]=JsonNode.Parse("[12175]");root["accepted_quests"]=JsonNode.Parse("[12176]");});
        s.AcceptedQuests=[12176u];
        await Send(45,[2,0,..new byte[98]]);
        check(Ack(45) && !s.PendingWisdomLayer && Frames().All(f=>f.Op!=29),"Wisdom same-cell replay stays on surface");
        await Send(45,layer);
        await Send(45,layer);
        check(s.PendingWisdomLayer && s.MapId==100000485 && Frames().All(f=>f.Op is not (29 or 45)),
            "coalesce early layer requests without an empty success or a premature move");
        byte[] death=new byte[88];
        BitConverter.GetBytes(402u).CopyTo(death,0);
        BitConverter.GetBytes((ushort)role.Id).CopyTo(death,4);
        death[30]=1;
        await Send(39,death);
        check(Changed(100000656,1) && !s.PendingWisdomLayer && s.KilledByMap[100000485].Contains(402) &&
            !s.KilledByMap.ContainsKey(100000656) && !s.SettlementStarted && !CharStore.WisdomReady(s.Selected!,12176),
            "surface death drains the Wisdom transition once and cannot clear the cinematic");
        await Send(39,death);
        check(!s.SettlementStarted && !CharStore.WisdomReady(s.Selected!,12176),"late surface death during loading is ignored");
        await Send(37,[]);
        await Send(39,death);
        check(s.SettlementStarted && CharStore.WisdomReady(store.FindCharacter(role.Id)!,12176) &&
            Frames().Any(f=>f.Class==0 && f.Op==561) && Frames().Count(f=>f.Class==0 && f.Op==31)==1,
            "loaded Wisdom terminal persists readiness and sends progress plus clear");
        await Send(39,death);
        check(Frames().All(f=>f.Op is not (31 or 561)),"duplicate cinematic death does not reissue clear");
        s.SettlementStarted=false;s.Phase="Dungeon";s.MapId=100000485;s.Room=2;
        await Send(45,layer[..64]);
        check(Changed(100000656,1) && !s.PendingWisdomLayer,"late Wisdom C45 after surface clear switches immediately");

        s.Phase="Town";s.DungeonId=0;s.MapId=0;s.Room=0;
        byte[] handIn=[34,0,..BitConverter.GetBytes((ushort)12176),255,255];
        await Send(34,handIn);
        var handedIn=store.FindCharacter(role.Id)!;
        check(Ack(34) && CharStore.GetCompletedQuests(handedIn).Contains(12176u) &&
            !CharStore.GetAcceptedQuests(handedIn).Contains(12176u),
            "Wisdom episode can be handed in after returning to town");
        await Send(34,handIn);
        check(!Ack(34) && CharStore.GetGold(store.FindCharacter(role.Id)!)==CharStore.GetGold(handedIn),
            "repeated Wisdom hand-in cannot award gold twice");

        void Scene(uint dungeon,uint map,int index)
        {
            s.Phase="Dungeon";s.DungeonId=dungeon;s.MapId=map;s.Room=index;
            s.Op31Sent=false;s.SettlementStarted=false;s.SettlementPublished=false;
            s.KilledByMap.Clear();s.RoomKills.Clear();s.LoadedRooms.Clear();s.PendingRoom=null;
            s.DungeonEnteredAt=DateTimeOffset.UtcNow;
        }
        var route12139=SirocoQuestChain.Layouts.Value.Single(r=>r.Quest==12139);
        int origin=Array.FindIndex(route12139.Rooms,r=>r.Id==100000489);
        Scene(route12139.Dungeon,100000489,origin);
        using(var peerStream=new MemoryStream())
        {
            var peer=new GameSession{Stream=peerStream,Authed=true,Account="peer",Phase="Dungeon",
                Selected=new CharRow(62000,"peer",0,"peer",100,0,"{}"),DungeonId=s.DungeonId,MapId=s.MapId,Room=origin};
            var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!;
            online[62000]=peer;
            s.PartyId=peer.PartyId=42;
            s.OrdinaryRun=peer.OrdinaryRun=new OrdinaryPartyRun(42,[s,peer],DateTimeOffset.UtcNow);
            s.SirocoChainQuest=peer.SirocoChainQuest=12139;
            s.ActiveDungeonRoute=peer.ActiveDungeonRoute=route12139;
            layer[0]=4;layer[1]=1;
            peer.PlayerDead=true;
            await Send(45,layer);
            check(!Ack(45) && s.MapId==100000489 && peer.MapId==s.MapId,"a blocked member prevents a split scene");
            peer.PlayerDead=false;
            async Task<bool> PeerSaw(uint map,byte transition)
            {
                peerStream.Position=0;
                while(peerStream.Position<peerStream.Length)
                {
                    var frame=await Wire.ReadServerFrameAsync(peerStream,CancellationToken.None);
                    if(frame[0]==0 && BitConverter.ToUInt16(frame,1)==29 && frame[18]==transition &&
                       BitConverter.ToUInt32(frame,30)==map)return true;
                }
                return false;
            }
            peerStream.SetLength(0);
            await Send(45,layer);
            check(Changed(100000446,1) && peer.MapId==s.MapId && await PeerSaw(s.MapId,1),
                "both members receive 12139 cinematic N29 rather than just a leader replay ACK");
            peerStream.SetLength(0);s.Phase=peer.Phase="Dungeon";layer[10]=0;
            await Send(45,layer);
            check(Changed(100000489,2) && peer.MapId==s.MapId && await PeerSaw(s.MapId,2),
                "both members return to the original 12139 tile on TO ORIGIN");
            online.TryRemove(62000,out _);
            s.PartyId=0;s.OrdinaryRun=null;s.ActiveDungeonRoute=null!;s.SirocoChainQuest=0;
            layer[1]=0;layer[10]=1;
        }
        Scene(AwakeningTrial.Dungeon,AwakeningTrial.Battle,1);
        Seed(root=>{root["grow_type"]=33;root["completed_quests"]=JsonNode.Parse("[6420,6421]");root["accepted_quests"]=JsonNode.Parse("[6422]");});
        s.AcceptedQuests=[6422u];layer[0]=1;
        await Send(45,layer);
        await Send(39,Kill(403));await Send(39,Kill(404));await Send(39,Kill(404));
        check(s.MapId==AwakeningTrial.Battle && s.PendingStoryLayerSource==s.MapId,
            "trial requires three distinct opponents before the queued layer");
        await Send(39,Kill(405));
        check(Changed(AwakeningTrial.Layer,1) && s.PendingStoryLayerSource==0 && !s.SettlementStarted,
            "trial 6422 loads the cinematic once without settling on the last APC");

        Scene(400000186,400000709,8);
        s.AcceptedQuests=[8720u];layer[0]=6;layer[1]=1;
        await Send(45,layer);
        check(Changed(400000708,1),"Miang prologue 8720 can enter its same-cell boss scene");

        Seed(root=>{root["blade_song"]=new JsonObject();root["completed_quests"]=JsonNode.Parse("[12455]");root["accepted_quests"]=JsonNode.Parse("[12456]");});
        s.AcceptedQuests=[12456u];
        foreach(var link in new[]{(x:(byte)0,map:100003181u,target:100003177u,count:6),(x:(byte)2,map:100003182u,target:100003179u,count:7)})
        {
            Scene(100002463,link.map,link.x);layer[0]=link.x;layer[1]=0;layer[10]=1;
            await Send(45,layer);
            check(Changed(link.target,1) && Frames().Single(f=>f.Op==29 && f.Class==0).Body[18]==link.count,
                $"Blade 12456 loads the actual battle layer at {link.x},0");
            await Send(37,[]);layer[10]=0;await Send(45,layer);
            check(Changed(link.map,2),"explicit Blade return is not another paid room");
        }
        Scene(100002465,100003192,4);layer[0]=2;layer[1]=2;layer[10]=1;
        await Send(45,layer);
        check(!Ack(45) && s.MapId==100003192,"reject a Blade layer from the wrong quest");
        Seed(root=>{root["completed_quests"]=JsonNode.Parse("[12457]");root["accepted_quests"]=JsonNode.Parse("[12458]");});
        s.AcceptedQuests=[12458u];
        await Send(45,layer);
        check(Changed(100003215,1) && !CharStore.WisdomReady(s.Selected!,12458),"Blade 12458 waits for the terminal cinematic");
        await Send(37,[]);await Send(39,Kill(402));
        check(s.SettlementStarted && CharStore.WisdomReady(store.FindCharacter(role.Id)!,12458),
            "Blade terminal actor persists 12458 readiness after load");

        Scene(100002469,100003214,3);layer[0]=3;layer[1]=0;
        await Send(45,layer);
        check(!Ack(45) && s.MapId==100003214,"prison cinematic requires the initial combat trigger");
        s.KilledByMap[s.MapId]=[403,404,405,406];
        await Send(45,layer);
        check(Changed(100003216,1),"prison layer can load during battle without granting a quest");
        await Send(37,[]);await Send(39,Kill(405));
        check(s.SettlementStarted && !CharStore.WisdomReady(s.Selected!,12479),"prison ends on the terminal dummy without a fabricated quest");

        foreach(var spec in new[]{
            ("PanelCareersWrite",JsonSerializer.SerializeToElement(new{action="set",job=0,branch=3,stage=3}),1),
            ("PanelProfileWrite",JsonSerializer.SerializeToElement(new{action="career",value=51}),2)})
        {
            var candidate=store.CreateCharacter(account,"Neo"+spec.Item3+suffix,0,spec.Item3+2)!;
            candidate=store.SetLevel(account,candidate.Id,100)!;
            typeof(CharStore).GetMethod(spec.Item1,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(store,[candidate,spec.Item2]);
            var promoted=store.FindCharacter(candidate.Id)!;
            check(CharStore.GetGrowType(promoted)==51 && AwakeningSp.Enabled(promoted) &&
                CharStore.GetCompletedQuests(promoted).Contains(6423u) && !CharStore.GetCompletedQuests(promoted).Contains(12313u) &&
                CharStore.GetSpSpent(promoted)==0 && CharStore.GetSkills(promoted).ContainsKey(340),
                spec.Item1+" commits third awakening skills and flags before first login");
        }
        s.Phase="Town";s.DungeonId=0;s.MapId=0;s.SettlementStarted=false;s.TicketProjectionCharacter=0;
        int price=SkillCatalog.Cost(SkillBranches.Get(0,90,51)!,2);
        Seed(root=>{
            root["grow_type"]=51;root["skills"]=JsonNode.Parse("[[90,2,5]]");root["sp_spent"]=price;
            root["completed_quests"]=JsonNode.Parse("[3370]");root["accepted_quests"]=new JsonArray();
        });
        var migrated=store.ReconcileGrowthAtSelection(s.Selected!);
        var twice=store.ReconcileGrowthAtSelection(migrated);
        check(CharStore.GetSpSpent(twice)==price-15 && CharStore.GetSkills(twice)[90].Slot==5 &&
              CharStore.GetCompletedQuests(twice).Contains(3370u) && twice.StateJson==migrated.StateJson,
              "legacy promotion restores discount once and keeps the shortcut");
        Refresh();memory.SetLength(0);
        await Invoke("ReconcileTicketProjectionAsync",memory,s,(ushort)1715);
        check(Frames().Any(f=>f.Class==1 && f.Op==34 && BitConverter.ToUInt16(f.Body,1)==6423 &&
              f.Body[9]==2 && f.Body[10]==3),"login sends native third awakening skill state");
        await Send(29,[0,2,83,1,0,1,89,1,0,1,0]);
        check(Ack(29) && CharStore.GetSkills(s.Selected!)[339].Level==1 && CharStore.GetSkills(s.Selected!)[345].Level==1,
              "C29 learns third awakening passive and active skills");
        static int PieceTotal(byte[] list)=>Enumerable.Range(0,BitConverter.ToInt32(list,1)).Sum(i=>BitConverter.ToInt32(list,9+i*8));
        int initialPieces=PieceTotal(store.EpicPieceList(account));
        s.ActiveDungeonRoute=null!;s.SirocoChainQuest=0;
        foreach(byte difficulty in new byte[]{0,1})
        {
            Scene(CharStore.WisdomDungeon,100000222,1);
            s.WisdomBossMap=s.MapId;s.DungeonDifficulty=difficulty;
            s.WisdomLootGranted=false;s.WisdomLootPlan=null;s.WisdomRewardPlan=null;s.GroundDrops.Clear();
            await Send(46,new byte[20]);
            check(!Frames().Any(f=>f.Op==1140),"no catalog award before clear");
            s.WisdomPillarInitialized=true;
            uint pillar=Packets.WisdomRewardActor(s.MapId);
            byte[] hit=Kill(pillar)[..74];hit[30]=0;hit[4]=hit[5]=255;
            await Send(39,hit);
            check(!s.WisdomLootGranted && !s.SettlementStarted,"no reward for premature pillar");
            s.KilledByMap[s.MapId]=Packets.BaseRoomMonsters(s.MapId).Select(m=>(uint)m.Item1)
                .Where(id=>id!=pillar && id!=pillar-1).ToHashSet();
            await Send(39,Kill(pillar-1));
            check(!s.SettlementStarted && !s.WisdomLootGranted && !Frames().Any(f=>f.Op==31),
                "last enemy waits for Wisdom pillar");
            await Send(46,new byte[20]);
            check(!s.WisdomLootGranted && !s.SettlementPublished,"early settlement cannot manufacture pillar loot");
            await Send(39,hit);
            check(s.SettlementStarted && s.WisdomLootGranted && Frames().Count(f=>f.Op==38)==1 &&
                Frames().Any(f=>f.Op==31),"pillar produces one ground event before settlement");
            await Send(39,hit);
            check(!Frames().Any(f=>f.Op==38 || f.Op==31),"repeated pillar is idempotent");
            await Send(46,new byte[20]);
            var total=initialPieces+(difficulty==0?1:3);
            check(Frames().Any(f=>f.Op==1140 && PieceTotal(f.Body)==total) && s.SettlementPublished && s.WisdomLootGranted,
                  $"C46 wisdom ground loot and persistent catalog balance difficulty={difficulty}");
            s.SettlementPublished=false;
            await Invoke("SettleWisdomPiecesAsync",memory,s);
            check(PieceTotal(store.EpicPieceList(account))==total,"replayed clear does not duplicate catalog pieces");
        }

        var reopened=new CharStore(cfg,log,output);
        check(PieceTotal(reopened.EpicPieceList(account))==initialPieces+3 &&
              CharStore.GetSkills(reopened.FindCharacter(role.Id)!)[345].Level==1,"catalog and third awakening survive restart");
        check(reopened.FindCharacter(role.Id)!.Name==newName && reopened.FindCharacter(role.Id)!.StateJson==store.FindCharacter(role.Id)!.StateJson,"rename, rewards and receipts survive a fresh MySQL snapshot load");
        before=store.FindCharacter(role.Id)!;
        long recipeQuote=config.Offers.Single(o=>o.Id==18).Version;
        var racers=await Task.WhenAll(Task.Run(()=>store.ExchangeLoop(before,18,recipeQuote,1,"concurrent-left",1,DateTimeOffset.UtcNow)),
            Task.Run(()=>reopened.ExchangeLoop(before,18,recipeQuote,1,"concurrent-right",1,DateTimeOffset.UtcNow)));
        var winner=new CharStore(cfg,log,output).FindCharacter(role.Id)!;
        check(racers.Count(r=>r.Row!=null)==1 && CharStore.GetCera(winner)==CharStore.GetCera(before)+9,
            "independent concurrent store instances commit only one competing exchange and one reward");
    }
}
