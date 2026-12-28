using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    // Layer transitions belong to the current paid tile. Do not re-enter
    // the surface through SpecialRoomAt, respawn actors or charge fatigue.
    private sealed record BladeLayer(uint Dungeon,uint Quest,uint Surface,uint Layer,byte X,byte Y);
    private static readonly BladeLayer[] BladeLayers = [
        new(100002463,12456,100003181,100003177,0,0),
        new(100002463,12456,100003182,100003179,2,0),
        new(100002465,12458,100003192,100003215,2,2),
        // The registered prison dungeon has a layer but no active 12479
        // quest in this build. Do not create a quest or grant its rewards.
        new(100002469,0,100003214,100003216,3,0)
    ];

    private static bool BladeTerminal(GameSession s,uint actor) =>
        (s.DungeonId,s.MapId,actor) is (100002465,100003215,402) or (100002469,100003216,405);

    private static bool BladeStorySurface(GameSession s) =>
        s.DungeonId==100002465 && s.MapId==100003192 &&
        s.AcceptedQuests.Contains(12458u) && BladeSongRestrictions.IsBladeSongChar(s.Selected);

    private async Task<bool> HandleBladeLayerAsync(Stream stream,GameSession s,byte[] body)
    {
        if(s.DungeonId is not (100002463 or 100002465 or 100002469) ||
           s.SpecialRunKind!=0 || s.ActiveDungeonRoute!=null)return false;
        var link=Array.Find(BladeLayers,l=>l.Dungeon==s.DungeonId && (l.Surface==s.MapId || l.Layer==s.MapId));
        bool same=link!=null && body.Length>=2 && body[0]==link.X && body[1]==link.Y;
        bool request=body.Length>10 && body[10]!=0;
        if(!same && !request)return false;
        if(!same || body.Length is not (64 or 100) || body[10]>1 ||
           s.PlayerDead || s.SettlementStarted || s.SettlementPublished ||
           !BladeSongRestrictions.IsBladeSongChar(s.Selected) ||
           (link.Quest!=0 && !s.AcceptedQuests.Contains(link.Quest)))
        {
            await SendAsync(stream,s,1,45,Packets.Fail(20),"blade-layer-denied45");
            return true;
        }
        bool enter=s.MapId==link.Surface;
        if(enter && !request)
        {
            await SendAsync(stream,s,1,45,Packets.Ack(),"blade-surface-replay45");
            return true;
        }
        // 100003214_0.act: fewer than six soldiers remain before the
        // mid-battle cinematic. The client owns the subsequent HP trigger.
        if(enter && link.Surface==100003214 &&
           (!s.KilledByMap.TryGetValue(link.Surface,out var dead) ||
            Packets.BaseRoomMonsters(link.Surface).Count(m=>(m.Item2 is 109012901 or 109012902) && !dead.Contains(m.Item1))>=6))
        {
            await SendAsync(stream,s,1,45,Packets.Fail(20),"blade-prison-pending45");
            return true;
        }
        uint target=enter?link.Layer:link.Surface;
        s.KilledByMap.TryGetValue(target,out var killed);
        var packet=BladeSongDungeons.ApplyMonsterLevel(Packets.StartMap(target,523124044u,killed),s.DungeonId);
        packet[2]=(byte)(enter?1:2);
        s.MapId=target;
        s.RoomKills.Clear();
        s.Phase="DungeonSelect";
        await SendAsync(stream,s,1,45,Packets.Ack(),"blade-layer45");
        await SendAsync(stream,s,0,29,RoomVisitPacket(s,packet),"blade-layer29");
        return true;
    }
}
