using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

// Detached existing-avatar display and metadata planning. No login, host,
// database, activation, equipment move or grant occurs in this fixture.
int checks = 0;
void Check(bool value, string label)
{
    if (!value) throw new InvalidOperationException("FAIL " + label);
    checks++;
}

const string owner = "synthetic_avatar_showcase";
const long now = 1_800_000_000;
const long bagItem = 39032;
const long wornItem = 42603;
var seed = JsonNode.Parse(CharStore.NewState(0, 100, 0))!.AsObject();
seed["avatar_inventory"] = JsonSerializer.SerializeToNode(new long[][]
{
    [2, bagItem, 3, 123, 1, AvatarOptionRules.Default(bagItem)]
});
seed["worn_avatars"] = JsonSerializer.SerializeToNode(new long[][]
{
    [1, wornItem, 3, 456, AvatarOptionRules.Default(wornItem)]
});
seed["equipment"] = JsonSerializer.SerializeToNode(new long[][] { [1, wornItem] });
var original = seed.ToJsonString();
var row = new CharRow(1, owner, 0, "展示测试", 100, 0, original);

Check(CharStore.AvatarWornSlot(bagItem) == 0 && CharStore.AvatarWornSlot(wornItem) == 1, "original ordinary avatar parts");
var observed = CharStore.OrdinaryShowcaseReferences(row, owner, row.Id, now)!;
Check(observed is { Length: 2 }, "two current ordinary avatar references");
var bag = observed.Single(v => !v.Worn);
var worn = observed.Single(v => v.Worn);
Check(bag.Slot == 2 && bag.Item == bagItem && bag.Part == 0, "bag reference retains source metadata");
Check(worn.Slot == 1 && worn.Item == wornItem && worn.Part == 1, "worn display agrees with current equipment");

var defaults = AvatarShowcaseModel.Read(original)!;
Check(defaults.Active == 0 && defaults.Pages.Length == 2, "default detached display pages");
Check(!JsonNode.Parse(original)!.AsObject().ContainsKey(AvatarShowcaseModel.Key), "read does not write default metadata");
Check(AvatarShowcaseModel.Plan(original, defaults, observed) == original, "unchanged default returns identical state");

var next = new AvatarShowcaseData(1, 0, [new(1, "收藏", [bag]), new(0, "当前", [])]);
var planned = AvatarShowcaseModel.Plan(original, next, observed) ?? throw new InvalidOperationException("FAIL metadata plan");
Check(AvatarShowcaseModel.Read(planned)!.Pages[0].Name == "收藏", "metadata plan preserves page order and name");
Check(AvatarShowcaseModel.Plan(planned, next, observed) == planned, "unchanged metadata produces no state change");
var existing = JsonNode.Parse(planned)!.AsObject();
existing.Remove(AvatarShowcaseModel.Key);
Check(JsonNode.DeepEquals(existing, JsonNode.Parse(original)), "all unrelated role fields unchanged");
var pages = AvatarShowcaseModel.Project(next, observed)!;
Check(pages[0].Items.SequenceEqual(new[] { bag }) && pages[0].Stale == 0, "inactive page projects current matching display reference");
Check(pages[1].Active && pages[1].Items.SequenceEqual(new[] { worn }), "active page reflects actually worn item");

var stale = bag with { Started = 999 };
var stalePages = AvatarShowcaseModel.Project(next, [stale, worn])!;
Check(stalePages[0].Items.Length == 0 && stalePages[0].Stale == 1, "slot reuse does not retain a stale display reference");
Check(AvatarShowcaseModel.Plan(original, next, [stale, worn]) == null, "stale reference cannot enter a new plan");
Check(AvatarShowcaseModel.Plan(original, next with { Active = 1 }, observed) == null, "no activation in metadata planner");
Check(AvatarShowcaseModel.Plan(original, new(1, 1, [new(0, "旧页", [bag]), new(1, "新页", [])]), observed) == null, "valid-shaped activation still rejected");
Check(AvatarShowcaseModel.Plan(original, new(1, 0, [new(0, "当前", []), new(1, "坏\n名称", [bag])]), observed) == null, "reject control character names");
Check(AvatarShowcaseModel.Project(next, [bag, bag, worn]) == null, "reject duplicate current slot reference");
Check(AvatarShowcaseModel.Project(next, [bag with { Item = uint.MaxValue }, worn]) == null, "reject unknown sentinel reference");
Check(AvatarShowcaseModel.Plan(original, new(1, 0, [new(0, "当前", []), new(1, "收藏", [bag, bag with { Slot = 3 }])]), [bag, bag with { Slot = 3 }, worn]) == null, "reject duplicate avatar part in one page");
Check(AvatarShowcaseModel.Read("{\"avatar_showcase\":null}") == null, "reject null saved metadata");
Check(AvatarShowcaseModel.Read("{\"avatar_showcase\":{\"Version\":2}}") == null, "reject unsupported metadata version");
Check(CharStore.OrdinaryShowcaseReferences(row, "wrong_owner", row.Id, now) == null, "wrong owner observation rejected");
Check(CharStore.OrdinaryShowcaseReferences(row, owner, row.Id + 1, now) == null, "wrong character observation rejected");

CharRow With(string key, JsonNode? value)
{
    var state = JsonNode.Parse(original)!.AsObject();
    state[key] = value;
    return row with { StateJson = state.ToJsonString() };
}
var expired = With("avatar_inventory", JsonSerializer.SerializeToNode(new long[][] { [2, bagItem, 1, 1, 1, AvatarOptionRules.Default(bagItem)] }));
Check(CharStore.OrdinaryShowcaseReferences(expired, owner, row.Id, now)!.All(v => v.Worn), "expired bag entry cannot be observed");
var stack = With("avatar_inventory", JsonSerializer.SerializeToNode(new long[][] { [2, bagItem, 3, 123, 2, AvatarOptionRules.Default(bagItem)] }));
Check(CharStore.OrdinaryShowcaseReferences(stack, owner, row.Id, now)!.All(v => v.Worn), "ambiguous stacked avatar is excluded");
var malformed = With("avatar_inventory", JsonNode.Parse("[[2,39032,3,123,1,\"not-number\"]]"));
Check(CharStore.OrdinaryShowcaseReferences(malformed, owner, row.Id, now) == null, "malformed detail cannot become a reference");
var wrongEquipment = With("equipment", new JsonArray());
Check(CharStore.OrdinaryShowcaseReferences(wrongEquipment, owner, row.Id, now)!.All(v => !v.Worn), "missing matching worn equipment is excluded");
Console.WriteLine($"AVATAR_SHOWCASE_MODEL_PASS checks={checks} detached=true");
