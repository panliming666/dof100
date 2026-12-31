using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    private static byte[] ModernStartAck() => [1,..new byte[15]];

    private Task PublishRaidStateAsync(GameSession s,byte state,byte phase) =>
        s.SpecialRunKind==12
            ? SendToSessionAsync(s,0,1511,[state,0,0],"fiend-state1511")
            : SendToSessionAsync(s,0,574,[state,phase,..new byte[14]],"raid-phase574");

    private async Task StartBoardClockAsync(GameSession s,byte phase,uint seconds,bool rest)
    {
        await SendToSessionAsync(s,0,584,AntonPackets.Remaining(rest?1:0,(int)seconds),"raid-clock584");
        if(!rest && s.Anton?.Options!=null) await PublishRaidStateAsync(s,2,phase);
    }

    private async Task<bool> StartSecondStageAsync(GameSession s)
    {
        if(s.Anton is not {State:AntonState.Fighting} raid || raid.CharacterId!=s.Selected.Id ||
           ActiveAdmission(s) is not {Paid:>0} pass || !pass.Members.Contains((s.Selected.Id,s.Account)))return false;
        await _partyGate.WaitAsync();
        try
        {
            if(s.Anton!=raid || ActiveAdmission(s)!=pass || !CurrentPlayer(s))return false;
            var members=RaidSessions(s);
            if(members.Any(p=>p.Phase!="Town" || ActiveAdmission(p)!=pass || p.SettlementStarted))return false;
            var now=DateTimeOffset.UtcNow;
            if(s.Sirocco is {InBreak:true,Phase:1,FirstExit:>0,Failed:false,Finished:false} si)
            {
                si.BreakEndsAt=now;
                si.Tick(now);
            }
            else if(s.Ozma is {InBreak:true,Phase:1,FirstExit:>0,Failed:false,Finished:false} oz)
            {
                oz.BreakEndsAt=now;
                oz.Tick(now);
            }
            else return false;
            raid.Phase=1;
            await SendToSessionAsync(s,1,658,ModernStartAck(),"raid-start-second658");
            foreach(var p in members)
            {
                await SendToSessionAsync(p,0,578,AntonPackets.Modify(raid,s.Selected,2),"raid-second578");
                await SendSpecialRunningAsync(p.Stream,p);
                await PublishRaidBoardAsync(p,true);
            }
            return true;
        }
        finally { _partyGate.Release(); }
    }

    private async Task RaidMarkerAsync(GameSession s,byte[] data)
    {
        if (s.Anton is not {State:AntonState.Fighting} raid || !IsModernRaidChannel(s) ||
            !CurrentPlayer(s) || raid.CharacterId!=s.Selected.Id || ActiveAdmission(s)==null ||
            data.Length is not (12 or 16) || (data.Length==16 && BitConverter.ToUInt32(data,12)!=0) ||
            BitConverter.ToUInt32(data)>1 || BitConverter.ToUInt32(data,4)>=(raid.RaidType==6?8:3) ||
            BitConverter.ToInt32(data,8)<0)return;
        byte[] order=[raid.RaidType,1,0,0,0,..data[..12]];
        foreach(var peer in RaidSessions(s))
            await SendToSessionAsync(peer,0,1786,order,"raid-marker1786");
    }

    // Build only the selected route. Hidden rooms are not clears and never enter reward counts.
    private async Task PublishRaidBoardAsync(GameSession s,bool opening)
    {
        if (s.Anton is not {State:AntonState.Fighting} raid || ActiveAdmission(s) is not {} pass ||
            s.Selected is not {} row || !pass.Members.Contains((row.Id,s.Account))) return;
        var now=DateTimeOffset.UtcNow;
        var mode=pass.Paths;
        bool rest=s.Sirocco?.InBreak==true || s.Ozma?.InBreak==true;
        uint seconds=s.Sirocco?.Remaining(now)??s.Ozma?.Remaining(now)??s.Prey?.Remaining(now)??s.CosmoFiend?.Remaining(now)??0;
        var phase=RaidPhase(s);
        raid.Phase=phase;
        if (rest)
        {
            await StartBoardClockAsync(s,phase,seconds,true);
            return;
        }
        var open=RaidSelection(s,pass,now).ToHashSet();
        if(s.CosmoFiend is {} war)
        {
            if(opening)await PublishRaidStateAsync(s,2,phase);
            var pos=new List<byte>{1};
            Wire.PutU32(pos,1);pos.Add((byte)s.Area);Wire.PutU32(pos,(uint)row.Id);Wire.PutU32(pos,0);
            await SendToSessionAsync(s,0,1513,pos.ToArray(),"fiend-position1513");
            foreach(var (op,data) in war.Board(mode==RaidPath.FiendWarGuide))
                await SendToSessionAsync(s,0,op,data,"fiend-board");
            await SendToSessionAsync(s,0,584,AntonPackets.Remaining(0,(int)seconds),"fiend-clock584");
        }
        else
        {
            var ids=new List<uint>();
            var symbols=new Dictionary<uint,uint>{{107,1},{105,phase},{106,phase}};
            void Initialize(params (uint First,uint Last)[] ranges)
            {
                foreach(var (first,last) in ranges)
                    for(uint id=first;id<=last;id++)symbols.TryAdd(id,0);
            }
            HashSet<uint> cleared;
            void Range(uint first,uint count){for(uint i=0;i<count;i++)ids.Add(first+i);}
            if(s.Sirocco is {} si)
            {
                Initialize((50,82),(102,107),(129,129),(140,140),(160,160),(201,245),(250,251));
                cleared=si.Cleared;
                uint origin=mode switch {
                    RaidPath.SiroccoHard=>phase==0?100000343u:100000359u,
                    RaidPath.SiroccoGuide=>phase==0?100000387u:100000403u,
                    RaidPath.SiroccoSquad=>phase==0?100000447u:100000463u,
                    _=>phase==0?100000231u:100000261u
                };
                Range(origin,phase==0?16u:14u);
                if(origin==100000343) ids.Add(100000374);
                bool single=mode is RaidPath.SiroccoGuide or RaidPath.SiroccoSquad;
                int top=ids.FindLastIndex(open.Contains);
                uint floor=phase==0 ? (uint)Math.Clamp(top/4,0,3) : (uint)Math.Clamp(4+top/4,4,6);
                symbols[201]=floor;
                uint first=single?origin-phase*16u:mode==RaidPath.SiroccoHard?100000343u:100000231u;
                symbols[129]=single && new uint[]{9,11,13,15}.Any(i=>cleared.Contains(first+i)||open.Contains(first+i))?1u:0u;
                if(floor==3)
                {
                    symbols[217]=cleared.Contains(first+12)?1u:0u;
                    symbols[218]=cleared.Contains(first+(mode==RaidPath.SiroccoHard?12u:13u))?1u:0u;
                }
                if(floor==5)
                {
                    symbols[219]=cleared.Contains(origin+4)?1u:0u;
                    symbols[220]=cleared.Contains(origin+5)?1u:0u;
                }
                if(floor==6 && single)symbols[240]=1;
                symbols[226]=phase==1?10000u:0u;
                if(phase==0)
                {
                    if(!single && floor==0)foreach(var (k,v) in si.GateSymbols())if(k>=232)symbols[k]=v;
                    for(uint i=0;i<4;i++)symbols[203+i]=(single && i>0)||cleared.Contains(origin+i)?1u:0u;
                }
                else if(floor==6)
                {
                    bool matched=cleared.Contains(origin+11);
                    for(uint i=0;i<3;i++)symbols[221+i]=(i+(matched?0u:1u))%3;
                    symbols[230]=matched?1u:0u;
                }
            }
            else if(s.Ozma is {} oz)
            {
                Initialize((51,71),(102,107),(121,126),(129,129),(140,140),(201,223),(227,242),(245,264),(300,305));
                cleared=oz.Cleared;
                bool single=mode is RaidPath.OzmaGuide or RaidPath.OzmaSquad;
                if(single)
                {
                    uint start=mode==RaidPath.OzmaGuide?400001551u:400001556u;
                    if(phase==0){
                        Range(100000593,4); Range(100000598,4);Range(100000603,4);Range(start,4);
                    }else ids.AddRange([100000608,100000609,100000611,100000612,start+4]);
                    symbols[129]=cleared.Contains(start+2)?0u:1u;
                }
                else if(phase==0) Range(100000592,16);
                else Range(100000608,5);
                symbols[201]=(uint)oz.ChaosLevel;
                symbols[216]=single?0u:phase;
                symbols[239]=phase;
                if(phase==1)symbols[237]=symbols[302]=symbols[303]=10000;
                symbols[51]=cleared.Contains(100000596)?1u:0u;
                symbols[53]=cleared.Contains(100000603)?1u:0u;
            }
            else if(s.Prey is {} prey)
            {
                cleared=prey.Cleared;
                ids.AddRange(SpecialDungeons.PreyFiendWarLayouts.Value.Select(l=>l.Id).Distinct().Where(id=>
                    PreyRun.IsPreyDungeon(id) && (phase==1)==PreyRun.IsPhase2(id) &&
                    (mode==RaidPath.PreyGuide ? PreyRun.PathFor(id)==PreyRun.Route.Guide :
                     mode==RaidPath.PreyNormal ? PreyRun.PathFor(id)==PreyRun.Route.Normal : PreyRun.PathFor(id)==PreyRun.Route.Raid)).Order());
                symbols[140]=1;
                if(pass.Paid==0){symbols[201]=10000;symbols[210]=10000;}
            }
            else return;
            await SendToSessionAsync(s,0,570,RaidSymbols(symbols.OrderBy(k=>k.Key).Select(k=>(k.Key,k.Value)).ToArray()),"raid-symbols570");
            var board=RaidStates(ids.Select(id=>(id,open.Contains(id)?(byte)0:cleared.Contains(id)?(byte)3:(byte)2)).ToArray());
            board[0]=phase;
            await SendToSessionAsync(s,0,572,board,"raid-board572");
            await StartBoardClockAsync(s,phase,seconds,false);
        }
        if(opening && mode is RaidPath.SiroccoGuide or RaidPath.OzmaGuide)
            await SendToSessionAsync(s,0,1615,GuideBinding(s),"raid-guide1615");
        if(opening)await SendToSessionAsync(s,0,1330,[1,(byte)row.Id,(byte)(row.Id>>8),..new byte[13]],"raid-status1330");
    }

    private static byte[] GuideBinding(GameSession s)
    {
        var binding=new List<byte>();
        Wire.PutU16(binding,1);Wire.PutU32(binding,s.Sirocco!=null?6u:11u);
        Wire.PutU16(binding,1);PutDStr(binding,s.Selected.Name,30);Wire.PutU32(binding,0);
        return binding.ToArray();
    }
}

public sealed partial class CosmoFiendWarRun
{
    internal IEnumerable<(ushort,byte[])> Board(bool guide)
    {
        (byte area,byte unit)[] rooms=guide ? GuideType==0
            ? [(35,2),(36,3),(37,4),(39,7),(42,11),(43,13)]
            : [(35,2),(36,1),(37,9),(39,8),(41,10),(42,12),(43,13)]
            : [(15,5),(17,6),(19,7),(21,8),(23,9),(27,10),(28,11),(29,12)];
        bool Done(int area)=>Cleared.Any(id=>Areas.TryGetValue(id,out var a)&&a.Index==area);
        var units=new List<byte>{0};
        var monsters=new List<byte>{0};
        var symbols=new List<byte>{0};
        void Symbol(int key,int value){symbols[0]++;Wire.PutI32(symbols,key);Wire.PutI32(symbols,value);}
        foreach(var (area,unit) in rooms)
        {
            bool monster=area==35 && GuideType==0;
            bool won=Done(area);
            var data=monster?monsters:units;
            data[0]++;data.Add(area);Wire.PutU32(data,area);data.Add(guide||Done(15)?unit:(byte)0);
            Wire.PutU32(data,won?2u:1u);
            if(!monster)Wire.PutU32(data,2);
            Symbol(area+(guide?98:48),won?0:monster?2:1);
        }
        Symbol(81,(guide?GuideType==1||Done(38):Done(15))?1:0);
        Symbol(82,(guide?GuideType==0||Done(40):Done(17))?1:0);
        Symbol(105,1);
        yield return (1514,monsters.ToArray());
        yield return (1515,units.ToArray());
        yield return (1518,symbols.ToArray());
    }
}
