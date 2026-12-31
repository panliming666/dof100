using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

internal sealed class RaidMySqlSuite
{
    private sealed record Mode(string Name,bool Sirocco,long Ticket,uint First,uint WrongMode,uint Later,
        uint OtherSamePrice=0,bool Squad=false,int Members=1);
    private sealed record Frame(byte Class,ushort Op,byte[] Body);
    private readonly AppConfig cfg;
    private readonly CharStore store;
    private readonly FileLog log;
    private readonly string root;
    private readonly Action<bool,string> check;
    private readonly ChannelTable table;
    private readonly GameServer game;
    private readonly ConcurrentDictionary<int,GameSession> online;
    private readonly PartyHub hub;
    private readonly List<object> observations=[];
    private int sequence;
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private static readonly MethodInfo Dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",Flags)!;
    private static readonly MethodInfo Commit=typeof(CharStore).GetMethod("CommitCharacterState",
        Flags,null,[typeof(CharRow),typeof(string)],null)!;
    private static readonly MethodInfo Inventory=typeof(CharStore).GetMethod("WithInventory",
        BindingFlags.Static|BindingFlags.NonPublic,null,[typeof(string),typeof(List<(int,long,long)>)],null)!;

    internal RaidMySqlSuite(AppConfig cfg,CharStore store,FileLog log,string root,Action<bool,string> check)
    {
        this.cfg=cfg;this.store=store;this.log=log;this.root=root;this.check=check;
        // Real channel parser, native channel group/type and the original
        // squad-channel expansion. No network listener or client connection.
        table=new ChannelTable(ChannelTable.DefaultScript()+"""
        
        [server]
        114
        1 `普雷` 50 `[prey]` 0 0 0 0 0 0 0 0 0 0 0 `Lv.100~100`
        [/server]
        [server]
        115
        1 `漩涡` 45 `[fiendwar]` 0 0 0 0 0 0 0 0 0 0 0 `Lv.100~100`
        [/server]
        [server]
        109
        1 `奥兹玛` 76 `[ozma]` 0 0 0 0 0 0 0 0 0 0 0 `Lv.100~100`
        [/server]
        [server]
        113
        1 `希洛克` 67 `[siroco]` 0 0 0 0 0 0 0 0 0 0 0 `Lv.100~100`
        [/server]
        """);
        game=new GameServer(cfg,store,log,table:table);
        online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",Flags)!.GetValue(game)!;
        hub=(PartyHub)typeof(GameServer).GetField("_parties",Flags)!.GetValue(game)!;
    }

    private static long TicketCount(CharRow row,long ticket) =>
        CharStore.GetInventory(row).Where(i=>i.ItemId==ticket).Sum(i=>i.Count);
    private CharRow Save(CharRow row,string state)=>(CharRow?)Commit.Invoke(store,[row,state])
        ?? throw new InvalidOperationException("Synthetic fixture save was rejected.");
    private CharRow WithTicket(CharRow row,long item,long count)
    {
        var inventory=CharStore.GetInventory(row);
        if(!CharStore.PlaceInBag(row,inventory,item,count,out _))
            throw new InvalidOperationException("Unable to seed synthetic native ticket in its actual allowed bag.");
        return Save(row,(string)Inventory.Invoke(null,[row.StateJson,inventory])!);
    }
    private GameSession Role(Mode mode,int level=100,bool ticket=true)
    {
        string account="raidmysql"+(++sequence);
        if(!store.CreateAccount(account,"synthetic-raid-audit-only"))
            throw new InvalidOperationException("Failed to create new synthetic account.");
        var row=store.CreateCharacter(account,"团审"+sequence,0,0,0)
            ?? throw new InvalidOperationException("Failed to create synthetic character.");
        row=store.SetLevel(account,row.Id,level)!;
        row=store.SetTutorialFinished(account,row.Id)!;
        row=store.SetFatigue(account,row.Id,156)!;
        if(ticket)row=WithTicket(row,mode.Ticket,2);
        uint group=mode.Sirocco?113u:109u;
        int type=mode.Sirocco?(mode.Ticket==10316916?68:67):(mode.Ticket==490021190?78:76);
        var endpoint=table.Endpoints.Single(e=>e.Def.Group==group && e.Def.Type==type);
        var player=new GameSession {Authed=true,Account=account,Selected=row,
            Roster=store.ListCharacters(account),AcceptedQuests=CharStore.GetAcceptedQuests(row),
            Stream=new MemoryStream(),Phase="Town",Town=mode.Sirocco?83u:98u,Area=1,
            X=500,Y=230,Dir=5,GamePort=endpoint.Port};
        if(!online.TryAdd(row.Id,player))throw new InvalidOperationException("Duplicate synthetic actor.");
        return player;
    }
    private GameSession[] Party(Mode mode)
    {
        var people=Enumerable.Range(0,mode.Members).Select(_=>Role(mode)).ToArray();
        if(people.Length>1)
        {
            // An ordinary pre-existing party is a test fixture; C656/C658
            // themselves must attach all original members through production.
            uint party=0;
            foreach(var player in people)
            {
                party=hub.Join(party,player.Account!, (uint)player.Selected!.Id).PartyId;
                player.PartyId=party;
            }
        }
        return people;
    }
    private void Cleanup(GameSession[] people)
    {
        foreach(var player in people)
        {
            if(player.PartyId!=0)hub.Leave(player.PartyId,player.Account!);
            online.TryRemove(player.Selected!.Id,out _);
            player.Stream?.Dispose();
        }
    }

    private static List<Frame> Read(GameSession player)
    {
        var stream=(MemoryStream)player.Stream!;
        stream.Position=0;
        var frames=new List<Frame>();
        while(stream.Position<stream.Length)
        {
            var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            frames.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
        }
        return frames;
    }
    private Dictionary<int,List<Frame>> Send(GameSession[] people,GameSession sender,ushort op,byte[] body)
    {
        foreach(var p in people)
        {
            var stream=(MemoryStream)p.Stream!;stream.SetLength(0);stream.Position=0;
        }
        try
        {
            ((Task)Dispatch.Invoke(game,[sender.Stream,sender,"synthetic-raid-mysql",op,body,null,null])!).GetAwaiter().GetResult();
        }
        catch(TargetInvocationException failure) when(failure.InnerException!=null)
        { ExceptionDispatchInfo.Capture(failure.InnerException).Throw(); }
        return people.ToDictionary(p=>p.Selected!.Id,Read);
    }
    private static List<Frame> Of(Dictionary<int,List<Frame>> frames,GameSession player)=>frames[player.Selected!.Id];
    private static bool Reply(List<Frame> frames,ushort op,byte status) =>
        frames.Count(f=>f.Class==1 && f.Op==op)==1 &&
        frames.Single(f=>f.Class==1 && f.Op==op).Body[0]==status;
    private static bool NoSuccess(List<Frame> frames,ushort op) =>
        !frames.Any(f=>f.Class==1 && f.Op==op && f.Body.Length>0 && f.Body[0]==1);
    private static bool Has(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==0 && f.Op==op);
    private static int Index(List<Frame> frames,ushort op)=>frames.FindIndex(f=>f.Class==0 && f.Op==op);
    private static byte[] Select(uint id)
    {
        var body=new byte[25];BitConverter.GetBytes(id).CopyTo(body,0);return body;
    }
    private static RaidAdmission? Pass(GameSession player)=>player.Sirocco?.Admission??player.Ozma?.Admission;
    private CharRow[] Snapshot(GameSession[] people)=>people.Select(p=>store.FindCharacter(p.Selected!.Id)!).ToArray();
    private bool Unchanged(GameSession[] people,CharRow[] before)=>
        Snapshot(people).SequenceEqual(before) && people.Select(p=>p.Selected).SequenceEqual(before);
    private CharStore Reload()=>new(cfg,log,root);
    private static uint Remaining(Frame clock)=>BitConverter.ToUInt32(clock.Body,9);
    private static uint Deadline(Frame clock)=>BitConverter.ToUInt32(clock.Body,5);
    private static Frame Clock(List<Frame> frames)=>frames.Single(f=>f.Class==0 && f.Op==583);
    private bool ValidClock(Frame clock,GameSession p,Mode mode)
    {
        var runDue=mode.Sirocco?p.Sirocco!.ExpiresAt:p.Ozma!.ExpiresAt;
        return clock.Body.Length==13 && clock.Body[0]==0 && BitConverter.ToUInt32(clock.Body,1)==0 &&
            Deadline(clock)==(uint)runDue.ToUnixTimeSeconds() && Remaining(clock)>0 &&
            Remaining(clock)<=(mode.Sirocco?2400u:1800u);
    }
    private static string[] Order(List<Frame> frames)=>frames.Select(f=>$"{f.Class}/{f.Op}").ToArray();

    private Dictionary<int,List<Frame>> Recruit(Mode mode,GameSession[] people)
    {
        var leader=people[0];
        var before=Snapshot(people);
        byte single=mode.Ticket is 10316916 or 490021190 ? (byte)1 : (byte)0;
        byte hard=mode.Ticket==490018323 ? (byte)1 : (byte)0;
        var create=Send(people,leader,656,[(byte)(mode.Sirocco?6:7),1,0,0,0,49,single,hard,mode.Squad?(byte)3:(byte)0,7]);
        if(single==1)
        {
            check(Order(Of(create,leader)).SequenceEqual(new[]{"0/578","1/656","0/23","0/24","0/1434","0/488"}) &&
                Of(create,leader).Single(f=>f.Op==23).Body[^1]==1 && Of(create,leader).Single(f=>f.Op==24).Body[^2]==1 &&
                leader.Area==2 && leader.X==560 && leader.Y==(mode.Sirocco?243:376) &&
                (leader.Anton!.Id>>16)==(mode.Sirocco?0x7102u:0x6d02u),
                mode.Name+" private lobby has native create order, group, channel and area");
            var inspection=Of(Send(people,leader,1353,[1,..BitConverter.GetBytes(leader.Anton!.Id)]),leader);
            check(Reply(inspection,1353,1) && inspection.Single(f=>f.Op==1353).Body.Length==
                78+System.Text.Encoding.GetEncoding(936).GetByteCount(leader.Selected!.Name),mode.Name+" private inspection tail");
            foreach(byte stage in new byte[]{0,1})
            {
                var query=Of(Send(people,leader,650,[stage]),leader);
                var held=TicketCount(leader.Selected!,mode.Ticket);
                check(Order(query).SequenceEqual(new[]{"0/585","0/1434","0/1448","0/1449","0/1615","1/650"}) &&
                    query.Single(f=>f.Op==1615).Body is [0,0] &&
                    query[0].Body[6]==(held>0?1:0) && BitConverter.ToUInt16(query[0].Body,7)==held,
                    mode.Name+" private cost and binding precede C650");
            }
        }
        var header=Of(create,leader).First(f=>f.Op==578).Body;
        int SeatEnd(int start,int index)
        {
            int nameBytes=BitConverter.ToInt32(header,start+3);
            int squad=start+9+nameBytes;
            check(header[squad]==index/4+1 && header[squad+1]==index%4 &&
                header.AsSpan(squad+2,13).IndexOfAnyExcept((byte)0)<0 &&
                BitConverter.ToUInt32(header,squad+15)==(index%4==0?1u:0u) &&
                header.AsSpan(squad+19,42).IndexOfAnyExcept((byte)0)<0,
                mode.Name+" valid recruited seat "+index+" without legacy sentinels");
            return start+70+nameBytes;
        }
        int cursor=SeatEnd(36,0);
        check(header[cursor++]==people.Length,mode.Name+" creation roster count");
        for(int i=0;i<people.Length;i++) cursor=SeatEnd(cursor,i);
        check(cursor==header.Length,mode.Name+" exact creation roster boundary");
        check(header[19]==255 && header[24]==single && header[25]==hard && header[26]==(mode.Squad?3:0) && header[30]==7,
            mode.Name+" native roster retains mode and filter");
        check(Reply(Of(create,leader),656,1) && leader.Anton is {State:AntonState.Recruiting} &&
            people.All(p=>ReferenceEquals(p.Anton,leader.Anton)) && Unchanged(people,before),
            mode.Name+" actual C656 recruits the real roster without changing persistent inventory");
        return create;
    }

    private Dictionary<int,List<Frame>> Start(Mode mode,GameSession[] people)
    {
        var leader=people[0];var before=Snapshot(people);
        var start=Send(people,leader,658,[]);
        var frames=Of(start,leader);
        check(frames.Single(f=>f.Op==658).Body.Length==16 && Has(frames,570) && Has(frames,572) &&
            frames.Single(f=>f.Op==570).Body[0]==(mode.Sirocco?89:100) && Has(frames,1330) && frames.Last(f=>f.Op==574).Body is [2,0,..],
            mode.Name+" start publishes native board and running state");
        check(Reply(Of(start,leader),658,1) && leader.Anton is {State:AntonState.Fighting} &&
            people.All(p=>p.SpecialRunKind==(mode.Sirocco?10:8) &&
                ReferenceEquals(Pass(p),Pass(leader)) && p.SpecialRunPartyId==p.PartyId && p.PartyId!=0),
            mode.Name+" actual C658 starts the real group through native mode admission");
        check(Pass(leader) is {Paid:0} && Pass(leader)!.Members.Length==people.Length &&
            Unchanged(people,before),mode.Name+" opening raid does not spend tickets or daily count");
        check(people.All(p=>Has(Of(start,p),574) && ValidClock(Clock(Of(start,p)),p,mode)),
            mode.Name+" actual C658 sends fighting state and live positive N583 for every roster member");
        if(mode.Ticket is 10316916 or 490021190)
        {
            var query=Of(Send(people,leader,650,[1]),leader);
            var binding=query.Single(f=>f.Op==1615).Body;
            check(mode.Squad ? binding is [0,0] :
                binding.SequenceEqual(frames.Single(f=>f.Op==1615).Body) &&
                BitConverter.ToUInt32(binding,2)==(mode.Sirocco?6u:11u),
                mode.Name+" C650 restores only the active guide binding");
        }
        return start;
    }

    private void RejectEntry(Mode mode,GameSession[] people,uint requested,string reason)
    {
        var before=Snapshot(people);var denied=Send(people,people[0],16,Select(requested));
        check(Reply(Of(denied,people[0]),16,0) && people.All(p=>p.Phase=="Town") &&
            Unchanged(people,before) && Pass(people[0])!.Paid==0,
            mode.Name+" "+reason+" rejects before first payment and leaves all persistent rows unchanged");
    }

    private void Paid(Mode mode,GameSession[] people,CharRow[] before,DateTimeOffset day)
    {
        var reopened=Reload();
        for(int i=0;i<people.Length;i++)
        {
            var row=reopened.FindCharacter(before[i].Id)!;
            var counts=CharStore.GetDungeonCounts(row,day);
            check(TicketCount(row,mode.Ticket)==TicketCount(before[i],mode.Ticket)-1 &&
                (mode.Sirocco?counts.SiroccoRaidDaily==1 && counts.SiroccoRaidWeekly==0 && counts.OzmaDaily==0:
                   counts.OzmaDaily==1 && counts.OzmaWeekly==0 && counts.SiroccoRaidDaily==0) &&
                CharStore.GetFatigue(row)==CharStore.GetFatigue(before[i]),
                mode.Name+" member "+(i+1)+" durable original ticket/day debit exactly once, no clear or fatigue charge");
        }
    }

    private void Positive(Mode mode)
    {
        var people=Party(mode);var leader=people[0];
        try
        {
            var before=Snapshot(people);var day=DateTimeOffset.UtcNow;
            Recruit(mode,people);
            var start=Start(mode,people);
            if(leader.Anton!.PrivateLobby)
            {
                var partyId=leader.PartyId;
                var autoParty=Convert.FromHexString("0000090000005061727479203A203104FFFFFFFF0500000000000007");
                for(int i=0;i<2;i++)
                {
                    var reply=Of(Send(people,leader,12,autoParty),leader);
                    check(Reply(reply,12,1) && Has(reply,9) && partyId!=0 && leader.PartyId==partyId &&
                        hub.Members(partyId).Count==1 && Pass(leader)!.Paid==0 && Unchanged(people,before),
                        mode.Name+" C12 reuses solo party without charging");
                }
                autoParty[15]=3;
                check(Reply(Of(Send(people,leader,12,autoParty),leader),12,0) && leader.PartyId==partyId,
                    mode.Name+" rejects different auto-party settings");
            }
            var replayStart=Send(people,leader,658,[]);
            check(Reply(Of(replayStart,leader),658,0) && Pass(leader)!.Paid==0 && Unchanged(people,before),
                mode.Name+" replay C658 cannot restart or consume an unpaid run");
            var choices=Send(people,leader,15,[]);
            var list=Of(choices,leader).Single(f=>f.Class==0 && f.Op==5).Body;
            var open=Enumerable.Range(0,BitConverter.ToUInt16(list,0)).Select(i=>BitConverter.ToUInt32(list,2+5*i)).ToArray();
            check(Reply(Of(choices,leader),15,1) && Has(Of(choices,leader),27) &&
                open.Contains(mode.First) && !open.Contains(mode.WrongMode) && !open.Contains(mode.Later) &&
                Unchanged(people,before),mode.Name+" actual C15 lists a legal origin only, without debit");
            RejectEntry(mode,people,mode.WrongMode,"wrong-mode map");
            RejectEntry(mode,people,mode.Later,"premature later-stage map");
            RejectEntry(mode,people,mode.Sirocco?100000592u:100000231u,"unrelated raid");

            var entered=Send(people,leader,16,Select(mode.First));
            check(people.All(p=>Reply(Of(entered,p),16,1) && Has(Of(entered,p),28) && Has(Of(entered,p),29) &&
                p.Phase=="DungeonSelect" && p.DungeonId==mode.First && p.MapId==leader.MapId && p.MapId!=0),
                mode.Name+" legal C16 sends true map initialization for the whole paid roster");
            check(Pass(leader)!.Paid==mode.Ticket &&
                (mode.OtherSamePrice==0 || !Pass(leader)!.Allows(mode.OtherSamePrice)),
                mode.Name+" actual debit fixes the chosen price and same-price branch");
            check(CharStore.DungeonCountsDay(DateTimeOffset.UtcNow)==CharStore.DungeonCountsDay(day),
                mode.Name+" fixture did not cross the native day boundary");
            Paid(mode,people,before,day);
            var paidSnapshot=Snapshot(people);
            var repeated=Send(people,leader,16,Select(mode.First));
            check(people.All(p=>NoSuccess(Of(repeated,p),16)&&p.Phase=="DungeonSelect"&&p.DungeonId==mode.First) &&
                Unchanged(people,paidSnapshot),mode.Name+" replay C16 while loading cannot reenter or consume again");

            var loads=new List<object>();
            foreach(var player in people)
            {
                var loaded=Send(people,player,37,[]);
                check(Reply(Of(loaded,player),37,1) && Has(Of(loaded,player),30) && player.Phase=="Dungeon",
                    mode.Name+" member "+player.Selected!.Id+" receives actual load acknowledgement and N30");
                loads.Add(new{member=player.Selected!.Id,packets=Order(Of(loaded,player)),
                    timer=Has(Of(loaded,player),583)});
            }
            var afterLoad=Snapshot(people);
            var again=Send(people,leader,16,Select(mode.First));
            check(people.All(p=>NoSuccess(Of(again,p),16)&&p.Phase=="Dungeon") && Unchanged(people,afterLoad),
                mode.Name+" replay C16 after loading cannot restart or charge the run");
            var stillSame=Snapshot(people);
            var bad=Send(people,leader,660,BitConverter.GetBytes(leader.Anton!.Id^1u));
            check(Reply(Of(bad,leader),660,0) && !Has(Of(bad,leader),583) && Unchanged(people,stillSame),
                mode.Name+" wrong raid identity cannot rejoin or publish its timer");
            var resumes=new List<object>();
            foreach(var player in people)
            {
                var rejoined=Send(people,player,660,BitConverter.GetBytes(player.Anton!.Id));
                var frames=Of(rejoined,player);var timer=Clock(frames);
                check(Reply(frames,660,1) && Index(frames,578)>=0 && Index(frames,574)>Index(frames,578) &&
                    Index(frames,583)>Index(frames,574) && ValidClock(timer,player,mode) &&
                    Deadline(timer)==Deadline(Clock(Of(start,player))),
                    mode.Name+" actual C660 preserves run deadline and publishes state before N583");
                resumes.Add(new{member=player.Selected!.Id,packets=Order(frames),deadline=Deadline(timer),remain=Remaining(timer)});
            }
            check(Unchanged(people,stillSame),mode.Name+" rejoin does not change persistent ticket or character state");
            Paid(mode,people,before,day);
            observations.Add(new{mode=mode.Name,first=mode.First,players=people.Length,
                // Observation only: do not assert a client-expectation for C658/N30.
                start=people.Select(p=>new{member=p.Selected!.Id,packets=Order(Of(start,p)),
                    timerIndex=Index(Of(start,p),583),stateIndex=Index(Of(start,p),574)}).ToArray(),
                entry=people.Select(p=>new{member=p.Selected!.Id,packets=Order(Of(entered,p)),timer=Has(Of(entered,p),583)}).ToArray(),
                loads,resumes});
            Observe(false);
            if(people.Length==1)
            {
                uint id=leader.Anton!.Id;
                var pass=Pass(leader);
                leader.Stream!.Dispose();leader.Stream=null;
                ((Task)typeof(GameServer).GetMethod("ClearPartyOnDisconnectAsync",Flags)!.Invoke(game,[leader])!).GetAwaiter().GetResult();
                var fresh=new GameSession{Account=leader.Account,Selected=leader.Selected,Authed=true,Phase="Town",
                    Stream=new MemoryStream(),GamePort=leader.GamePort,Town=leader.Town,Area=leader.Area,Roster=leader.Roster};
                people[0]=fresh;online[fresh.Selected!.Id]=fresh;
                var invalid=Of(Send(people,fresh,660,BitConverter.GetBytes(id^1u)),fresh);
                check(Reply(invalid,660,0) && fresh.Anton==null,mode.Name+" new connection rejects wrong raid");
                var actual=Of(Send(people,fresh,660,BitConverter.GetBytes(id)),fresh);
                check(Reply(actual,660,1) && Pass(fresh)==pass && Has(actual,572) && fresh.SpecialRunMembers==1 &&
                    Unchanged(people,stillSame) && Deadline(Clock(actual))==Deadline(Clock(Of(start,leader))),
                    mode.Name+" new connection restores paid group and preserves original deadline");
            }
        }
        finally {Cleanup(people);}
    }

    private void RejectedStart(Mode mode,bool hasTicket,int level,string label)
    {
        var player=Role(mode,level,hasTicket);GameSession[] people=[player];
        try
        {
            Recruit(mode,people);
            var before=Snapshot(people);
            var fail=Send(people,player,658,[]);
            check(Reply(Of(fail,player),658,0) && Pass(player)==null && player.SpecialRunKind==0 &&
                player.Anton is {State:AntonState.Recruiting} && !Has(Of(fail,player),583) &&
                Unchanged(people,before) && Reload().FindCharacter(before[0].Id)==before[0],
                label+" rejects C658 without changing a real stored row or emitting a started timer");
        }
        finally {Cleanup(people);}
    }

    private void MissingMemberTicket(Mode mode)
    {
        var people=Party(mode); var leader=people[0];var other=people[1];
        try
        {
            Recruit(mode,people);Start(mode,people);
            // A real stored inventory change after the unpaid start: the
            // second member no longer owns a ticket when first map is selected.
            var removed=store.SpendItem(other.Selected!,mode.Ticket,2)
                ?? throw new InvalidOperationException("Synthetic ticket removal failed.");
            other.Selected=removed;other.Roster=store.ListCharacters(other.Account!);
            var before=Snapshot(people);
            var denied=Send(people,leader,16,Select(mode.First));
            check(people.All(p=>NoSuccess(Of(denied,p),16)&&p.Phase=="Town") &&
                Pass(leader)!.Paid==0 && Unchanged(people,before) &&
                TicketCount(before[0],mode.Ticket)==2 && TicketCount(before[1],mode.Ticket)==0,
                mode.Name+" missing peer ticket after C658 rejects entire first-map payment");
            var read=Reload();
            check(before.All(row=>read.FindCharacter(row.Id)==row),
                mode.Name+" first-map rejection leaves both durable MySQL role snapshots unchanged");
        }
        finally {Cleanup(people);}
    }

    private void DualTicket(Mode normal)
    {
        var player=Role(normal,ticket:false);
        GameSession[] people=[player];
        try
        {
            player.Selected=WithTicket(WithTicket(player.Selected!,490018323,2),10316916,1);
            var before=Snapshot(people);
            Recruit(normal,people);
            var denied=Of(Send(people,player,658,[]),player);
            check(Reply(denied,658,0)&&!Has(denied,583)&&Unchanged(people,before),"test1 normal rejected before start");
            Send(people,player,657,BitConverter.GetBytes((ushort)player.Selected.Id));
            var hard=normal with {Ticket=490018323,Name="dual hard"};
            Recruit(hard,people);Start(hard,people);
            var marker=Of(Send(people,player,1634,new byte[16]),player);
            check(Has(marker,1786),"C1634 marker broadcast");
            var entry=Of(Send(people,player,16,Select(100000343)),player);
            check(Reply(entry,16,1)&&TicketCount(player.Selected!,490018323)==1&&TicketCount(player.Selected!,10316916)==1,
                "test1 only the selected hard ticket spent");
        }
        finally{Cleanup(people);}
    }

    private void Classic(Mode basis,bool prey,bool guide)
    {
        var player=Role(basis,ticket:false);GameSession[] people=[player];
        try
        {
            long main=prey?10308560:10306760,alt=prey?10309342:10309054;
            player.Selected=WithTicket(WithTicket(player.Selected!,main,2),alt,2);
            player.GamePort=table.Endpoints.Single(e=>e.Def.Group==(prey?114u:115u)).Port;
            string title=(prey?"Prey":"Fiend")+(guide?" guide":" normal");
            var created=Of(Send(people,player,656,[(byte)(prey?3:2),1,0,0,0,49,(byte)(guide?1:0),0,0,7]),player);
            check(Reply(created,656,1),title+" C656");
            var start=Of(Send(people,player,658,[]),player);
            check(Reply(start,658,1) && Has(start,(ushort)(prey?572:1515)),title+" board");
            var list=Of(Send(people,player,15,[]),player).Single(f=>f.Class==0 && f.Op==5).Body;
            var open=Enumerable.Range(0,BitConverter.ToUInt16(list,0)).Select(i=>BitConverter.ToUInt32(list,2+5*i)).ToArray();
            check(open.Length>0&&open.All(x=>prey?(PreyRun.PathFor(x)==(guide?PreyRun.Route.Guide:PreyRun.Route.Raid)):
                (guide?CosmoFiendWarRun.IsGuideMap(x):CosmoFiendWarRun.IsRaidMap(x))),title+" only selected maps");
            var entry=Of(Send(people,player,16,Select(open[0])),player);
            check(Reply(entry,16,1)&&TicketCount(player.Selected!,main)==(guide?2:1)&&TicketCount(player.Selected!,alt)==(guide?1:2),title+" debit");
            var load=Of(Send(people,player,37,[]),player);
            check(Reply(load,37,1)&&Has(load,30),title+" actual first room load");
        }
        finally{Cleanup(people);}
    }

    private void Trading(Mode basis)
    {
        var people=Party(basis);
        try
        {
            var entries=people.Select((_,i)=>DateTimeOffset.UtcNow.AddSeconds(-i)).ToArray();
            for(int i=0;i<people.Length;i++)
            {
                var row=store.GrantDungeonLoot(people[i].Selected!,"fixture-raid-currency",
                    [(CharStore.SongId,200L)],gold:200000)!;
                var paid=JsonNode.Parse(row.StateJson)!.AsObject();
                paid["dungeon_reward_receipts"]![CharStore.RaidCardKey(entries[i])]=true;
                people[i].Selected=Save(row,paid.ToJsonString());
            }
            var first=people[0];
            var root=JsonNode.Parse(first.Selected!.StateJson)!.AsObject();
            root["raid_trophy_week"]=CharStore.DungeonCountsWeek(DateTimeOffset.UtcNow);
            root["raid_trophies"]=new JsonObject {["test"]=10316265u};
            first.Selected=Save(first.Selected,root.ToJsonString());
            ((Task)typeof(GameServer).GetMethod("SendTrophiesAsync",Flags)!.Invoke(game,[first,true])!).GetAwaiter().GetResult();
            check(Has(Read(first),1787),"weekly trophy view");
            byte[] request=[0,0,..BitConverter.GetBytes(10316265u)];
            var bought=Of(Send(people,first,1737,request),first);
            check(Reply(bought,1737,1)&&Has(bought,1787)&&TicketCount(first.Selected,10312874)==60 &&
                store.AdventureMaterials(first.Account!).Undying==100,"trophy purchase debits songs and grants material");
            check(Reply(Of(Send(people,first,1737,request),first),1737,0)&&store.AdventureMaterials(first.Account!).Undying==100,
                "consumed trophy denied");
            var rows=Snapshot(people);
            long[] ticks=entries.Select(t=>t.UtcTicks).ToArray();
            var lot=AssaultAuction.Roll(0,CharStore.PreyWeek(DateTimeOffset.UtcNow)).First();
            lot=lot with {Cost=100000};
            var saved=store.SettleRaidLot(rows,ticks,0,1,lot,100000)!;
            check(saved!=null && CharStore.GetGold(saved[0])==CharStore.GetGold(rows[0])+45000 &&
                CharStore.GetGold(saved[1])==CharStore.GetGold(rows[1])-55000 &&
                TicketCount(saved[1],lot.Item)==TicketCount(rows[1],lot.Item)+1,"auction split and winner delivery");
            check(store.SettleRaidLot(saved!,ticks,0,1,lot,100000)==null &&
                saved!.All(p=>Reload().FindCharacter(p.Id)==p),"auction receipt durable, duplicate denied");
        }
        finally{Cleanup(people);}
    }

    private void Observe(bool complete)
    {
        File.WriteAllText(Path.Combine(root,"raid-wire-observations.json"),
            JsonSerializer.Serialize(new{complete,runs=observations},
                new JsonSerializerOptions{WriteIndented=true}));
    }
    internal void Run()
    {
        Mode[] modes=[
            new("Ozma normal party",false,490021188,100000592,400001551,100000612,Members:2),
            new("Ozma guide",false,490021190,400001551,100000592,400001555,400001556),
            new("Ozma squad",false,490021190,400001556,100000592,400001560,400001551,Squad:true),
            new("Sirocco normal party",true,10316036,100000231,100000343,100000269,Members:2),
            new("Sirocco hard",true,490018323,100000343,100000231,100000367),
            new("Sirocco guide",true,10316916,100000387,100000231,100000411,100000447),
            new("Sirocco squad",true,10316916,100000447,100000231,100000471,100000387,Squad:true)
        ];
        foreach(var mode in modes.Where(m=>m.Ticket is 10316916 or 490021190))
        {
            var leader=Role(mode,ticket:false);
            GameSession[] players=[leader];
            try
            {
                Recruit(mode,players);
                var left=Of(Send(players,leader,657,BitConverter.GetBytes((ushort)leader.Selected!.Id)),leader);
                check(Order(left).SequenceEqual(new[]{"1/657","0/578","0/574","0/23","0/24","0/1434"}) &&
                    leader.Anton==null && leader.Area==1 && leader.X==500 && leader.Y==230 && leader.Dir==5,
                    mode.Name+" leave restores the exact entry point");
            }
            finally {Cleanup(players);}
        }
        foreach(var mode in new[]{modes[1],modes[5]})
        {
            var leader=Role(mode);
            GameSession[] players=[leader];
            try
            {
                byte raid=mode.Sirocco?(byte)6:(byte)7;
                var invalid=Of(Send(players,leader,656,[raid,1,0,0,0,49,1,0,2,7]),leader);
                check(Reply(invalid,656,0) && leader.Anton==null && leader.Area==1,
                    mode.Name+" unknown submode leaves no raid or lobby");
                // Matching100 RaidPacketTests.GuideCreation, logical C656 bodies without transport padding.
                var sample=Convert.FromHexString(mode.Sirocco?"0605000000736972303101000007":"0707000000736F6C6F30316F01000007");
                var actual=Of(Send(players,leader,656,sample),leader);
                var created=actual.Single(f=>f.Op==656).Body;
                var roster=actual.Single(f=>f.Op==578).Body;
                check(created is [1,_,_,2,_] && created[4]==(mode.Sirocco?113:109) &&
                    created.AsSpan(1).SequenceEqual(roster.AsSpan(0,4)) &&
                    created.AsSpan(1).SequenceEqual(roster.AsSpan(8,4)) &&
                    leader.Anton?.Title==(mode.Sirocco?"sir01":"solo01o"),
                    mode.Name+" capture replay keeps private roster, group and acknowledgement consistent");
                Send(players,leader,657,BitConverter.GetBytes((ushort)leader.Selected!.Id));
                leader.GamePort=table.Endpoints.Single(e=>e.Def.Type==(mode.Sirocco?67:76)).Port;
                var direct=Of(Send(players,leader,656,[raid,1,0,0,0,49,1,0,0,7]),leader);
                check(Reply(direct,656,1) && leader.Area==2,mode.Name+" original channel still accepts guide");
                Start(mode,players);
            }
            finally {Cleanup(players);}
        }
        byte[] chat=[0,0,0,0,0,0,0,9,0,0,0,.."raidstart"u8];
        foreach(var mode in new[]{modes[1],modes[5],modes[3]})
        {
            var people=Party(mode);
            try
            {
                var before=Snapshot(people);
                Recruit(mode,people);
                if(people.Length>1)
                {
                    var other=Of(Send(people,people[1],17,chat),people[1]);
                    check(NoSuccess(other,658) && people.All(p=>Pass(p)==null),mode.Name+" only leader starts by chat");
                }
                var started=Of(Send(people,people[0],17,chat),people[0]);
                check(Reply(started,658,1) && Has(started,583) && Pass(people[0])!.Paid==0 &&
                    Unchanged(people,before),mode.Name+" leader command follows normal unpaid start");
                var owner=people[0];
                owner.LastChatTick=0;
                byte[] enter=[0,0,0,0,0,0,0,9,0,0,0,.."raidenter"u8];
                var joined=Of(Send(people,owner,17,enter),owner);
                if(people.Length>1)
                    check(NoSuccess(joined,16) && Unchanged(people,before) && Pass(owner)!.Paid==0,
                        mode.Name+" cannot spend party entries by chat");
                else
                {
                    if (!mode.Sirocco)
                    {
                        check(NoSuccess(joined,16) && Has(joined,488) && Unchanged(people,before) &&
                            Pass(owner)!.Paid==0,mode.Name+" ambiguous choice only lists maps");
                        owner.LastChatTick=0;
                        byte[] wrong=[0,0,0,0,0,0,0,19,0,0,0,.."raidenter 100000592"u8];
                        check(NoSuccess(Of(Send(people,owner,17,wrong),owner),16) && Unchanged(people,before),
                            mode.Name+" wrong branch rejected by chat");
                        owner.LastChatTick=0;
                        enter=[0,0,0,0,0,0,0,19,0,0,0,.."raidenter 400001551"u8];
                        joined=Of(Send(people,owner,17,enter),owner);
                    }
                    check(Reply(joined,16,1) && Has(joined,29) && owner.DungeonId==mode.First &&
                        Pass(owner)!.Paid==mode.Ticket,mode.Name+" explicit solo entry uses legal first map and ticket");
                    var paid=Snapshot(people);
                    owner.LastChatTick=0;
                    check(NoSuccess(Of(Send(people,owner,17,enter),owner),16) && Unchanged(people,paid),
                        mode.Name+" repeated command never double charges");
                }
            }
            finally {Cleanup(people);}
        }
        var noTicket=Role(modes[5],ticket:false);
        try
        {
            Recruit(modes[5],[noTicket]);
            var denied=Of(Send([noTicket],noTicket,17,chat),noTicket);
            check(Reply(denied,658,0) && Pass(noTicket)==null && !Has(denied,583),"chat start still requires ticket");
        }
        finally {Cleanup([noTicket]);}
        RejectedStart(modes[0],false,100,"Ozma missing ticket");
        RejectedStart(modes[3],true,99,"Sirocco below native minimum level");
        MissingMemberTicket(modes[3]);
        foreach(var mode in modes)Positive(mode);
        DualTicket(modes[3]);
        foreach(bool prey in new[]{true,false})foreach(bool guide in new[]{false,true})Classic(modes[3],prey,guide);
        Trading(modes[3]);
        Observe(true);
    }
}
