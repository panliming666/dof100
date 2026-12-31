using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FreshRoot;
using MySqlConnector;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
string output = args.SkipWhile(a => a != "--output").Skip(1).FirstOrDefault()
    ?? Path.Combine("artifacts", "character-order");
Directory.CreateDirectory(output);
if (args.Contains("--restart-probe")) return MySqlCases.Probe(output);
int assertions = 0;
void Check(bool value, string name)
{
    if (!value) throw new InvalidOperationException("FAIL " + name);
    ++assertions; Console.WriteLine("PASS " + name);
}
var result = new Dictionary<string, object?> { ["scope"] = "character_order_town_services_and_operating_features", ["mysql"] = "not_run", ["ui"] = "not_run" };
try
{
    ServiceRepairCases.Rules(Check);
    DecemberAuditCases.Rules(Check);
    December29Cases.Rules(Check);
    December30Cases.Rules(Check,output);
    ChannelCompatibilityCases.Rules(Check);
    List<CharRow> Rows() => Enumerable.Range(0, 5).Select(i => new CharRow(10 + i, "synthetic", i, "role" + i, 19, 0,
        "{\"level\":19,\"job\":0,\"gold\":12345,\"equipment\":[]}")).ToList();
    var original = Rows(); var rows = Rows();
    string Apply(string hex)
    {
        var request = CharacterOrderRequest.Read(Convert.FromHexString(hex));
        var plan = request == null ? null : CharacterOrder.Plan(rows, request);
        if (plan == null) return "rejected";
        rows = plan;
        return string.Join(",", rows.Select(r => r.FavoriteSlot == 0 ? $"{r.Id}" : $"{r.Id}@{r.FavoriteSlot}"));
    }
    Check(Apply("000000030000000102") == "10,11,12,13@2,14", "ordinary character can enter an empty top-row slot");
    Check(Apply("000000040000000105") == "10,11,12,13@2,14@5", "last preferred slot is accepted");
    Check(Apply("0100000000000102000000") == "13,11,12,10@2,14@5", "occupied top-row position swaps its old character into the source position");
    Check(Apply("0101020000000105000000") == "13,11,12,14@2,10@5", "two preferred characters swap their slots");
    Check(Apply("0000010200000001030000") == "13,11,12,14@3,10@5", "preferred character can move to an empty preferred slot");
    Check(Apply("000101030000000000000000") == "14,13,11,12,10@5", "moving out clears the preferred slot and retains ordinary insertion order");
    foreach (string bad in new[] { "000000000000000100", "000000000000000106", "000001010000000000000000" })
        Check(Apply(bad) == "rejected", "invalid preferred source or destination is rejected: " + bad);
    foreach (string bad in new[] { "", "02", "00020001", "0001020100000000", "0001000100000000030000000000000100" })
        Check(CharacterOrderRequest.Read(Convert.FromHexString(bad)) == null, "malformed C295 does not become a placement request: " + bad);
    Check(CharacterOrderRequest.Read(Convert.FromHexString("000100010000000003")) ==
        CharacterOrderRequest.Read(Convert.FromHexString("00010001000000000300000000000000")), "native trimmed and padded requests describe the same operation");
    Check(rows.All(r => r.StateJson == original.Single(o => o.Id == r.Id).StateJson) &&
        rows.Select(r => r.Id).Order().SequenceEqual(original.Select(r => r.Id).Order()), "placement retains every character identity and all character state bytes");
    Check(rows.Select(r => r.Slot).Order().SequenceEqual(original.Select(r => r.Slot).Order()), "placement permutes only the account's original physical slots");
    var serialized = JsonSerializer.Serialize(rows);
    var reloaded = JsonSerializer.Deserialize<List<CharRow>>(serialized)!;
    Check(rows.SequenceEqual(reloaded), "preferred placement round-trips the exact MySQL character snapshot representation");
    Check(!JsonSerializer.Serialize(original[0]).Contains("FavoriteSlot") &&
        JsonSerializer.Deserialize<CharRow>(JsonSerializer.Serialize(original[0]))!.FavoriteSlot == 0,
        "existing snapshots without preferred metadata stay compatible");
    byte[] packet = Packets.Roster(rows);
    int offset = 15;
    foreach (var row in rows)
    {
        Check(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(offset)) == rows.IndexOf(row), "N2 roster index matches the server selection index");
        offset += 2;
        int nameLength = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(offset)); offset += 4 + nameLength + 7;
        int equipment = packet[offset++]; offset += equipment * 25;
        Check(packet[offset + 65] == row.FavoriteSlot, "N2 row tail +65 restores the saved preferred slot");
        offset += 68;
    }
    Check(offset + 10 == packet.Length, "preferred metadata does not change native roster row lengths");
    var eye=rows[0] with {Level=100,StateJson="""{"completed_quests":[12167]}"""};
    var missing=eye with {StateJson="""{"completed_quests":[6229]}"""};
    var exileOnly=eye with {StateJson="""{"completed_quests":[12361]}"""};
    var both=eye with {StateJson="""{"completed_quests":[12167,12361]}"""};
    var eyeRoster=Packets.Roster([eye,missing,exileOnly,both,both with {Level=99}]);
    int start=15;
    foreach(var (oculusFlag,exileFlag) in new[]{(1,0),(0,0),(0,1),(1,1),(0,0)})
    {
        int equipmentAt=start+13+BitConverter.ToInt32(eyeRoster,start+2);
        int tail=equipmentAt+1+eyeRoster[equipmentAt]*25;
        Check(eyeRoster[tail+51]==oculusFlag && eyeRoster[tail+54]==exileFlag && eyeRoster[tail+55]==0 && eyeRoster[tail+65]==eye.FavoriteSlot,
            "Oculus and Exile roster flags respect each character's level and independent prerequisites");
        start=tail+68;
    }
    Check(start+10==eyeRoster.Length,"Oculus roster preserves all following record boundaries");
    int[] channelQuests=[8672,8935,12167,12312,8751,12361,12380,12392,12422,8721];
    byte[] sourceTypes=[45,50,63,67,75,72,74,73,76,69];
    for(int i=0;i<channelQuests.Length;i++)
    {
        int minimum=i<2?95:100;
        var qualified=eye with {Level=minimum,StateJson=JsonSerializer.Serialize(new{completed_quests=new[]{channelQuests[i]}})};
        byte[] flags=new byte[10];flags[i]=1;
        var townOnly=missing with {Level=1};
        var normal=Packets.Roster([townOnly]);
        var returning=Packets.Roster([townOnly],townSource:sourceTypes[i]);
        normal[^(29-i)]=1;
        Check(returning.SequenceEqual(normal) && Packets.Roster([townOnly])[^29..^19].All(v=>v==0),
            $"Town selection after {sourceTypes[i]} changes only the cached UI gate on that connection");
        Check(Packets.Roster([qualified])[^29..^19].SequenceEqual(flags) &&
            Packets.Roster([qualified with {Level=minimum-1}])[^29..^19].All(v=>v==0),
            $"N2 special channel prerequisite {channelQuests[i]} is independent and level gated");
    }
    Check(Packets.Roster([missing],townSource:68).SequenceEqual(Packets.Roster([missing],townSource:67)) &&
        Packets.Roster([missing],townSource:78).SequenceEqual(Packets.Roster([missing],townSource:76)) &&
        new byte[]{8,13,22,54,71,79}.All(type=>Packets.Roster([missing],townSource:type).SequenceEqual(Packets.Roster([missing]))),
        "Squad channels use their raid gate and ungated channels leave all fields intact");
    if (args.Contains("--mysql"))
    {
        result["mysql"] = "running";
        await MySqlCases.Run(output, Check, args);
    }
    result["mysql"] = args.Contains("--mysql") ? "passed" : "not_run";
    result["status"] = "PASS";
}
catch (Exception ex)
{
    result["status"] = "FAIL"; result["error"] = ex.GetType().Name + ": " + ex.Message;
    if (ex.InnerException != null) result["cause"] = ex.GetBaseException().Message;
    if (args.Contains("--mysql")) result["mysql"] = "failed";
    Console.Error.WriteLine(result["error"]);
}
result["assertions"] = assertions;
File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(result));
return (string)result["status"]! == "PASS" ? 0 : 1;
