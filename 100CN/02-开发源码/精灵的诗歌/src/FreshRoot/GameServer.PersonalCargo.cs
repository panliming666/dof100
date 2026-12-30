using System.IO;using System.Linq;using System.Threading.Tasks;
namespace FreshRoot;
public sealed partial class GameServer {
 // Unlimited owls open the native cargo UI locally without a separate use packet.
 // Keep dungeon access deposit-only and out of shared storage, trades and raids.
 internal static bool OwlDeposit(GameSession s,byte source,byte destination) =>
    source==0 && destination==2 && s.Phase=="Dungeon" && s.DungeonId!=0 &&
    s.SpecialRunKind==0 && s.Selected is {} row && CharStore.GetInventory(row).Any(i=>
       i.ItemId is 51 or 2660234 && i.Count>0 && CharStore.AllowedBagPosition(row,i.ItemId,i.Slot));
 private async Task HandlePersonalCargoMoveAsync(Stream stream,GameSession s,byte source,ushort sourceSlot,byte destination,ushort destinationSlot,uint count,uint item,uint destinationItem){
  if(source==2 && destination==2)
  {
   var saved=CurrentPlayer(s)&&s.Phase=="Town"
       ? _store.SwapCargoSlots(s.Selected,sourceSlot,destinationSlot,item,destinationItem,count) : null;
   if(saved==null){await SendAsync(stream,s,1,19,Packets.MoveItemspaceFail(2,2,2,item),"cargo-swap-rejected19");return;}
   ApplyTicketRow(s,saved);
   await SendAsync(stream,s,1,19,Packets.MoveItemspaceAck(2,sourceSlot,count,2,destinationSlot),"cargo-swap19");
   await SendAsync(stream,s,0,13,Packets.PersonalCargo13(saved),"personal-cargo13");
   await PublishMovedPinsAsync(s,2,sourceSlot,destinationSlot,System.Text.Json.Nodes.JsonNode.Parse(saved.StateJson)?[CharStore.PositionProtection] as System.Text.Json.Nodes.JsonObject);
   return;
  }
  var before=s.Selected;
  var moved=CurrentPlayer(s)&&(s.Phase=="Town"||OwlDeposit(s,source,destination))&&(source==0&&destination==2||source==2&&destination==0)?_store.MovePersonalCargo(s.Selected,source==0,sourceSlot,destinationSlot,count,item):(Row:(CharRow)null,Slot:0);
  if(moved.Row==null){await SendAsync(stream,s,1,19,Packets.MoveItemspaceFail(2,source,destination,item),"personal-cargo-rejected19");
   await RefreshRejectedDepositCountAsync(stream,s,source,sourceSlot,destination,destinationSlot,count,item,personal:true);return;}
  ApplyTicketRow(s,moved.Row);await SendAsync(stream,s,1,19,Packets.MoveItemspaceAck(source,sourceSlot,count,destination,(ushort)moved.Slot),"personal-cargo-moved19");
  await SendItemMain13Async(stream,s);await SendAsync(stream,s,0,13,Packets.PersonalCargo13(s.Selected),"personal-cargo13");
  await RefreshPlainMaterialMoveQuestsAsync(stream,s,item,moved.Row.Id);
  await RefreshFixedCargoMoveQuestsAsync(stream,s,before,item);
 }
 // Fixed pool materials are deliberately not eligible for plain-stack
 // merging. A committed warehouse transfer can still change a
 // collection quest's original requirement mask.
 private async Task RefreshFixedCargoMoveQuestsAsync(Stream stream,GameSession s,CharRow before,uint item){
  if(before!=null&&CharStore.FixedCubeSlot(item)>=0&&CurrentPlayer(s)&&s.Phase=="Town"&&
     s.Selected is {} current&&current.Id==before.Id)
  {
   var active=QuestCatalog.EffectiveAccepted(current,s.AcceptedQuests);
   foreach(uint quest in active)
   {
    var definition=QuestCollectionDrops.Get(quest);
    if(definition==null||!QuestCollectionDrops.Required(definition).ContainsKey(item)||
       !QuestCatalog.CharacterEligible(current,quest)||!QuestCatalog.RequirementsMet(current,quest)||
       !CharStore.TryQuestRemainingWire(before,quest,out uint previous)||
       !CharStore.TryQuestRemainingWire(current,quest,out uint progress)||previous==progress)continue;
    await SendAsync(stream,s,0,561,Packets.ActiveQuestList(active,current),"fixed-cargo-quest561");
    break;
   }
  }
 }
}
