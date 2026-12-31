#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    // The entire sale (including redistribution) is one compare-and-save.
    internal CharRow[]? SettleRaidLot(CharRow[] rows,long[] entries,int index,int winner,
        AssaultAuction.Lot lot,int gold)
    {
        if(rows.Length is <1 or >12 || entries.Length!=rows.Length || winner<0 || winner>=rows.Length ||
           index is <0 or >=5 || gold<lot.Cost || gold<=0 || lot.Item==0 ||
           rows.Select(r=>r.Id).Distinct().Count()!=rows.Length || GetGold(rows[winner])<gold)return null;
        int share=(gold-gold/10)/rows.Length;
        var plans=new string[rows.Length];
        for(int i=0;i<rows.Length;i++)
        {
            var row=rows[i];
            if(!RaidCardSaved(row,new DateTimeOffset(entries[i],TimeSpan.Zero),true))return null;
            long balance=(long)GetGold(row)+share-(i==winner?gold:0);
            if(balance is <0 or >int.MaxValue)return null;
            var root=JsonNode.Parse(row.StateJson)!.AsObject();
            var ledger=root["dungeon_reward_receipts"]!.AsObject();
            string key=$"raid-bid:{entries[i]}:{index}";
            if(!ledger.TryAdd(key,true))return null;
            string state=WithGold(root.ToJsonString(),(int)balance);
            if(i==winner)
            {
                var bag=GetInventory(row);
                if(!PlaceInBag(row,bag,lot.Item,1,out var gain)||LockedInBag(row,gain.Slot))return null;
                state=WithInventory(state,bag);
            }
            plans[i]=state;
        }
        return CommitSpecialParty(rows,plans);
    }
}

public sealed partial class GameServer
{
    private sealed record BidSeat(GameSession Session,int Actor,int Port,long Entry);
    private sealed class RaidSale(BidSeat[] seats,AssaultAuction.Lot[] lots)
    {
        internal readonly BidSeat[] Seats=seats;
        internal readonly AssaultAuction.Lot[] Lots=lots;
        internal int Index=-1,Leader=-1,Price;
        internal DateTimeOffset Until;
    }
    private readonly ConditionalWeakTable<GameSession,RaidSale> _sales=new();

    private static RaidSale? CollectLots(GameSession[] party)
    {
        var s=party[0];
        var pass=ActiveAdmission(s);
        if(pass==null || pass.Members.Length!=party.Length || party.Any(p=>
            ActiveAdmission(p)!=pass || p.Selected==null || !pass.Members.Contains((p.Selected.Id,p.Account)) ||
            !p.SettlementStarted || p.DungeonEnteredAt==default || !CharStore.RaidCardSaved(p.Selected,p.DungeonEnteredAt,true)))
            return null;
        int pool=s.SpecialRunKind switch
        {
            10 when s.Sirocco is {Finished:true,Admission.Paid:490018323} si && si.CompletedAt(s.DungeonId)=>0,
            8 when s.Ozma is {Finished:true,Admission.Paid:490021188,ChaosLevel: >=1 and <=3} oz &&
                oz.CompletedAt(s.DungeonId)=>oz.ChaosLevel,
            _=>-1
        };
        if(pool<0)return null;
        return new(party.Select(p=>new BidSeat(p,p.Selected.Id,p.GamePort,p.DungeonEnteredAt.UtcTicks)).ToArray(),
            AssaultAuction.Roll(pool,CharStore.PreyWeek(DateTimeOffset.UtcNow)));
    }

    private bool Present(BidSeat seat,RaidSale sale)
    {
        var p=seat.Session;
        return CurrentPlayer(p) && p.Selected.Id==seat.Actor && p.GamePort==seat.Port && p.Phase=="Town" &&
            p.Stream!=null && p.SpecialRunKind==0 && _sales.TryGetValue(p,out var other) && other==sale;
    }

    private async Task AuctionNotice(RaidSale sale,ushort op,byte[] body)
    {
        foreach(var seat in sale.Seats)
            if(Present(seat,sale))await SendToSessionAsync(seat.Session,op==1901?(byte)1:(byte)0,op,body,"raid-auction");
    }

    private async Task OpenAuctionAsync(RaidSale sale)
    {
        var roster=new List<byte>();
        Wire.PutU32(roster,(uint)sale.Seats.Length);
        foreach(var seat in sale.Seats)
        {
            _sales.Remove(seat.Session);
            _sales.Add(seat.Session,sale);
            Wire.PutU16(roster,(ushort)seat.Actor); roster.Add(1);
        }
        var goods=new List<byte>();
        Wire.PutU32(goods,(uint)sale.Lots.Length);
        foreach(var lot in sale.Lots){ Wire.PutU32(goods,lot.Item); Wire.PutU32(goods,1); goods.Add(0); }
        await AuctionNotice(sale,2069,roster.ToArray());
        await AuctionNotice(sale,2068,goods.ToArray());
        await AuctionNotice(sale,574,[8,1]);
        _=AdvanceAuctionAsync(sale);
    }

    private async Task AdvanceAuctionAsync(RaidSale sale)
    {
        try
        {
            for(int i=0;i<sale.Lots.Length;i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(15));
                if(!sale.Seats.All(seat=>Present(seat,sale)))break;
                var lot=sale.Lots[i];
                var start=new List<byte>();
                Wire.PutU32(start,lot.Item);Wire.PutU32(start,0);Wire.PutI32(start,lot.Cost);
                await AuctionNotice(sale,574,[9,1]);
                lock(sale)
                {
                    sale.Index=i;sale.Leader=-1;sale.Price=0;
                    sale.Until=DateTimeOffset.UtcNow.AddSeconds(15);
                }
                await AuctionNotice(sale,2067,start.ToArray());
                while(true)
                {
                    TimeSpan remaining;
                    lock(sale)
                    {
                        remaining=sale.Until-DateTimeOffset.UtcNow;
                        if(remaining<=TimeSpan.Zero){sale.Until=default;break;}
                    }
                    await Task.Delay(remaining);
                }
                await _partyGate.WaitAsync();
                try
                {
                    if(!sale.Seats.All(seat=>Present(seat,sale)))break;
                    var rows=sale.Seats.Select(x=>x.Session.Selected).ToArray();
                    var updates=sale.Leader<0?null:_store.SettleRaidLot(rows,sale.Seats.Select(x=>x.Entry).ToArray(),
                        i,sale.Leader,lot,sale.Price);
                    if(updates==null)await AuctionNotice(sale,1901,BidResult(null,i,0,2));
                    else
                    {
                        for(int n=0;n<rows.Length;n++)ApplyTicketRow(sale.Seats[n].Session,updates[n]);
                        await AuctionNotice(sale,1901,BidResult(updates[sale.Leader],i,sale.Price,1));
                        for(int n=0;n<rows.Length;n++)
                        {
                            var p=sale.Seats[n].Session;
                            if(n==sale.Leader)await SendQuestInventoryChangesAsync(p.Stream,p,rows[n],updates[n]);
                            await SendToSessionAsync(p,0,14,Packets.GoldWallet14((uint)CharStore.GetGold(updates[n])),"raid-auction-wallet");
                        }
                    }
                    await AuctionNotice(sale,574,[10,1]);
                }
                finally{_partyGate.Release();}
            }
            await AuctionNotice(sale,574,[11,1]);
        }
        catch(Exception ex){_log.Write($"DIAG raid-auction-stop reason={ex.GetType().Name}");}
        finally
        {
            lock(sale)sale.Until=default;
            foreach(var seat in sale.Seats)
                if(_sales.TryGetValue(seat.Session,out var current)&&current==sale)_sales.Remove(seat.Session);
        }
    }

    private static byte[] BidResult(CharRow? row,int index,int gold,byte result)
    {
        var data=new List<byte>{1};
        Wire.PutU16(data,(ushort)(row?.Id??0));
        PutDStr(data,row?.Name??"",31);
        data.Add((byte)index);
        Wire.PutI32(data,gold);Wire.PutI32(data,0);Wire.PutI32(data,gold);
        data.Add(result);
        return data.ToArray();
    }

    private bool LocalBid(GameSession s,byte[] body,out int price)
    {
        price=0;
        int at=7;
        if(body.Length<15 || body[0] is not (2 or 3) || !_sales.TryGetValue(s,out _) ||
            !NativeSocialText.Read(body,ref at,24,out var text) || at!=body.Length ||
            !text.StartsWith("竞拍 ",StringComparison.Ordinal))return false;
        return int.TryParse(text.AsSpan(3),NumberStyles.None,CultureInfo.InvariantCulture,out price);
    }

    internal static long NextRaidBid(int opening,int price)=>price==0?opening:
        Math.Max((long)price+10000,((long)price*105+99)/100);

    private async Task HandleBidAsync(Stream stream,GameSession s,byte[] body,int? local=null)
    {
        int price=local??(body.Length is >=5 and <=20 && body[0]<=1 && body.AsSpan(5).IndexOfAnyExcept((byte)0)<0 ?
            BitConverter.ToInt32(body,1):0);
        if(price>0 && _sales.TryGetValue(s,out var sale))
        {
            byte[]? notice=null;
            lock(sale)
            {
                int actor=Array.FindIndex(sale.Seats,x=>x.Session==s);
                if(actor>=0 && actor!=sale.Leader && Present(sale.Seats[actor],sale) &&
                    DateTimeOffset.UtcNow<sale.Until && price<=CharStore.GetGold(s.Selected))
                {
                    long min=NextRaidBid(sale.Lots[sale.Index].Cost,sale.Price);
                    if(price==min || price>min && (local!=null || body[0]==1))
                    {
                        sale.Price=price;sale.Leader=actor;
                        sale.Until=DateTimeOffset.UtcNow.AddSeconds(18);
                        notice=BidResult(s.Selected,sale.Index,price,0);
                    }
                }
            }
            if(notice!=null){await AuctionNotice(sale,1901,notice);return;}
        }
        await SendAsync(stream,s,1,1901,Packets.Fail(20),"raid-auction-denied");
    }
}
