using System.IO;
using System.Threading.Tasks;
namespace FreshRoot;
public sealed partial class GameServer {
 // The 12176 cinematic shares the visible (2,0) cell with its
 // actual underground target. Classify only this original layer request
 // before the ordinary same-cell replay path; the existing movement and
 // actual target-room completion handlers remain the authorities.
 internal static bool WisdomEpisodeLayerRequest(uint dungeon,uint map,int room,byte[] body,
     bool currentOwner,bool ordinaryRun,bool acceptedQuest,bool dungeonPhase,bool alive,bool forwardOpen) =>
  currentOwner && ordinaryRun && acceptedQuest && dungeonPhase && alive &&
  dungeon==100000197u && room==2 && (map is 100000485u or 100000656u) &&
  (map==100000656u || forwardOpen) &&
  (body.Length is 64 or 100) && body[0]==2 && body[1]==0 && body[10]==1;

 private bool WisdomEpisodeLayerMove(GameSession s,byte[] body) =>
  s.Selected is {} row && row.AccountId==s.Account &&
  WisdomEpisodeLayerRequest(s.DungeonId,s.MapId,s.Room,body,
      CurrentPlayer(s),
      s.SpecialRunKind==0 && s.SpecialRunPartyId==0 && s.OrdinaryRun==null && s.ActiveDungeonRoute==null,
      s.AcceptedQuests.Contains(12176u) && CharStore.GetAcceptedQuests(row).Contains(12176u) &&
      !CharStore.GetCompletedQuests(row).Contains(12176u) &&
      QuestCatalog.CharacterEligible(row,12176u) && QuestCatalog.RequirementsMet(row,12176u),
      s.Phase=="Dungeon",!s.PlayerDead,!s.SettlementStarted&&!s.SettlementPublished);

 private async Task<bool> HandleWisdomMoveAsync(Stream stream,GameSession s,byte[] body){
  if(s.DungeonId!=100000197u)return false;
  if(s.Phase!="Dungeon"||s.Selected==null||s.Account!=s.Selected.AccountId||!s.AcceptedQuests.Contains(12176u)||body.Length is not (64 or 100)||body[10]>1)return true;
  byte x=body[0],y=body[1],transition=0;uint target;
  if(body[10]==1){
   if(x!=2||y!=0)return true;
   if(s.MapId==100000485u){target=100000656u;transition=1;}
   else if(s.MapId==100000656u){target=100000485u;transition=2;}
   else return true;
  }else{
   if(y!=0||x>2)return true;target=100000483u+x;
   if(target==s.MapId)return true;
  }
  if (transition == 0 && !CanMoveEpisodeSurface(s,target))
  {
      await SendAsync(stream,s,1,45,Packets.Fail(20),"wisdom-episode-door45");
      return true;
  }
  s.MapId=target;s.Room=x;s.RoomKills.Clear();s.Phase="DungeonSelect";
  s.KilledByMap.TryGetValue(target,out var killed);var packet=Packets.StartMap(target,523124044u,killed);packet[2]=transition;
  await SendAsync(stream,s,1,45,new byte[]{1},"wisdom-move45");
  await SendAsync(stream,s,0,29,packet,"wisdom-layer29");
  _log.Write($"DIAG wisdom-room char={s.Selected.Id} map={target} transition={transition}");return true;
 }
}
