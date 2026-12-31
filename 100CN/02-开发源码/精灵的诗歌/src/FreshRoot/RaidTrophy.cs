#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace FreshRoot;

public sealed partial class CharStore
{
    // PVF [need material] and [etc]. The pot itself is the reward.
    internal static (int Cost,uint Item,int Count) TrophyOffer(uint sku)=>sku switch
    {
        10316259=>(100,10305821,50),
        10316260=>(100,10305821,60),
        10316261=>(100,10305821,70),
        10316262=>(100,3330,500),
        10316263=>(100,3330,600),
        10316264=>(100,3330,700),
        10316253=>(100,10305821,45),
        10316254=>(100,10305821,50),
        10316255=>(100,10305821,55),
        10316256=>(100,3330,450),
        10316257=>(100,3330,500),
        10316258=>(100,3330,550),
        10316048=>(500,10316048,1),
        10316265=>(100,10312874,60),
        10316266=>(100,10312874,70),
        10316267=>(100,10312874,80),
        490018248=>(100,10312874,80),
        490018249=>(100,10312874,90),
        490018250=>(100,10312874,100),
        490018474=>(300,490018252,6),
        490018475=>(300,490018252,7),
        490018476=>(300,490018252,8),
        490021449=>(100,10312874,70),
        490021450=>(100,10312874,85),
        490021451=>(100,10312874,100),
        _=>default
    };

    internal static uint TrophyDraw(long paid,uint dungeon,int roll)
    {
        if(roll<0)return 0;
        return (paid,dungeon) switch
        {
            (10308560,5003) when roll is >=8000 and <9998=>10316259u+(uint)(roll-8000)/333,
            (10306760,291100339 or 291100364) when roll is >=8000 and <9998=>10316253u+(uint)(roll-8000)/333,
            (10316036,>=100000269 and <=100000271) when roll is >=7900 and <10001=>
                roll<8000?10316048u:10316265u+(uint)(roll-8000)/667,
            (490021188,100000612) when roll is >=7900 and <10001=>
                roll<8000?10316048u:490021449u+(uint)(roll-8000)/667,
            (490018323,>=100000367 and <=100000369) when roll is >=6900 and <10001=>roll switch
            {
                <7000=>10316048u,<9001=>490018248u+(uint)(roll-7000)/667,
                <9401=>490018474u,<9801=>490018475u,_=>490018476u
            },
            _=>0
        };
    }

    private static void CreditRaidTrophy(GameSession s,JsonObject root,DateTimeOffset now)
    {
        var pass=s.SpecialRunKind switch
        {
            8=>s.Ozma?.Admission,9=>s.Prey?.Admission,10=>s.Sirocco?.Admission,12=>s.CosmoFiend?.Admission,_=>null
        };
        if(s.Selected is not {} row || pass is not {Paid:>0} || !pass.Members.Contains((row.Id,row.AccountId)))return;
        var id=s.DungeonEnteredAt.UtcTicks;
        byte[] seed=[..BitConverter.GetBytes(id),..BitConverter.GetBytes(s.Selected.Id),..BitConverter.GetBytes(pass.Paid)];
        int total=pass.Paid is 10308560 or 10306760 ? 9998 : 10001;
        var sku=TrophyDraw(pass.Paid,s.DungeonId,(int)(BitConverter.ToUInt64(SHA256.HashData(seed))%(ulong)total));
        if(sku==0)return;
        var week=DungeonCountsWeek(now);
        if(root["raid_trophy_week"]?.GetValue<string>()!=week || root["raid_trophies"] is not JsonObject)
        {
            root["raid_trophy_week"]=week;
            root["raid_trophies"]=new JsonObject();
        }
        root["raid_trophies"]!.AsObject().TryAdd(id.ToString(),sku);
    }

    internal static (string Id,uint Sku)[] TrophyView(CharRow row,DateTimeOffset now)
    {
        if(!row.StateJson.Contains("raid_trophies"))return [];
        var root=JsonNode.Parse(row.StateJson)!;
        if(root["raid_trophy_week"]?.GetValue<string>()!=DungeonCountsWeek(now) ||
           root["raid_trophies"] is not JsonObject rows)return [];
        return rows.Select(p=>(p.Key,p.Value!.GetValue<uint>())).Where(p=>TrophyOffer(p.Item2).Cost>0)
            .OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray();
    }

    internal CharRow? BuyTrophy(CharRow row,int index,string id,uint sku,DateTimeOffset now)
    {
        lock(_gate)
        {
            if(PostgresUp || !_file.Characters.Contains(row))return null;
            var view=TrophyView(row,now);
            if(index<0 || index>=view.Length || view[index]!=(id,sku))return null;
            var (price,item,count)=TrophyOffer(sku);
            var team=AdventureData(row.AccountId);
            if(price<=0 || team.Materials.Undying<price)return null;
            var bag=GetInventory(row);
            if(!PlaceInBag(row,bag,item,count,out var gain) || LockedInBag(row,gain.Slot))return null;
            var root=JsonNode.Parse(row.StateJson)!.AsObject();
            root["raid_trophies"]![id]=0u;
            var next=team with {Materials=team.Materials with {Undying=team.Materials.Undying-price}};
            return CommitTeamAndCharacter(row,next,WithInventory(root.ToJsonString(),bag),row.Level);
        }
    }
}

public sealed partial class GameServer
{
    private async Task SendTrophiesAsync(GameSession s,bool force=false)
    {
        if(s.Selected==null)return;
        var view=CharStore.TrophyView(s.Selected,DateTimeOffset.UtcNow);
        bool publish=force || view.Length>0 || s.TrophyRows.Length>0;
        s.TrophyActor=s.Selected.Id;
        s.TrophyRows=view;
        if(!publish)return;
        var list=new List<byte>();
        Wire.PutU16(list,(ushort)view.Length);
        foreach(var entry in view)Wire.PutU32(list,entry.Sku);
        await SendToSessionAsync(s,0,1787,list.ToArray(),"raid-trophies1787");
    }

    private async Task BuyTrophyAsync(GameSession s,byte[] body)
    {
        var before=s.Selected;
        var index=body.Length==6?BitConverter.ToUInt16(body):-1;
        if(before!=null && s.Stream!=null && CurrentPlayer(s) && s.Phase=="Town" && s.TrophyActor==before.Id && index>=0 && index<s.TrophyRows.Length &&
           s.TrophyRows[index] is var entry && entry.Sku==BitConverter.ToUInt32(body,2) &&
           _store.BuyTrophy(before,index,entry.Id,entry.Sku,DateTimeOffset.UtcNow) is {} saved)
        {
            ApplyTicketRow(s,saved);
            await SendToSessionAsync(s,1,1737,[1],"raid-trophy-purchase");
            await SendQuestInventoryChangesAsync(s.Stream,s,before,saved);
            await SyncRaidSongsAsync(s.Stream,s);
            await SendTrophiesAsync(s,true);
        }
        else await SendToSessionAsync(s,1,1737,[0,3,0],"raid-trophy-denied");
    }
}
