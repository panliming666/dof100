#nullable enable
using System;
using System.Text.Json.Nodes;

namespace FreshRoot;

public sealed partial class CharStore
{
    // Clone appearance belongs to the worn part, never to the donor's stats or inventory position.
    private const string CloneVisuals="worn_clone_visuals";
    private static bool ClonePart(int job,int part,long item) =>
        AvatarCraftCatalog.Find(job,item) is {} entry && entry.Part==part &&
        entry.Name.Contains("克隆",StringComparison.Ordinal);

    private static bool DonorPart(int job,int part,long item) =>
        item is >0 and <uint.MaxValue && AvatarWornSlot(item)==part && !ClonePart(job,part,item);

    internal static uint CloneVisual(CharRow row,int part,long worn)
    {
        if(part is <0 or >7 || !row.StateJson.Contains(CloneVisuals,StringComparison.Ordinal) ||
           !ClonePart(row.Job,part,worn))return 0;
        if(JsonNode.Parse(row.StateJson)?[CloneVisuals] is JsonObject all &&
           all[part.ToString()] is JsonArray pair && pair.Count==2 &&
           pair[0] is JsonValue source && source.TryGetValue<long>(out var clone) && worn==clone &&
           pair[1] is JsonValue visual && visual.TryGetValue<uint>(out var code) && DonorPart(row.Job,part,code))
            return code;
        return 0;
    }

    internal static string ExchangeCloneVisual(CharRow before,string state,int part,long incoming,long outgoing)
    {
        if(part is <0 or >7)return state;
        uint donor=0;
        if(ClonePart(before.Job,part,incoming))
            donor=DonorPart(before.Job,part,outgoing) ? (uint)outgoing : CloneVisual(before,part,outgoing);
        if(donor==0 && !state.Contains(CloneVisuals,StringComparison.Ordinal))return state;
        var root=JsonNode.Parse(state)!.AsObject();
        if(root[CloneVisuals] is not JsonObject slots)root[CloneVisuals]=slots=new JsonObject();
        if(donor==0)slots.Remove(part.ToString());
        else slots[part.ToString()]=new JsonArray(incoming,donor);
        if(slots.Count==0)root.Remove(CloneVisuals);
        return root.ToJsonString();
    }
}
