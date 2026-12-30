using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
namespace FreshRoot;
public sealed partial class CharStore {
 private static bool MoveSortedAttributes(CharRow row,JsonObject root,IReadOnlyDictionary<int,int> mapping)
 {
  foreach(int target in mapping.Values)
   if(!mapping.ContainsKey(target)&&!ClearBagPosition(root,row,target,true))return false;
  foreach(string key in new[]{"unsealed","durability","equipment_craft","change_ability"})
  {
   if(root[key]==null)continue;
   if(root[key] is not JsonObject attrs)return false;
   var original=mapping.Keys.ToDictionary(slot=>slot,slot=>attrs[slot.ToString()]);
   foreach(int slot in mapping.Keys)attrs.Remove(slot.ToString());
   foreach(var pair in mapping)
    if(original[pair.Key]!=null)attrs[pair.Value.ToString()]=original[pair.Key];
  }
  return true;
 }

 public CharRow SortInventory(CharRow expected,uint category,uint order)=>SortInventory(expected,category,order,out _);
 internal CharRow SortInventory(CharRow expected,uint category,uint order,out bool merged)
 {
  merged=false;
  int first=category switch{1=>9,2=>65,3=>121,4=>177,9=>289,10=>233,_=>-1};
  if(expected==null||first<0||order!=0)return null;
  int last=category==9?360:Math.Min(first+31+GetExpansionExtraSlots(expected),first+55);
  var inv=GetInventory(expected);
  if(inv.Select(i=>i.Slot).Distinct().Count()!=inv.Count)return null;
  var root=JsonNode.Parse(expected.StateJson)!.AsObject();
  int[] positions=Enumerable.Range(first,last-first+1).Where(slot=>!LockedForCraft(root,slot)).ToArray();
  var movable=positions.ToHashSet();
  // Recover earlier grants that were put in locked expansion space only
  // when real free space exists. Never evict an accessible row.
  int end=category==9?last:first+55;
  var selected=inv.Where(i=>movable.Contains(i.Slot)||
      (i.Slot>last&&i.Slot<=end&&!LockedForCraft(root,i.Slot)))
   .OrderBy(i=>i.Slot).Take(positions.Length)
   .OrderBy(i=>category==1?WornSlotForEquipment(i.ItemId):0)
   .ThenByDescending(i=>category==1?EquipmentMetadata.Level(i.ItemId):0)
   .ThenByDescending(i=>category==1?EquipmentMetadata.Rarity(i.ItemId):0)
   .ThenBy(i=>i.ItemId).ThenBy(i=>i.Slot).ToArray();
  var ordered=selected.ToList();
  Dictionary<int,int> Map(List<(int Slot,long ItemId,long Count)> rows)=>rows.Select((item,index)=>(item.Slot,To:positions[index])).ToDictionary(x=>x.Slot,x=>x.To);
  var originalMap=Map(ordered);
  var compact=category is 3 or 10?CoalescePlainSortRows(expected,root,ordered,false,first,last,out _):ordered;
  bool coalesced=compact!=ordered;
  var mapping=coalesced?Map(compact):originalMap;
  if(coalesced&&!SafeCompactedSortMapping(root,ordered,compact,originalMap,mapping,0))
  {
   coalesced=false;compact=ordered;mapping=originalMap;
  }
  if(!coalesced&&mapping.All(pair=>pair.Key==pair.Value))return expected;
  if(!MoveSortedAttributes(expected,root,mapping))return null;
  var selectedSlots=selected.Select(i=>i.Slot).ToHashSet();
  var next=coalesced?inv.Where(i=>!selectedSlots.Contains(i.Slot))
   .Concat(compact.Select(i=>(Slot:mapping[i.Slot],i.ItemId,i.Count))).ToList():
   inv.Select(i=>mapping.TryGetValue(i.Slot,out int slot)?(Slot:slot,i.ItemId,i.Count):i).ToList();
  string state=MoveAdventureTimes(expected,WithInventory(root.ToJsonString(),next),mapping);
  if(category==1 && SkillSwitchCN.Has(expected))
  {
   var registration=SkillSwitchCN.Read(expected);
   if(registration==null)return null;
   // All references use the old positions, including overlapping moves
   // and two separate copies of the same template. Apply the sort's
   // mapping once rather than replaying a sequence of pairwise swaps.
   var parts=registration.Parts.Select(p=>p.List==0 && mapping.TryGetValue(p.Slot,out int slot)
       ? p with {Slot=checked((ushort)slot)} : p).ToArray();
   state=SkillSwitchCN.Write(state,registration with {Parts=parts});
  }
  var saved=CommitCharacterState(expected,state);
  merged=saved!=null&&coalesced;
  return saved;
 }
 public CharRow SortTalismanInventory(CharRow expected,uint order){
  if(expected==null||order!=0)return null;
  var bag=GetTalismanItems(expected);var result=bag.Where(i=>i.Slot>=320).ToList();
  foreach(var group in new[]{bag.Where(i=>i.Slot<80).OrderBy(i=>i.Item),bag.Where(i=>i.Slot>=80&&i.Slot<320).OrderBy(i=>i.Item)}){
   int at=group.Any()&&group.First().Slot>=80?80:0;foreach(var item in group)result.Add(item with{Slot=at++});
  }
  return CommitTalismanMove(expected,result,GetWornTalismans(expected));
 }
 // An empty source is valid for reverse drags. Validate both ends before moving metadata.
 internal CharRow SwapCargoSlots(CharRow row,int a,int b,uint left,uint right,uint count)
 {
  var plan=PlanCargoSwap(row,GetCargoCapacity(row),a,b,left,right,count);
  return plan==null ? null : CommitCharacterState(row,plan);
 }
 internal CharRow SwapAccountCargoSlots(CharRow row,int a,int b,uint left,uint right,uint count)
 {
  var snapshot=AccountCargoSnapshot(row.AccountId);
  int capacity=snapshot["Capacity"]?.GetValue<int>()??0;
  if(capacity<=0 || snapshot["Items"] is not JsonArray items)return null;
  var projected=AccountCargoVirtual(row,snapshot);
  if(GetPersonalCargo(projected).Count!=items.Count)return null;
  var plan=PlanCargoSwap(projected,capacity,a,b,left,right,count);
  return plan==null ? null : FinishAccountCargoPlan(row,snapshot,(plan,b)).Row;
 }
 internal static string PlanCargoSwap(CharRow row,int capacity,int a,int b,uint left,uint right,uint count)
 {
  if(a==b || a<0 || a>=capacity || b<0 || b>=capacity)return null;
  var items=GetPersonalCargo(row);
  if(items.Any(i=>i.Slot<0||i.Slot>=capacity||i.Count<=0) ||
     items.GroupBy(i=>i.Slot).Any(g=>g.Count()!=1))return null;
  var src=items.FirstOrDefault(i=>i.Slot==a);
  var dst=items.FirstOrDefault(i=>i.Slot==b);
  if(src.ItemId!=(left==uint.MaxValue?0:left) || dst.ItemId!=(right==uint.MaxValue?0:right) ||
     src.ItemId==0&&dst.ItemId==0 || count!=0&&count!=src.Count)return null;
  var root=JsonNode.Parse(row.StateJson).AsObject();
  // A sort pin follows the item during an explicit drag. Safety locks still block both ends.
  if(LockedForCraft(root,131072+a,false)||LockedForCraft(root,131072+b,false))return null;
  if(root[PositionProtection]!=null)
  {
   if(root[PositionProtection] is not JsonObject pins)return null;
   string from=(131072+a).ToString(),to=(131072+b).ToString();
   bool Pinned(string key,long id)=>id!=0 && pins[key] is JsonValue v && v.TryGetValue<long>(out var value) && value==id;
   bool pinA=Pinned(from,src.ItemId),pinB=Pinned(to,dst.ItemId);
   pins.Remove(from);pins.Remove(to);
   if(pinA)pins[to]=src.ItemId;
   if(pinB)pins[from]=dst.ItemId;
  }
  int Swap(int slot)=>slot==a?b:slot==b?a:slot;
  var map=items.ToDictionary(i=>131072+i.Slot,i=>131072+Swap(i.Slot));
  root["personal_cargo_items"]=new JsonArray(items.Select(i=>(JsonNode)new JsonArray(Swap(i.Slot),i.ItemId,i.Count)).ToArray());
  if(!MoveSortedAttributes(row,root,map))return null;
  return MoveAdventureTimes(row,root.ToJsonString(),map);
 }

 public CharRow SortPersonalCargo(CharRow expected,uint order){
  if(expected==null||order!=0)return null;
  var state=PlanCargoSort(expected,GetCargoCapacity(expected));
  return state==null ? null : state==expected.StateJson ? expected : CommitCharacterState(expected,state);
 }
 internal CharRow SortAccountCargo(CharRow expected,uint order){
  if(expected==null||order!=0)return null;
  var snapshot=AccountCargoSnapshot(expected.AccountId);
  int capacity=snapshot["Capacity"]?.GetValue<int>()??0;
  if(capacity<=0 || snapshot["Items"] is not JsonArray items)return null;
  var projected=AccountCargoVirtual(expected,snapshot);
  if(GetPersonalCargo(projected).Count!=items.Count)return null;
  var plan=PlanCargoSort(projected,capacity);
  return plan==null ? null : plan==projected.StateJson ? expected : FinishAccountCargoPlan(expected,snapshot,(plan,0)).Row;
 }
 internal static string PlanCargoSort(CharRow expected,int capacity){
  var items=GetPersonalCargo(expected).OrderBy(i=>i.ItemId).ThenBy(i=>i.Slot).ToArray();
  if(items.Length>capacity||items.Any(i=>i.Slot<0||i.Slot>=capacity)||items.Select(i=>i.Slot).Distinct().Count()!=items.Length)return null;
  var root=JsonNode.Parse(expected.StateJson).AsObject();
  var ordered=items.ToList();
  Dictionary<int,int> Map(List<(int Slot,long ItemId,long Count)> rows)
  {
   var available=new Queue<int>(Enumerable.Range(0,capacity).Where(slot=>!LockedForCraft(root,131072+slot)));
   return rows.ToDictionary(i=>131072+i.Slot,i=>LockedForCraft(root,131072+i.Slot)?131072+i.Slot:131072+available.Dequeue());
  }
  var originalMap=Map(ordered);
  var compact=CoalescePlainSortRows(expected,root,ordered,true,0,capacity-1,out bool merged);
  var mapping=merged?Map(compact):originalMap;
  if(merged&&!SafeCompactedSortMapping(root,ordered,compact,originalMap,mapping,131072))
  {
   merged=false;compact=ordered;mapping=originalMap;
  }
  if(!merged&&mapping.All(pair=>pair.Key==pair.Value))return expected.StateJson;
  root["personal_cargo_items"]=new JsonArray(compact.Select(i=>(JsonNode)new JsonArray(mapping[131072+i.Slot]-131072,i.ItemId,i.Count)).ToArray());
  if(!MoveSortedAttributes(expected,root,mapping))return null;
  return MoveAdventureTimes(expected,root.ToJsonString(),mapping);
 }

}
public sealed partial class GameServer {
 private static uint SortField(byte[] b,ref int at,byte tag){
  if(at>=b.Length||b[at++]!=tag)throw new InvalidDataException();uint v=0;
  for(int shift=0;shift<=28;shift+=7){if(at>=b.Length)throw new InvalidDataException();byte x=b[at++];if(shift==28&&x>15)throw new InvalidDataException();v|=(uint)(x&127)<<shift;if(x<128)return v;}throw new InvalidDataException();
 }
 private static byte[] SortAck(bool ok,uint list){var p=new List<byte>{8};uint v=list;while(v>=128){p.Add((byte)(v|128));v>>=7;}p.Add((byte)v);p.Add(16);p.Add(0);var b=new List<byte>{ok?(byte)1:(byte)0};if(!ok)Wire.PutU16(b,0);Wire.PutU32(b,(uint)p.Count);b.AddRange(p);return b.ToArray();}
 private async Task HandleSortInventoryAsync(Stream stream,GameSession s,byte[] body){
  uint list=0;CharRow row=null;bool mergedMain=false;
  try{
   if(body.Length<10||body.Length>22||BitConverter.ToUInt32(body,0)!=body.Length-4)throw new InvalidDataException();
   int at=4;list=SortField(body,ref at,16);uint category=SortField(body,ref at,24),order=SortField(body,ref at,32);
   if(at!=body.Length)throw new InvalidDataException();
   if(CurrentPlayer(s)&&s.Phase=="Town")row=list==0?_store.SortInventory(s.Selected,category,order,out mergedMain):list==2?_store.SortPersonalCargo(s.Selected,order):list==12?_store.SortAccountCargo(s.Selected,order):list==46?_store.SortTalismanInventory(s.Selected,order):null;
  }catch(InvalidDataException){}
  if(row==null){await SendAsync(stream,s,1,20,SortAck(false,list),"sort20-rejected");return;}
  ApplyTicketRow(s,row);
  if(list==46)await SendAsync(stream,s,0,13,TalismanInventory(row),"sort-talisman13");
  else if(list==2)await SendAsync(stream,s,0,13,Packets.PersonalCargo13(row),"sort-cargo13");
  else if(list==12)await SendAsync(stream,s,0,13,AccountCargo13(s),"sort-account-cargo13");
  else await SendAsync(stream,s,0,13,Packets.ItemMain13Town((uint)Math.Max(0,CharStore.GetGold(row)),CharStore.GetInventory(row),CharStore.GetExpansionExtraSlots(row),CharStore.GetUnsealed(row),CharStore.GetDurability(row)),"sort-main13");
  await SendAsync(stream,s,1,20,SortAck(true,list),"sort20");
  // N13 replaces the client list. C20 then clears its displayed pins even on a no-op sort.
  if(list is 0 or 2 or 12)await ReplayBagProtectionAsync(stream,s,(byte)list);
  if(mergedMain&&CurrentPlayer(s)&&s.Phase=="Town"&&s.Selected is {} current)
  {
   var active=QuestCatalog.EffectiveAccepted(current,s.AcceptedQuests);
   if(active.Count!=0)await SendAsync(stream,s,0,561,Packets.ActiveQuestList(active,current),"sort-material-quest561");
  }
 }
}
