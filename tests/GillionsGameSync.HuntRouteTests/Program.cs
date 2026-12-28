using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GillionsGameSync;

// Hunt routing phase 1 (12-06). Run from the repository: dotnet run --project tests/GillionsGameSync.HuntRouteTests -c Release
var root = FindRoot();
int passed = 0, failed = 0;
void Check(bool value, string name) { if (!value) throw new Exception(name); }
void Case(string name, Action body) {
    try { body(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + ": " + error.Message); }
}

// ---- The fare port against the Site's standardHuntFare (release 492702fe) ----
var fixture = Path.Combine(root, "tests", "GillionsGameSync.HuntRouteTests", "site-hunt-travel-fares-v1.json");
var fixtureBytes = File.ReadAllBytes(fixture).Where(b => b != 13).ToArray(); // autocrlf checkouts add CR
var fares = SiteFares(fixtureBytes, out var ids);

Case("F1 the fare fixture is the Site's hunt-travel-fares-v1.json at 492702fe", () =>
    Check(Convert.ToHexStringLower(SHA256.HashData(fixtureBytes)) == "8edcfc2727b1d732ca0a5e19642dba8d8593060ba0989a74db976e652c813156", "fixture sha256"));

Case("F2 every ordered pair of the 1,290 territories matches the Site (node: sha256 of the joined fares)", () => {
    // Computed by node from hunt-travel-model.mjs standardHuntFare over the same catalog: "-" for null, joined by ",".
    var text = new StringBuilder();
    int priced = 0;
    foreach (var a in ids) foreach (var b in ids) {
        var fare = fares.Standard(a, b);
        if (fare is not null) priced++;
        text.Append(fare?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-").Append(',');
    }
    text.Length--;
    Check(ids.Length == 1290 && priced == 86436, $"pairs {ids.Length}, priced {priced}");
    Check(Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(text.ToString())))
        == "6951bec6753ddf21153fb778196a6a429732e7e4dbef2443189f58cf589a8798", "joined fare sha256 differs from the Site");
});

Case("F3 sample fares from the Site, including relay crossings", () => {
    (uint, uint, int)[] sample = [(129, 132, 617), (129, 956, 1089), (132, 1186, 1460), (956, 963, 1664), (1185, 1186, 707), (128, 1187, 1090), (963, 1190, 2008)];
    foreach (var (a, b, gil) in sample) Check(fares.Standard(a, b) == gil, $"{a}->{b}: {fares.Standard(a, b)} not {gil}");
    Check(fares.Standard(1, 129) is null && fares.Standard(129, 99999) is null, "invalid rows price nothing");
    Check(fares.Region(129) is not null && fares.Region(1) is null, "regions only for valid rows");
});

// ---- The shipped spawn file ----
var spawnPath = Path.Combine(root, "data", "hunt-spawn-points-v1.json");
var spawnBytes = File.ReadAllBytes(spawnPath);
// Stable 1.0.31.25 / Testing 0.0.129.8 (PC credits review 12-24): Teamcraft's points built in, the wiki's in a file of their own.
// Joined they are 1.0.31.24's single file except the 27 targets hunt-spawn-files-joined-test.py lists (the 25 live map targets now
// from the wiki, and a missed row each for 573 and 579), so every case below that reads "the shipped file" reads the two joined.
var wikiBytes = File.ReadAllBytes(Path.Combine(root, "data", HuntSpawnFile.WikiFileName));
HuntSpawnFile JoinedSpawns() => HuntSpawnFile.Join(HuntSpawnFile.Parse(spawnBytes), HuntSpawnFile.Parse(wikiBytes), out _)!;
Case("S1 the two spawn files are the generated files (one line, no CR) and parse; joined, 1.0.31.24's file with 27 targets changed", () => {
    Check(!spawnBytes.Contains((byte)13) && !spawnBytes.Contains((byte)10) && !wikiBytes.Contains((byte)13) && !wikiBytes.Contains((byte)10),
        "the spawn files must be one line with no line ending");
    Check(Convert.ToHexStringLower(SHA256.HashData(spawnBytes)) == "563a93f506da3543267f04e6d39dd6f907ce977b4a724f7404ea90ce34a3883b", "Teamcraft spawn file sha256 (Site fe9ea3cd2)");
    Check(Convert.ToHexStringLower(SHA256.HashData(wikiBytes)) == "69595e9da2b6c35a2661162ba3c3c67d3df20cd775d0995369c25d927a5170fe", "wiki spawn file sha256 (Site fe9ea3cd2, PC 12-24)");
    var main = HuntSpawnFile.Parse(spawnBytes);
    var wiki = HuntSpawnFile.Parse(wikiBytes);
    Check(main is not null && wiki is not null, "parse");
    Check(main!.Targets.Count == 619 && main.Targets.Values.Sum(t => t.Points.Length) == 16497 && main.Fates.Count == 95, "Teamcraft counts");
    Check(wiki!.Targets.Count == 103 && wiki.Targets.Values.Sum(t => t.Points.Length) == 984 && wiki.Fates.Keys.SequenceEqual([238u]), "wiki counts");
    var file = HuntSpawnFile.Join(main, wiki, out var state);
    Check(state == "used" && file is not null, "joined: " + state);
    Check(file!.Targets.Count == 722 && file.Targets.Values.Sum(t => t.Points.Length) == 17481 && file.Fates.Count == 96,
        "counts (1.0.31.24's 17572, less the 25's 146 live map points, plus their 53 wiki points and the 2 missed rows)");
    Check(file.Targets[143].MapId == 5 && file.Targets[143].Points.SequenceEqual([new RoutePoint(21.5, 21.4), new RoutePoint(25, 22.6)]) && !main.Targets.ContainsKey(143),
        "Sylvan Snarl (143) from the wiki, with its real point at the map centre");
    Check(file.Targets[573].Points.Length == 10 && file.Targets[573].Points.Contains(new RoutePoint(31.6, 20.2)) && file.Targets[579].Points.Contains(new RoutePoint(12.2, 35.9)),
        "the rows the Site's reading missed for 573 and 579");
    Check(file.Targets[251].Points.Length == 23 && !main.Targets.ContainsKey(251) && main.Targets.ContainsKey(801), "White Joker from the wiki file; 801 from Teamcraft's");
    Check(file.Targets[1].MapId == 53 && file.Targets[1].Points[0] == new RoutePoint(13.5, 25.4), "target 1");
    Check(file.Fates[366] == new HuntSpawnFate(20, new RoutePoint(14.41, 6.84)), "FATE 366");
    foreach (var gap in new uint[] { 25, 31, 32, 34, 42, 63, 83, 807, 810 }) Check(!file.Targets.ContainsKey(gap), "known gap " + gap);
});

// 0.0.126.1 item 3 (PP 12-07): Teamcraft records with an unknown position carry x = 21.5, the map centre. One far from its
// target's other points drew the arrival flag across the map (Fly Agaric 742 at 21.5,18.3; Turali Morbol 723 at 21.5,23.7).
// The Site's rule (source commit 7a84ffb9), so plugin and website drop the same 183 points: x exactly 21.5 with no other
// x != 21.5 point of the target within 3.0. Kept: targets with only x 21.5 points (124, 236) and Yumcax's published table (680).
// 0.0.129.6 (#1382): since Site fe9ea3cd2 the Site's file itself has none of them (the maker's rule leaves out 0), so the
// 183 are counted against the 492702fe source.
// Stable 1.0.31.25 (PP 12-24): the rule is for Teamcraft's points; the wiki file's points are published table rows and keep
// their centre points (Yumcax 680 at 21.5, 5.7; Sylvan Snarl 143 at 21.5, 21.4).
Case("S3 no Teamcraft spawn point is a stray map-centre record (the Site's rule): x 21.5 and more than 3.0 from every other point of its target", () => {
    var file = JoinedSpawns();
    var wikiFile = HuntSpawnFile.Parse(wikiBytes)!;
    static double Distance(RoutePoint a, RoutePoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    var strays = file.Targets.Where(t => !wikiFile.Targets.ContainsKey(t.Key) && t.Value.Points.Any(p => p.X == 21.5
        && t.Value.Points.Any(q => q.X != 21.5) && t.Value.Points.Where(q => q.X != 21.5).All(q => Distance(p, q) > 3.0))).Select(t => t.Key).ToArray();
    Check(strays.Length == 0, "stray centre points in targets " + string.Join(",", strays));
    Check(file.Targets[742].Points.All(p => p.X < 20) && file.Targets[723].Points.All(p => p.X < 20), "Fly Agaric or Turali Morbol kept its stray point");
    Check(file.Targets[124].Points.Length > 0 && file.Targets[236].Points.Length > 0, "a target with only x 21.5 points lost them (the Site keeps them)");
    Check(file.Targets[680].Points.Contains(new RoutePoint(21.5, 5.7)), "Yumcax's published table lost its 21.5 point");
    Check(file.Targets.Values.Sum(t => t.Points.Count(p => p.X == 21.5)) == 285 - 183 - 4 + 1,
        "x 21.5 points kept: 285 in the source, 183 left out (1.0.31.24: 102), less the 25 live map targets' 4, plus Sylvan Snarl's");
    Check(wikiFile.Targets.Where(t => t.Value.Points.Any(p => p.X == 21.5)).Select(t => t.Key).Order().SequenceEqual([143u, 680u]), "the wiki file's centre points: 143 and 680");
});

// 0.0.129.6 (#1382, PP 12-19): Site fe9ea3cd2's filter uses each map's own centre, so on The Dravanian Forelands (map 212,
// a Heavensward map whose centre is x 22.6) 13 stray records at x 22.6 leave 10 targets, Syricta's (22.6, 22.4) among them.
Case("S4 the 13 x 22.6 strays on The Dravanian Forelands are gone (#1382, Site fe9ea3cd2); real x 22.6 points stay", () => {
    var file = JoinedSpawns();
    (uint Target, double X, double Y)[] strays = [(292, 22.6, 21.6), (293, 22.6, 21.6), (294, 22.6, 21.7), (298, 22.6, 20.9), (298, 22.6, 21),
        (299, 22.6, 20.8), (299, 22.6, 21.1), (302, 22.6, 21.6), (304, 22.6, 26.2), (304, 22.6, 28.4), (306, 22.6, 22.4), (307, 22.6, 22.4), (368, 22.6, 22.4)];
    foreach (var (target, x, y) in strays)
        Check(file.Targets[target].MapId == 212 && !file.Targets[target].Points.Contains(new RoutePoint(x, y)), $"target {target} kept its stray ({x}, {y})");
    Check(!file.Targets[368].Points.Contains(new RoutePoint(22.6, 22.4)) && file.Targets[368].Points.Length == 15, "Syricta: the stray (22.6, 22.4) gone, 15 points left");
    Check(file.Targets.Values.Where(t => t.MapId == 212).Sum(t => t.Points.Count(p => p.X == 22.6)) == 3, "x 22.6 points near their target's others stay (3 on map 212)");
});

Case("S2 a malformed spawn file is refused whole", () => {
    string[] bad = [
        "", "{}", "[]", """{"schemaVersion":2,"targets":{"1":[53,[13.5,25.4]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"1":[53,[13.5]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"1":[53,[13.5,25.4,1]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"1":[0,[13.5,25.4]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"1":[53,[0.5,25.4]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"1":[53,[13.5,44.2]]},"fates":{}}""", // #1382: past 1 + 41 x 100 / 95, the widest map
        """{"schemaVersion":1,"targets":{"01":[53,[13.5,25.4]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"0":[53,[13.5,25.4]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"1":[53,[13.5,"25.4"]]},"fates":{}}""",
        """{"schemaVersion":1,"targets":{"1":[53,[13.5,25.4]]},"fates":{"5":[20,14.4]}}""",
        """{"schemaVersion":1,"targets":{},"fates":{}}""",
    ];
    foreach (var text in bad) Check(HuntSpawnFile.Parse(Encoding.UTF8.GetBytes(text)) is null, "accepted: " + text);
    // #1382: a Heavensward (scale 95) map runs to 44.2, so 44.1 is a real coordinate and the file keeps it.
    Check(HuntSpawnFile.Parse(Encoding.UTF8.GetBytes("""{"schemaVersion":1,"targets":{"1":[211,[13.5,44.1]]},"fates":{}}""")) is not null,
        "a scale-95 coordinate past 42 refused");
    Check(HuntSpawnFile.Parse(Encoding.UTF8.GetBytes("""{"schemaVersion":1,"targets":{"1":[53,[13.5,25.4]]},"fates":{"5":[20,14.4,6.8]}}""")) is not null, "minimal file");
});

// PP 12-24: the wiki file may be missing, damaged or left out; the plugin then uses every other point (the built-in file).
Case("W1 the wiki file beside the DLL: missing, empty, too large, malformed or overlapping, it is not used and every other point is", () => {
    var main = HuntSpawnFile.Parse(spawnBytes)!;
    var folder = Directory.CreateTempSubdirectory("gillions-wiki-");
    try {
        var path = Path.Combine(folder.FullName, HuntSpawnFile.WikiFileName);
        HuntSpawnFile? Read(out string state) => HuntSpawnFile.ReadWiki(folder.FullName, out state);
        void Only(HuntSpawnFile? wiki, string why) {
            var joined = HuntSpawnFile.Join(main, wiki, out var state);
            Check(ReferenceEquals(joined, main) && state is "not used" or "overlaps, not used",
                why + ": the built-in file alone was not used (" + state + ")");
            Check(joined!.Targets.Count == 619 && joined.Targets[1].Points[0] == new RoutePoint(13.5, 25.4) && joined.Fates.Count == 95, why + ": a built-in point was lost");
        }
        Check(Read(out var missing) is null && missing == "missing", "missing: " + missing);
        Only(Read(out _), "missing");
        Check(HuntSpawnFile.ReadWiki(null, out var noFolder) is null && noFolder == "missing", "no plugin folder: " + noFolder);
        File.WriteAllBytes(path, []);
        Check(Read(out var empty) is null && empty == "damaged", "empty: " + empty);
        Only(Read(out _), "empty");
        File.WriteAllBytes(path, wikiBytes[..^1]);
        Check(Read(out var cut) is null && cut == "damaged", "cut short: " + cut);
        Only(Read(out _), "cut short");
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes("""{"schemaVersion":1,"targets":{"251":[4,[10.0,99.0]]},"fates":{}}"""));
        Check(Read(out var bad) is null && bad == "damaged", "a point off the map: " + bad);
        using (var stream = File.Create(path)) stream.SetLength(HuntSpawnFile.MaximumFileBytes + 1);
        Check(Read(out var large) is null && large == "damaged", "too large: " + large);
        File.Delete(path);
        Directory.CreateDirectory(path);
        Check(Read(out var folderNamed) is null && folderNamed == "missing", "a folder by that name: " + folderNamed);
        Directory.Delete(path);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes("""{"schemaVersion":1,"targets":{"1":[53,[13.5,25.4]]},"fates":{}}"""));
        var overlap = Read(out var overlapRead);
        Check(overlap is not null && overlapRead == "read", "an overlapping file still parses");
        Only(overlap, "overlap");
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes("""{"schemaVersion":1,"targets":{"999999":[53,[13.5,25.4]]},"fates":{"366":[20,14.4,6.8]}}"""));
        Only(Read(out _), "an overlapping FATE");
        File.WriteAllBytes(path, wikiBytes);
        var good = Read(out var goodRead);
        var joined = HuntSpawnFile.Join(main, good, out var goodState);
        Check(goodRead == "read" && goodState == "used" && joined!.Targets.Count == 722 && joined.Fates.Count == 96, "the shipped wiki file: " + goodRead + ", " + goodState);
        Check(HuntSpawnFile.Join(null, good, out var alone) == good && alone == "alone", "a refused built-in file leaves the wiki file alone: " + alone);
        Check(HuntSpawnFile.Join(null, null, out var none) is null && none == "not used", "neither file: zone-only routing");
    } finally { folder.Delete(true); }
});

// ---- The planner, on a small synthetic world ----
// Region A: relay 0, expansion 0, territories 10 and 11 (close). Region B: relay 0, expansion 300, territory 20 (far).
// Region C: relay 1, territory 30, reached through the relay 0 -> 1 leg (enter 10, exit 30, 100 gil).
var places = new Dictionary<uint, TelepoPlace> {
    [10] = new(100, 100, 0, 0), [11] = new(300, 100, 0, 0), [12] = new(500, 100, 0, 0),
    [20] = new(2000, 2000, 300, 0), [21] = new(2100, 2000, 300, 0), [22] = new(320, 100, 300, 0), [30] = new(50, 50, 0, 1),
};
var relays = new Dictionary<int, TelepoRelayLeg[]> {
    [0] = [new(0, 0, 0), new(10, 30, 100)],
    [1] = [new(30, 10, 100), new(0, 0, 0)],
};
var world = new TeleportFares(places, relays);
RouteAetheryte Aeth(uint id, uint territory, double x, double y) => new(id, territory, territory + 100, new(x, y), "A" + id);
var aetherytes = new List<RouteAetheryte> {
    Aeth(1, 10, 10, 10), Aeth(2, 11, 10, 10), Aeth(3, 12, 10, 10), Aeth(4, 20, 10, 10), Aeth(5, 21, 10, 10), Aeth(6, 30, 10, 10),
    Aeth(7, 11, 30, 30), Aeth(8, 22, 10, 10),
};
RouteStop Stop(string key, uint territory, params (double X, double Y)[] points) =>
    new(key, (uint)key.GetHashCode() & 0xFFFF, key, "Zone " + territory, territory, territory + 100, points.Select(p => new RoutePoint(p.X, p.Y)).ToArray(), false);
HuntRouteInput Input(RouteStart start, RouteStop[] stops, Dictionary<(uint, uint), uint>? quotes = null, uint free = 0, uint[]? favoured = null) =>
    new(start, stops, aetherytes, world, free, (favoured ?? []).ToHashSet(), quotes ?? [], new Dictionary<uint, string> {
        [10] = "Region A", [11] = "Region A", [12] = "Region A", [20] = "Region B", [21] = "Region B", [22] = "Region B", [30] = "Region C" });
string Order(HuntRoutePlan plan) => string.Join(" ", plan.Legs.Select(leg => leg.Stop.Key));
// 12-22 (PP, after CI missed "small plan is exact" on a slow runner): a case that checks what a route contains passes this
// ample budget, so the planner's search always finishes and no result depends on the runner's speed. The shipped 50 ms
// Budget keeps its own cases: P7b (a valid, usable route at the shipped budget, and at none) and P8.
var Ample = TimeSpan.FromMinutes(1);

Case("P1 the standard fares in the synthetic world", () => {
    Check(world.Standard(10, 11) == 140 && world.Standard(10, 12) == 180, "same relay: 100 + d*1000/5000");
    Check(world.Standard(10, 20) == 637, "far: 100 + 2687*max(1000, 900)/5000 = 637");
    Check(world.Standard(10, 30) == 300, "relay: 100 + 100 + 100");
});

Case("P2 (0.0.128.3) regions no longer go in blocks: a cheaper zone in another region comes first; a region met again is a new group", () => {
    // Territory 22 (region B) is the cheapest teleport from 11, cheaper than 10 and 12 in the player's own region.
    Check(world.Standard(11, 22) < world.Standard(11, 12) && world.Standard(11, 22) < world.Standard(11, 10), "the setup: B is nearer next");
    var plan = HuntRoutePlanner.Plan(Input(new(11, 111, new(10, 10)),
        [Stop("a10", 10, (12, 12)), Stop("a11", 11, (11, 11)), Stop("a12", 12, (12, 12)), Stop("b22", 22, (12, 12)), Stop("b21", 21, (12, 12))]), Ample);
    Check(new string(plan.Legs.Select(leg => leg.Stop.Key[0]).ToArray()) is "abaab", "cheapest first, across regions: " + Order(plan));
    Check(plan.Legs[0].Stop.Key == "a11" && plan.Legs[0].Fare == RouteFare.Here && plan.Legs[0].Gil == 0, "starts where the player is, by air: " + Order(plan));
    Check(plan.Groups.Select(g => g.Label).SequenceEqual(["Region A", "Region B", "Region A", "Region B"]) && plan.Groups.Sum(g => g.Stops) == 5,
        "a group per run of one region: " + string.Join(", ", plan.Groups.Select(g => g.Label)));
    Check(plan.Groups.Select(g => g.Gil).SequenceEqual([0, 104, 280, 623]), "each group's fares from 11: " + string.Join(", ", plan.Groups.Select(g => g.Gil)));
    Check(plan.Legs.Select(leg => leg.Group).SequenceEqual([0, 1, 2, 2, 3]), "each leg names its own group: " + string.Join(" ", plan.Legs.Select(leg => leg.Group)));
    Check(plan.Exact, "small plan is exact");
});

Case("P3 relay crossings are priced through the relay, and regions with no fare row are not routed", () => {
    var plan = HuntRoutePlanner.Plan(Input(new(10, 110, null), [Stop("c30", 30, (12, 12)), Stop("x99", 99, (12, 12)), Stop("x0", 0)]), Ample);
    Check(plan.Legs.Length == 1 && plan.Legs[0].Stop.Key == "c30" && plan.Legs[0].Fare == RouteFare.Estimate, "c30 routed: " + Order(plan));
    Check(plan.Legs[0].Gil == world.Standard(10, 30) && plan.Legs[0].Gil == 100 + 100 + 100, "relay fare " + plan.Legs[0].Gil);
    Check(plan.Unrouted.Select(s => s.Key).Order().SequenceEqual(["x0", "x99"]), "unrouted");
});

Case("P4 a Teleport-list price wins; the free destination is 0; a favourite is half the estimate", () => {
    var stops = new[] { Stop("a12", 12, (12, 12)) };
    var estimate = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), stops), Ample);
    Check(estimate.Legs[0].Fare == RouteFare.Estimate && estimate.Legs[0].Gil == 180, "estimate");
    var quoted = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), stops, new() { [(10u, 3u)] = 233 }), Ample);
    Check(quoted.Legs[0].Fare == RouteFare.Quote && quoted.Legs[0].Gil == 233 && quoted.Gil == 233, "quote");
    var otherOrigin = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), stops, new() { [(11u, 3u)] = 233 }), Ample);
    Check(otherOrigin.Legs[0].Fare == RouteFare.Estimate, "a quote from another zone does not apply");
    var free = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), stops, free: 3), Ample);
    Check(free.Legs[0].Fare == RouteFare.Free && free.Legs[0].Gil == 0, "free");
    var favoured = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), stops, favoured: [3]), Ample);
    Check(favoured.Legs[0].Fare == RouteFare.Estimate && favoured.Legs[0].Gil == 90, "favoured half");
});

Case("P5 a zone is entered at the aetheryte that makes the whole zone cheapest", () => {
    // Territory 11 has aetherytes 2 at (10,10) and 7 at (30,30); the stops sit by aetheryte 7.
    var plan = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), [Stop("n", 11, (29, 29)), Stop("m", 11, (31, 31))]), Ample);
    Check(plan.Legs[0].Entry?.Id == 7 && plan.Legs[1].Fare == RouteFare.Here, "entry 7 then fly: " + plan.Legs[0].Entry?.Id);
});

// ---- 0.0.128.3 (owner 12-11, Forgejo #1274, "Cheapest from here"): zones by their teleport fare from where you stand ----
string Fares(HuntRoutePlan plan) => string.Join(" ", plan.Legs.Where(leg => leg.Entry is not null || leg.Fare != RouteFare.Here || leg == plan.Legs[0])
    .Select(leg => $"{leg.Stop.Key}:{leg.Fare}:{leg.Gil}"));

Case("O1 zones go from the cheapest teleport from where you stand to the most expensive; regions don't block", () => {
    // From 11: 22 (region B) 104, 10 and 12 140 each (a tie, by zone name), 21 (region B, far) 623.
    Check(world.Standard(11, 22) == 104 && world.Standard(11, 10) == 140 && world.Standard(11, 12) == 140 && world.Standard(11, 21) == 623, "the setup's fares");
    var plan = HuntRoutePlanner.Plan(Input(new(11, 111, new(10, 10)),
        [Stop("a10", 10, (12, 12)), Stop("a11", 11, (11, 11)), Stop("a12", 12, (12, 12)), Stop("b22", 22, (12, 12)), Stop("b21", 21, (12, 12))]), Ample);
    Check(Order(plan) == "a11 b22 a10 a12 b21", "Here, then by fare from 11: " + Fares(plan));
    Check(plan.Legs[0].Fare == RouteFare.Here && plan.Legs[0].Gil == 0, "starts where the player is, by air");
    Check(plan.Legs.Skip(1).Select(leg => leg.Gil).SequenceEqual([104, 140, 140, 623]), "each zone's fare is its fare from 11: " + Fares(plan));
    Check(plan.Legs.Skip(1).All(leg => leg.Fare == RouteFare.Estimate && leg.Entry is not null), "each a teleport from here");
    // The total is the route as travelled, re-sorted after each teleport: 11, then 22 (104), 12 (136 from 22), 10 (180 from 12), 21 (651 from 10).
    Check(world.Standard(22, 12) < world.Standard(22, 10) && world.Standard(22, 10) < world.Standard(22, 21) && world.Standard(12, 10) < world.Standard(12, 21), "the chain's picks");
    int travelled = world.Standard(11, 22)!.Value + world.Standard(22, 12)!.Value + world.Standard(12, 10)!.Value + world.Standard(10, 21)!.Value;
    Check(plan.Gil == travelled, $"gil as travelled {travelled}, got {plan.Gil}");
    // The follower's score is the same route in gil-equivalents: its gil plus 10 per second (one aetheryte per zone here, so
    // the travelled route's seconds are the list's).
    Check(Math.Abs(plan.Score - (travelled + HuntRoutePlanner.GilPerSecond * plan.Seconds)) < 1e-6, $"score {plan.Score:F1} = gil + 10/s");
    Check(plan.Exact, "a sort is exact");
});

Case("O2 after a teleport the remaining zones re-sort by fare from the new zone", () => {
    // a11 killed; the player teleports to 22 (b22's zone): from 22, 12 is 136 and 10 is 144, so 12 now comes before 10.
    var plan = HuntRoutePlanner.Plan(Input(new(22, 122, new(10, 10)),
        [Stop("a10", 10, (12, 12)), Stop("a12", 12, (12, 12)), Stop("b22", 22, (12, 12)), Stop("b21", 21, (12, 12))]), Ample);
    Check(Order(plan) == "b22 a12 a10 b21", "Here, then by fare from 22: " + Fares(plan));
    Check(plan.Legs.Skip(1).Select(leg => leg.Gil).SequenceEqual([world.Standard(22, 12), world.Standard(22, 10), world.Standard(22, 21)]), "fares from 22: " + Fares(plan));
});

Case("O3 equal fares: by zone name, then territory and map (never the stop key)", () => {
    // 10 and 12 are both 140 from 11. Named so that the name order is not the territory or key order.
    RouteStop Named(string key, uint territory, string zone) => new(key, (uint)key.GetHashCode() & 0xFFFF, key, zone, territory, territory + 100, [new(12, 12)], false);
    var plan = HuntRoutePlanner.Plan(Input(new(11, 111, null), [Named("a", 10, "Zzz"), Named("b", 12, "Aaa")]), Ample);
    Check(Order(plan) == "b a", "Aaa (12) before Zzz (10): " + Fares(plan));
    var same = HuntRoutePlanner.Plan(Input(new(11, 111, null), [Named("b", 12, "Same"), Named("a", 10, "Same")]), Ample);
    Check(Order(same) == "a b", "same name: territory 10 before 12: " + Fares(same));
});

Case("O4 a zone with no fare goes last, after every priced zone; a free teleport is 0 and goes first", () => {
    // Territory 40 is on relay 2, which has no relay row: no fare.
    var unknownPlaces = new Dictionary<uint, TelepoPlace>(places) { [40] = new(60, 60, 0, 2) };
    var unknownWorld = new TeleportFares(unknownPlaces, relays);
    Check(unknownWorld.Standard(11, 40) is null && unknownWorld.Region(40) is not null, "the setup: 40 is routable with no fare");
    var input = Input(new(11, 111, null), [Stop("x40", 40, (12, 12)), Stop("a12", 12, (12, 12)), Stop("b21", 21, (12, 12)), Stop("a10", 10, (12, 12))], free: 3)
        with { Fares = unknownWorld, Aetherytes = [.. aetherytes, Aeth(9, 40, 10, 10)] };
    var plan = HuntRoutePlanner.Plan(input, Ample);
    Check(Order(plan) == "a12 a10 b21 x40", "free 12 first, priced next, no fare last: " + Fares(plan));
    Check(plan.Legs[0].Fare == RouteFare.Free && plan.Legs[^1].Fare == RouteFare.Unknown && plan.UnknownFares == 1, "fares: " + Fares(plan));
});

Case("O5 PlanAll: the player's own map is first even when a free teleport is also 0", () => {
    // Aetheryte 1 (territory 10, "Zone 10", before "Zone 11" by name) is free; the player stands in 11.
    var plan = HuntRoutePlanner.PlanAll(Input(new(11, 111, new(10, 10)), [Stop("a10", 10, (12, 12)), Stop("a11", 11, (11, 11))], free: 1), Ample);
    Check(Order(plan) == "a11 a10" && plan.Legs[0].Fare == RouteFare.Here && plan.Legs[1].Fare == RouteFare.Free, "Here, then free: " + Fares(plan));
});

Case("O6 inside a zone the targets keep the shortest flying order, and a zone's targets stay together", () => {
    // Three targets in 12 along a line, one in 10: 12 is a tie with 10 from 11, so by name 10 ("Zone 10") goes first.
    var plan = HuntRoutePlanner.Plan(Input(new(11, 111, null),
        [Stop("c", 12, (30, 10)), Stop("a", 12, (12, 10)), Stop("b", 12, (20, 10)), Stop("z", 10, (12, 12))]), Ample);
    Check(Order(plan) == "z a b c", "zone 10, then 12 from its aetheryte at (10,10) outwards: " + Order(plan));
    Check(plan.Legs[2].Fare == RouteFare.Here && plan.Legs[3].Fare == RouteFare.Here, "one teleport into 12, then fly");
});

Case("P6 the in-zone order is the shortest open path (Held-Karp against brute force)", () => {
    var random = new Random(1206);
    for (int trial = 0; trial < 40; trial++) {
        int n = 2 + trial % 6;
        var stops = Enumerable.Range(0, n).Select(i => Stop($"s{i}", 12, (random.Next(2, 40), random.Next(2, 40)))).ToArray();
        var plan = HuntRoutePlanner.Plan(Input(new(12, 112, new(10, 10)), stops), Ample);
        double Path(IEnumerable<RoutePoint> order) {
            double total = 0; var at = new RoutePoint(10, 10);
            foreach (var p in order) { total += at.To(p); at = p; }
            return total;
        }
        double got = Path(plan.Legs.Select(leg => leg.Stop.Points[0]));
        double best = Permute(stops.Select(s => s.Points[0]).ToList()).Min(Path);
        Check(Math.Abs(got - best) < 1e-6, $"trial {trial}: {got:F3} vs best {best:F3}");
    }
});

HuntRouteInput NinetyStops() {
    var random = new Random(612);
    var bigPlaces = new Dictionary<uint, TelepoPlace>();
    var bigAetherytes = new List<RouteAetheryte>();
    for (uint t = 1; t <= 25; t++) {
        bigPlaces[t] = new(random.Next(1, 3000), random.Next(1, 3000), (int)((t - 1) / 5) * 100, 0);
        bigAetherytes.Add(new(t, t, t + 100, new(random.Next(5, 38), random.Next(5, 38)), "A" + t));
        bigAetherytes.Add(new(t + 100, t, t + 100, new(random.Next(5, 38), random.Next(5, 38)), "B" + t));
    }
    var bigWorld = new TeleportFares(bigPlaces, new Dictionary<int, TelepoRelayLeg[]>());
    // Reviewer R2: Site intake allows 22 bills of up to 5 targets, about 86 open targets at most.
    var stops = Enumerable.Range(0, 90).Select(i => {
        uint t = (uint)(1 + i % 25);
        return new RouteStop($"k{i:D2}", (uint)i + 1, $"Mob {i}", "Zone", t, t + 100,
            Enumerable.Range(0, 5).Select(_ => new RoutePoint(random.Next(3, 40), random.Next(3, 40))).ToArray(), false);
    }).ToArray();
    var input = new HuntRouteInput(new(3, 103, new(20, 20)), stops, bigAetherytes, bigWorld, 0, new HashSet<uint>(), new Dictionary<(uint, uint), uint>(),
        new Dictionary<uint, string>());
    return input;
}

// The route's shape, whatever budget made it: every stop once, the player's map first, then each other zone entered once,
// cheapest teleport from territory 3 first. None of this depends on the search finishing.
void UsableNinety(HuntRouteInput input, HuntRoutePlan plan, string budget) {
    var stops = input.Stops;
    Check(plan.Legs.Select(leg => leg.Stop.Key).Order().SequenceEqual(stops.Select(s => s.Key).Order()), budget + ": every stop exactly once");
    // 0.0.125: the stops on the player's map (territory 3, map 103) come first. 0.0.128.3: after them, each zone is entered
    // once, cheapest teleport from territory 3 first.
    int here = plan.Legs.TakeWhile(leg => leg.Stop.TerritoryId == 3 && leg.Stop.MapId == 103).Count();
    Check(here == stops.Count(s => s.TerritoryId == 3) && here > 0, $"{budget}: the {here} stops on the player's map come first");
    var teleports = plan.Legs.Skip(here).Where(leg => leg.Fare != RouteFare.Here).ToArray();
    Check(teleports.Length == 24 && teleports.Select(leg => leg.Stop.TerritoryId).Distinct().Count() == 24, budget + ": each of the other 24 zones entered once");
    Check(teleports.Zip(teleports.Skip(1)).All(pair => pair.First.Gil <= pair.Second.Gil), budget + ": fares from territory 3 ascending");
}

Case("P7 ninety stops over five regions: every stop once, each zone once, cheapest first; the same input gives the same route", () => {
    var input = NinetyStops();
    var plan = HuntRoutePlanner.Plan(input, Ample);
    UsableNinety(input, plan, "ample budget");
    Check(Order(HuntRoutePlanner.Plan(input, Ample)) == Order(plan), "the same input gives the same route");
    Console.WriteLine($"     90 stops: exact {plan.Exact}, {plan.Gil} gil, {plan.Seconds / 60:F0} min");
});

// The shipped budget stays 50 ms. Whether the search finishes inside it depends on the machine, so this case checks only
// what holds either way: the route is valid and usable at the shipped budget, and at no budget at all. Time is printed, not judged.
Case("P7b at the shipped 50 ms budget, or none, ninety stops still give a valid, usable route", () => {
    Check(HuntRoutePlanner.Budget == TimeSpan.FromMilliseconds(50), "the shipped budget is 50 ms: " + HuntRoutePlanner.Budget.TotalMilliseconds);
    var input = NinetyStops();
    HuntRoutePlanner.Plan(input); // warm the JIT
    var clock = Stopwatch.StartNew();
    var plan = HuntRoutePlanner.Plan(input);
    clock.Stop();
    UsableNinety(input, plan, "shipped budget");
    UsableNinety(input, HuntRoutePlanner.Plan(input, TimeSpan.Zero), "no budget");
    Console.WriteLine($"     90 stops at the shipped budget: {clock.Elapsed.TotalMilliseconds:F1} ms, exact {plan.Exact}");
});

Case("P8 a zero budget still returns a full route", () => {
    var stops = Enumerable.Range(0, 20).Select(i => Stop($"z{i:D2}", (uint)(i % 2 == 0 ? 10 : 20), (2 + i, 3 + i))).ToArray();
    var plan = HuntRoutePlanner.Plan(Input(new(10, 110, null), stops), TimeSpan.Zero);
    Check(plan.Legs.Length == 20 && !plan.Exact, "greedy fallback, not exact");
});

Case("P9 targets with no spawn points route by zone and flag the entry aetheryte; others flag a spawn area (#1382)", () => {
    var plan = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), [Stop("none", 12), Stop("pts", 12, (30, 30), (12, 12), (20, 20))]), Ample);
    var none = plan.Legs.Single(leg => leg.Stop.Key == "none");
    var pts = plan.Legs.Single(leg => leg.Stop.Key == "pts");
    Check(plan.Legs[0].Stop.Key == "none" && none.FlagPoint(0, null) == new RoutePoint(10, 10), "no points: entry aetheryte");
    Check(pts.FlagPoint(112, new(29, 29)) == new RoutePoint(30, 30), "on the map: the area nearest the player");
    Check(pts.FlagPoint(999, new(29, 29)) == new RoutePoint(12, 12), "elsewhere: the Site's first area (three one-point areas: lowest X)");
    // #1382: off the map the entry aetheryte no longer picks the point; the area with the most points does, as on the Site.
    var first = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), [Stop("pts", 12, (30, 30), (12, 12), (29, 29.5), (29.5, 30.5), (13, 12))]), Ample).Legs[0];
    Check(first.Entry?.Id == 3 && first.FlagPoint(999, new(11, 11)) == new RoutePoint(29.5, 30.5), "elsewhere: the area with the most points, not the one nearest the entry");
    Check(first.FlagPoint(112, new(11, 11)) == new RoutePoint(12, 12), "on the map: the area whose anchor is nearest the player");
    // Reviewer C1: "Here" and later legs in a zone have no Entry; a pointless stop still flags the zone's aetheryte.
    var here = HuntRoutePlanner.Plan(Input(new(12, 112, new(30, 30)), [Stop("none", 12)]), Ample).Legs[0];
    Check(here.Fare == RouteFare.Here && here.Entry is null && here.FlagPoint(112, new(30, 30)) == new RoutePoint(10, 10), "Here: the zone's aetheryte");
    var two = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), [Stop("n1", 12), Stop("n2", 12)]), Ample);
    Check(two.Legs.Length == 2 && two.Legs[1].Entry is null && two.Legs.All(leg => leg.FlagPoint(0, null) == new RoutePoint(10, 10)), "two pointless stops: both the zone's aetheryte");
    var bare = new RouteStop("bare", 7, "bare", "Zone 12", 12, 999, [], false); // a map with no aetheryte
    var noFlag = HuntRoutePlanner.Plan(Input(new(10, 110, new(10, 10)), [bare]), Ample).Legs[0];
    Check(noFlag.Fallback is null && noFlag.FlagPoint(0, null) is null, "no points and no aetheryte: no flag (the plugin says so in chat)");
});

Case("P10 Medoid is a real point nearest all the others", () => {
    Check(HuntRoutePlanner.Medoid([new(1, 1), new(2, 2), new(3, 3), new(40, 40)]) == new RoutePoint(2, 2) ||
        HuntRoutePlanner.Medoid([new(1, 1), new(2, 2), new(3, 3), new(40, 40)]) == new RoutePoint(3, 3), "medoid");
    Check(HuntRoutePlanner.Medoid([new(5, 5)]) == new RoutePoint(5, 5), "single");
});

// ---- Phase 2: following one target (hysteresis) ----
HuntRoutePlan Scored(string key, double score) =>
    new([new(Stop(key, 10, (12, 12)), 0, null, RouteFare.Here, 0, 0)], [new("Region A", 0, 1)], [], 0, 0, 0, true, score);

Case("H1 a fresh plan replaces the kept one only when it is at least 20% and 300 cheaper", () => {
    Check(HuntRouteFollower.ClearlyBetter(Scored("f", 1600), Scored("k", 2000)), "20% and 400: better");
    Check(!HuntRouteFollower.ClearlyBetter(Scored("f", 1601), Scored("k", 2000)), "just under 20%: kept");
    Check(!HuntRouteFollower.ClearlyBetter(Scored("f", 790), Scored("k", 1000)), "21% but only 210: kept");
    Check(!HuntRouteFollower.ClearlyBetter(Scored("f", 2500), Scored("k", 3000)), "500 but under 20%: kept");
    Check(HuntRouteFollower.ClearlyBetter(Scored("f", 2400), Scored("k", 3000)), "600 and exactly 20%: better");
});

Case("H2 the first plan starts following; a small gain keeps the target; a clear gain switches it", () => {
    var follower = new HuntRouteFollower();
    var plan = follower.Choose(Scored("a", 1000), null, RouteChange.None, out var change);
    Check(follower.Current == "a" && change == RouteChange.Start && plan.Legs[0].Stop.Key == "a", "start: " + change);
    plan = follower.Choose(Scored("b", 900), Scored("a", 1000), RouteChange.Zone, out change);
    Check(follower.Current == "a" && change == RouteChange.None && plan.Legs[0].Stop.Key == "a", "kept on a small gain");
    plan = follower.Choose(Scored("b", 500), Scored("a", 1000), RouteChange.Quote, out change);
    Check(follower.Current == "b" && change == RouteChange.Quote && plan.Legs[0].Stop.Key == "b", "switched on a clear gain: " + change);
    plan = follower.Choose(Scored("b", 500), Scored("b", 500), RouteChange.Bill, out change);
    Check(follower.Current == "b" && change == RouteChange.None, "the same target is no change");
});

Case("H3 a finished target moves on; an empty bill clears", () => {
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("a", 1000), null, RouteChange.None, out _);
    follower.Choose(Scored("c", 1000), null, RouteChange.Bill, out var change);
    Check(follower.Current == "c" && change == RouteChange.Finished, "finished: " + change);
    follower.Choose(HuntRoutePlan.Empty, null, RouteChange.Bill, out change);
    Check(follower.Current is null && change == RouteChange.Cleared, "cleared: " + change);
});

Case("H4 a pin always wins, and lapses when that target is done", () => {
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("a", 1000), null, RouteChange.None, out _);
    int version = follower.Version;
    follower.Pin("z");
    Check(follower.Pinned == "z" && follower.Version > version, "pinned");
    follower.Choose(Scored("a", 100), Scored("z", 5000), RouteChange.Pin, out var change);
    Check(follower.Current == "z" && change == RouteChange.Pin, "a pin beats a much cheaper plan: " + change);
    follower.Choose(Scored("a", 100), Scored("z", 5000), RouteChange.Quote, out change);
    Check(follower.Current == "z" && change == RouteChange.None, "the pin holds on later plans");
    follower.Choose(Scored("a", 100), null, RouteChange.Bill, out change);
    Check(follower.Current == "a" && follower.Pinned is null && change == RouteChange.Finished, "the pin lapses when done: " + change);
});

Case("H5 a skip drops the target; a skip clears a pin on it; restore brings skipped targets back", () => {
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("a", 1000), null, RouteChange.None, out _);
    follower.Pin("a");
    follower.Skip("a");
    Check(follower.Pinned is null && follower.Skipped.Contains("a"), "skipped and unpinned");
    follower.Choose(Scored("b", 1000), null, RouteChange.Skip, out var change);
    Check(follower.Current == "b" && change == RouteChange.Skip, "moved on by the skip: " + change);
    int version = follower.Version;
    follower.RestoreSkipped();
    Check(follower.Skipped.Count == 0 && follower.Version > version, "restored");
    version = follower.Version;
    follower.RestoreSkipped();
    Check(follower.Version == version, "restoring nothing changes nothing");
});

Case("H6 leaving the target's map after reaching it releases the target; leaving before does not", () => {
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("a", 1000), null, RouteChange.None, out _);
    Check(!follower.Observe(200, 110) && follower.Current == "a", "not there yet");
    Check(!follower.Observe(110, 110), "arrived");
    Check(!follower.Observe(0, 110) && follower.Current == "a", "no map (between areas) is not leaving");
    int version = follower.Version;
    Check(follower.Observe(300, 110) && follower.Current is null && follower.Version > version, "left after arriving: released");
    follower.Choose(Scored("a", 1000), null, RouteChange.Zone, out var change);
    Check(follower.Current == "a" && change == RouteChange.Zone, "the next plan starts afresh: " + change);
    Check(!follower.Observe(300, 110), "a new target needs a new arrival");
    follower.Reset();
    Check(follower.Current is null && follower.Pinned is null && follower.Skipped.Count == 0, "reset");
});

Case("H8 a new bill's targets are routed while the followed target is kept (Reviewer R5: same stop set)", () => {
    var before = new[] { Stop("a11", 11, (11, 11)), Stop("a12", 12, (12, 12)) };
    var follower = new HuntRouteFollower();
    var first = HuntRoutePlanner.Plan(Input(new(11, 111, new(10, 10)), before), Ample);
    follower.Choose(first, null, RouteChange.None, out _);
    Check(follower.Current == "a11", "following a11");
    var after = Input(new(11, 111, new(10, 10)), [.. before, Stop("b21", 21, (12, 12)), Stop("b22", 22, (12, 12)), Stop("a10", 10, (12, 12))]);
    var fresh = HuntRoutePlanner.Plan(after, Ample);
    var kept = HuntRoutePlanner.PlanFrom(after, follower.Current!, Ample)!;
    Check(kept.Legs.Length == 5 && fresh.Legs.Length == 5, "both plans cover the same five stops");
    Check(kept.Score > first.Score, "the kept plan is re-priced on the new stop set");
    var plan = follower.Choose(fresh, kept, RouteChange.Bill, out var change);
    Check(follower.Current == "a11" && change == RouteChange.None, "the target is kept: " + change);
    Check(plan.Legs.Select(l => l.Stop.Key).Order().SequenceEqual(["a10", "a11", "a12", "b21", "b22"]), "and the new bill's targets are in the route: " + Order(plan));
});

// The cheapest-first route as travelled over territories (one stop each, no aetheryte choice): each time the cheapest
// teleport from where you are; equal fares by territory (the synthetic zones are named "Zone <territory>").
int Travelled(uint from, IEnumerable<uint> territories) {
    var left = territories.ToList();
    int gil = 0;
    while (left.Count > 0) {
        var next = left.OrderBy(t => world.Standard(from, t)!.Value).ThenBy(t => t).First();
        gil += world.Standard(from, next)!.Value;
        left.Remove(next);
        from = next;
    }
    return gil;
}

Case("H7 PlanFrom starts with the given target; 0.0.128.3: the rows after it are priced from where you stand, the gil is as travelled", () => {
    var stops = new[] { Stop("a10", 10, (12, 12)), Stop("a11", 11, (11, 11)), Stop("a12", 12, (12, 12)), Stop("b22", 22, (12, 12)), Stop("b21", 21, (12, 12)) };
    var input = Input(new(11, 111, new(10, 10)), stops);
    var fresh = HuntRoutePlanner.Plan(input, Ample);
    var same = HuntRoutePlanner.PlanFrom(input, fresh.Legs[0].Stop.Key, Ample)!;
    Check(Order(same) == Order(fresh) && Math.Abs(same.Score - fresh.Score) < 1e-6, $"from the best first stop: the same route ({same.Score:F1} vs {fresh.Score:F1})");
    Check(same.Groups.Length == fresh.Groups.Length && same.Groups.Sum(g => g.Stops) == 5, "groups joined");
    var pinned = HuntRoutePlanner.PlanFrom(input, "b21", Ample)!;
    Check(pinned.Legs[0].Stop.Key == "b21" && pinned.Legs.Select(l => l.Stop.Key).Order().SequenceEqual(stops.Select(s => s.Key).Order()), "b21 first, every stop once: " + Order(pinned));
    Check(pinned.Score > fresh.Score, "a worse start costs more");
    // 0.0.128.3 (Reviewer 1, #107): the page shows this plan while b21 is kept, so the rows after it read from 11, where the
    // player stands (Here, then 22 104, 10 140, 12 140), not from 21. Its gil is the trip as travelled: 21, then the cheapest
    // from each zone in turn.
    Check(Order(pinned) == "b21 a11 b22 a10 a12", "after the pin, cheapest from 11: " + Order(pinned));
    Check(pinned.Legs.Skip(1).Select(leg => leg.Gil).SequenceEqual([0, 104, 140, 140]), "the rows' fares from 11: " + string.Join(" ", pinned.Legs.Select(l => l.Gil)));
    int trip = world.Standard(11, 21)!.Value + Travelled(21, [10, 11, 12, 22]);
    Check(pinned.Gil == trip, $"gil as travelled {trip}, got {pinned.Gil}");
    Check(HuntRoutePlanner.PlanFrom(input, "gone", Ample) is null, "an unknown target has no plan");
    Check(HuntRoutePlanner.PlanFrom(Input(new(10, 110, null), [Stop("x99", 99, (12, 12)), Stop("a12", 12, (12, 12))]), "x99", Ample) is null, "an unroutable target has no plan");
    Check(fresh.Score > 0, "plans carry their score");
});

HuntRouteSiteState? Presence(string json) { using var document = System.Text.Json.JsonDocument.Parse(json); return HuntRoutePresence.Parse(document.RootElement); }

Case("H9 presence huntRoute: the switch and the /hunts preferences are read strictly (Reviewer R1, A3)", () => {
    var absent = Presence("{\"ok\":true}")!;
    Check(absent.Website is null && absent.Preferences is null, "no huntRoute: no switch (0.0.122 keeps the member's setting)");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"website\"}}")!.Website == true, "website");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\"}}")!.Website == false, "game");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"other\"}}")!.Website == true, "an unknown planner is the safe side, website");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":2,\"planner\":\"game\"}}") is null, "another schema: unread, keep what we had");
    Check(Presence("{\"huntRoute\":{\"planner\":\"game\"}}") is null && Presence("{\"huntRoute\":7}") is null, "malformed: unread");
    var full = Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":3735928559012,\"pin\":\"6:2:3:1234\","
        + "\"skipped\":[\"9:1:0:2001\",\"9:1:0:2001\"],\"deferred\":[\"21:1000000:4:1000000\"]}}}")!;
    Check(full.Preferences is { Revision: 3735928559012, Pin: "6:2:3:1234" } p && p.Skipped.SequenceEqual(["9:1:0:2001"]) && p.Deferred.SequenceEqual(["21:1000000:4:1000000"]), "preferences, duplicates dropped");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":1,\"pin\":null}}}")!.Preferences is { Pin: null, Skipped.Length: 0 }, "no pin, no lists");
    foreach (var bad in new[] { "\"6:2:5:1\"", "\"6:02:3:1\"", "\"6:2:3\"", "\"a:2:3:1\"", "\"6:2:3:12345678901\"", "7" })
        Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":1,\"skipped\":[" + bad + "]}}}") is null, "bad key " + bad);
    bool Field(string fields) => Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"reportFields\":" + fields + "}}")!.SkipFateField;
    Check(Field("[\"skipFateTargets\"]") && Field("[1,null,\"x\",\"skipFateTargets\"]") && !full.SkipFateField && !absent.SkipFateField, "the optional report fields (#1479)");
    Check(new[] { "[]", "null", "7", "{}", "\"skipFateTargets\"", "[\"skipfatetargets\"]", "[[\"skipFateTargets\"]]" }.All(fields => !Field(fields)), "anything else names no field, and the rest is still read");
    var many = string.Join(",", Enumerable.Range(1, 111).Select(i => $"\"1:{i}:0:1\""));
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":1,\"skipped\":[" + many + "]}}}") is null, "over 110 keys: unread");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":-1}}}") is null, "negative revision");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":4503599627370496}}}") is null, "a revision above 2^52-1");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":\"7\"}}}") is null, "a string revision");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":null}}")!.Preferences is null, "null preferences: keep the last");
    Check(full.Preferences is { PinStamp: null, SkipStamp: null }, "no stamps: null");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":1,\"pinStamp\":1765000000000,\"skipStamp\":0}}}")!.Preferences
        is { PinStamp: 1765000000000, SkipStamp: 0 }, "stamps read");
    Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":1,\"pinStamp\":null,\"skipStamp\":null}}}")!.Preferences
        is { PinStamp: null, SkipStamp: null }, "null stamps: none");
    foreach (var bad in new[] { "-1", "4503599627370496", "\"7\"", "1.5", "true" })
        foreach (var field in new[] { "pinStamp", "skipStamp" })
            Check(Presence("{\"huntRoute\":{\"schemaVersion\":1,\"planner\":\"game\",\"preferences\":{\"revision\":1,\"" + field + "\":" + bad + "}}}") is null, $"bad {field} {bad}");
});

Case("H10 the /hunts preferences reach the follower when their revision changes; only what changed on the Site applies", () => {
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("a", 1000), null, RouteChange.None, out _);
    int version = follower.Version;
    Check(follower.ApplySite(new(5, null, [], [])) == RouteChange.None && follower.Version == version, "the same state (first presence): nothing to do");
    Check(follower.ApplySite(new(6, "z", [], [])) == RouteChange.Pin && follower.Pinned == "z" && follower.Version > version, "a /hunts pin");
    Check(follower.ApplySite(new(6, null, ["z"], [])) == RouteChange.None && follower.Pinned == "z", "the same revision is not applied twice");
    Check(follower.ApplySite(new(7, null, ["b"], ["c"])) == RouteChange.Defer && follower.Pinned is null
        && follower.Skipped.SetEquals(["b", "c"]), "unpinned; skipped and deferred left out");
    Check(follower.ApplySite(new(8, null, ["b", "d"], ["c"])) == RouteChange.Skip && follower.Skipped.SetEquals(["b", "c", "d"]), "a /hunts skip");
    follower.Skip("e");
    Check(follower.Skipped.Contains("e"), "an in-game skip");
    Check(follower.ApplySite(new(9, null, ["b"], [])) == RouteChange.Defer && follower.Skipped.SetEquals(["b", "e"]), "c and d left the Site's lists and come back; the in-game skip e stays");
    follower.Reset();
    Check(follower.ApplySite(new(9, "q", [], [])) == RouteChange.Pin, "after a reset the Site's state is applied again");
    Check(follower.ApplySite(new(10, "q", ["q"], [])) == RouteChange.None && !follower.Skipped.Contains("q"), "a pinned key is never also skipped");
});

Case("H11 a Site revision with nothing new keeps in-game choices (Reviewer S1: a defer expiring keeps an in-game pin)", () => {
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("a", 1000), null, RouteChange.None, out _);
    follower.ApplySite(new(1, null, [], ["f"]));
    Check(follower.Skipped.SetEquals(["f"]), "a FATE target deferred on the Site");
    follower.Pin("x");
    follower.Skip("s");
    int version = follower.Version;
    Check(follower.ApplySite(new(2, null, [], [])) == RouteChange.Defer && follower.Pinned == "x" && follower.Skipped.SetEquals(["s"]),
        "the defer expires: f comes back, the in-game pin x and skip s stay");
    Check(follower.Version > version, "a re-plan for f");
    version = follower.Version;
    Check(follower.ApplySite(new(3, null, [], [])) == RouteChange.None && follower.Pinned == "x" && follower.Version == version, "a new revision with the same lists: nothing");
    Check(follower.ApplySite(new(4, "y", [], [])) == RouteChange.Pin && follower.Pinned == "y", "a new /hunts pin replaces the in-game pin (latest wins)");
    Check(follower.ApplySite(new(5, null, [], [])) == RouteChange.Skip && follower.Pinned is null, "clearing the /hunts pin clears that pin");
    follower.Pin("x");
    Check(follower.ApplySite(new(6, null, [], [])) == RouteChange.None && follower.Pinned == "x", "an unchanged null /hunts pin keeps an in-game pin");
    Check(follower.ApplySite(new(7, null, ["x"], [])) == RouteChange.Skip && follower.Pinned is null && follower.Skipped.Contains("x"), "skipping it on /hunts later unpins and skips it");
});

Case("H12 a new pinStamp or skipStamp applies a repeated /hunts choice over in-game choices (Reviewer P1: last action wins)", () => {
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("a", 1000), null, RouteChange.None, out _);
    Check(follower.ApplySite(new(1, "p", ["s"], ["d"], 10, 20)) == RouteChange.Pin && follower.Pinned == "p" && follower.Skipped.SetEquals(["s", "d"]), "the first Site state");
    follower.Pin("q");
    int version = follower.Version;
    Check(follower.ApplySite(new(2, "p", ["s"], ["d"], 10, 20)) == RouteChange.None && follower.Pinned == "q" && follower.Version == version,
        "a new revision with the same stamps (a defer timer, say): the in-game pin q stays");
    Check(follower.ApplySite(new(3, "p", ["s"], ["d"], 11, 20)) == RouteChange.Pin && follower.Pinned == "p", "p pinned again on /hunts: it replaces the in-game pin");
    version = follower.Version;
    Check(follower.ApplySite(new(4, "p", ["s"], ["d"], 12, 20)) == RouteChange.None && follower.Pinned == "p" && follower.Version == version, "pinned again while it is the pin: nothing to re-plan");
    follower.Pin("q");
    Check(follower.ApplySite(new(5, null, ["s"], ["d"], 13, 20)) == RouteChange.Skip && follower.Pinned is null, "a /hunts clear (auto) clears the in-game pin too");
    follower.Pin("q");
    Check(follower.ApplySite(new(6, null, ["s"], ["d"], 13, 20)) == RouteChange.None && follower.Pinned == "q", "the same pinStamp and pin: the in-game pin stays (S1)");
    follower.RestoreSkipped();
    follower.Skip("e");
    Check(follower.ApplySite(new(7, null, ["s"], ["d"], 13, 20)) == RouteChange.None && follower.Skipped.SetEquals(["e"]), "the same skipStamp: an in-game restore stays");
    Check(follower.ApplySite(new(8, null, ["s"], ["d"], 13, 21)) == RouteChange.Skip && follower.Skipped.SetEquals(["s", "d", "e"]),
        "skipped again on /hunts: s and d are left out again; the in-game skip e stays");
    Check(follower.ApplySite(new(9, null, ["s", "q"], ["d"], 13, 22)) == RouteChange.Skip && follower.Pinned is null && follower.Skipped.Contains("q"),
        "a re-applied skip list that holds the in-game pin q unpins it");
    Check(follower.ApplySite(new(9, "z", [], [], 14, 22)) == RouteChange.Pin && follower.Pinned == "z", "a stamp change counts even if a Site bug repeats the revision");
    follower.Reset();
    Check(follower.ApplySite(new(9, null, ["s"], [], 14, 22)) == RouteChange.Skip && follower.Skipped.SetEquals(["s"]), "after a reset the Site's state is applied again");
});

// ---- 0.0.123: the plan report, revisions and the hand-back (design v3, C2, Site agreement df90d714) ----
HuntRoutePlan ReportPlan(params RouteStop[] stops) => new(stops.Select((stop, i) => new RouteLeg(stop, 0, null, RouteFare.Here, 0, 10)).ToArray(),
    [new("Region A", 120, stops.Length), new("Region B", 0, 0)], [], 120, 0, 64.6, true, 900);
// One point for the first leg (none without coordinates), nothing for the others.
RouteShownPoint?[] At(HuntRoutePlan plan, double? x = null, double? y = null) =>
    [.. plan.Legs.Select((_, i) => i == 0 && x is { } px && y is { } py ? new RouteShownPoint(new(px, py), RoutePointWhy.Area) : null)];
RouteStop KeyStop(string key, params string[] shared) => new(key, 7, key, "Zone", 956, 695, [new(21.44, 13.05)], false, shared.Length == 0 ? null : [key, .. shared]);

Case("T1 the report body is the Site's exact shape: order with shared keys, skips outside it, estimate, rounded flag", () => {
    var plan = ReportPlan(KeyStop("6:2:3:1234", "9:0:1:1234"), KeyStop("6:2:4:1240"));
    var body = HuntRouteReport.Build(1765034567890, HuntRouteReason.Finished, "2026.11.25.0000.0000", plan, false,
        ["7:1:0:1500", "6:2:4:1240", "7:1:0:1500"], At(plan, 21.44, 13.05))!;
    Check(Encoding.UTF8.GetString(body.Json) == """{"schemaVersion":1,"planRevision":1765034567890,"reason":"finished","gameVersion":"2026.11.25.0000.0000","target":{"key":"6:2:3:1234","territoryId":956,"mapId":695,"mapX":21.4,"mapY":13.1,"pinned":false},"order":["6:2:3:1234","9:0:1:1234","6:2:4:1240"],"points":[[695,21.4,13.1,"area"],[695,21.4,13.1,"area"],null],"skipped":["7:1:0:1500"],"estimate":{"gil":120,"seconds":65,"regionChanges":1}}""",
        Encoding.UTF8.GetString(body.Json));
    var again = HuntRouteReport.Build(1765034567891, HuntRouteReason.Bill, "2026.11.25.0000.0000", plan with { Gil = 999 }, false, ["7:1:0:1500"], At(plan, 21.44, 13.05))!;
    Check(again.Signature == body.Signature, "the revision, reason and estimate are not in the signature");
    var pinned = HuntRouteReport.Build(1765034567892, HuntRouteReason.Pin, "2026.11.25.0000.0000", plan, true, [], At(plan, 21.44, 13.05))!;
    Check(pinned.Signature != body.Signature && Encoding.UTF8.GetString(pinned.Json).Contains("\"pinned\":true") && !Encoding.UTF8.GetString(pinned.Json).Contains("skipped"), "pinned, no skipped field when none");
    var empty = HuntRouteReport.Build(5, HuntRouteReason.Cleared, "2026.11.25.0000.0000", HuntRoutePlan.Empty, false, [], [])!;
    Check(Encoding.UTF8.GetString(empty.Json) == """{"schemaVersion":1,"planRevision":5,"reason":"cleared","gameVersion":"2026.11.25.0000.0000","target":null,"order":[]}""", "cleared: no target, empty order");
    foreach (var setting in new[] { true, false }) {
        var told = HuntRouteReport.Build(5, HuntRouteReason.Cleared, "2026.11.25.0000.0000", HuntRoutePlan.Empty, false, [], [], skipFate: setting)!;
        Check(Encoding.UTF8.GetString(told.Json) == Encoding.UTF8.GetString(empty.Json)[..^1] + ",\"skipFateTargets\":" + (setting ? "true}" : "false}") && told.SkipFate == setting, "the setting (#1479) as true or false");
    }
    var noFlag = HuntRouteReport.Build(6, HuntRouteReason.Start, "2026.11.25.0000.0000", plan, false, [], At(plan))!;
    Check(Encoding.UTF8.GetString(noFlag.Json).Contains("\"mapX\":0,\"mapY\":0"), "no flag point: 0, inside the Site's 0-100 range");
});

Case("T2 a report outside the contract is not built: 111 keys, a zero target id, a bad build, a bad revision; the fullest body fits 8192", () => {
    var many = Enumerable.Range(1, 111).Select(i => KeyStop($"21:{1000000 - i}:4:{1000000 - i}")).ToArray();
    Check(HuntRouteReport.Build(1, HuntRouteReason.Start, "2026.11.25.0000.0000", ReportPlan(many), false, [], At(ReportPlan(many))) is null, "111 order keys");
    Check(HuntRouteReport.Build(1, HuntRouteReason.Start, "2026.11.25.0000.0000", ReportPlan(KeyStop("6:2:3:0")), false, [], [null]) is null, "targetId 0");
    Check(HuntRouteReport.Build(1, HuntRouteReason.Start, "2026.11.25", ReportPlan(KeyStop("6:2:3:1")), false, [], [null]) is null, "bad game version");
    Check(HuntRouteReport.Build(0, HuntRouteReason.Start, "2026.11.25.0000.0000", ReportPlan(KeyStop("6:2:3:1")), false, [], [null]) is null, "revision 0");
    var full = HuntRouteReport.Build(HuntRouteReport.MaximumSafeInteger, HuntRouteReason.Finished, "2026.11.25.0000.0000",
        ReportPlan(many[..110]) with { Gil = 10_000_000, Seconds = 864_000 }, true,
        Enumerable.Range(1, 110).Select(i => $"21:{1000000 + i}:4:{1000000 + i}"), At(ReportPlan(many[..110]), 40.9, 40.9), skipFate: false);
    Check(full is not null && full.Json.Length <= HuntRouteReport.MaximumBytes, "fullest body: " + full?.Json.Length);
});

Case("T2b points (#1382): one for each key, with its reason, and nothing the Site would refuse", () => {
    const string build = "2026.11.25.0000.0000";
    RouteStop Stop(string key, uint map, RoutePoint[] points, bool fate = false, params string[] shared) =>
        new(key, 7, key, "Zone", 956, map, points, fate, shared.Length == 0 ? null : [key, .. shared]);
    var gate = new RouteAetheryte(1, 956, 697, new(30.04, 9.96), "Gate");
    RoutePoint[] two = [new(10, 10), new(10.5, 10), new(10.2, 10.4), new(30, 30), new(30.5, 30)];
    RouteLeg Leg(RouteStop stop, RouteAetheryte? entry = null, RouteAetheryte? back = null) => new(stop, 0, entry, RouteFare.Here, 0, 10, back);
    RouteLeg[] legs = [Leg(Stop("1:1:0:11", 695, two, false, "2:1:0:11")), Leg(Stop("1:1:1:12", 696, [new(5.55, 6.66)], true)),
        Leg(Stop("1:1:2:13", 697, []), gate), Leg(Stop("1:1:3:14", 697, []), null, gate), Leg(Stop("1:1:4:15", 698, []))];
    var plan = new HuntRoutePlan(legs, [new("Region A", 0, 5)], [Stop("3:1:0:16", 699, two)], 0, 0, 50, true, 5);
    RouteShownPoint?[] shown = [.. legs.Select(leg => leg.Shown(0, null))];
    Check(shown.Select(point => point?.Why).SequenceEqual([RoutePointWhy.Area, RoutePointWhy.Fate, RoutePointWhy.Aetheryte, RoutePointWhy.Aetheryte, null]), "reasons");
    Check(Enum.GetValues<RoutePointWhy>().Select(HuntRouteReport.Word).SequenceEqual(["area", "fate", "aetheryte"]), "no reason stands for a position this PC read");
    Check(legs.Select((leg, i) => leg.FlagPoint(695, new(29, 29)) == leg.Shown(695, new(29, 29))?.Point).All(same => same), "the reported point is the flag's own point");
    Check(ReferenceEquals(HuntSpawnArea.Of(two), HuntSpawnArea.Of(two)) && HuntSpawnArea.Of(two).SequenceEqual(HuntSpawnArea.Areas(two)), "a list's areas are worked out once");
    Check(legs[0].Shown(695, new(29, 29))!.Point.X >= 30 && legs[0].Shown(1, new(29, 29))!.Point.X < 11, "on its map the area nearest you, elsewhere the largest");
    string Points(HuntRouteReportBody? body) => JsonDocument.Parse(body!.Json).RootElement.TryGetProperty("points", out var points) ? points.GetRawText() : "absent";
    var sent = HuntRouteReport.Build(1, HuntRouteReason.Start, build, plan, false, [], shown)!;
    Check(sent.Points && Points(sent) == """[[695,10,10,"area"],[695,10,10,"area"],[696,5.6,6.7,"fate"],[697,30,10,"aetheryte"],[697,30,10,"aetheryte"],null,null]""", "points: " + Points(sent));
    Check(sent.Order.Length == 7 && sent.Order[6] == "3:1:0:16", "an unrouted key is listed and has no point");
    var other = HuntRouteReport.Build(2, HuntRouteReason.Start, build, plan, false, [], [new(new(12.34, 20), RoutePointWhy.Area), .. shown[1..]])!;
    Check(Points(other).StartsWith("""[[695,12.3,20,"area"],[695,12.3,20,"area"],[696""", StringComparison.Ordinal), "a key that shares the stop has the same point");
    Check(Encoding.UTF8.GetString(other.Json).Contains("\"mapX\":12.3,\"mapY\":20,"), "the target's own coordinates are its point's");
    var none = HuntRouteReport.Build(3, HuntRouteReason.Start, build, plan, false, [], [null, .. shown[1..]])!;
    Check(Points(none).StartsWith("[null,null,[696", StringComparison.Ordinal) && Encoding.UTF8.GetString(none.Json).Contains("\"mapX\":0,\"mapY\":0"), "no flag: 0 and null together");
    var outside = HuntRouteReport.Build(3, HuntRouteReason.Start, build, plan, false, [], [new(new(0.4, 20), RoutePointWhy.Area), new(new(double.NaN, 3), RoutePointWhy.Fate), .. shown[2..]])!;
    Check(Points(outside).StartsWith("[null,null,null,[697", StringComparison.Ordinal) && Encoding.UTF8.GetString(outside.Json).Contains("\"mapX\":0,\"mapY\":0"), "a point outside every map is never sent");
    Check(sent.Signature != other.Signature && sent.Signature == HuntRouteReport.Build(9, HuntRouteReason.Zone, build, plan, false, [], shown)!.Signature, "a changed point changes the signature; a new revision doesn't");
    var moved = HuntRouteReport.Build(4, HuntRouteReason.Start, build, plan, false, [], [shown[0], new(new(5, 6), RoutePointWhy.Fate), .. shown[2..]])!;
    Check(moved.Signature != sent.Signature, "a later leg's changed point too");
    var plain = HuntRouteReport.Build(5, HuntRouteReason.Start, build, plan, false, [], shown, withPoints: false)!;
    Check(!plain.Points && Points(plain) == "absent" && plain.Signature != sent.Signature, "without points for a Site that refused them");
    Check(HuntRouteReport.Build(6, HuntRouteReason.Start, build, plan, false, [], shown[1..]) is null, "one point for each leg, or no report");
    Check(Points(HuntRouteReport.Build(7, HuntRouteReason.Cleared, build, HuntRoutePlan.Empty, false, [], [])) == "absent", "no target: no points");
    // The largest report: 110 keys and 110 skips of the longest form. With points it passes the limit, so they are left out.
    RouteStop Long(int i) => KeyStop($"21:10000000:4:{4294967000 + i}");
    var big = ReportPlan(Enumerable.Range(1, 110).Select(Long).ToArray());
    string[] skips = [.. Enumerable.Range(111, 110).Select(i => $"21:10000000:4:{4294967000L + i}")];
    RouteShownPoint?[] all = [.. big.Legs.Select(leg => leg.Shown(0, null))];
    var full = HuntRouteReport.Build(8, HuntRouteReason.Start, build, big, false, skips, all);
    var half = HuntRouteReport.Build(8, HuntRouteReason.Start, build, big, false, [], all);
    Check(full is { Points: false } && full.Json.Length <= HuntRouteReport.MaximumBytes && full.Order.Length == 110, "too large with points: sent without them, " + full?.Json.Length);
    Check(half is { Points: true } && half.Json.Length <= HuntRouteReport.MaximumBytes, "110 keys with points fit, " + half?.Json.Length);
});

Case("T2c the current target's point stays where its flag was put (#1382)", () => {
    RouteShownPoint a = new(new(10, 10), RoutePointWhy.Area), b = new(new(30, 30), RoutePointWhy.Area), s = new(new(12, 13), RoutePointWhy.Fate);
    var shown = new HuntRouteShownFlag();
    Check(shown.For("k") is null, "nothing yet");
    shown.Planned("k", a);
    Check(shown.For("k") == a && shown.For("other") is null, "a plan names it");
    shown.Planned("k", b);
    Check(shown.For("k") == b, "no flag yet: a new plan names it anew");
    shown.Flagged("k", a);
    shown.Planned("k", b);
    Check(shown.For("k") == a, "flagged: a new plan with the same target keeps the flag's place");
    shown.Flagged("k", s);
    Check(shown.For("k") == s, "the next flag moves it");
    shown.Planned("n", b);
    Check(shown.For("n") == b && shown.For("k") is null, "another target starts anew");
    shown.Planned("n", a);
    Check(shown.For("n") == a, "and is not held before its own flag");
    shown.Flagged("p", s);
    shown.Planned("p", a);
    Check(shown.For("p") == s, "a clicked target's flag holds through the plan it causes");
    shown.Clear();
    Check(shown.For("p") is null, "cleared");
});

Case("T2d the points the Site did not use (#1382): read for the logs only; anything malformed counts as none", () => {
    HuntRoutePointReplaced[] Read(string json, int order = 3) => HuntRouteReport.Replaced(JsonDocument.Parse(json).RootElement, order);
    Check(Read("""{"ok":true,"planRevision":4,"pointsReplaced":[{"index":1,"why":"map"},{"index":2,"why":"range"}]}""")
        .SequenceEqual([new(1, "map"), new(2, "range")]), "both reasons");
    Check(Read("""{"ok":true,"planRevision":4}""").Length == 0 && Read("""{"ok":true,"planRevision":4,"pointsReplaced":[]}""").Length == 0, "absent or empty");
    foreach (var bad in (string[])["""{"pointsReplaced":7}""", """{"pointsReplaced":[1]}""", """{"pointsReplaced":[{"index":3,"why":"map"}]}""", """{"pointsReplaced":[{"index":-1,"why":"map"}]}""",
        """{"pointsReplaced":[{"index":"1","why":"map"}]}""", """{"pointsReplaced":[{"index":1,"why":"else"}]}""", """{"pointsReplaced":[{"index":1}]}""", "[]",
        """{"pointsReplaced":[{"index":0,"why":"map"},{"index":0,"why":"map"},{"index":0,"why":"map"},{"index":0,"why":"map"}]}"""])
        Check(Read(bad).Length == 0, "malformed: " + bad);
    Check(HuntRouteReport.Acknowledged(JsonDocument.Parse("""{"ok":true,"planRevision":4,"pointsReplaced":7}""").RootElement) == 4, "the acknowledgement stands");
});

Case("T3 revisions, reasons and the acknowledgement", () => {
    Check(HuntRouteReport.NextRevision(0, 1765034567890) == 1765034567890 && HuntRouteReport.NextRevision(1765034567890, 1765034567000) == 1765034567891,
        "max(previous + 1, Unix ms): a clock step back still rises");
    Check(HuntRouteReport.Reason(RouteChange.Finished, RouteChange.Bill) == HuntRouteReason.Finished
        && HuntRouteReport.Reason(RouteChange.None, RouteChange.Quote) == HuntRouteReason.Quote
        && HuntRouteReport.Reason(RouteChange.None, RouteChange.None) == HuntRouteReason.Bill
        && HuntRouteReport.Word(HuntRouteReason.Contact) == "contact", "reasons");
    long? Ack(string json) => HuntRouteReport.Acknowledged(JsonDocument.Parse(json).RootElement);
    Check(Ack("""{"ok":true,"planRevision":42}""") == 42, "ack");
    Check(Ack("""{"ok":false,"planRevision":42}""") is null && Ack("""{"ok":true}""") is null && Ack("""{"ok":true,"planRevision":"42"}""") is null
        && Ack("""{"ok":true,"planRevision":0}""") is null, "not acks");
});

Case("T4 hand-back: lost flags locally; back holds the poll and applies no hunt_map until the contact report is acked", () => {
    var hand = new HuntRouteHandBack();
    hand.Lost();
    Check(!hand.LocalFlags && hand.Accept(null) && hand.Accept(5), "off: today's website flow");
    hand.Start();
    Check(!hand.Accept(10) && hand.Accept(null), "nothing sent yet: no plan's flags, clicks as today");
    hand.Sent(9, contact: false);
    hand.Sent(10, contact: false);
    hand.Acknowledged(10);
    Check(!hand.LocalFlags && !hand.HoldPoll && hand.Accept(10) && hand.Accept(null) && !hand.Accept(9), "in contact: only the newest acked plan's flags, and clicks");
    // Reviewer D2: the Site queues R2's hunt_map before answering, so the poll may bring it before the ack is applied.
    hand.Sent(11, contact: false);
    Check(hand.Accept(11) && hand.Accept(10) && !hand.Accept(9) && !hand.Accept(12), "R2 sent, not yet acked: its flag is shown; older than acked, or never sent, is not");
    hand.Acknowledged(11);
    Check(hand.Accept(11) && !hand.Accept(10), "R2 acked: R1's flag no longer");
    hand.Lost();
    Check(hand.LocalFlags && !hand.Accept(11) && !hand.Accept(null), "lost: the plugin flags; no hunt_map");
    Check(hand.Back() && hand.LocalFlags && hand.HoldPoll && !hand.Accept(null) && !hand.Accept(11), "back: still local, poll held, nothing applied");
    Check(!hand.Back(), "back only once");
    hand.Acknowledged(11);
    Check(hand.HoldPoll, "an ack before the contact report went out does not end the hand-back");
    hand.Sent(12, contact: true);
    hand.Acknowledged(11);
    Check(hand.HoldPoll, "an older ack does not end it");
    hand.Lost();
    Check(hand.Back(), "a second drop during the hand-back");
    hand.Sent(13, contact: true);
    hand.Acknowledged(13);
    Check(!hand.LocalFlags && !hand.HoldPoll && hand.Accept(13) && !hand.Accept(12) && !hand.Accept(11) && hand.Accept(null), "acked: the website flags again, newest plan only");
    hand.Leave();
    Check(!hand.LocalFlags && hand.Accept(1) && hand.Acked is null, "left (403 HUNT_ROUTE_DISABLED): today's flow");
});

// 0.0.124: 0.0.123 TEST step 10 (12-06 21:32Z). The last presence answered about 13 s before the drop, and the kill came
// about 45 s into it: the 30 s permission lease had lapsed, so the game placed no flag of its own. Clocks are milliseconds
// from that presence. The game's route flags (PluginHuntRoute.cs HuntRouteFlagsAllowed) read AutomaticHuntRouteFlags with
// held = the hand-back's LocalFlags.
Case("T6 a kill 45 s into a drop: the game still flags its route on the last decision received (0.0.123 step 10)", () => {
    var issued = new DateTime(2026, 12, 6, 21, 32, 3, DateTimeKind.Utc);
    string AuthorityJson(string? automatic) {
        var permissions = new System.Text.Json.Nodes.JsonObject();
        foreach (var key in PermissionAuthority.Keys) permissions[key] = new System.Text.Json.Nodes.JsonObject {
            ["scope"] = key == "marketContribution" ? "account" : "device", ["state"] = automatic is null ? "legacy" : "explicit",
            ["enabled"] = automatic is null ? null : System.Text.Json.Nodes.JsonValue.Create(key != "automaticHuntMaps" || automatic == "on"),
            ["generation"] = automatic is null ? null : "00000000-0000-4000-8000-000000000002",
            ["decidedAt"] = automatic is null ? null : issued.AddSeconds(-1).ToString("O") };
        var json = new System.Text.Json.Nodes.JsonObject { ["ok"] = true, ["permissionAuthority"] = new System.Text.Json.Nodes.JsonObject {
            ["revision"] = 1, ["deviceBinding"] = new System.Text.Json.Nodes.JsonObject { ["deviceId"] = "00000000-0000-4000-8000-000000000001",
                ["pairedAt"] = issued.AddDays(-1).ToString("O"), ["characterId"] = 100 },
            ["issuedAt"] = issued.ToString("O"), ["expiresAt"] = issued.AddSeconds(30).ToString("O"), ["permissions"] = permissions } };
        return json.ToJsonString();
    }
    PermissionAuthority Authority(string? automatic, long clock) {
        var authority = new PermissionAuthority();
        authority.Bind("paired-session:1", "00000000-0000-4000-8000-000000000001");
        Check(authority.Apply(AuthorityJson(automatic), issued, clock), "presence applied");
        return authority;
    }
    const long drop = 13_000, kill = 58_000;
    var on = Authority("on", 0);
    var hand = new HuntRouteHandBack();
    hand.Start();
    hand.Sent(1, contact: false);
    hand.Acknowledged(1);
    Check(on.AutomaticHuntRouteFlags(false, hand.LocalFlags, drop) && on.HuntReceiving(false, drop), "in contact, lease fresh: allowed");
    hand.Lost();
    Check(!on.Fresh(kill) && !on.HuntReceiving(false, kill), "the 0.0.123 gate at the kill: lease lapsed, no flag (the TEST failure)");
    Check(on.AutomaticHuntRouteFlags(false, hand.LocalFlags, kill), "0.0.124: contact lost, the last decision received allows the flag");
    Check(on.AutomaticHuntRouteFlags(false, hand.LocalFlags, kill + 600_000), "and through a long drop");
    Check(hand.Back() && on.AutomaticHuntRouteFlags(false, hand.LocalFlags, kill + 1), "contact back, before the new presence: still allowed while the hand-back waits");
    on.Invalidate();
    Check(!on.AutomaticHuntRouteFlags(false, hand.LocalFlags, kill + 2), "an answer from Gillions (refusal or bad response) ends it");
    var renewed = Authority("on", kill + 3);
    hand.Sent(2, contact: true);
    hand.Acknowledged(2);
    Check(!hand.LocalFlags && renewed.AutomaticHuntRouteFlags(false, hand.LocalFlags, kill + 4), "hand-back done: the fresh lease");
    Check(!renewed.AutomaticHuntRouteFlags(false, hand.LocalFlags, kill + 3 + 30_000), "in contact a lapsed lease still closes it (not held)");
    var rebound = Authority("on", 0);
    rebound.Bind("paired-session:2", "00000000-0000-4000-8000-000000000001");
    Check(!rebound.AutomaticHuntRouteFlags(false, true, 1), "a new pairing or character ends it");
    var off = Authority("off", 0);
    Check(off.HuntReceiving(false, 1) && !off.AutomaticHuntRouteFlags(true, false, 1) && !off.AutomaticHuntRouteFlags(true, true, kill),
        "explicit OFF: \"Show in FFXIV\" clicks still arrive, but the game never flags on its own (0.0.123 did)");
    var legacy = Authority(null, 0);
    Check(legacy.AutomaticHuntRouteFlags(true, true, kill) && !legacy.AutomaticHuntRouteFlags(false, true, kill)
        && !legacy.AutomaticHuntRouteFlags(true, false, kill), "legacy: the old setting decides; held only while the hand-back flags");
    // 0.0.129.6 (PP 12-19, W8): an unclicked live sighting reads Allows("automaticHuntMaps") (PluginHuntAwareness.HuntSightingAllowed).
    Check(!off.Allows("automaticHuntMaps", true, 1), "explicit OFF: clicks arrive (above) but no unclicked sighting");
    Check(renewed.Allows("automaticHuntMaps", false, kill + 4) && !renewed.Allows("automaticHuntMaps", false, kill + 3 + 30_000)
        && !on.Allows("automaticHuntMaps", false, drop), "explicit ON: allowed while the lease is fresh; lapsed or ended by an answer: none (fail closed)");
    Check(legacy.Allows("automaticHuntMaps", true, 1) && !legacy.Allows("automaticHuntMaps", false, 1), "legacy: the setting decides");
    // 0.0.125 (PP ruling 2) and 0.0.126 (lost kills, Reviewer B1): the Hunt journal's queued line. Plugin.HuntJournalEnabled:
    // AllowsHeld("personalHunts", held: true) && (LocalRetentionEnabled || Explicit("personalHunts") || HoldAdmitted), where
    // HoldAdmitted is retention off with HeldCustody("personalHunts") set (HuntBills.cs). Held while the decision is valid,
    // not only once contact is lost: a presence request can hang past the lease first. Uploads keep the fresh lease.
    bool Journal(PermissionAuthority a, bool retention, long clock) =>
        a.AllowsHeld("personalHunts", false, true, clock) && (retention || a.Explicit("personalHunts", clock) || a.HeldCustody("personalHunts") is not null);
    bool Upload(PermissionAuthority a, bool retention, long clock) =>
        a.Allows("personalHunts", false, clock) && (retention || a.Explicit("personalHunts", clock));
    var hunts = Authority("on", 0);
    Check(Journal(hunts, false, drop) && Upload(hunts, false, drop), "in contact: journalled and uploaded");
    Check(Journal(hunts, false, kill) && Journal(hunts, true, kill), "0.0.126: a kill 58 s into a drop is journalled, local retention on or off (0.0.124 wrote nothing)");
    Check(!Upload(hunts, false, kill) && !Upload(hunts, true, kill), "uploads unchanged: a lapsed lease sends nothing");
    // The custody the held kills are kept under: the lapse keeps it, a renewal of the same decision keeps it.
    var custody = hunts.HeldCustody("personalHunts");
    Check(custody is not null && hunts.HeldCustody("personalHunts") == custody && !hunts.Fresh(kill), "a lapsed lease keeps the custody");
    Check(hunts.Apply(AuthorityJson("on"), issued, kill) && hunts.HeldCustody("personalHunts") == custody, "a renewal of the same decision keeps the custody");
    hunts.Invalidate();
    Check(!Journal(hunts, true, kill + 1) && !hunts.AllowsHeld("personalHunts", false, true, kill + 1) && hunts.HeldCustody("personalHunts") is null,
        "an answer from Gillions ends it");
    Check(hunts.Apply(AuthorityJson("on"), issued, kill + 2) && hunts.HeldCustody("personalHunts") is { } after && after != custody,
        "after an answer from Gillions, even the same decision is a new custody (held kills are dropped, never written)");
    var huntsRebound = Authority("on", 0);
    var boundCustody = huntsRebound.HeldCustody("personalHunts");
    huntsRebound.Bind("paired-session:2", "00000000-0000-4000-8000-000000000001");
    Check(!Journal(huntsRebound, true, 1) && huntsRebound.HeldCustody("personalHunts") is null, "a new pairing or character ends it");
    Check(huntsRebound.Apply(AuthorityJson("on"), issued, 2) && huntsRebound.HeldCustody("personalHunts") != boundCustody,
        "the same decision under a new pairing is a new custody, even with no read between (ApplyPermissions binds then applies)");
    var legacyHunts = Authority(null, 0);
    Check(!Journal(legacyHunts, true, kill) && legacyHunts.HeldCustody("personalHunts") is null, "legacy: nothing held; with the old setting off, no line");
});

Case("T5 presence: acceptsReports false or not a boolean is read as website or refused", () => {
    HuntRouteSiteState? Read(string json) => HuntRoutePresence.Parse(JsonDocument.Parse(json).RootElement);
    Check(Read("""{"huntRoute":{"schemaVersion":1,"planner":"game","acceptsReports":true}}""")?.Website == false, "game");
    Check(Read("""{"huntRoute":{"schemaVersion":1,"planner":"game","acceptsReports":false}}""")?.Website == true, "no reports: website");
    Check(Read("""{"huntRoute":{"schemaVersion":1,"planner":"game","acceptsReports":"yes"}}""") is null, "not a boolean: untrusted");
    Check(HuntRoutePresence.Capabilities == "hunt_route_follow_v1,hunt_route_report_v1", "both capabilities");
});

// ---- Fixed route scenarios (PP 2026-12-06): real game geography, so the code review sees the route and the switches ----
// route-scenarios-v1.json is game data (MobHuntTarget, Map, TerritoryType, Aetheryte, MapMarker) read from client
// 2026.11.25 by the offline replay harness (build-evidence/hunt-route-replay-20261206). Fares are the pinned Site fixture
// above, spawn points the shipped file. Stops are built as HuntRouteInputFrom builds them; each step re-plans and chooses
// as PlanHuntRoute and ApplyHuntRoute do, after the follower's Observe, as FollowHuntRoute does.
var scenarioRoot = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "tests", "GillionsGameSync.HuntRouteTests", "route-scenarios-v1.json"))).RootElement;
var scenarioSpawns = JoinedSpawns();
var scenarioAetherytes = scenarioRoot.GetProperty("aetherytes").EnumerateArray().Select(a => new RouteAetheryte(a.GetProperty("id").GetUInt32(),
    a.GetProperty("territoryId").GetUInt32(), a.GetProperty("mapId").GetUInt32(), new(a.GetProperty("x").GetDouble(), a.GetProperty("y").GetDouble()),
    a.GetProperty("name").GetString()!)).ToArray();
HuntRouteInput Scenario(uint territory, uint map, (double X, double Y) at, params string[] keys) {
    var stops = new List<RouteStop>();
    var regions = new Dictionary<uint, string>();
    foreach (var key in keys) {
        var target = scenarioRoot.GetProperty("targets").GetProperty(key);
        uint targetId = uint.Parse(key.Split(':')[3]), mapId = target.GetProperty("mapId").GetUInt32();
        uint territoryId = target.GetProperty("territoryId").GetUInt32(), fateId = target.GetProperty("fateId").GetUInt32();
        regions[territoryId] = target.GetProperty("region").GetString()!;
        RoutePoint[] points = [];
        bool fateArea = false;
        if (fateId != 0 && scenarioSpawns.Fates.GetValueOrDefault(fateId) is { } fate && fate.MapId == mapId) { points = [fate.Area]; fateArea = true; }
        else if (scenarioSpawns.Targets.GetValueOrDefault(targetId) is { } spawn && spawn.MapId == mapId) points = spawn.Points;
        stops.Add(new(key, targetId, target.GetProperty("name").GetString()!, target.GetProperty("zone").GetString()!, territoryId, mapId, points, fateArea));
    }
    return new(new(territory, map, new(at.X, at.Y)), [.. stops], scenarioAetherytes, fares, 0, new HashSet<uint>(), new Dictionary<(uint, uint), uint>(), regions);
}
HuntRoutePlan Follow(HuntRouteFollower follower, HuntRouteInput input, RouteChange trigger, out RouteChange change) {
    var fresh = HuntRoutePlanner.Plan(input, Ample);
    var kept = (follower.Pinned ?? follower.Current) is { } key ? HuntRoutePlanner.PlanFrom(input, key, Ample) : null;
    return follower.Choose(fresh, kept, trigger, out change);
}
string Route(HuntRoutePlan plan) => string.Join(" > ", plan.Legs.Select(leg => $"{leg.Stop.Name} ({leg.Stop.Zone}, {leg.Fare} {leg.Gil})"));

Case("R1 the 12-06 19:08Z case: in Coerthas with Klythios open the route keeps Klythios; at Iq Br'aax it moves to Yak T'el and stays", () => {
    // From the owner's screenshots (14:08-14:10 local) and journal: Klythios (a FATE target) 1 left in Coerthas Central
    // Highlands at X 19.7 Y 26.0; Yak T'el open: Vawtsaral Br'aax 0/1, Killer Piranha 0/2, Ty'aitya 0/3. In Website mode the
    // website flagged Ty'aitya while the owner was still in Coerthas, then Vawtsaral Br'aax at the Iq Br'aax aetheryte.
    const string klythios = "0:30:4:150", piranha = "19:285:0:734", tyaitya = "19:285:1:727", vawtsaral = "20:293:1:732";
    var follower = new HuntRouteFollower();
    var plan = Follow(follower, Scenario(155, 53, (19.7, 26.0), klythios, piranha, tyaitya, vawtsaral), RouteChange.None, out var change);
    Console.WriteLine("  R1 in Coerthas: " + Route(plan));
    Check(follower.Current == klythios && change == RouteChange.Start && plan.Legs[0].Fare == RouteFare.Here, "Klythios first, by air: " + Route(plan));
    Check(plan.Legs.Skip(1).All(leg => leg.Stop.TerritoryId == 1189) && plan.Groups.Select(g => g.Label).SequenceEqual(["Coerthas", "Yok Tural"]),
        "then Yak T'el in one block: " + Route(plan));
    Check(!follower.Observe(53, 53), "on Klythios's map: arrived");
    // The owner teleports to Iq Br'aax with Klythios still open (its FATE was not up).
    Check(follower.Observe(859, 53) && follower.Current is null, "leaving Klythios's map after arriving releases it");
    var yakTel = Scenario(1189, 859, (15.8, 12.5), klythios, piranha, tyaitya, vawtsaral);
    plan = Follow(follower, yakTel, RouteChange.Zone, out change);
    Console.WriteLine("  R1 at Iq Br'aax: " + Route(plan));
    Check(change == RouteChange.Zone && plan.Legs[0].Stop.TerritoryId == 1189 && plan.Legs[0].Fare == RouteFare.Here, "a Yak T'el target, by air: " + Route(plan));
    Check(plan.Legs[^1].Stop.Key == klythios, "Klythios last: " + Route(plan));
    var first = follower.Current;
    Check(!follower.Observe(859, 859), "arrived");
    plan = Follow(follower, yakTel with { Start = new(1189, 859, new(18.0, 14.0)) }, RouteChange.None, out change);
    Check(follower.Current == first && change == RouteChange.None, "flying on does not switch the target: " + Route(plan));
    var left = new[] { klythios, piranha, tyaitya, vawtsaral }.Where(key => key != first).ToArray();
    plan = Follow(follower, Scenario(1189, 859, (18.0, 14.0), left), RouteChange.Bill, out change);
    Check(change == RouteChange.Finished && plan.Legs[0].Stop.TerritoryId == 1189, "the next target is in Yak T'el, not Coerthas: " + Route(plan));
});

Case("R2 cross-region bills from Thavnair: Thavnair first, then the cheapest teleport from there (0.0.128.3: Yanxia before Garlemald)", () => {
    // The design's example (DESIGN-LOCAL-HUNT-ROUTING 12-05): the old picker sent the owner from Thavnair to Namai for a
    // 617-gil teleport with hunts still open nearby. Thavnair's own targets still come first. Until 0.0.128.2 Ilsabard was
    // then finished as a block (Garlemald); the owner's 12-11 rule ("Cheapest from here", Forgejo #1274) takes Yanxia,
    // the cheaper teleport from Thavnair (1,029 against Garlemald's 1,221).
    Check(fares.Standard(957, 614) == 1029 && fares.Standard(957, 958) == 1221, "the fares from Thavnair");
    const string pisaca = "14:218:1:588", kacchapa = "14:219:1:589", almasty = "14:218:4:605", bear = "14:219:4:606";
    const string minobi = "7:128:0:424", beetle = "7:129:0:425";
    var all = new[] { pisaca, kacchapa, almasty, bear, minobi, beetle };
    var follower = new HuntRouteFollower();
    var plan = Follow(follower, Scenario(957, 696, (10.97, 22.22), all), RouteChange.None, out var change);
    Console.WriteLine("  R2 at The Great Work: " + Route(plan));
    Check(change == RouteChange.Start && plan.Legs[0].Stop.TerritoryId == 957 && plan.Legs[0].Fare == RouteFare.Here, "a Thavnair target first, by air: " + Route(plan));
    Check(plan.Legs.Select(leg => leg.Stop.TerritoryId).SequenceEqual([957u, 957u, 614u, 614u, 958u, 958u]), "Thavnair, Yanxia, then Garlemald: " + Route(plan));
    Check(plan.Groups.Select(g => g.Label).SequenceEqual(["Ilsabard", "Othard", "Ilsabard"]), "a group per region run: " + string.Join(", ", plan.Groups.Select(g => g.Label)));
    Check(plan.Legs.Count(leg => leg.Stop.Zone == "Yanxia" && leg.Entry is not null) == 1, "one teleport into Yanxia");
    var first = follower.Current!;
    Check(!follower.Observe(696, 696), "arrived");
    var left = all.Where(key => key != first).ToArray();
    plan = Follow(follower, Scenario(957, 696, (20.0, 20.0), left), RouteChange.Bill, out change);
    Check(change == RouteChange.Finished && plan.Legs[0].Stop.TerritoryId == 957, "the other Thavnair target next: " + Route(plan));
    left = [almasty, bear, minobi, beetle];
    plan = Follow(follower, Scenario(957, 696, (20.0, 20.0), left), RouteChange.Bill, out change);
    Console.WriteLine("  R2 Thavnair done: " + Route(plan));
    Check(change == RouteChange.Finished && plan.Legs[0].Stop.TerritoryId == 614 && plan.Legs[0].Gil == 1029, "Yanxia next, the cheaper teleport: " + Route(plan));
});

Case("R3 the 12-06 23:02Z case: Lesser Apollyon finished in Kozama'uka; the next target is in Kozama'uka, not Living Memory", () => {
    // From the owner's journal and bill cache: 16 open targets after Lesser Apollyon 3/3, Heavy Matamata and Turali Morbol in
    // Kozama'uka. 0.0.124 chose Brownie (Living Memory, its own region) because each region was one block and Kozama'uka
    // was "Here" only if its whole region went first (build-evidence/hunt-route-finish-0124-20261206).
    const string apollyon = "20:295:0:704", matamata = "18:277:3:713", morbol = "18:277:4:723", brownie = "20:295:4:785";
    string[] open = ["20:295:1:734", "20:295:3:768", brownie, "0:30:1:147", "0:30:3:149", "0:30:4:150", "18:277:0:693", "18:277:1:703",
        "18:277:2:688", matamata, morbol, "19:283:0:732", "19:283:1:742", "19:283:3:749", "19:283:4:759", "21:311:0:801"];
    (double, double)[] places = [(18.10, 11.91), (32.33, 25.58), (11.93, 27.73), (37.28, 16.78), (10, 10), (20, 20), (30, 30), (25, 12), (14, 33), (35, 35)];
    foreach (var at in places) {
        var input = Scenario(1188, 858, at, open);
        var before = HuntRoutePlanner.PlanAll(input, Ample);
        var plan = HuntRoutePlanner.Plan(input, Ample);
        Check(plan.Legs.Take(2).All(leg => leg.Stop.TerritoryId == 1188) && plan.Legs.Skip(2).All(leg => leg.Stop.TerritoryId != 1188),
            $"at {at}: both Kozama'uka targets first: " + Route(plan));
        Check(plan.Legs[1].Fare == RouteFare.Here && plan.Legs[0].Fare is RouteFare.Here or RouteFare.Estimate
            && (plan.Legs[0].Fare == RouteFare.Here || plan.Legs[0].Entry?.TerritoryId == 1188), $"at {at}: by air or an in-zone aetheryte: " + Route(plan));
        Check(plan.Legs.Select(leg => leg.Stop.Key).Order().SequenceEqual(open.Order()), $"at {at}: every target once");
        // Reviewer C3: for this fixture only; here-first is not cheaper in general.
        Check(plan.Score <= before.Score + 1e-6, $"at {at}: no dearer than before ({plan.Score:F1} against {before.Score:F1})");
    }
    var old = HuntRoutePlanner.PlanAll(Scenario(1188, 858, (32.33, 25.58), open), Ample);
    Console.WriteLine("  R3 PlanAll at Many Fires: " + Route(old));
    Console.WriteLine("  R3 Plan at Many Fires: " + Route(HuntRoutePlanner.Plan(Scenario(1188, 858, (32.33, 25.58), open), Ample)));
    // 0.0.124 chose Brownie here (the region blocks). 0.0.128.3 has no region blocks, and Kozama'uka is the cheapest teleport
    // from Kozama'uka, so even PlanAll, without 0.0.125's own-map split, starts in Kozama'uka.
    Check(old.Legs[0].Stop.Key != brownie && old.Legs[0].Stop.TerritoryId == 1188, "0.0.124's choice can't come back: " + Route(old));
    // The finish itself, through the follower: Lesser Apollyon pinned, then 3/3.
    var follower = new HuntRouteFollower();
    follower.Pin(apollyon);
    var plan2 = Follow(follower, Scenario(1188, 858, (32.33, 25.58), [apollyon, .. open]), RouteChange.Pin, out var change);
    Check(follower.Current == apollyon && change == RouteChange.Pin, "pinned first");
    // While pinned, the plan after Lesser Apollyon finishes Kozama'uka before leaving (PlanFrom's rest is Plan).
    Check(plan2.Legs.Skip(1).Take(2).All(leg => leg.Stop.TerritoryId == 1188), "after the pin, Kozama'uka next: " + Route(plan2));
    plan2 = Follow(follower, Scenario(1188, 858, (32.33, 25.58), open), RouteChange.Bill, out change);
    Check(change == RouteChange.Finished && plan2.Legs[0].Stop.TerritoryId == 1188 && follower.Pinned is null,
        "finished: the next target is in Kozama'uka: " + Route(plan2));
});

Case("O7 real game data: from The Great Work every zone's fare is at least the one before (the owner's 12-11 screenshot rule)", () => {
    var keys = scenarioRoot.GetProperty("targets").EnumerateObject().Select(p => p.Name).ToArray();
    foreach (var (territory, map, at) in new (uint, uint, (double, double))[] { (957, 696, (10.97, 22.22)), (155, 53, (19.7, 26.0)), (1188, 858, (32.33, 25.58)) }) {
        var plan = HuntRoutePlanner.Plan(Scenario(territory, map, at, keys), Ample);
        var firsts = plan.Legs.Where(leg => leg.Fare != RouteFare.Here).ToArray(); // each zone's teleport leg
        Check(firsts.Length > 3, "several zones");
        var priced = firsts.TakeWhile(leg => leg.Fare != RouteFare.Unknown).Select(leg => leg.Gil!.Value).ToArray();
        Check(priced.Zip(priced.Skip(1)).All(pair => pair.First <= pair.Second), $"ascending from {territory}: " + string.Join(" ", priced));
        Check(firsts.SkipWhile(leg => leg.Fare != RouteFare.Unknown).All(leg => leg.Fare == RouteFare.Unknown), "no-fare zones last");
        Check(plan.Legs.Select(leg => (leg.Stop.TerritoryId, leg.Stop.MapId)).Distinct().Count() == firsts.Length + (plan.Legs[0].Fare == RouteFare.Here ? 1 : 0),
            "each zone entered once, its targets together");
    }
});

Case("H13 the follower's shown plan: no targets on your map, a kept or pinned target first, then fares from where you stand ascending (Reviewer 1, #107)", () => {
    // Ul'dah (130, map 73) has no Hunt target in the fixture: every row is a teleport. Choose, re-plan with the target kept
    // (PlanFrom), and pin the dearest zone's target: in each the rows after the first are priced from 130 and ascend.
    var keys = scenarioRoot.GetProperty("targets").EnumerateObject().Select(p => p.Name).ToArray();
    var input = Scenario(130, 73, (11.0, 11.0), keys);
    Check(input.Stops.All(stop => !HuntRoutePlanner.OnPlayerMap(stop, input.Start)), "the setup: nothing on the player's map");
    void Ascending(HuntRoutePlan plan, string what) {
        var rows = plan.Legs.Skip(1).Where(leg => leg.Fare != RouteFare.Here).ToArray();
        var priced = rows.TakeWhile(leg => leg.Fare != RouteFare.Unknown).Select(leg => leg.Gil!.Value).ToArray();
        Check(priced.Zip(priced.Skip(1)).All(pair => pair.First <= pair.Second), what + ": the rows after the first ascend: " + string.Join(" ", priced));
        Check(rows.All(leg => leg.Fare is RouteFare.Unknown || leg.Gil == fares.Standard(130, leg.Stop.TerritoryId)), what + ": each row's fare is its fare from Ul'dah");
    }
    var follower = new HuntRouteFollower();
    var plan = Follow(follower, input, RouteChange.None, out var change);
    var first = follower.Current!;
    Check(change == RouteChange.Start && plan.Legs[0].Stop.Key == first, "the first plan starts following");
    Ascending(plan, "fresh");
    plan = Follow(follower, input, RouteChange.Quote, out change);
    Check(change == RouteChange.None && plan.Legs[0].Stop.Key == first, "re-planned, the target is kept");
    Ascending(plan, "kept");
    var dearest = plan.Legs.Where(leg => leg.Fare == RouteFare.Estimate).MaxBy(leg => leg.Gil)!.Stop.Key;
    follower.Pin(dearest);
    plan = Follow(follower, input, RouteChange.Pin, out change);
    Check(change == RouteChange.Pin && plan.Legs[0].Stop.Key == dearest, "the pinned target first");
    Ascending(plan, "pinned");
    // The kept plan's gil and score are still the trip as travelled (the pin, then the rest from its middle point), not the
    // rows' fares from here, so the hysteresis compares trips. (Cheapest-next is not the cheapest trip, so a pin can cost less.)
    var pin = input.Stops.Single(stop => stop.Key == dearest);
    var head = HuntRoutePlanner.Plan(input with { Stops = [pin] }, Ample);
    var after = HuntRoutePlanner.Plan(input with { Start = new(pin.TerritoryId, pin.MapId, pin.Points.Length > 0 ? HuntRoutePlanner.Medoid(pin.Points) : head.Legs[0].Entry?.Position),
        Stops = input.Stops.Where(stop => stop.Key != dearest).ToArray() }, Ample);
    Check(plan.Gil == head.Gil + after.Gil && Math.Abs(plan.Score - (head.Score + after.Score)) < 1e-6,
        $"the trip as travelled: gil {plan.Gil} = {head.Gil} + {after.Gil}, score {plan.Score:F1} = {head.Score + after.Score:F1}");
    Check(plan.Gil != plan.Legs.Sum(leg => leg.Gil ?? 0), "not the rows' fares from here");
});

HuntRoutePlan Priced(string key, uint territory, RouteFare fare, int? gil, double score) =>
    new([new(Stop(key, territory, (12, 12)), 0, null, fare, gil, 0)], [new("Region A", 0, 1)], [], gil ?? 0, 0, 0, true, score);

Case("H14 cheapest from here (owner 12-16, #1274): a kept target dearer to reach than the fresh first is replaced; the owner's 1,300 vs 199", () => {
    // The owner's numbers on a long route: 1,100 gil is under 20% of the trip, so the whole-route rule alone kept the 1,300.
    var dear = Priced("k", 20, RouteFare.Estimate, 1300, 9000);
    var cheap = Priced("f", 21, RouteFare.Estimate, 199, 8000);
    Check(!HuntRouteFollower.ClearlyBetter(cheap, dear), "the setup: the whole-route rule keeps the 1,300 target");
    Check(HuntRouteFollower.CheaperFromHere(cheap, dear), "199 from here is cheaper than 1,300");
    var follower = new HuntRouteFollower();
    follower.Choose(dear, null, RouteChange.None, out _);
    var plan = follower.Choose(cheap, dear, RouteChange.Zone, out var change);
    Check(follower.Current == "f" && change == RouteChange.Zone && plan.Legs[0].Gil == 199, "the 199 target goes first: " + change);
    plan = follower.Choose(cheap, cheap, RouteChange.Quote, out change);
    Check(follower.Current == "f" && change == RouteChange.None, "and stays: no flap");
    // Not replaced: equal fares, a dearer fresh first, the kept target's own zone (Here), the same zone, or an unknown fresh fare.
    Check(!HuntRouteFollower.CheaperFromHere(Priced("f", 21, RouteFare.Estimate, 1300, 1), dear), "an equal fare keeps the target");
    Check(!HuntRouteFollower.CheaperFromHere(Priced("f", 21, RouteFare.Estimate, 1301, 1), dear), "a dearer fresh first keeps it");
    Check(!HuntRouteFollower.CheaperFromHere(Priced("f", 21, RouteFare.Here, 0, 1), Priced("k", 20, RouteFare.Here, 0, 9000)), "in the target's zone it is kept");
    Check(!HuntRouteFollower.CheaperFromHere(Priced("f", 20, RouteFare.Here, 0, 1), dear), "the same zone: the whole-route rule decides");
    Check(!HuntRouteFollower.CheaperFromHere(Priced("f", 21, RouteFare.Unknown, null, 1), dear), "an unknown fresh fare keeps it");
    Check(HuntRouteFollower.CheaperFromHere(cheap, Priced("k", 20, RouteFare.Unknown, null, 9000)), "a known fare beats an unknown one");
    Check(HuntRouteFollower.CheaperFromHere(Priced("f", 21, RouteFare.Here, 0, 8800), dear), "a target on the player's map beats a teleport");
    // A pin always wins, even when dearer.
    var pinned = new HuntRouteFollower();
    pinned.Choose(dear, null, RouteChange.None, out _);
    pinned.Pin("k");
    pinned.Choose(cheap, dear, RouteChange.Zone, out change);
    Check(pinned.Current == "k" && change == RouteChange.None, "a pinned 1,300 target stays first");
});

Case("H15 cheapest from here on the fixture: a target kept from its own zone is replaced after teleporting elsewhere; a pin is not", () => {
    // Every fixture target. The player follows the target dearest to reach from Ul'dah while standing on its map, then is in
    // Ul'dah (130, map 73) without having killed it. 0.0.129.5 kept it first; the cheapest from Ul'dah goes first now.
    var keys = scenarioRoot.GetProperty("targets").EnumerateObject().Select(p => p.Name).ToArray();
    var uldah = Scenario(130, 73, (11.0, 11.0), keys);
    var fresh = HuntRoutePlanner.Plan(uldah, Ample);
    var dearest = fresh.Legs.Where(leg => leg.Fare == RouteFare.Estimate).MaxBy(leg => leg.Gil)!;
    var stop = dearest.Stop;
    var there = Scenario(stop.TerritoryId, stop.MapId, stop.Points.Length > 0 ? (HuntRoutePlanner.Medoid(stop.Points).X, HuntRoutePlanner.Medoid(stop.Points).Y) : (11.0, 11.0), keys);
    var keptFollower = new HuntRouteFollower();
    Follow(keptFollower, there, RouteChange.None, out _);
    Check(keptFollower.Current == stop.Key && keptFollower.Pinned is null, "the setup: following " + stop.Name + " from its own map, not pinned");
    var follower = new HuntRouteFollower();
    follower.Pin(stop.Key);
    Follow(follower, there, RouteChange.Pin, out _);
    var kept = HuntRoutePlanner.PlanFrom(uldah, stop.Key, Ample)!;
    Console.WriteLine($"  H15 kept {stop.Name} {kept.Legs[0].Gil} gil (score {kept.Score:F0}); fresh {fresh.Legs[0].Stop.Name} {fresh.Legs[0].Gil} gil (score {fresh.Score:F0})");
    Check(fresh.Legs[0].Gil < kept.Legs[0].Gil, "the setup: the fresh first is cheaper from Ul'dah");
    Check(!HuntRouteFollower.ClearlyBetter(fresh, kept), "the setup: the whole-route rule alone keeps the dear target (0.0.129.5)");
    var plan = keptFollower.Choose(fresh, kept, RouteChange.Zone, out var change);
    Check(keptFollower.Current == fresh.Legs[0].Stop.Key && change == RouteChange.Zone, $"from Ul'dah the cheapest goes first: {Route(plan)}");
    plan = Follow(keptFollower, uldah, RouteChange.Quote, out change);
    Check(change == RouteChange.None && plan.Legs[0].Stop.Key == fresh.Legs[0].Stop.Key, "re-planned, it is kept");
    // The same trip pinned keeps the dear target first.
    Check(follower.Pinned == stop.Key, "the setup: pinned");
    plan = Follow(follower, uldah, RouteChange.Zone, out change);
    Check(plan.Legs[0].Stop.Key == stop.Key, "a pinned dear target stays first: " + change);
});

Case("H16 Skip FATE targets (#1479): off leaves nothing out; on leaves out only the listed targets with their own FATE", () => {
    (string Key, uint Target, uint Fate)[] rows = [("a", 14, 0), ("b", 14, 543), ("c", 1, 0), ("d", 119, 238), ("not known", 159, 436), ("new", 999, 543), ("other FATE", 14, 544)];
    var off = HuntFateSkip.Split(rows, row => row.Target, row => row.Fate, false);
    Check(off.Kept.Length == rows.Length && off.LeftOut.Length == 0, "off: nothing left out");
    var on = HuntFateSkip.Split(rows, row => row.Target, row => row.Fate, true);
    Check(on.Kept.Select(row => row.Key).SequenceEqual(["a", "c", "not known", "new", "other FATE"]), "on: every target not proven is kept, in order");
    Check(on.LeftOut.Select(row => row.Key).SequenceEqual(["b", "d"]), "on: each listed target is left out, in order");
    var list = HuntFateSkip.FateOnly;
    Check(list.Count == 95 && !list.ContainsKey(159) && !list.ContainsKey(0), "the shipped list: 95 targets, without the one not known");
    Check(list.Values.Distinct().Count() == 95, "each listed target has a FATE of its own");
    IReadOnlyDictionary<uint, uint> Read(string text) => HuntFateSkip.Parse(System.Text.Encoding.UTF8.GetBytes(text));
    Check(Read("""{"schemaVersion":1,"fateOnly":{"5":137},"notKnown":{}}""").Count == 1, "a sound list is read");
    foreach (var bad in (string[])["", "[]", """{"schemaVersion":2,"fateOnly":{"5":137},"notKnown":{}}""", """{"schemaVersion":1,"fateOnly":{"5":137}}""",
        """{"schemaVersion":1,"fateOnly":{"5":137,"6":0},"notKnown":{}}""", """{"schemaVersion":1,"fateOnly":{"5":137,"x":1},"notKnown":{}}""",
        """{"schemaVersion":1,"fateOnly":{"5":137},"notKnown":{"5":137}}"""])
        Check(Read(bad).Count == 0, "a damaged list leaves nothing out: " + bad);
});

Case("P12 a Hunt row click, by (TargetId, MapId): a planned target's leg; a routable skipped target pinned; anything else no pin (Reviewer R3; 0.0.127)", () => {
    var places = new Dictionary<uint, TelepoPlace> { [1] = new(100, 100, 0, 0), [2] = new(200, 100, 0, 0) };
    var world = new TeleportFares(places, new Dictionary<int, TelepoRelayLeg[]>());
    RouteAetheryte[] gates = [new(11, 1, 101, new(20, 20), "One"), new(21, 2, 201, new(10, 10), "Two")];
    var shared = new RouteStop("1:10:0:5", 5, "Shared", "Zone 1", 1, 101, [new(30, 30)], false, ["1:10:0:5", "2:20:1:5"]);
    var other = new RouteStop("1:10:1:6", 6, "Other", "Zone 2", 2, 201, [new(12, 12)], false);
    var plan = HuntRoutePlanner.Plan(new HuntRouteInput(new(1, 101, new(20, 20)), [shared, other], gates, world, 0, new HashSet<uint>(),
        new Dictionary<(uint, uint), uint>(), new Dictionary<uint, string>()), Ample);
    var skippedHere = new RouteStop("1:10:2:7", 7, "Skipped", "Zone 2", 2, 201, [new(14, 14)], false);
    var skippedNowhere = new RouteStop("1:10:3:8", 8, "Nowhere", "Zone 9", 9, 901, [new(14, 14)], false);
    var floorless = new RouteStop("1:10:4:9", 9, "No map", "Zone 2", 2, 0, [], false);
    RouteStop[] skipped = [skippedHere, skippedNowhere, floorless];
    var byTarget = HuntProgressChoice.Choose(plan, skipped, world, 6, 201);
    Check(byTarget.Leg?.Stop == other && byTarget.Pin == "1:10:1:6", "a planned target: its leg");
    var bySharedTarget = HuntProgressChoice.Choose(plan, skipped, world, 5, 101);
    Check(bySharedTarget.Leg?.Stop == shared && bySharedTarget.Pin == "1:10:0:5", "a target on two bills (one merged row): the stop, pinned by the leg's key");
    Check(HuntProgressChoice.Choose(plan, skipped, world, 7, 201) is { Leg: null, Pin: "1:10:2:7" }, "a routable skipped target: pinned");
    Check(HuntProgressChoice.Choose(plan, skipped, world, 8, 901) is { Leg: null, Pin: null }, "a skipped target the fares can't route: no pin");
    Check(HuntProgressChoice.Choose(plan, skipped, world, 9, 0) is { Leg: null, Pin: null }, "a skipped target with no map: no pin");
    Check(HuntProgressChoice.Choose(plan, skipped, null, 7, 201) is { Leg: null, Pin: null }, "geography not loaded yet: no pin");
    Check(HuntProgressChoice.Choose(plan, skipped, world, 99, 101) is { Leg: null, Pin: null }, "an unknown target: no pin");
    Check(HuntProgressChoice.Choose(plan, skipped, world, 6, 101) is { Leg: null, Pin: null }, "the same target on another map is another stop: no pin");
    Check(HuntProgressChoice.Choose(HuntRoutePlan.Empty, [], world, 6, 201) is { Leg: null, Pin: null }, "no plan: no pin");
});

Case("P11 own map first: none or all here plan as before; another floor of the same territory is not here", () => {
    var places = new Dictionary<uint, TelepoPlace> { [1] = new(100, 100, 0, 0), [2] = new(200, 100, 0, 0), [3] = new(2900, 2900, 100, 0) };
    var world = new TeleportFares(places, new Dictionary<int, TelepoRelayLeg[]>());
    RouteAetheryte[] gates = [new(11, 1, 101, new(20, 20), "One"), new(12, 1, 102, new(20, 20), "One B"), new(21, 2, 201, new(10, 10), "Two"),
        new(31, 3, 301, new(10, 10), "Three")];
    RouteStop Stop(string key, uint territory, uint map, double x, double y) => new(key, 1, key, "Zone " + territory, territory, map, [new(x, y)], false);
    HuntRouteInput At(uint territory, uint map, params RouteStop[] stops) => new(new(territory, map, new(20, 20)), stops, gates, world, 0,
        new HashSet<uint>(), new Dictionary<(uint, uint), uint>(), new Dictionary<uint, string>());
    string Keys(HuntRoutePlan plan) => string.Join(",", plan.Legs.Select(leg => leg.Stop.Key));
    var floor = Stop("a-floor", 1, 102, 38, 38);
    var near = Stop("b-near", 2, 201, 11, 11);
    var far = Stop("c-far", 3, 301, 11, 11);
    var none = At(1, 101, floor, near, far);
    Check(Keys(HuntRoutePlanner.Plan(none, Ample)) == Keys(HuntRoutePlanner.PlanAll(none, Ample)), "no stop on the player's map: as before");
    Check(!HuntRoutePlanner.OnPlayerMap(floor, none.Start) && HuntRoutePlanner.OnPlayerMap(Stop("a-here", 1, 101, 5, 5), none.Start)
        && !HuntRoutePlanner.OnPlayerMap(Stop("zero", 0, 101, 5, 5), new(0, 101, null)), "another floor of the territory is not here; a zero territory never is");
    var all = At(2, 201, near, Stop("b-two", 2, 201, 30, 30));
    Check(Keys(HuntRoutePlanner.Plan(all, Ample)) == Keys(HuntRoutePlanner.PlanAll(all, Ample)), "every stop on the player's map: as before");
    var mixed = HuntRoutePlanner.Plan(At(2, 201, far, near, floor), Ample);
    Check(mixed.Legs[0].Stop.Key == "b-near" && (mixed.Legs[0].Fare == RouteFare.Here || mixed.Legs[0].Entry?.TerritoryId == 2),
        "the stop here first, by air or an in-zone aetheryte: " + Keys(mixed));
    var unrouted = At(9, 901, Stop("z-here", 9, 901, 5, 5), near);
    Check(Keys(HuntRoutePlanner.Plan(unrouted, Ample)) == Keys(HuntRoutePlanner.PlanAll(unrouted, Ample))
        && HuntRoutePlanner.Plan(unrouted, Ample).Unrouted.Single().Key == "z-here", "a zone the fares can't route: as before, listed unrouted");
});

// PP 12-06 (CI P2): one budget for the whole plan; when the head on the player's map uses it all, the rest still gets a full
// greedy plan, never an empty one. A zero budget is that case: the head's deadline has passed and the rest gets nothing left.
Case("P13 own map first with the budget used up: the rest is still a full greedy route, never empty", () => {
    var random = new Random(1206);
    var places = new Dictionary<uint, TelepoPlace>();
    var gates = new List<RouteAetheryte>();
    for (uint t = 1; t <= 12; t++) {
        places[t] = new(random.Next(1, 3000), random.Next(1, 3000), (int)((t - 1) / 4) * 100, 0);
        gates.Add(new(t, t, t + 100, new(random.Next(5, 38), random.Next(5, 38)), "A" + t));
    }
    var world = new TeleportFares(places, new Dictionary<int, TelepoRelayLeg[]>());
    RouteStop Mob(int i, uint t) => new($"m{i:D2}", (uint)i + 1, $"Mob {i}", "Zone", t, t + 100,
        Enumerable.Range(0, 3).Select(_ => new RoutePoint(random.Next(3, 40), random.Next(3, 40))).ToArray(), false);
    // 16 stops on the player's map (more than the exact limit, so the head itself is greedy), 30 elsewhere in three regions,
    // and one stop the fares can't route.
    var stops = Enumerable.Range(0, 16).Select(i => Mob(i, 2))
        .Concat(Enumerable.Range(16, 30).Select(i => Mob(i, (uint)(3 + i % 10))))
        .Append(new RouteStop("x-unrouted", 99, "Nowhere", "Zone", 0, 0, [], false)).ToArray();
    var input = new HuntRouteInput(new(2, 102, new(20, 20)), stops, gates, world, 0, new HashSet<uint>(), new Dictionary<(uint, uint), uint>(),
        new Dictionary<uint, string>());
    Check(stops.Count(stop => HuntRoutePlanner.OnPlayerMap(stop, input.Start)) == 16 && HuntRoutePlanner.ExactStops < 16, "the setup: a large head");
    foreach (var budget in new[] { TimeSpan.Zero, TimeSpan.FromTicks(1) }) {
        var plan = HuntRoutePlanner.Plan(input, budget);
        var keys = plan.Legs.Select(leg => leg.Stop.Key).ToArray();
        Check(keys.Order().SequenceEqual(stops.Where(stop => stop.TerritoryId != 0).Select(stop => stop.Key).Order()),
            $"budget {budget.Ticks} ticks: every routable stop exactly once ({keys.Length} legs)");
        Check(keys.Take(16).All(key => int.Parse(key[1..]) < 16) && keys.Skip(16).Any(), $"budget {budget.Ticks} ticks: the player's map first, then a non-empty rest");
        Check(plan.Unrouted.Single().Key == "x-unrouted" && !plan.Exact, $"budget {budget.Ticks} ticks: the unrouted stop listed; greedy, not exact");
        Check(plan.Legs[16].Fare != RouteFare.Here && plan.Legs[16].Stop.TerritoryId != 2,
            $"budget {budget.Ticks} ticks: the rest starts with a jump from the player's map");
    }
    // The rest on its own with nothing left: still every stop, as PlanAll at a zero budget (P8).
    var rest = input with { Stops = stops.Where(stop => !HuntRoutePlanner.OnPlayerMap(stop, input.Start)).ToArray() };
    Check(HuntRoutePlanner.PlanAll(rest, TimeSpan.Zero).Legs.Length == 30, "the rest with no budget left: all 30 stops");
});

// 0.0.127 (design v9.1 sections 2 and 7): what a row click leaves for the follower (HuntRouteClickLatch).
Case("K1 a click stands for one website plan command for its stop: never a website click, a next candidate or another stop", () => {
    var latch = new HuntRouteClickLatch();
    Check(!latch.Take(5, 0, "a", true), "not armed: every command shows");
    latch.Arm("a", shown: true);
    Check(!latch.Take(null, 0, "a", true) && latch.ClickKey == "a", "a website click (no PlanRevision) is never suppressed and keeps the latch");
    Check(!latch.Take(5, 1, "a", true) && latch.ClickKey == "a", "a next candidate (CandidateIndex > 0) is never suppressed");
    Check(!latch.Take(5, 0, "a", false) && latch.ClickKey == "a", "a command for another stop shows");
    Check(!latch.Take(5, 0, "b", true) && latch.ClickKey == "a", "the followed key is another target: shows");
    Check(latch.Take(5, 0, "a", true) && latch.ClickKey is null, "the first plan command for the clicked stop is taken");
    Check(!latch.Take(6, 0, "a", true), "one command only: the next for the same stop (possible location n of m) shows");
});

Case("K2 the latch follows the followed target (Pinned ?? Current); no timer", () => {
    var latch = new HuntRouteClickLatch();
    latch.Arm("a", shown: true);
    latch.Follow("a", "old");
    Check(latch.ClickKey == "a", "pinned, not yet planned: kept");
    latch.Follow(null, "a");
    Check(latch.ClickKey == "a", "planned: kept");
    latch.Follow(null, "b");
    Check(latch.ClickKey is null, "the route moved on: cleared");
    latch.Arm("c", shown: true);
    latch.Reset();
    Check(latch.ClickKey is null && latch.FlagWhenPlanned is null, "a reset clears it");
});

Case("K3 a skipped row's click: the first plan after it flags its first leg, says it can't be routed, or just clears", () => {
    var latch = new HuntRouteClickLatch();
    Check(latch.PlanApplied("s", true) == HuntRouteClickLatch.Planned.None, "nothing awaited: nothing");
    latch.AwaitPlan("s");
    latch.Follow("s", "a");
    Check(latch.FlagWhenPlanned == "s", "kept while pinned");
    Check(latch.PlanApplied("s", true) == HuntRouteClickLatch.Planned.Flag && latch.FlagWhenPlanned is null, "first leg: flag once");
    Check(latch.PlanApplied("s", true) == HuntRouteClickLatch.Planned.None, "fires once");
    latch.AwaitPlan("s");
    Check(latch.PlanApplied("x", false) == HuntRouteClickLatch.Planned.CantRoute && latch.FlagWhenPlanned is null, "left out of the plan: can't be routed");
    latch.AwaitPlan("s");
    Check(latch.PlanApplied("x", true) == HuntRouteClickLatch.Planned.None && latch.FlagWhenPlanned is null, "planned but not first: cleared, no flag");
    latch.AwaitPlan("s");
    latch.Follow("t", "t");
    Check(latch.FlagWhenPlanned is null, "the pin is lost: cleared");
    latch.AwaitPlan("s");
    latch.Reset();
    Check(latch.FlagWhenPlanned is null, "a reset clears it");
});

Case("K5 a click whose own map did not open never arms: the website's plan command for that stop still shows (Reviewer 1 D1)", () => {
    var latch = new HuntRouteClickLatch();
    latch.Arm("a", shown: false);
    Check(latch.ClickKey is null && !latch.Take(5, 0, "a", true), "failed flag: the first plan command for the stop shows");
    latch.Arm("b", shown: true);
    latch.Arm("a", shown: false);
    Check(latch.ClickKey is null && !latch.Take(5, 0, "b", true), "a failed click also drops an older armed key");
    latch.Arm("a", shown: true);
    Check(latch.Take(5, 0, "a", true), "a shown flag still arms");
});

Case("K4 offline, one click gives one map: right after a pin the follower's Current is still the old target until a plan lands", () => {
    // FollowHuntRoute returns while Pinned != Current, so the old plan never flags the old target once more after a pin.
    var follower = new HuntRouteFollower();
    var a = new RouteStop("a", 1, "A", "Zone 1", 1, 101, [new(10, 10)], false);
    var b = new RouteStop("b", 2, "B", "Zone 1", 1, 101, [new(30, 30)], false);
    var legA = new RouteLeg(a, 0, null, RouteFare.Here, 0, 10);
    var legB = new RouteLeg(b, 0, null, RouteFare.Here, 0, 20);
    var first = new HuntRoutePlan([legA, legB], [new("Zone 1", 0, 2)], [], 0, 0, 30, true);
    follower.Choose(first, null, RouteChange.Bill, out _);
    Check(follower.Current == "a", "following a");
    follower.Pin("b");
    Check(follower.Pinned == "b" && follower.Current == "a", "pinned b, not yet planned: Pinned != Current, the follower waits");
    var pinned = new HuntRoutePlan([legB, legA], [new("Zone 1", 0, 2)], [], 0, 0, 30, true);
    follower.Choose(pinned, pinned, RouteChange.Pin, out _);
    Check(follower.Current == "b" && follower.Pinned == "b", "the plan landed: b is followed");
});

// ---- 0.0.127 Hunts page headings (PP 12-08): one plain heading per zone, never the planner's region groups ----
Case("Z1 the R2 route is headed by zone (Thavnair, Yanxia, Garlemald), not by its region groups (Ilsabard, Othard, Ilsabard)", () => {
    var plan = HuntRoutePlanner.Plan(Scenario(957, 696, (10.97, 22.22),
        "14:218:1:588", "14:219:1:589", "14:218:4:605", "14:219:4:606", "7:128:0:424", "7:129:0:425"), Ample);
    Check(plan.Groups.Select(g => g.Label).SequenceEqual(["Ilsabard", "Othard", "Ilsabard"]), "the planner's groups: " + string.Join(", ", plan.Groups.Select(g => g.Label)));
    string[] zones = [.. plan.Legs.Select(leg => leg.Stop.Zone)];
    string[] tips = [.. plan.Legs.Select(leg => $"{leg.Stop.Key} {leg.Fare}")];
    var headings = HuntListHeadings.Runs(zones, tips);
    Check(headings.Select(h => h.Label).SequenceEqual(["Thavnair", "Yanxia", "Garlemald"]), "zone headings: " + string.Join(", ", headings.Select(h => h.Label)));
    Check(headings.Select(h => h.Row).SequenceEqual([0, 2, 4]), "each heading opens its zone's first row");
    Check(headings.All(h => h.Tooltip == tips[h.Row]), "each tooltip is the zone's first row's (how you reach that zone)");
    Check(headings[1].Tooltip.EndsWith(" Estimate") || headings[1].Tooltip.EndsWith(" Quote"), "Yanxia is reached by a teleport: " + headings[1].Tooltip);
});

Case("Z2 a zone the route comes back to is headed again, in route order, never merged with its first visit", () => {
    string[] zones = ["Azys Lla", "Azys Lla", "The Fringes", "Azys Lla", "The Lochs"];
    string[] tips = ["Fly there (no teleport).", "Fly there (no teleport).", "Teleport, ~327 gil (estimate).", "Teleport, free.", "Teleport, price from your Teleport list."];
    var headings = HuntListHeadings.Runs(zones, tips);
    Check(headings.Select(h => (h.Row, h.Label)).SequenceEqual([(0, "Azys Lla"), (2, "The Fringes"), (3, "Azys Lla"), (4, "The Lochs")]),
        "four headings, Azys Lla twice: " + string.Join(", ", headings.Select(h => $"{h.Row}:{h.Label}")));
    Check(headings[0].Tooltip == "Fly there (no teleport)." && headings[2].Tooltip == "Teleport, free.", "the return's own fare line, not the first visit's");
});

Case("Z3 bill headings and edge cases: one heading per bill run; none for an empty list; one row, one heading", () => {
    var bills = HuntListHeadings.Runs(["Daily · Elite", "Daily · Elite", "Weekly"], ["", "", ""]);
    Check(bills.Select(h => (h.Row, h.Label)).SequenceEqual([(0, "Daily · Elite"), (2, "Weekly")]), "bill runs");
    Check(HuntListHeadings.Runs([], []).Length == 0, "an empty list has no heading");
    Check(HuntListHeadings.Runs(["The Lochs"], ["Teleport, free."]) is [{ Row: 0, Label: "The Lochs", Tooltip: "Teleport, free." }], "one row");
    bool threw = false;
    try { HuntListHeadings.Runs(["a"], []); } catch (ArgumentException) { threw = true; }
    Check(threw, "a tooltip per row is required");
});

// ---- 0.0.127.1 (owner 12-08): a bill row's flag puts a flag on the map, from the target's own spawn point when the website
// holds no point and no FATE is up (the owner's 0.0.126.1 report: the row's button drew but did nothing).
var billSpawns = HuntSpawnFile.Parse(Encoding.UTF8.GetBytes(
    """{"schemaVersion":1,"targets":{"1":[53,[10,10,20,20,30,30]],"2":[54,[5,5]]},"fates":{"7":[53,12,12]}}"""))!;

Case("B1 a bill target's own points: its FATE area on the bill's map, else its spawn points on the bill's map, else none", () => {
    var (points, fateArea) = HuntBillSpawn.Points(billSpawns, 1, 53, 0);
    Check(points.SequenceEqual([new RoutePoint(10, 10), new(20, 20), new(30, 30)]) && !fateArea, "spawn points");
    (points, fateArea) = HuntBillSpawn.Points(billSpawns, 1, 53, 7);
    Check(points.SequenceEqual([new RoutePoint(12, 12)]) && fateArea, "a hunt FATE target goes to its FATE area");
    (points, fateArea) = HuntBillSpawn.Points(billSpawns, 1, 53, 8);
    Check(points.Length == 3 && !fateArea, "an unknown FATE falls back to the target's points");
    Check(HuntBillSpawn.Points(billSpawns, 1, 54, 7).Points.Length == 0, "neither the FATE area nor the points are on the bill's map");
    Check(HuntBillSpawn.Points(billSpawns, 2, 54, 0).Points.SequenceEqual([new RoutePoint(5, 5)]), "a one-point target");
    Check(HuntBillSpawn.Points(billSpawns, 3, 53, 0).Points.Length == 0, "a target the file doesn't have");
    Check(HuntBillSpawn.Points(billSpawns, 0, 53, 7).Points.Length == 0 && HuntBillSpawn.Points(billSpawns, 1, 0, 0).Points.Length == 0,
        "no target or no map: none");
    Check(HuntBillSpawn.Points(null, 1, 53, 0).Points.Length == 0, "no spawn file: none");
});

Case("B2 which spawn point: the area nearest the player on that map, else the Site's first area (#1382); a FATE target its area", () => {
    Check(HuntBillSpawn.Point(billSpawns, 1, 53, 0, 53, new(29, 29)) == new RoutePoint(30, 30), "nearest the player");
    Check(HuntBillSpawn.Point(billSpawns, 1, 53, 0, 53, new(11, 9)) == new RoutePoint(10, 10), "nearest the player, other end");
    Check(HuntBillSpawn.Point(billSpawns, 1, 53, 0, 54, new(29, 29)) == new RoutePoint(10, 10), "on another map: the Site's first area (one-point areas: lowest X)");
    Check(HuntBillSpawn.Point(billSpawns, 1, 53, 0, 53, null) == new RoutePoint(10, 10), "no position: the Site's first area");
    Check(HuntBillSpawn.Point(billSpawns, 1, 53, 7, 53, new(29, 29)) == new RoutePoint(12, 12), "the FATE area");
    Check(HuntBillSpawn.Point(billSpawns, 3, 53, 0, 53, new(29, 29)) is null, "no points: no flag (the row draws none)");
});

// ---- #1382 (owner 12-14, PP ruling 12-14): the game's flag and the website's point come from the Site's one rule.
var areaVectors = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "tests", "GillionsGameSync.HuntRouteTests", "hunt-area-vectors-v1.json"))).RootElement;

Case("A1 every target in the shipped file: the plugin's spawn areas equal the Site's own code's (hunt-area-vectors-v1.json)", () => {
    var source = areaVectors.GetProperty("source");
    // Made from the two shipped files, joined as the plugin joins them (Stable 1.0.31.25, PP 12-24).
    Check(source.GetProperty("spawnFileSha256").GetString() == Convert.ToHexStringLower(SHA256.HashData(spawnBytes))
        && source.GetProperty("wikiFileSha256").GetString() == Convert.ToHexStringLower(SHA256.HashData(wikiBytes)),
        "the vectors were made from other spawn files: run scripts/make-hunt-area-vectors.mjs again");
    Check(source.GetProperty("model").GetString() == "hunt-primary-radius-v2", "another Site area model");
    var file = JoinedSpawns();
    int areas = 0;
    foreach (var (id, target) in file.Targets) {
        var expected = areaVectors.GetProperty("targets").GetProperty(id.ToString(System.Globalization.CultureInfo.InvariantCulture)).EnumerateArray()
            .Select(a => (a[0].GetDouble(), a[1].GetDouble(), a[2].GetInt32())).ToArray();
        var actual = HuntSpawnArea.Areas(target.Points).Select(a => (a.Anchor.X, a.Anchor.Y, a.Count)).ToArray();
        Check(actual.SequenceEqual(expected), $"target {id}: {string.Join(" ", actual)} vs the Site's {string.Join(" ", expected)}");
        areas += actual.Length;
    }
    Check(file.Targets.Count == 722 && areaVectors.GetProperty("targets").EnumerateObject().Count() == 722 && areas == 2908, $"722 targets, {areas} areas");
});

Case("A2 the owner's cases: Gelato and Syricta flag an area anchor, the Site's point off the map", () => {
    var file = JoinedSpawns();
    var gelato = file.Targets[283];
    Check(gelato.MapId == 211 && HuntSpawnArea.Choose(gelato.Points, null) == new RoutePoint(18.2, 9.1), "Gelato off the map: the Site's Twinpools point");
    // Arriving at Falcon's Nest (31.9, 36.54): the nearest anchor, never the lone raw point (11.4, 19.2) the 0.0.129.5 build flagged.
    Check(HuntSpawnArea.Choose(gelato.Points, new(31.9, 36.54)) == new RoutePoint(11.2, 17.2), "Gelato from Falcon's Nest: the west area's anchor");
    Check(HuntSpawnArea.Choose(gelato.Points, new(19, 9)) == new RoutePoint(18.2, 9.1), "Gelato in the north: the Twinpools area");
    var syricta = file.Targets[368];
    Check(syricta.MapId == 212 && HuntSpawnArea.Choose(syricta.Points, null) == new RoutePoint(19.2, 12.1), "Syricta off the map: the Site's point");
    var leg = new RouteLeg(new RouteStop("k", 368, "Syricta", "z", 398, 212, syricta.Points, false), 0, null, RouteFare.Unknown, null, 0);
    Check(leg.FlagPoint(212, new(19.5, 12)) == new RoutePoint(19.2, 12.1) && leg.FlagPoint(0, new(19.5, 12)) == new RoutePoint(19.2, 12.1),
        "a leg flags the same area anchor");
});

Case("A5 the owner's case of 12-14: Naked Yumemi in The Ruby Sea flags the area nearest the player, the Site's point off the map", () => {
    var file = JoinedSpawns();
    var yumemi = file.Targets[419];
    var areas = HuntSpawnArea.Areas(yumemi.Points).Select(a => (a.Anchor.X, a.Anchor.Y, a.Count)).ToArray();
    Check(yumemi.MapId == 371 && areas.SequenceEqual([(24.6, 26.3, 3), (21.0, 25.8, 2), (14.8, 13.8, 2)]), "three areas: south 3 points, south-west 2, north 2");
    Check(HuntSpawnArea.Choose(yumemi.Points, null) == new RoutePoint(24.6, 26.3), "off the map: the Site's point, the one My Hunts showed (X 24.6 Y 26.3)");
    // The owner's screenshot: at X 24.3 Y 11.4, near Rasen Kaikyo. The 0.0.129.5 build flagged the nearest raw point (15.3, 14.9).
    Check(HuntSpawnArea.Choose(yumemi.Points, new(24.3, 11.4)) == new RoutePoint(14.8, 13.8), "from Rasen Kaikyo: the north area's anchor");
    Check(HuntSpawnArea.Choose(yumemi.Points, new(21, 24)) == new RoutePoint(21, 25.8) && HuntSpawnArea.Choose(yumemi.Points, new(25, 30)) == new RoutePoint(24.6, 26.3),
        "from the south: the nearer southern area");
    var leg = new RouteLeg(new RouteStop("k", 419, "Naked Yumemi", "z", 613, 371, yumemi.Points, false), 0, null, RouteFare.Unknown, null, 0);
    Check(leg.FlagPoint(371, new(24.3, 11.4)) == new RoutePoint(14.8, 13.8) && leg.FlagPoint(0, new(24.3, 11.4)) == new RoutePoint(24.6, 26.3),
        "a leg flags the nearest area on its map, the Site's point from another map");
});

// The owner's case of 12-20 (0.0.129.5): in Avalonia Fallen at about X 21.7 Y 22.3, Bandersnatch (294) flagged, then the route
// moved on to Loaghtan (299); the flag stayed beside the player. 0.0.129.5 flagged the nearest raw point, an x 22.6 stray, for
// either target, and a move on a re-plan (Bill, Quote) never re-flagged (the 0.0.128.1 owner latch).
Case("A6 the owner's case of 12-20: Loaghtan from Avalonia Fallen flags (24.9, 30.3); a re-plan move on the same map re-flags", () => {
    var file = JoinedSpawns();
    RoutePoint player = new(21.7, 22.3);
    foreach (uint target in new uint[] { 294, 299 })
        Check(file.Targets[target].MapId == 212 && file.Targets[target].Points.All(p => p.X != 22.6), $"target {target}: no x 22.6 point");
    Check(HuntSpawnArea.Choose(file.Targets[299].Points, player) == new RoutePoint(24.9, 30.3), "Loaghtan: the area nearest the player");
    Check(HuntSpawnArea.Choose(file.Targets[294].Points, player) == new RoutePoint(28.3, 16.1), "Bandersnatch: the area nearest the player");
    var follower = new HuntRouteFollower();
    follower.Choose(Scored("bandersnatch", 5000), null, RouteChange.None, out _);
    follower.Choose(Scored("loaghtan", 100), Scored("bandersnatch", 5000), RouteChange.Bill, out var change);
    Check(follower.Current == "loaghtan" && change == RouteChange.Bill, "a re-plan moves on while Bandersnatch is open: " + change);
    var gate = new HuntFlagGate();
    gate.Map(211); gate.Map(212);
    string? flagged = "bandersnatch", arrival = "bandersnatch";
    Check(HuntRouteOwnFlags.Next("loaghtan", true, gate.Allows(true, false), ref flagged, ref arrival) == HuntFollowFlag.Arrival && arrival == "loaghtan",
        "Loaghtan is flagged on its map, whatever moved the route");
});

Case("A3 spawn areas: link 1.5, medoid anchor, Site order; invalid points dropped", () => {
    Check(HuntSpawnArea.Choose([], null) is null && HuntSpawnArea.Choose([new(double.NaN, 3)], null) is null, "no valid point: no area");
    var areas = HuntSpawnArea.Areas([new(10, 10), new(11.5, 10), new(13, 10), new(30, 30), new(30, 31), new(10, 10)]);
    Check(areas.Length == 2 && areas[0] == new HuntSpawnArea.Area(new(11.5, 10), 3, 1.5) && areas[1].Count == 2 && areas[1].Anchor == new RoutePoint(30, 30),
        "a chain at exactly 1.5 is one area, its anchor the middle point; a duplicate counts once; most points first");
    Check(HuntSpawnArea.Areas([new(10, 10), new(11.51, 10)]).Length == 2, "past 1.5: two areas");
    var tie = HuntSpawnArea.Areas([new(20, 20), new(21, 20), new(5, 5), new(5, 5.2)]);
    Check(tie[0].Anchor == new RoutePoint(5, 5) && tie[1].Anchor == new RoutePoint(20, 20), "equal counts: the more compact area, then the lower X");
    Check(HuntSpawnArea.Choose([new(20, 20), new(5, 5)], new(12.5, 12.5)) == new RoutePoint(5, 5), "equal distance: the Site's order wins");
});

Case("A4 a map coordinate's range follows its map's SizeFactor (1 to 1 + 41 x 100 / SizeFactor)", () => {
    Check(HuntSpawnFile.MaximumCoordinate(100) == 42 && Math.Abs(HuntSpawnFile.MaximumCoordinate(95) - 44.157894736842) < 1e-9
        && Math.Abs(HuntSpawnFile.MaximumCoordinate(200) - 21.5) < 1e-12, "maxima 42, 44.2, 21.5");
    Check(HuntSpawnFile.MapCoordinate(new(44.1, 1), 95) && !HuntSpawnFile.MapCoordinate(new(44.1, 1), 100), "44.1: a scale-95 map only");
    Check(HuntSpawnFile.MapCoordinate(new(42, 42), 100) && !HuntSpawnFile.MapCoordinate(new(42.01, 2), 100) && !HuntSpawnFile.MapCoordinate(new(2, 21.6), 200),
        "42 at scale 100; 21.5 at scale 200");
    Check(!HuntSpawnFile.MapCoordinate(new(0.99, 2), 100) && !HuntSpawnFile.MapCoordinate(new(2, 2), 0) && !HuntSpawnFile.MapCoordinate(new(double.NaN, 2), 100),
        "below 1, no SizeFactor, not a number");
    Check(HuntSpawnFile.MapCoordinate(new(44.1, 3)) && !HuntSpawnFile.MapCoordinate(new(44.2, 3)), "with no map: the widest game map (scale 95)");
});

Case("B3 every target and hunt FATE in the shipped file: the bill point is the point \"Flag next\" picks with no entry aetheryte", () => {
    var file = JoinedSpawns();
    int checkedPoints = 0;
    foreach (var (id, target) in file.Targets) {
        var stop = new RouteStop("k", id, "n", "z", 1, target.MapId, target.Points, false);
        var leg = new RouteLeg(stop, 0, null, RouteFare.Unknown, null, 0);
        foreach (var (playerMap, player) in new (uint, RoutePoint?)[] { (0, null), (target.MapId, null), (target.MapId, new(21, 21)), (target.MapId, new(2, 40)) }) {
            var bill = HuntBillSpawn.Point(file, id, target.MapId, 0, playerMap, player);
            Check(bill is { } point && HuntSpawnFile.MapCoordinate(point) && bill == leg.FlagPoint(playerMap, player), $"target {id}");
            checkedPoints++;
        }
    }
    foreach (var (fateId, fate) in file.Fates) {
        var bill = HuntBillSpawn.Point(file, 1, fate.MapId, fateId, fate.MapId, new(21, 21));
        Check(bill == fate.Area, $"FATE {fateId}");
        checkedPoints++;
    }
    Check(checkedPoints == 722 * 4 + 96, $"checked {checkedPoints}");
});

Case("B4 which source a click flags: the spawn point only when nothing else exists; otherwise as 0.0.127", () => {
    static HuntFlagSource Reference(bool following, bool website, bool exact, bool fate, bool leg, bool spawn) =>
        following
            ? (website && exact ? HuntFlagSource.Website : fate ? HuntFlagSource.Fate : leg ? HuntFlagSource.Leg : website ? HuntFlagSource.Website
                : spawn ? HuntFlagSource.Spawn : HuntFlagSource.None)
            : (website ? HuntFlagSource.Website : fate ? HuntFlagSource.Fate : leg ? HuntFlagSource.Leg : spawn ? HuntFlagSource.Spawn : HuntFlagSource.None);
    for (int bits = 0; bits < 64; bits++) {
        bool following = (bits & 1) != 0, website = (bits & 2) != 0, exact = (bits & 4) != 0, fate = (bits & 8) != 0, leg = (bits & 16) != 0, spawn = (bits & 32) != 0;
        if (exact && !website) continue; // an exact point is a website point
        var chosen = HuntFlagChoice.Choose(following, website, exact, fate, leg, spawn);
        Check(chosen == Reference(following, website, exact, fate, leg, spawn), $"case {bits}");
        Check((chosen == HuntFlagSource.Spawn) == (spawn && !website && !fate && !leg), $"spawn only when alone, case {bits}");
        Check((chosen == HuntFlagSource.None) == !(spawn || website || fate || leg), $"none only with no source, case {bits}");
    }
    // The owner's case: bill order, the route report OFF on TEST (no website point), no FATE up, no leg.
    Check(HuntFlagChoice.Choose(false, false, false, false, false, true) == HuntFlagSource.Spawn, "the owner's bill row flags its spawn point");
    Check(HuntFlagChoice.Choose(false, true, false, true, true, true) == HuntFlagSource.Website, "not following: the website's point first");
    Check(HuntFlagChoice.Choose(true, true, false, true, true, true) == HuntFlagSource.Fate, "following: a live FATE before a usual-area point");
    Check(HuntFlagChoice.Choose(true, true, true, true, true, true) == HuntFlagSource.Website, "following: a sighting first");
    Check(HuntFlagChoice.Choose(true, true, false, false, false, true) == HuntFlagSource.Website, "following: a usual-area point before the spawn point");
    Check(HuntFlagChoice.Choose(true, false, false, false, false, false) == HuntFlagSource.None, "nothing: none (the click says so)");
});

// ---- 0.0.127.1 (owner 12-08: "It is not supposed to depend on the site"; PP ruling 12-08): the game owns its route's flags.
// The owner's 0.0.126.1 report: blocked by the firewall on a Daily Tier 1 bill, Mythrilcap done, "it didnt go to next map spot".

Case("W1 the follower's own flags: once per target, once on arrival; at once on arrival when already on its map", () => {
    string? flagged = null, arrival = null;
    Check(HuntRouteOwnFlags.Next("a", false, true, ref flagged, ref arrival) == HuntFollowFlag.NewTarget, "a new target off its map");
    Check(HuntRouteOwnFlags.Next("a", false, true, ref flagged, ref arrival) == HuntFollowFlag.None, "only once");
    Check(HuntRouteOwnFlags.Next("a", true, true, ref flagged, ref arrival) == HuntFollowFlag.Arrival, "arrival on its map");
    Check(HuntRouteOwnFlags.Next("a", true, true, ref flagged, ref arrival) == HuntFollowFlag.None, "arrival only once");
    Check(HuntRouteOwnFlags.Next("b", true, true, ref flagged, ref arrival) == HuntFollowFlag.Arrival && flagged == "b" && arrival == "b",
        "the next target on the same map: its nearest spawn point at once, no wait for any website flag");
    Check(HuntRouteOwnFlags.Next("b", true, true, ref flagged, ref arrival) == HuntFollowFlag.None, "and not again");
    // A click flags and records both keys (FlagClickedTarget); the follower never repeats it.
    flagged = "c"; arrival = "c";
    Check(HuntRouteOwnFlags.Next("c", true, true, ref flagged, ref arrival) == HuntFollowFlag.None, "a clicked target is not flagged again");
});

Case("W2 the website unreachable, the Site's switch on, a lapsed lease: the route still advances and flags after a kill", () => {
    // Daily Tier 1: Mythrilcap finished, then the next targets. Nothing here reads contact, the switch or a website flag:
    // the plan, the follower and HuntRouteOwnFlags are all local.
    RouteLeg Leg(string key, uint target, uint map) =>
        new(new RouteStop(key, target, key, "z", 1, map, [new(10, 10), new(20, 20)], false), 0, null, RouteFare.Here, 0, 0);
    HuntRoutePlan Plan(params RouteLeg[] legs) => new(legs, [], [], 0, 0, 0, true);
    var follower = new HuntRouteFollower();
    string? flagged = null, arrival = null;
    var plan = follower.Choose(Plan(Leg("mythrilcap", 1, 53), Leg("manjusaka", 2, 53), Leg("pephredo", 3, 54)), null, RouteChange.None, out _);
    Check(follower.Current == "mythrilcap", "following Mythrilcap");
    Check(HuntRouteOwnFlags.Next(follower.Current!, true, true, ref flagged, ref arrival) == HuntFollowFlag.Arrival, "on its map: flagged");
    // The kill finishes Mythrilcap: the next bill read re-plans without it (kept is null: the followed target is finished).
    plan = follower.Choose(Plan(Leg("manjusaka", 2, 53), Leg("pephredo", 3, 54)), null, RouteChange.None, out var change);
    Check(change == RouteChange.Finished && follower.Current == "manjusaka" && plan.Legs[0].Stop.Key == "manjusaka", "the route advances");
    Check(HuntRouteOwnFlags.Next(follower.Current!, true, true, ref flagged, ref arrival) == HuntFollowFlag.Arrival,
        "the next target is flagged at once (0.0.126.1 flagged nothing: the Site's switch had stopped following)");
    plan = follower.Choose(Plan(Leg("pephredo", 3, 54)), null, RouteChange.None, out change);
    Check(follower.Current == "pephredo" && HuntRouteOwnFlags.Next(follower.Current!, false, true, ref flagged, ref arrival) == HuntFollowFlag.NewTarget,
        "a target on another map is flagged as the next target");
    // The automatic Hunt maps consent (kept by the PP ruling) is held through the block, though no route report hands back.
    var issued = new DateTime(2026, 12, 8, 21, 0, 0, DateTimeKind.Utc);
    var permissions = new System.Text.Json.Nodes.JsonObject();
    foreach (var key in PermissionAuthority.Keys) permissions[key] = new System.Text.Json.Nodes.JsonObject {
        ["scope"] = key == "marketContribution" ? "account" : "device", ["state"] = "explicit", ["enabled"] = true,
        ["generation"] = "00000000-0000-4000-8000-000000000002", ["decidedAt"] = issued.AddSeconds(-1).ToString("O") };
    var json = new System.Text.Json.Nodes.JsonObject { ["ok"] = true, ["permissionAuthority"] = new System.Text.Json.Nodes.JsonObject {
        ["revision"] = 1, ["deviceBinding"] = new System.Text.Json.Nodes.JsonObject { ["deviceId"] = "00000000-0000-4000-8000-000000000001",
            ["pairedAt"] = issued.AddDays(-1).ToString("O"), ["characterId"] = 100 },
        ["issuedAt"] = issued.ToString("O"), ["expiresAt"] = issued.AddSeconds(30).ToString("O"), ["permissions"] = permissions } };
    var authority = new PermissionAuthority();
    authority.Bind("paired-session:1", "00000000-0000-4000-8000-000000000001");
    Check(authority.Apply(json.ToJsonString(), issued, 0), "presence applied");
    var hand = new HuntRouteHandBack(); // the Site's switch is on: the report and its hand-back are off
    const long blocked = 10 * 60_000;
    Check(!hand.LocalFlags && !authority.Fresh(blocked), "the switch on, the lease lapsed");
    Check(!authority.AutomaticHuntRouteFlags(false, hand.LocalFlags, blocked), "0.0.127's gate (hand-back only) closed here");
    Check(authority.AutomaticHuntRouteFlags(false, HuntRouteOwnFlags.HeldConsent(contactLost: true, hand.LocalFlags), blocked),
        "0.0.127.1: contact lost holds the last decision received");
    Check(!authority.AutomaticHuntRouteFlags(false, HuntRouteOwnFlags.HeldConsent(contactLost: false, hand.LocalFlags), blocked),
        "in contact a lapsed lease still closes it (a fresh presence renews it)");
    authority.Invalidate();
    Check(!authority.AutomaticHuntRouteFlags(false, HuntRouteOwnFlags.HeldConsent(contactLost: true, hand.LocalFlags), blocked + 1),
        "an answer from Gillions still ends it");
});

Case("W3 only one flag, the game's: no website flag is shown while the game follows; sightings and marked clicks are", () => {
    Check(HuntRouteOwnFlags.DropsWebsiteFlag(true, explicitClick: false, sighting: false), "a plan flag or the Site's picker (no marker) while following: dropped");
    Check(!HuntRouteOwnFlags.DropsWebsiteFlag(true, explicitClick: false, sighting: true), "a live sighting: shown (the better point)");
    Check(!HuntRouteOwnFlags.DropsWebsiteFlag(true, explicitClick: true, sighting: false), "a website click marked \"source\":\"click\": shown while following");
    Check(!HuntRouteOwnFlags.DropsWebsiteFlag(false, explicitClick: false, sighting: false)
        && !HuntRouteOwnFlags.DropsWebsiteFlag(false, explicitClick: true, sighting: false), "not following (a route error or isolation): as before");
    // F2: "following" means the game itself flags: automatic flags allowed and a pinned or current stop.
    Check(!HuntRouteOwnFlags.Following(false, null, "6:2:3:1234") && !HuntRouteOwnFlags.Following(false, "6:2:3:1234", null),
        "automatic Hunt maps off: not following, so a website click shows");
    Check(!HuntRouteOwnFlags.Following(true, null, null), "automatic flags on with no stop (no plan yet, all done): not following");
    Check(HuntRouteOwnFlags.Following(true, null, "6:2:3:1234") && HuntRouteOwnFlags.Following(true, "9:0:1:1234", null)
        && HuntRouteOwnFlags.Following(true, "9:0:1:1234", "6:2:3:1234"), "automatic flags on with a current or pinned stop: following");
    Check(!HuntRouteOwnFlags.DropsWebsiteFlag(HuntRouteOwnFlags.Following(false, null, "6:2:3:1234"), explicitClick: false, sighting: false)
        && !HuntRouteOwnFlags.DropsWebsiteFlag(HuntRouteOwnFlags.Following(true, null, null), explicitClick: false, sighting: false)
        && HuntRouteOwnFlags.DropsWebsiteFlag(HuntRouteOwnFlags.Following(true, null, "6:2:3:1234"), explicitClick: false, sighting: false),
        "an unmarked website click: shown with auto flags off or no stop, dropped only while the game flags a stop");
    Check(HuntRouteOwnFlags.HeldConsent(true, false) && HuntRouteOwnFlags.HeldConsent(false, true) && !HuntRouteOwnFlags.HeldConsent(false, false),
        "held whenever contact is lost or the hand-back flags");
});

// ---- 0.0.129.6 (owner 12-16: "The hunt marker map feature should only work when in the area of the mob or on the hunts page.";
// PP ruling 12-19, replacing the 0.0.128.1 owner latch; kept from 12-09: load and login place nothing). An automatic flag needs
// the target's zone (after a zone change, a page opening, a click or a Site choice since load or login) or a hunts page open.
// The gate and the follower are local: nothing here needs the Site (site unreachable behaves the same).

Case("W4 load and login place nothing, even standing on the target's map; then a page, a click or the next zone change in", () => {
    var gate = new HuntFlagGate();
    string? flagged = null, arrival = null;
    gate.Map(53); // the plugin loads (or the player logs in) on the target's map
    for (var frame = 0; frame < 3; frame++) gate.Map(53);
    Check(gate.Quiet && HuntRouteOwnFlags.Next("6:2:3:660", true, gate.Allows(true, false), ref flagged, ref arrival) == HuntFollowFlag.None,
        "already on its map at load: no flag");
    Check(flagged is null && arrival is null, "nothing recorded, so it waits");
    Check(HuntRouteOwnFlags.Next("7:1:0:500", false, gate.Allows(false, false), ref flagged, ref arrival) == HuntFollowFlag.None,
        "a target elsewhere at load: no flag");
    // A Hunts page opening: the waiting target is flagged (arrival, it is on this map), once.
    Check(gate.Allows(true, true) && HuntRouteOwnFlags.Next("6:2:3:660", true, gate.Allows(true, true), ref flagged, ref arrival) == HuntFollowFlag.Arrival,
        "the Hunts page opens: flagged");
    gate.Act(); // TickHuntRoute: a page drawn counts as acting
    Check(HuntRouteOwnFlags.Next("6:2:3:660", true, gate.Allows(true, false), ref flagged, ref arrival) == HuntFollowFlag.None, "and only once");
    // Login again: quiet again; the next zone change into the target's map flags it.
    gate.Reset(); flagged = arrival = null;
    gate.Map(130);
    Check(HuntRouteOwnFlags.Next("6:2:3:660", false, gate.Allows(false, false), ref flagged, ref arrival) == HuntFollowFlag.None, "login in town: nothing");
    gate.Map(0); gate.Map(53); // between areas, then the target's map
    Check(!gate.Quiet && HuntRouteOwnFlags.Next("6:2:3:660", true, gate.Allows(true, false), ref flagged, ref arrival) == HuntFollowFlag.Arrival,
        "the zone change into the target's map flags it");
    // A click also ends the quiet start (it flags its own target itself, FlagClickedTarget).
    var clicked = new HuntFlagGate();
    clicked.Map(53);
    clicked.Act();
    Check(clicked.Allows(true, false), "after a click, the target's zone flags");
});

Case("W5 bills picked up in town: no flag without a page; with the Hunts tab or the overlay open, one", () => {
    var gate = new HuntFlagGate();
    gate.Map(130); gate.Map(131); // moved about since login: not quiet
    string? flagged = null, arrival = null;
    // A bill picked up: a new plan, its target on another map.
    Check(HuntRouteOwnFlags.Next("1:68:0:100", false, gate.Allows(false, false), ref flagged, ref arrival) == HuntFollowFlag.None
        && flagged is null, "no page open: no flag, and the target waits");
    Check(HuntRouteOwnFlags.Next("1:68:0:100", false, gate.Allows(false, true), ref flagged, ref arrival) == HuntFollowFlag.NewTarget,
        "the Hunts page (or the player-opened overlay) opens: the waiting target is flagged");
    Check(HuntRouteOwnFlags.Next("1:68:0:100", false, gate.Allows(false, true), ref flagged, ref arrival) == HuntFollowFlag.None, "once");
    // The same pickup with the tab already open: flagged at once.
    string? f2 = null, a2 = null;
    Check(HuntRouteOwnFlags.Next("2:85:0:59", false, gate.Allows(false, true), ref f2, ref a2) == HuntFollowFlag.NewTarget, "tab open: one flag");
    // Then the player travels there: the arrival flag at the nearest spawn area, once.
    gate.Map(17);
    Check(HuntRouteOwnFlags.Next("2:85:0:59", true, gate.Allows(true, false), ref f2, ref a2) == HuntFollowFlag.Arrival, "entering its zone: arrival");
    Check(HuntRouteOwnFlags.Next("2:85:0:59", true, gate.Allows(true, false), ref f2, ref a2) == HuntFollowFlag.None, "arrival once");
});

Case("W6 after a kill: the next target in this zone is flagged; one in another zone waits for arrival or a page", () => {
    var gate = new HuntFlagGate();
    gate.Map(130); gate.Map(53);
    string? flagged = null, arrival = null;
    Check(HuntRouteOwnFlags.Next("a", true, gate.Allows(true, false), ref flagged, ref arrival) == HuntFollowFlag.Arrival, "hunting in the zone");
    Check(HuntRouteOwnFlags.Next("b", true, gate.Allows(true, false), ref flagged, ref arrival) == HuntFollowFlag.Arrival,
        "the kill moves on to a target on the same map: flagged");
    Check(HuntRouteOwnFlags.Next("c", false, gate.Allows(false, false), ref flagged, ref arrival) == HuntFollowFlag.None && flagged == "b",
        "the next one is in another zone and no page is open: it waits");
    gate.Map(54);
    Check(HuntRouteOwnFlags.Next("c", true, gate.Allows(true, false), ref flagged, ref arrival) == HuntFollowFlag.Arrival, "flagged on arrival");
});

Case("W7 a Site choice after the first presence counts as the site's hunts page; website flags not clicked pass the same gate", () => {
    var gate = new HuntFlagGate();
    gate.Map(130);
    Check(!gate.Site(RouteChange.Pin) && gate.Quiet, "the saved /hunts state at load: not an action");
    Check(gate.Site(RouteChange.Skip) && !gate.Quiet, "a /hunts skip after that: the member acting on the site's page");
    Check(!gate.Site(RouteChange.None), "a presence with nothing new: nothing");
    gate.Reset();
    Check(gate.Quiet && !gate.Site(RouteChange.Pin), "after logout or login the first presence is the saved state again");
    // Website hunt_map flags: a click ("source":"click") and a live sighting pass; anything else only where the gate allows.
    Check(!HuntRouteOwnFlags.DropsUnaskedWebsiteFlag(explicitClick: true, sighting: false, allowed: false), "a site click shows anywhere");
    Check(!HuntRouteOwnFlags.DropsUnaskedWebsiteFlag(explicitClick: false, sighting: true, allowed: false), "a sighting keeps its own rules");
    Check(HuntRouteOwnFlags.DropsUnaskedWebsiteFlag(explicitClick: false, sighting: false, allowed: false), "an unasked website flag in town: dropped");
    Check(!HuntRouteOwnFlags.DropsUnaskedWebsiteFlag(explicitClick: false, sighting: false, allowed: true), "in its zone or with a page open: shown");
});

Case("W8 a live sighting the member did not click shows only with automatic Hunt maps on (PP 12-19); a clicked one always", () => {
    Check(HuntRouteOwnFlags.DropsUnaskedSighting(explicitClick: false, sighting: true, automaticAllowed: false), "an unclicked sighting with automatic off: dropped");
    Check(!HuntRouteOwnFlags.DropsUnaskedSighting(explicitClick: false, sighting: true, automaticAllowed: true), "an unclicked sighting with automatic on: shown");
    Check(!HuntRouteOwnFlags.DropsUnaskedSighting(explicitClick: true, sighting: true, automaticAllowed: false), "a clicked sighting with automatic off: shown");
    Check(!HuntRouteOwnFlags.DropsUnaskedSighting(explicitClick: false, sighting: false, automaticAllowed: false), "not a sighting: the website flag rules decide");
});

Case("W9 a website flag dropped in town is held and flagged once its zone or a hunts page allows it; a newer one replaces it (PP 12-19, option A)", () => {
    var held = new HuntHeldWebsiteFlag<string>();
    var gate = new HuntFlagGate();
    gate.Map(10); gate.Act();                          // in town (map 10), after acting: the next target is on map 20
    bool Allowed(uint map, uint player, bool page) => gate.Allows(player == map, page);
    held.Hold("next", 20);
    Check(held.Release(map => Allowed(map, 10, false)) is null && held.Holding, "in town, no page: still held");
    gate.Map(20);                                      // the zone change into its map
    Check(held.Release(map => Allowed(map, 20, false)) == "next", "on arrival: flagged");
    Check(held.Release(_ => true) is null && !held.Holding, "once only");
    held.Hold("next", 20);
    Check(held.Release(map => Allowed(map, 10, true)) == "next", "a hunts page open: flagged from anywhere");
    held.Hold("old", 20);
    held.Hold("newer", 30);
    Check(held.Release(map => map == 30) == "newer", "a newer command replaces the held one");
    held.Hold("next", 20);
    held.Clear();
    Check(held.Release(_ => true) is null, "a click, logout or reset clears it");
});

Console.WriteLine($"hunt route tests: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static TeleportFares SiteFares(byte[] bytes, out uint[] ids) {
    using var document = JsonDocument.Parse(bytes);
    var places = new Dictionary<uint, TelepoPlace>();
    foreach (var property in document.RootElement.GetProperty("territories").EnumerateObject()) {
        var row = property.Value;
        places[uint.Parse(property.Name)] = new(row.GetProperty("X").GetDouble(), row.GetProperty("Y").GetDouble(),
            row.GetProperty("Expansion").GetInt32(), row.GetProperty("Relay").GetInt32());
    }
    var relays = new Dictionary<int, TelepoRelayLeg[]>();
    foreach (var property in document.RootElement.GetProperty("relays").EnumerateObject())
        relays[int.Parse(property.Name)] = property.Value.EnumerateArray().Select(leg => new TelepoRelayLeg(
            leg.GetProperty("EnterTerritory").GetUInt32(), leg.GetProperty("ExitTerritory").GetUInt32(), leg.GetProperty("Cost").GetInt32())).ToArray();
    ids = [.. places.Keys.Order()];
    return new TeleportFares(places, relays);
}

static IEnumerable<List<RoutePoint>> Permute(List<RoutePoint> items) {
    if (items.Count <= 1) { yield return items; yield break; }
    for (int i = 0; i < items.Count; i++) {
        var rest = items.Where((_, j) => j != i).ToList();
        foreach (var tail in Permute(rest)) yield return [items[i], .. tail];
    }
}

static string FindRoot() {
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        if (File.Exists(Path.Combine(directory.FullName, "GillionsGameSync.csproj"))) return directory.FullName;
    throw new Exception("repository root not found");
}
