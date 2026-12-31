using FreshRoot;
using System.Reflection;

internal static class RaidModes
{
    internal static void Run(DateTimeOffset now,Action<bool,string> check)
    {
        foreach(var (channel,type) in new (byte,byte)[]{(45,2),(50,3),(67,6),(76,7)})
        {
            var normal=RaidOptions.Parse(channel,type,[0,0,0,0]);
            var guide=RaidOptions.Parse(channel,type,[1,0,0,0]);
            check(normal.Ticket!=guide.Ticket && (normal.Path&guide.Path)==0,"different ticket "+channel);
        }
        var visit=new CosmoFiendWarRun.PlanetBattle(291100364,now);
        check(visit.Report(1,5) && visit.Report(1,6),"planet exposed");
        visit.HoldDeath([33,0,0,0]);
        check(visit.TakeDeath()==null && visit.Report(2,20),"positive HP invalidates premature kill");
        check(visit.Report(1,5) && visit.Report(1,6) && visit.TakeDeath()==null,"no stale death");
        visit.HoldDeath([34,0,0,0]);
        check(visit.Report(2,0)&&visit.TakeDeath() is [34,0,0,0] && visit.TakeDeath()==null,"HP zero replays death once");
        foreach(var (ticket,room,offers) in new (long,uint,int)[]{(10308560,5003,6),(10306760,291100364,6),
            (10316036,100000269,4),(490021188,100000612,4),(490018323,100000369,7)})
        {
            var skus=Enumerable.Range(0,10001).Select(v=>CharStore.TrophyDraw(ticket,room,v)).Where(v=>v!=0).Distinct().ToArray();
            check(skus.Length==offers && skus.All(v=>CharStore.TrophyOffer(v) is {Cost:>0,Item:>0,Count:>0}),"trophy pool "+ticket);
        }
        check(CharStore.TrophyDraw(10316916,100000269,8555)==0,"guide never rolls regular pool");
        check(GameServer.NextRaidBid(50000,0)==50000 && GameServer.NextRaidBid(50000,50000)==60000 &&
            GameServer.NextRaidBid(50000,500001)==525002,"minimum auction increments and ceiling");
        var both=RaidRegressionFixture.Row(6,490018323,10316916,490021188,490021190,10308560,10309342,10306760,10309054);
        RaidAdmission? Limit(byte kind,RaidPath route) => RaidAdmission.ForRaid([both],kind,now)?.Restrict(route);
        check(Limit(10,RaidPath.SiroccoNormal)==null,"test1 hard and guide tickets cannot start normal");
        foreach(var (kind,path,ok,bad) in new (byte,RaidPath,uint,uint)[]{
            (10,RaidPath.SiroccoHard,100000343,100000231),(10,RaidPath.SiroccoGuide,100000387,100000447),
            (10,RaidPath.SiroccoSquad,100000447,100000387),(8,RaidPath.OzmaNormal,100000593,400001551),
            (8,RaidPath.OzmaGuide,400001551,400001556),(8,RaidPath.OzmaSquad,400001556,400001551),
            (9,RaidPath.PreyGuide,291100382,4988),(9,RaidPath.PreyRaid,4988,291100382),
            (12,RaidPath.FiendWarGuide,5350,291100340),(12,RaidPath.FiendWarRaid,291100340,5350)})
        {
            var admission=Limit(kind,path);
            check(admission is {Paid:0} && admission.Allows(ok) && !admission.Allows(bad),path+" first room");
        }
        foreach(var (ticket,gate,exit) in new (long,uint,uint)[]{(10316036,100000231,100000238),(490018323,100000343,100000350),(10316916,100000387,100000394)})
        {
            var a=RaidAdmission.Prepare([RaidRegressionFixture.Row(6,ticket)],true,now)!;
            typeof(RaidAdmission).GetProperty("Paid",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(a,ticket);
            var run=new SiroccoRun(6,now){Admission=a};
            if(ticket==10316036) {
                run.BeginSoloVisit(gate+1,now);
                check(run.GateReport(gate+1,SpecialDungeons.Find(gate+1)!.Boss,now,204,1,now,out var reset)&&!reset,"solo second gate first");
                check(run.GateSymbols().Contains((233u,1u)) && !run.Cleared.Any(),"preview rank without clear");
                run.EndSoloVisit();
            }
            if(ticket!=10316916)foreach(uint i in new uint[]{1,0,2,3})check(run.MarkCleared(gate+i,now),"clear gate");
            else check(run.MarkCleared(gate,now),"guide opener");
            check(run.MarkCleared(exit,now)&&!run.CanEnter(gate+4,now)&&run.CanEnter(gate+8,now),"previous support floor closed");
        }
    }
}
