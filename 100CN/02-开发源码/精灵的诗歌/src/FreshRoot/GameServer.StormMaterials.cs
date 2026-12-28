using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading.Tasks;
namespace FreshRoot;
public static class StormMaterials {
 public static bool IsAioliteEnemy(uint map,uint code)=>map==100000092&&code is 5000 or 50001||map==100000097&&code==56134;
 // Preserve the dedicated ore encounters. Routes without one get a
 // single ore from their actual boss, never from a mid-route dummy.
 private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint,bool> OreRoutes=new();
 private static bool HasOreEncounter(uint dungeon)=>OreRoutes.GetOrAdd(dungeon,id=>
     StormLane.Find(id).Rooms.Any(r=>Packets.BaseRoomMonsters(r.Id)
         .Any(m=>m.Item5!=1 && IsAioliteEnemy(r.Id,m.Item2))));
 public static List<(long Item,long Count)> Roll(uint dungeon,uint map,uint code,byte kind,Func<int,int> random){
  var rows=new List<(long,long)>();
  if(StormLane.Find(dungeon) is not {} route)return rows;
  bool boss=kind==3 && route.Boss==map;
  if(IsAioliteEnemy(map,code) || (boss && !HasOreEncounter(dungeon)))rows.Add((10312876,1));
  if(boss && random(10000)<8000)rows.Add((10312874,1));
  return rows;
 }
}
public sealed partial class GameServer {
 private async Task<bool> SendStormMaterialsDeathAsync(Stream stream,GameSession s,ushort actor,bool modEnemy){
  if(s.SpecialRunKind!=0 || !StormLane.Is(s.DungeonId) || s.SettlementStarted ||
     s.ActiveDungeonRoute?.Dungeon!=s.DungeonId || SirocoQuestChain.CurrentRoom(s.ActiveDungeonRoute,s)==null)return false;
  // TryGetRoomMonster's last result is SpecialPassive, not the MAP monster type.
  var placement=Packets.BaseRoomMonsters(s.MapId).FirstOrDefault(m=>m.Item1==actor);
  uint code=placement.Item2;
  if(code==0 || placement.Item5==1)return false;
  byte kind=placement.Item4;
  var rewards=StormMaterials.Roll(s.DungeonId,s.MapId,code,kind,Random.Shared.Next);if(rewards.Count==0)return false;
  ushort scene=(ushort)(1000+s.GroundDrops.Count);var drops=new List<DungeonGroundDrop>();foreach(var item in rewards){uint key=(uint)(50000+scene);var drop=new DungeonGroundDrop(key,scene++,item.Item,item.Count,s.MapId);s.GroundDrops[key]=drop;drops.Add(drop);}
  await SendAsync(stream,s,0,38,EnemyGround(s,modEnemy,actor,0,drops),"storm-material-ground38");_log.Write($"DIAG storm-material-ground char={s.Selected.Id} map={s.MapId} actor={actor} monster={code} rewards=[{string.Join(",",rewards)}]");return true;
 }
}
