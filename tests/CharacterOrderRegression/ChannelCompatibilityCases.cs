using FreshRoot;
using System.Text;

internal static class ChannelCompatibilityCases
{
    internal static void Rules(Action<bool,string> check)
    {
        var script = File.ReadAllText("tests/fixtures/channel_info.etc");
        foreach (bool neo in new[] { false, true })
        {
            var local = new ChannelTable(script, neo);
            var remote = new ChannelTable(script, neo, remote: true);
            var ports = remote.Endpoints.Select(e => e.Port).Order().ToArray();
            check(!ChannelTable.SupportsBrokerGamePorts(local.Endpoints.Select(e => e.Port).ToArray()) &&
                local.Endpoints.Count == (neo ? 23 : 22), $"unmodified local catalog exceeds broker limit neo={neo}");
            check(ChannelTable.SupportsBrokerGamePorts(ports) &&
                ports.SequenceEqual(new[] { 10019 }.Concat(Enumerable.Range(20000, 19))),
                $"remote catalog fits original launcher with no missing or duplicate ports neo={neo}");
            check(remote.Endpoints.Where(e => e.Def.Type is 13 or 8).Select(e => e.Def.Id)
                .SequenceEqual(new uint[] { 125, 126 }) &&
                local.Endpoints.Where(e => e.Def.Type != 22 && e.Port <= 20018).All(remote.Endpoints.Contains) &&
                local.Endpoints.Where(e => e.Def.Type != 22).All(e => remote.Endpoints.Any(r => r.Def == e.Def)),
                $"remote keeps both duel entries and existing special routes neo={neo}");
            var expected = local.Channels.Where(d => !(d.Group == 99 && (d.Id is 11 or 13 || neo && d.Id == 12)));
            check(remote.Channels.SequenceEqual(expected) &&
                new ChannelTable(remote.ScriptText, neo).Channels.ToHashSet().SetEquals(
                    remote.Channels.Where(d => d.Group != 98 && d.Dungeon != "[stormpass]")),
                $"only spare town rows merged in served script neo={neo}");
            using var reader = new BinaryReader(new MemoryStream(remote.BuildDirectoryPlain("127.0.0.1", _ => 0)));
            var seen = new HashSet<int>();
            int groups = reader.ReadInt32();
            for (int i = 0; i < groups; i++)
            {
                uint group = reader.ReadUInt32();
                int count = reader.ReadInt32();
                for (int j = 0; j < count; j++)
                {
                    var name = Encoding.ASCII.GetString(reader.ReadBytes(20)).TrimEnd('\0');
                    reader.ReadBytes(40);
                    int port = reader.ReadInt32();
                    if (!seen.Add(port) || !remote.TryGetChannelByPort(port, out var g, out var id) ||
                        g != group || name != $"#ch.{id}") throw new InvalidDataException($"route mismatch {port}");
                }
            }
            check(reader.BaseStream.Position == reader.BaseStream.Length && seen.SetEquals(ports),
                $"published directory resolves every route to its unique channel neo={neo}");
        }
        int[] original = [10019, ..Enumerable.Range(20000, 17)];
        check(ChannelTable.SupportsBrokerGamePorts(original) &&
            !ChannelTable.SupportsBrokerGamePorts([..original.SkipLast(1), 20017]) &&
            !ChannelTable.SupportsBrokerGamePorts([..original, 20019]) &&
            !ChannelTable.SupportsBrokerGamePorts([..original, 10019]), "broker rejects missing, out-of-range and duplicate routes");
    }
}
