#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FreshRoot;

// Only a display fingerprint of an already observed ordinary avatar slot.
// Current avatar rows do not have a stable physical instance identifier.
// This reference must never authorize a move, equip, or material operation.
internal sealed record AvatarShowcaseRef(bool Worn, int Slot, long Item, int Period, long Started, int Ability, int Part);
internal sealed record AvatarShowcasePage(int Id, string Name, AvatarShowcaseRef[] Items);
internal sealed record AvatarShowcaseData(int Version, int Active, AvatarShowcasePage[] Pages);
internal sealed record AvatarShowcaseViewPage(int Id, string Name, bool Active, AvatarShowcaseRef[] Items, int Stale);

// A detached display and metadata-planning model. The initial two pages are
// an internal showcase policy, not a declaration of the client's wire format.
// No production handler, activation, asset move, or database commit is added.
internal static class AvatarShowcaseModel
{
    internal const string Key = "avatar_showcase";

    internal static AvatarShowcaseData Default() =>
        new(1, 0, [new(0, "方案 1", []), new(1, "方案 2", [])]);

    private static bool ValidRef(AvatarShowcaseRef? item) => item is not null && item.Slot >= 0 &&
        item.Item > 0 && item.Item < uint.MaxValue && item.Period is >= 1 and <= 3 && item.Started >= 0 &&
        item.Part is >= 0 and <= 7 && (!item.Worn || item.Slot == item.Part);

    private static bool ValidPage(AvatarShowcasePage? page) => page is not null &&
        page.Id is 0 or 1 && page.Name is { Length: >= 1 and <= 32 } && !page.Name.Any(char.IsControl) &&
        page.Items is { Length: <= 8 } && page.Items.All(ValidRef) &&
        page.Items.Select(i => (i.Worn, i.Slot)).Distinct().Count() == page.Items.Length &&
        page.Items.Select(i => i.Part).Distinct().Count() == page.Items.Length;

    private static bool Valid(AvatarShowcaseData? data) => data is { Version: 1, Pages.Length: 2 } &&
        data.Active is 0 or 1 && data.Pages.All(ValidPage) && data.Pages.Select(p => p.Id).Distinct().Count() == 2 &&
        data.Pages.Single(p => p.Id == data.Active).Items.Length == 0;

    private static bool ValidObservation(IReadOnlyList<AvatarShowcaseRef> observed) =>
        observed.All(ValidRef) && observed.Select(i => (i.Worn, i.Slot)).Distinct().Count() == observed.Count;

    internal static AvatarShowcaseData? Read(string state)
    {
        try
        {
            using var document = JsonDocument.Parse(state);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!document.RootElement.TryGetProperty(Key, out var value)) return Default();
            var data = value.Deserialize<AvatarShowcaseData>();
            return Valid(data) ? data : null;
        }
        catch (JsonException) { return null; }
    }

    internal static AvatarShowcaseViewPage[]? Project(AvatarShowcaseData data, IReadOnlyList<AvatarShowcaseRef> observed)
    {
        if (!Valid(data) || !ValidObservation(observed)) return null;
        return data.Pages.Select(page =>
        {
            bool active = page.Id == data.Active;
            var items = active ? observed.Where(i => i.Worn).OrderBy(i => i.Slot).ToArray()
                : page.Items.Where(observed.Contains).ToArray();
            return new AvatarShowcaseViewPage(page.Id, page.Name, active, items, active ? 0 : page.Items.Length - items.Length);
        }).ToArray();
    }

    /// <summary>Plan metadata only. The active clothing page is not switched.</summary>
    internal static string? Plan(string state, AvatarShowcaseData next, IReadOnlyList<AvatarShowcaseRef> observed)
    {
        var old = Read(state);
        if (old is null || !Valid(next) || old.Active != next.Active || !ValidObservation(observed)) return null;
        if (next.Pages.SelectMany(p => p.Items).Any(i => !observed.Contains(i))) return null;
        var nextNode = JsonSerializer.SerializeToNode(next);
        if (JsonNode.DeepEquals(JsonSerializer.SerializeToNode(old), nextNode)) return state;
        if (JsonNode.Parse(state) is not JsonObject root) return null;
        root[Key] = nextNode;
        return root.ToJsonString();
    }
}

public sealed partial class CharStore
{
    // Current same-owner read only. Invalid or lossy legacy rows cannot become
    // showcase evidence, and stale references are filtered rather than moved.
    internal static AvatarShowcaseRef[]? OrdinaryShowcaseReferences(CharRow row, string owner, int character, long now)
    {
        if (row.AccountId != owner || row.Id != character || character <= 0 || now < 0) return null;
        try
        {
            using var document = JsonDocument.Parse(row.StateJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var bag = GetAvatarInventory(row);
            var worn = GetWornAvatars(row);
            var equipment = GetEquipment(row);
            bool RowsMatch(string key, int count, int width) =>
                !root.TryGetProperty(key, out var rows) ? count == 0 :
                rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() == count &&
                rows.EnumerateArray().All(r => r.ValueKind == JsonValueKind.Array && r.GetArrayLength() >= width &&
                    r.EnumerateArray().Take(width).All(v => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out _)));
            if (!RowsMatch("avatar_inventory", bag.Count, 6) || !RowsMatch("worn_avatars", worn.Count, 5) ||
                bag.Select(i => i.Slot).Distinct().Count() != bag.Count || worn.Select(i => i.Slot).Distinct().Count() != worn.Count)
                return null;
            bool Ordinary(long item, int period, long started, int ability) => item > 0 && item < uint.MaxValue &&
                !MayRewardsCN.PandaOutfit(item) && AvatarWornSlot(item) is >= 0 and <= 7 && period is >= 1 and <= 3 &&
                started >= 0 && (period == 3 || started <= long.MaxValue - 30 * 86400L) &&
                AvatarOptionRules.CanWear(row, item, ability) && Packets.AvatarExpiry(period, started, now).AvatarValue != uint.MaxValue;

            var references = new List<AvatarShowcaseRef>();
            foreach (var item in bag)
                if (item.Slot >= 0 && item.Slot <= LastAvatarSlot(row) && item.Count == 1 && Ordinary(item.ItemId, item.Period, item.PurchasedAt, item.Ability))
                    references.Add(new(false, item.Slot, item.ItemId, item.Period, item.PurchasedAt, item.Ability, AvatarWornSlot(item.ItemId)));
            foreach (var item in worn)
                if (item.Slot is >= 0 and <= 7 && AvatarWornSlot(item.ItemId) == item.Slot && Ordinary(item.ItemId, item.Period, item.PurchasedAt, item.Ability) &&
                    equipment.Count(e => e.EquipSlot == item.Slot) == 1 && equipment.Any(e => e.EquipSlot == item.Slot && e.ItemId == item.ItemId))
                    references.Add(new(true, item.Slot, item.ItemId, item.Period, item.PurchasedAt, item.Ability, item.Slot));
            return references.ToArray();
        }
        catch (JsonException) { return null; }
    }
}
