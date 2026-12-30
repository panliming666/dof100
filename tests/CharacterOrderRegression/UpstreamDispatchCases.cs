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
        eyeState["completed_quests"]=new System.Text.Json.Nodes.JsonArray(12167,6229);
        var save=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,
            null,[typeof(CharRow),typeof(string)],null)!;
        viewer.Selected=(CharRow)save.Invoke(store,[viewer.Selected,eyeState.ToJsonString()])!;
        viewer.SpecialPartyMode=3;viewer.LastOculusCounts=[1];viewer.OculusMovieDone=true;
        var before=CharStore.GetCompletedQuests(viewer.Selected!);
        await Send(viewer,7,[]);
        var back=Frames(viewer);
        // Wire transforms N1 in transit. Assert ordering on frames, identity on the logical endpoint.
        int channel=back.FindIndex(f=>f.Class==0&&f.Op==1&&f.Body.Length==28);
        int ack=back.FindIndex(f=>f.Class==1&&f.Op==7);
        // One character: 10-byte trailer, 68-byte tail, Oculus at tail +54.
        check(back.Single(f=>f.Op==2&&f.Body[0]==2).Body[^24]==1,
            "C7 returns the completed Oculus prerequisite before the next C4");
        check(ack>=0 && channel>ack &&
            table.TryGetChannelByPort(viewer.GamePort,out var group,out var number) && group==99 && number==lobby.Def.Id &&
            back.FindIndex(f=>f.Op==2&&f.Body[0]==2)>channel && viewer.GamePort==lobby.Port &&
            viewer.Selected==null && viewer.SpecialPartyMode==0 && viewer.LastOculusCounts==null &&
            !viewer.OculusMovieDone,"remote Oculus C7 sends lobby identity before the roster and clears transient state");
        await Send(viewer,8,[255,255,2]);
        check(Frames(viewer).Any(f=>f.Op==2&&f.Body[0]==2&&f.Body[^24]==1),
            "native C8 refresh retains the Oculus flag even after the logical channel changed");
        await Send(viewer,4,[0,0]);
        check(Frames(viewer).Any(f=>f.Class==1&&f.Op==4&&f.Body[0]==1) && viewer.Selected!=null &&
            viewer.Town==38&&viewer.Area==1 && CharStore.GetCompletedQuests(viewer.Selected).SequenceEqual(before),
            "C4 after Oculus returns to Seria without granting entrance quests");
        await Send(viewer,7,[]);
        check(!Frames(viewer).Any(f=>f.Class==0&&f.Op==1) && viewer.GamePort==lobby.Port,
            "ordinary C7 leaves the original lobby intact");
        var exile=Player(5);
        exile.GamePort=table.Endpoints.First(e=>e.Def.Group==105).Port;
        exile.Town=93;exile.Area=1;
        byte[] gate=new byte[21];gate[0]=93;gate[4]=2;gate[9]=5;
        BitConverter.GetBytes((ushort)1102).CopyTo(gate,5);
        BitConverter.GetBytes((ushort)294).CopyTo(gate,7);
        await Send(exile,36,gate);
        check(exile.Town==93 && exile.Area==2 && exile.X==700 && exile.Y==260 && Frames(exile).Any(f=>f.Op==23),
            "Chantri left gate lands inside the waiting room away from its return trigger");
        gate[4]=1;BitConverter.GetBytes((ushort)990).CopyTo(gate,5);
        await Send(exile,36,gate);
        check(exile.Town==93 && exile.Area==1 && exile.X==990,"intentional exit from Chantri waiting room remains open");
    }
}
