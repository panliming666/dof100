using System.Collections.Concurrent;
using System.Reflection;
using FreshRoot;

internal static class UpstreamDispatchCases
{
    internal static async Task Run(AppConfig cfg,CharStore store,FileLog log,string output,Action<bool,string> check)
    {
        var table=new ChannelTable(File.ReadAllText("tests/fixtures/channel_info.etc"));var game=new GameServer(cfg,store,log,table:table);
        var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!;
        var dispatch=typeof(GameServer).GetMethod("DispatchAsync",BindingFlags.NonPublic|BindingFlags.Instance)!;
        GameSession Player(int n)
        {
            string suffix=Guid.NewGuid().ToString("N")[..6],account="duel_"+suffix;store.EnsureAccount(account);
            var row=store.CreateCharacter(account,"D"+suffix,0,0)!;row=store.SetLevel(account,row.Id,100)!;
            var s=new GameSession{Authed=true,Account=account,Peer=1000+n,Selected=row,Stream=new MemoryStream(),Phase="Town",Town=10,Area=0,GamePort=table.Endpoints.Single(e=>e.Def.Type==13).Port,UdpEndpoint=new(1,0x0100007F,0x0100007F,10000,1200)};
            online[row.Id]=s;return s;
        }
        var a=Player(1);var b=Player(2);
        async Task Send(GameSession s,ushort op,byte[] body)
        {((MemoryStream)s.Stream!).SetLength(0);await(Task)dispatch.Invoke(game,[s.Stream,s,"synthetic-duel",op,body])!;}
        List<(byte Class,ushort Op,byte[] Body)> Frames(GameSession s)
        {
            var m=(MemoryStream)s.Stream!;m.Position=0;var list=new List<(byte,ushort,byte[])>();
            while(m.Position<m.Length){byte[] f=Wire.ReadServerFrameAsync(m,CancellationToken.None).GetAwaiter().GetResult();list.Add((f[0],BitConverter.ToUInt16(f,1),f[16..]));}return list;
        }
        string stateA=a.Selected!.StateJson,stateB=b.Selected!.StateJson;
        await Send(a,50,[1,0,0,0,0,0]);
        var listed=Frames(a).Single(f=>f.Op==41).Body;ushort room=BitConverter.ToUInt16(listed,2);
        await Send(b,51,[..BitConverter.GetBytes(room),0]);
        check(Frames(b).Any(f=>f.Class==1&&f.Op==51&&f.Body.Length==17)&&a.DuelRoomActive&&b.DuelRoomActive,
            "actual dispatch registers both native duel seats and their exclusive scene state");
        await Send(b,53,[1]);await Send(a,53,[1]);
        check(Frames(a).Any(f=>f.Op==45)&&Frames(a).All(f=>f.Op!=26),"real start dispatch publishes battle entry without an ordinary party-host notification");
        await Send(a,52,[0,254]);
        check(!a.DuelRoomActive&&Frames(a).Any(f=>f.Op==24),"actual leave publishes the native lobby return instead of leaving a freed current-room pointer");
        await Send(b,52,[1,254]);
        a.Area=4;a.GamePort=table.Endpoints.Single(e=>e.Def.Type==8).Port;
        await Send(a,50,[0,0,0,0,0,0,0,0,3,1]);
        check(a.PracticeRoom!=0&&a.PracticeMode==10&&Frames(a).Any(f=>f.Op==41),"ranked AI entrance admits the native client-owned Arcade presentation");
        await Send(a,52,[0,254]);
        check(a.PracticeRoom==0&&!a.DuelRoomActive&&Frames(a).Count(f=>f.Op==42)==2,"AI leave resets waiting state before deleting its room and restores the lobby");
        check(store.FindCharacter(a.Selected.Id)!.StateJson==stateA&&store.FindCharacter(b.Selected.Id)!.StateJson==stateB,
            "duel and local AI presentation never fabricate persisted wins, quest credit, equipment or money");
        var completed=(byte[])typeof(GameServer).GetMethod("CompletedForChannel",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(game,[a,QuestCatalog.Completed(a.Selected)])!;
        check(Wire.ZlibDecompress(completed)[2670+4]==1&&!CharStore.GetCompletedQuests(store.FindCharacter(a.Selected.Id)!).Contains(2670u),
            "dedicated-channel AI prerequisites are a client projection and never a persisted completed quest");
        var views=store.ClientViews();store.SaveClientViews(views with{HideStory=false});
        check(store.StoryLevel(a.Selected)==0,"showing story digest restores the unviewed state rather than marking it read");
        await Send(a,1438,[]);
        check(new CharStore(cfg,log,output).ReadNativeOptions(a.Account!).Character(a.Selected.Id).StoryLevel==100,
            "a real story acknowledgement retains the authoritative level through a fresh MySQL store");
        store.SaveClientViews(store.ClientViews() with{HideStory=true});
        check(store.StoryLevel(a.Selected)==100,"default story suppression can be restored without altering quest state");

        var viewer=Player(3);var target=Player(4);
        var lobby=table.DirectoryEndpoints.First(e=>e.Def.Type==22 && e.Def.Group==99);
        var oculus=table.DirectoryEndpoints.Single(e=>e.Def.Type==63 && e.Def.Group==103);
        viewer.GamePort=target.GamePort=lobby.Port;
        viewer.Town=target.Town=38;viewer.Area=target.Area=0;
        ushort actor=checked((ushort)target.Selected!.Id);
        byte[] inspect=[..BitConverter.GetBytes(actor),3];
        await Send(viewer,10,[..BitConverter.GetBytes(actor),15,..new byte[10]]);
        check(Frames(viewer).Any(f=>f.Op==7&&BitConverter.ToUInt16(f.Body)==actor),"C10 opens the nearby actor menu");
        await Send(viewer,8,inspect);
        var info=Frames(viewer).Single(f=>f.Class==0&&f.Op==2).Body;
        var worn=CharStore.EquipmentForClient(target.Selected);
        check(info[0]==3 && BitConverter.ToUInt16(info,32)==actor && info[3]==99 &&
            BitConverter.ToUInt32(info,42)==89 && info[136]==worn.Count && worn.Count>0 &&
            BitConverter.ToUInt32(info,138)==worn.OrderBy(e=>e.EquipSlot).First().ItemId &&
            ((MemoryStream)target.Stream!).Length==0,"C8 profile carries target ID and worn equipment only to requester");
        var skills=store.DisplaySkills(target.Selected);
        int page=info.Length-37-3*skills.Count-1;
        check(info[page]==skills.Count && info[^37]==0 && info[^36]==0 && info[^35..].All(v=>v==0) &&
            skills.OrderBy(p=>p.Key).Select((p,i)=>BitConverter.ToUInt16(info,page+1+i*3)==p.Key &&
                info[page+3+i*3]==p.Value.Level).All(ok=>ok),"inspection skill page and optional section boundaries");
        var dressed=target.Selected with {StateJson=PetInventory.Write(
            """{"equipment":[[10,101600018],[11,101010950]],"equipment_craft":{"65547":{"Item":101010950,"Type":3,"Upgrade":12}}}""",
            [new(1000,63022,123,Level:17),new(0,100330837,124)])};
        var publicView=GameServer.TownInspectionProfile(dressed,[(44,5)],7);
        int weapon=137+Packets.Mode1RowLength(10);
        int pet=weapon+Packets.Mode1RowLength(11);
        check(BitConverter.ToUInt32(publicView,5)==7 && publicView[136]==3 && publicView[137]==10 &&
            publicView[weapon]==12 && BitConverter.ToUInt32(publicView,weapon+1)==101010950 &&
            publicView[weapon+9]==12 && publicView[pet]==26 && publicView[^36]==17 &&
            publicView.AsSpan(pet+119+23,5).SequenceEqual(new byte[]{1,44,0,5,0}),
            "mode 3 includes cosmetic, upgraded weapon and equipped pet with no private inventory rows");
        async Task NoProfile(byte[] request,string reason)
        {
            await Send(viewer,8,request);
            check(!Frames(viewer).Any(f=>f.Op==2),reason);
        }
        target.GamePort=oculus.Port;
        await NoProfile(inspect,"no cross-channel profile");
        target.GamePort=lobby.Port;target.Area=viewer.Area=1;
        await NoProfile(inspect,"private rooms do not share profiles");
        target.Area=viewer.Area=0;
        await NoProfile([1,0],"short C8 is not a roster query");
        await NoProfile([255,255,2],"in-town roster query does not replace the profile");
        await Send(viewer,8,[..inspect,0,0,0,0]);
        check(Frames(viewer).Single(f=>f.Op==2).Body[0]==3,"extended C8 supports the same visible player");
        online.TryRemove(actor,out _);
        await NoProfile(inspect,"departed target does not expose cached information");
        viewer.GamePort=oculus.Port;viewer.IsLoopback=false;viewer.Town=81;viewer.Area=1;
        var eyeState=System.Text.Json.Nodes.JsonNode.Parse(viewer.Selected!.StateJson)!.AsObject();
        eyeState["completed_quests"]=new System.Text.Json.Nodes.JsonArray();
        var save=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,
            null,[typeof(CharRow),typeof(string)],null)!;
        viewer.Selected=(CharRow)save.Invoke(store,[viewer.Selected,eyeState.ToJsonString()])!;
        check(Packets.Roster([viewer.Selected])[^27]==0,
            "Oculus roster does not grant an unmet prerequisite");
        eyeState["completed_quests"]=new System.Text.Json.Nodes.JsonArray(12167);
        viewer.Selected=(CharRow)save.Invoke(store,[viewer.Selected,eyeState.ToJsonString()])!;
        viewer.SpecialPartyMode=3;viewer.LastOculusCounts=[1];viewer.OculusMovieDone=true;
        var before=CharStore.GetCompletedQuests(viewer.Selected!);
        await Send(viewer,7,[]);
        var back=Frames(viewer);
        // Wire transforms N1 in transit. Assert ordering on frames, identity on the logical endpoint.
        int channel=back.FindIndex(f=>f.Class==0&&f.Op==1&&f.Body.Length==28);
        int ack=back.FindIndex(f=>f.Class==1&&f.Op==7);
        check(back.Single(f=>f.Class==1&&f.Op==7).Body.SequenceEqual((byte[])[1,..new byte[15]]),
            "C7 native response is one success byte and fifteen padding bytes");
        check(ack>=0 && channel>ack &&
            table.TryGetChannelByPort(viewer.GamePort,out var group,out var number) && group==99 && number==lobby.Def.Id &&
            !back.Any(f=>f.Op==2&&f.Body[0]==2) && viewer.GamePort==lobby.Port &&
            viewer.Selected==null && viewer.SpecialPartyMode==0 && viewer.LastOculusCounts==null &&
            !viewer.OculusMovieDone,"remote Oculus C7 sends lobby identity before the roster and clears transient state");
        await Send(viewer,8,[255,255,2]);
        check(Frames(viewer).Any(f=>f.Op==2&&f.Body[0]==2&&f.Body[^27]==1),
            "native C8 refresh retains the Oculus flag even after the logical channel changed");
        await Send(viewer,4,[0,0]);
        check(Frames(viewer).Any(f=>f.Class==1&&f.Op==4&&f.Body[0]==1) && viewer.Selected!=null &&
            viewer.Town==38&&viewer.Area==1 && CharStore.GetCompletedQuests(viewer.Selected).SequenceEqual(before),
            "C4 after Oculus returns to Seria without granting entrance quests");
        await Send(viewer,7,[]);
        check(!Frames(viewer).Any(f=>f.Op==1) && viewer.GamePort==lobby.Port,
            "ordinary C7 leaves the original lobby intact");
        var exile=Player(5);
        exile.GamePort=table.Endpoints.First(e=>e.Def.Group==105).Port;
        exile.Town=93;exile.Area=1;exile.BackpackInitSent=true;
        var mountain=System.Text.Json.Nodes.JsonNode.Parse(exile.Selected!.StateJson)!.AsObject();
        mountain["completed_quests"]=new System.Text.Json.Nodes.JsonArray(12361);
        exile.Selected=(CharRow)save.Invoke(store,[exile.Selected,mountain.ToJsonString()])!;
        byte[] gate=new byte[21];gate[0]=93;gate[4]=2;gate[9]=5;
        BitConverter.GetBytes((ushort)1102).CopyTo(gate,5);
        BitConverter.GetBytes((ushort)294).CopyTo(gate,7);
        int fatigue=CharStore.GetFatigue(exile.Selected!);
        await Send(exile,36,gate);
        check(exile.PartyId==0 && exile.Area==1 && exile.X==260 && Frames(exile).Any(f=>f.Op==488)
              && !Frames(exile).Any(f=>f.Op==9) && exile.Exile==null && CharStore.GetFatigue(exile.Selected!)==fatigue,
              "Chantri left gate directs an ungrouped character to Teida without forcing a mode or entering a loop");
        void EquipForExile(GameSession player,bool eligible)
        {
            var state=System.Text.Json.Nodes.JsonNode.Parse(player.Selected!.StateJson)!.AsObject();
            state["equipment"]=System.Text.Json.Nodes.JsonNode.Parse(eligible?"[[17,400330390]]":"[]");
            player.Selected=(CharRow)save.Invoke(store,[player.Selected,state.ToJsonString()])!;
        }
        var parties=(PartyHub)typeof(GameServer).GetField("_parties",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(game)!;
        check(ExileRun.RequiredFame(0)==9885 && ExileRun.RequiredFame(2)==6904 && ExileRun.RequiredFame(6)==9885,
              "Exile fame matches CN100 channel 72 by mode");
        foreach(byte mode in new byte[]{0,2,6})
        {
            byte[] create=new byte[15];create[1]=1;create[2]=(byte)(mode==0?4:1);create[11]=7;create[12]=mode;
            EquipForExile(exile,false);
            await Send(exile,12,create);
            check(exile.PartyId==0 && Frames(exile).Any(f=>f.Class==1&&f.Op==12&&f.Body[0]==0) &&
                Frames(exile).Any(f=>f.Op==488) && !Frames(exile).Any(f=>f.Op==9),
                $"Exile C12 rejects insufficient fame before party creation in mode {mode}");
            EquipForExile(exile,true);
            await Send(exile,12,create);
            uint partyId=exile.PartyId;
            check(partyId!=0 && exile.SpecialPartyMode==mode && Frames(exile).Any(f=>f.Class==0 && f.Op==9) &&
                Frames(exile).Any(f=>f.Class==0 && f.Op==1948 && f.Body.SequenceEqual(ExileRun.EmptyProgressPacket())) &&
                Frames(exile).Any(f=>f.Class==0 && f.Op==1947),
                $"Exile C12 creates native party in requested mode {mode}");
            await Send(exile,36,gate);
            check(exile.Town==93 && exile.Area==2 && exile.X==700 && exile.Y==260 && Frames(exile).Any(f=>f.Op==23)
                && exile.PartyId==partyId && exile.SpecialPartyMode==mode && exile.Exile==null &&
                CharStore.GetFatigue(exile.Selected!)==fatigue,
                $"Chantri waiting room preserves mode {mode} and spends no fatigue");
            if(mode==0)
            {
                var member=Player(7);
                member.GamePort=exile.GamePort;member.Town=93;member.Area=2;
                member.PartyId=parties.Join(partyId,member.Account!,(uint)member.Selected!.Id).PartyId;
                EquipForExile(member,false);
                var original=member.Selected!.StateJson;
                await Send(exile,1816,[]);
                check(exile.Exile==null && member.Exile==null && member.Selected.StateJson==original &&
                    Frames(exile).Any(f=>f.Class==1&&f.Op==1816&&f.Body[0]==0) && Frames(exile).Any(f=>f.Op==488),
                    "Exile checks non-leader fame before charging the party");
                parties.Leave(partyId,member.Account!);
                member.PartyId=0;
            }
            EquipForExile(exile,false);
            var beforeDenied=exile.Selected!.StateJson;
            await Send(exile,1816,[]);
            check(exile.PartyId==partyId && exile.Exile==null && exile.Selected.StateJson==beforeDenied &&
                Frames(exile).Any(f=>f.Class==1&&f.Op==1816&&f.Body[0]==0) && Frames(exile).Any(f=>f.Op==488),
                $"Exile C1816 checks again after unequipping, preserving entries and fatigue in mode {mode}");
            var backGate=(byte[])gate.Clone();backGate[4]=1;
            BitConverter.GetBytes((ushort)24).CopyTo(backGate,5);
            BitConverter.GetBytes((ushort)300).CopyTo(backGate,7);
            await Send(exile,36,backGate);
            check(exile.Town==93 && exile.Area==1 && exile.X==24,"intentional exit from Chantri waiting room remains open");
            await Send(exile,13,new byte[4]);
        }
        var solo=Player(6);
        solo.GamePort=exile.GamePort;
        exile.IsLoopback=false;
        await Send(exile,7,[]);
        await Send(exile,8,[255,255,2]);
        var listedAgain=Frames(exile).Single(f=>f.Op==2&&f.Body[0]==2).Body;
        check(listedAgain[^27]==0 && listedAgain[^24]==1 && exile.GamePort==lobby.Port &&
            exile.SpecialPartyMode==0 && exile.PartyId==0 && exile.Selected==null,
            "C7 after Exile returns to the normal lobby and preserves only the earned Exile flag");
        await Send(exile,4,[0,0]);
        check(exile.Selected!=null && exile.Town==38 && exile.Area==1 &&
            CharStore.GetCompletedQuests(exile.Selected).Contains(12361u),
            "C4 after Exile returns to Seria with the prerequisite intact");
        solo.Town=93;solo.Area=1;
        await Send(solo,1816,[]);
        check(solo.PartyId==0 && solo.Exile==null && Frames(solo).Any(f=>f.Op==488),
            "Exile direct solo start checks fame before binding a party");
        EquipForExile(solo,true);
        await Send(solo,1816,[]);
        var entered=Frames(solo);
        check(solo.Exile!=null && solo.SpecialRunKind==7 && solo.Area==2 && solo.Town==93 &&
            entered.Any(f=>f.Class==1&&f.Op==1816&&f.Body[0]==1) &&
            entered.Any(f=>f.Class==0&&f.Op==23) && entered.Any(f=>f.Class==0&&f.Op==1948),
            "Exile start in recruiting zone transfers to waiting room after admission");
        var receipt=solo.Selected!.StateJson;
        await Send(solo,1816,[]);
        check(solo.Selected.StateJson==receipt && !Frames(solo).Any(f=>f.Class==0&&f.Op==23),
            "Exile duplicate start neither teleports again nor spends more fatigue");

        table=new ChannelTable(File.ReadAllText("tests/fixtures/channel_info.etc"),includeNeo:true,remote:true);
        game=new GameServer(cfg,store,log,table:table);
        online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!;
        var remoteLobby=table.DirectoryEndpoints.First(e=>e.Def.Type==22 && e.Def.Group==99);
        var night=Player(10);
        var nightRole=night.Selected!;
        var nightState=System.Text.Json.Nodes.JsonNode.Parse(nightRole.StateJson)!.AsObject();
        nightState["completed_quests"]=new System.Text.Json.Nodes.JsonArray(12380);
        nightRole=(CharRow)save.Invoke(store,[nightRole,nightState.ToJsonString()])!;
        online.TryRemove(nightRole.Id,out _);
        night.Selected=null;
        night.IsLoopback=false;
        night.Roster=[nightRole];
        night.GamePort=table.DirectoryEndpoints.Single(e=>e.Def.Type==74).Port;
        await Send(night,4,[0,0]);
        check(night.Selected?.Id==nightRole.Id && night.Town==94 && night.Area==0 &&
            Frames(night).Any(f=>f.Class==1&&f.Op==4&&f.Body[0]==1),"qualified C4 enters Night of Revelation");
        await Send(night,7,[]);
        check(!Frames(night).Any(f=>f.Op==2),"Revelation waits for C8 before publishing the roster");
        await Send(night,8,[255,255,2]);
        var nightRoster=Frames(night).Single(f=>f.Class==0&&f.Op==2&&f.Body[0]==2).Body;
        check(nightRoster[^29..^19].SequenceEqual(new byte[]{0,0,0,0,0,0,1,0,0,0}),
            "Revelation C7 and C8 retain the isolated quest 12380 flag");
        await Send(night,4,[0,0]);
        check(night.Selected?.Id==nightRole.Id && night.GamePort==remoteLobby.Port && night.Town==38 &&
            night.Area==1 && Frames(night).Any(f=>f.Class==1&&f.Op==4&&f.Body[0]==1) &&
            CharStore.GetCompletedQuests(store.FindCharacter(nightRole.Id)!).SequenceEqual(new uint[]{12380}),
            "same Revelation character returns to Seria with its original quest state");
        foreach(var endpoint in table.DirectoryEndpoints.Where(e=>e.Def.Type is 22 or 8 or 13))
        {
            var plain=Player(9);
            plain.GamePort=endpoint.Port;
            plain.IsLoopback=false;
            await Send(plain,7,[]);
            check(plain.GamePort==endpoint.Port && !Frames(plain).Any(f=>f.Op==1),
                $"C7 keeps town or duel port {endpoint.Port} unchanged");
        }
        var switcher=Player(8);
        var first=switcher.Selected!;
        var alternate=store.CreateCharacter(first.AccountId,"B"+first.Name[1..],0,1)!;
        var endpoints=table.DirectoryEndpoints.Where(e=>e.Def.Type is not (8 or 13 or 22)).ToArray();
        check(new[]{45,50,54,63,67,68,69,71,72,73,74,75,76,78,79}.All(type=>endpoints.Any(e=>e.Def.Type==type)),
            "special return tests include both squad channels and all enabled special groups");
        foreach(var source in endpoints)
        {
            var original=switcher.Selected!.Id;
            switcher.GamePort=source.Port;
            switcher.IsLoopback=false;
            await Send(switcher,7,[]);
            await Send(switcher,8,[255,255,2]);
            int sameIndex=switcher.Roster.FindIndex(r=>r.Id==original);
            await Send(switcher,4,BitConverter.GetBytes(checked((ushort)sameIndex)));
            check(switcher.Selected?.Id==original && switcher.GamePort==remoteLobby.Port && switcher.Town==38 &&
                switcher.Area==1 && Frames(switcher).Any(f=>f.Class==1&&f.Op==4&&f.Body[0]==1),
                $"C4 after type {source.Def.Type} reselects the same character in town");
            switcher.GamePort=source.Port;
            switcher.IsLoopback=false;
            switcher.SpecialPartyMode=2;
            switcher.SpecialPeerActorsInitialized=true;
            switcher.RevelationEntry=Guid.NewGuid();
            switcher.MiangPlacedSlot=5;
            switcher.MiangPlacedOwner=switcher.Selected!.Id;
            switcher.MiangFundingPrice=100;
            switcher.LastOculusCounts=[1];
            var next=switcher.Selected.Id==first.Id?alternate:first;
            await Send(switcher,7,[]);
            var frames=Frames(switcher);
            int notice=frames.FindIndex(f=>f.Class==0 && f.Op==1 && f.Body.Length==28);
            int ackIndex=frames.FindIndex(f=>f.Class==1&&f.Op==7);
            check(ackIndex>=0 && notice>ackIndex && switcher.TownRosterSourceType==source.Def.Type &&
                !frames.Any(f=>f.Op==2&&f.Body[0]==2) && switcher.GamePort==remoteLobby.Port &&
                switcher.Selected==null && !switcher.SpecialPeerActorsInitialized && switcher.SpecialPartyMode==0 &&
                switcher.RevelationEntry==Guid.Empty && switcher.MiangPlacedOwner==0 && switcher.MiangFundingPrice==0 &&
                switcher.MiangPlacedSlot==-1 && switcher.LastOculusCounts==null,
                $"C7 resets special type {source.Def.Type} before the new roster");
            await Send(switcher,8,[255,255,2]);
            var townList=Packets.Roster(switcher.Roster,cfg.RosterSlots,(byte)source.Def.Type);
            check(Frames(switcher).Single(f=>f.Class==0&&f.Op==2&&f.Body[0]==2).Body.SequenceEqual(townList),
                $"C7 and C8 keep the town selector consistent for type {source.Def.Type}");
            var index=switcher.Roster.FindIndex(r=>r.Id==next.Id);
            await Send(switcher,4,BitConverter.GetBytes(checked((ushort)index)));
            check(switcher.Selected?.Id==next.Id && switcher.GamePort==remoteLobby.Port && switcher.Town==38 &&
                switcher.Area==1 && Frames(switcher).Any(f=>f.Class==1&&f.Op==4&&f.Body[0]==1) &&
                CharStore.GetCompletedQuests(switcher.Selected).SequenceEqual(CharStore.GetCompletedQuests(next)),
                $"C4 after type {source.Def.Type} allows another character without granting special access");
        }
    }
}
