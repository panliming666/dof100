#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    // Process-local paid runs only. Never retain a socket, character snapshot or pending kill.
    private sealed record RaidSeat(string Account,int Port,DateTimeOffset Until,AntonRaid Raid,
        RaidAdmission Pass,byte Kind,uint Group,int Started,SiroccoRun? Mirrors,OzmaRun? Chaos,
        PreyRun? Sky,CosmoFiendWarRun? War);
    private readonly Dictionary<int,RaidSeat> _resumeSeats=new();

    // Caller holds the party gate. C7, voluntary leave, unpaid recruitment and completed
    // settlements are not disconnects.
    private void ParkRaid(GameSession s)
    {
        var now=DateTimeOffset.UtcNow;
        foreach(var key in _resumeSeats.Where(x=>x.Value.Until<=now).Select(x=>x.Key).ToArray())_resumeSeats.Remove(key);
        if(s.Stream!=null || s.Selected is not {} row || s.Account!=row.AccountId || s.SettlementStarted ||
           s.Anton is not {State:AntonState.Fighting} raid || ActiveAdmission(s) is not {Paid:>0} pass ||
           !pass.Members.Contains((row.Id,row.AccountId)) || s.SpecialRunPartyId==0 ||
           !_online.TryGetValue(row.Id,out var session) || session!=s)return;
        LeaveClassicRaidMap(s);
        _resumeSeats[row.Id]=new(row.AccountId,s.GamePort,now.AddMinutes(5),raid,pass,s.SpecialRunKind,
            s.SpecialRunPartyId,s.SpecialRunStartedMembers,s.Sirocco,s.Ozma,s.Prey,s.CosmoFiend);
    }

    private async Task RestoreRaidAsync(GameSession s,uint? requested=null)
    {
        if(!CurrentPlayer(s)||s.Phase!="Town"||s.Anton!=null||s.SpecialRunKind!=0||s.PartyId!=0||!IsModernRaidChannel(s))return;
        await _partyGate.WaitAsync();
        try
        {
            var now=DateTimeOffset.UtcNow;
            if(!CurrentPlayer(s) || s.Anton!=null || s.PartyId!=0 || s.Selected is not {} row ||
                !_resumeSeats.TryGetValue(row.Id,out var seat) || seat.Account!=s.Account || seat.Port!=s.GamePort ||
                requested.HasValue && requested!=seat.Raid.Id || seat.Until<=now ||
                seat.Raid.State!=AntonState.Fighting || !seat.Pass.Members.Contains((row.Id,row.AccountId)))return;
            uint remaining=seat.Mirrors?.Remaining(now)??seat.Chaos?.Remaining(now)??
                seat.Sky?.Remaining(now)??seat.War?.Remaining(now)??0;
            if(remaining==0 || seat.Mirrors is {Finished:true} or {Failed:true} ||
               seat.Chaos is {Finished:true} or {Failed:true} || seat.Sky is {Finished:true} or {Failed:true} ||
               seat.War is {Finished:true} or {Failed:true})return;
            var members=_parties.Members(seat.Group);
            if(members.Any(m=>!_online.TryGetValue((int)m.Item2,out var peer) ||
                peer.Account!=m.Item1 || !CurrentPlayer(peer) || peer.Phase!="Town" ||
                peer.Anton!=seat.Raid || ActiveAdmission(peer)!=seat.Pass))return;
            var party=_parties.Join(seat.Group,s.Account,(uint)row.Id);
            _resumeSeats.Remove(row.Id);
            foreach(var pair in _resumeSeats.Where(k=>k.Value.Pass==seat.Pass && k.Value.Group==seat.Group).ToArray())
                _resumeSeats[pair.Key]=pair.Value with {Group=party.PartyId};
            s.PartyId=s.SpecialRunPartyId=party.PartyId;
            s.SpecialRunKind=seat.Kind;s.SpecialRunInitialMembers=seat.Started;s.SpecialPartyMode=0;
            s.Sirocco=seat.Mirrors;s.Ozma=seat.Chaos;s.Prey=seat.Sky;s.CosmoFiend=seat.War!;
            s.Anton=seat.Raid;
            foreach(var member in SpecialMembers(s))member.SpecialRunMembers=party.Members.Count;
            foreach(var member in SpecialMembers(s))
                await SendToSessionAsync(member,0,9,NativePartyInfo(member,true),"raid-resume-party9");
            _log.Write($"DIAG raid-resume actor={row.Id} raid={seat.Raid.Id} paid={seat.Pass.Paid}");
            if(requested==null)
            {
                await AntonProjectAsync(s.Stream,s,create:true);
                await SendSpecialRunningAsync(s.Stream,s);
                await PublishRaidBoardAsync(s,true);
            }
        }
        finally{_partyGate.Release();}
    }
}
