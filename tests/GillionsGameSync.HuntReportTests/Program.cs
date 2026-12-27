// #1382: a flag may stand on a position this PC read (a monster nearby, a FATE that is up, a chat message). The route report
// must then name the target's own area. Each case runs the plugin's own code from the website's command to the request's bytes.
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using GillionsGameSync;

int passed = 0, failed = 0;
async Task Case(string name, Func<Task> run) {
    try { await run(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception error) { failed++; Console.WriteLine($"FAIL {name}: {error.Message}"); }
}

// The monster stands between the two spawn areas, and the player near the second one: none of the four places is another's.
Vector3 monster = World(21.4f, 17.3f), player = World(27.6f, 28.7f), fate = World(16.8f, 23.9f), chat = World(19.2f, 14.1f);

await Case("M1 a monster nearby as the website's command arrives, then the automatic flag", async () => {
    var plugin = Fixture.Plugin(player, monster);
    Fixture.Check(plugin.CommandArrives(Fixture.Command(), Fixture.Clock()), "the command was shown");
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await Expect(plugin, monster);
});
await Case("M2 a monster that loads later, then a click on its row", async () => {
    var plugin = Fixture.Plugin(player, null);
    var command = Fixture.Command();
    plugin.CommandArrives(command, Fixture.Clock());
    plugin.Planned(Fixture.Plan());
    plugin.objects.Loaded.Add(Fixture.Monster(monster));
    plugin.AwarenessTick(command);
    plugin.Click();
    await Expect(plugin, monster);
});
await Case("M3 automatic Hunt maps off: the position is only remembered, then a click on its row", async () => {
    var plugin = Fixture.Plugin(player, monster);
    plugin.configuration.AutomaticallyShowHuntMap = false;
    plugin.CommandArrives(Fixture.Command(), Fixture.Clock());
    Fixture.Check(plugin.huntMapGui.Flags.Count == 0, "no flag before the click");
    plugin.Planned(Fixture.Plan());
    plugin.Click();
    await Expect(plugin, monster);
});
await Case("M4 a monster nearby, then Mark only", async () => {
    var plugin = Fixture.Plugin(player, monster);
    plugin.CommandArrives(Fixture.Command(), Fixture.Clock());
    plugin.Planned(Fixture.Plan());
    plugin.MarkOnly();
    await Expect(plugin, monster);
});
await Case("M5 a chat message's position, then the automatic flag", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.ChatPosition(new(Fixture.Territory, Fixture.MapId, (int)(chat.X * 1000), (int)(chat.Z * 1000)));
    var command = Fixture.Command();
    plugin.CommandArrives(command, Fixture.Clock());
    plugin.ChatPosition(new(Fixture.Territory, Fixture.MapId, (int)(chat.X * 1000), (int)(chat.Z * 1000)));
    plugin.AwarenessTick(command);
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await Expect(plugin, chat);
});
await Case("M6 a FATE that is up, then a click on its row", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.fateLocal.Hunts = new(new(1, 66, Fixture.Territory, 0), Fixture.MapId, long.MaxValue, true, [new(Fixture.FateId, "FATE", 50, 0, "Running", null, fate)], "Zone");
    plugin.huntLocal.TabBills = new([new(1, 1, false, 1, new(Fixture.Key, "Target"), "Zone", Fixture.TargetId, Fixture.MapId, Fixture.FateId, "FATE")], false, long.MaxValue);
    plugin.Planned(Fixture.Plan());
    plugin.Click();
    await Expect(plugin, fate);
});
Console.WriteLine($"hunt report position tests: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static Vector3 World(float x, float y) => new((x - 21.48f) / 0.02f, 3, (y - 21.48f) / 0.02f);

// The flag in the game stands on the position this PC read, and no report holds it: every coordinate sent is a spawn area's.
async Task Expect(Plugin plugin, Vector3 read) {
    var flag = plugin.huntMapGui.Flags.LastOrDefault();
    Fixture.Check(flag is not null && Math.Abs(flag.RawX - read.X * 1000) < 2 && Math.Abs(flag.RawY - read.Z * 1000) < 2, "the flag in the game is on the position this PC read");
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count > 0, "a report was sent");
    foreach (var bytes in plugin.Site.Bodies) {
        var text = Encoding.UTF8.GetString(bytes);
        var root = JsonDocument.Parse(bytes).RootElement;
        var target = root.GetProperty("target");
        Fixture.Check(target.GetProperty("key").GetString() == Fixture.Key, "the report names the target");
        Fixture.Check(Area(target.GetProperty("mapX").GetDouble(), target.GetProperty("mapY").GetDouble()), "the target's coordinates are its own area's, not " + text);
        var points = root.GetProperty("points").EnumerateArray().ToArray();
        Fixture.Check(points.Length == 2 && points.All(point => point.GetArrayLength() == 4), "one point for each target");
        foreach (var point in points) {
            Fixture.Check(Area(point[1].GetDouble(), point[2].GetDouble()), "every point is a spawn area's, not " + text);
            Fixture.Check(point[3].GetString() == "area", "its reason is the area");
        }
        // Whatever the field: no number in the report is a coordinate of the monster, the FATE, the chat position or the player.
        foreach (var place in (Vector3[])[monster, player, fate, chat])
            foreach (var number in Numbers(root))
                Fixture.Check(!Near(number, place.X) && !Near(number, place.Z) && !Near(number, Shown(place.X)) && !Near(number, Shown(place.Z)), $"{number} is no position this PC read");
    }
    static double Shown(float world) => 21.48 + 0.02 * world;
    static bool Near(double a, double b) => Math.Abs(a - b) < 0.11;
    static bool Area(double x, double y) => Fixture.Areas.Any(area => Math.Abs(area.X - x) < 0.051 && Math.Abs(area.Y - y) < 0.051);
    static IEnumerable<double> Numbers(JsonElement value) => value.ValueKind switch {
        JsonValueKind.Number => [value.GetDouble()],
        JsonValueKind.Array => value.EnumerateArray().SelectMany(Numbers),
        JsonValueKind.Object => value.EnumerateObject().SelectMany(property => Numbers(property.Value)),
        _ => [],
    };
}

internal static class Fixture {
    internal const uint Territory = 956, MapId = 695, NameId = 4321, TargetId = 77;
    internal const ushort FateId = 1501;
    internal const string Key = "1:1:0:77";
    private static readonly RoutePoint[] Spawns = [new(10, 10), new(10.4, 10), new(10.2, 10.4), new(30, 31), new(30.4, 31)];
    private static readonly RoutePoint[] Later = [new(35, 12)];
    internal static IEnumerable<RoutePoint> Areas => HuntSpawnArea.Of(Spawns).Concat(HuntSpawnArea.Of(Later)).Select(area => area.Anchor);
    internal static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    internal static Plugin Plugin(System.Numerics.Vector3 player, System.Numerics.Vector3? monster) {
        var plugin = new Plugin();
        plugin.objects.LocalPlayer = new(player);
        if (monster is { } at) plugin.objects.Loaded.Add(Monster(at));
        return plugin;
    }
    internal static Monster Monster(System.Numerics.Vector3 at) => new(NameId, 100, at);
    internal static WebsiteResponseClock Clock() => WebsiteResponseClock.Capture(null, DateTime.UtcNow, TimeSpan.Zero);
    internal static HuntMapRequest Command() => new() {
        RequestId = "00000000-0000-4000-8000-000000000001", ClaimToken = "claim", Revision = new('a', 64), CandidateId = "candidate",
        TargetId = TargetId, TargetName = "Target", TerritoryId = Territory, MapId = MapId, MapX = 10.2f, MapY = 10.1f, CandidateCount = 1,
        ExpiresAtUtc = DateTime.UtcNow.AddMinutes(2), Classification = "UNKNOWN", ContractVersion = 2, CandidateKind = "DISCRETE_SPAWN_LOCATIONS",
    };
    internal static HuntRoutePlan Plan() {
        RouteLeg Leg(string key, uint target, RoutePoint[] points) =>
            new(new(key, target, "Target", "Zone", Territory, MapId, points, false), 0, null, RouteFare.Here, 0, 10);
        return new([Leg(Key, TargetId, Spawns), Leg("1:1:1:78", 78, Later)], [new("Region", 0, 2)], [], 0, 0, 20, true, 2);
    }
}
