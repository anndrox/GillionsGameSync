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

// Two answers: a page that is not from Gillions, and a refusal of Gillions.
const string Page = "<html>Bad request</html>", Refusal = """{"ok":false,"code":"HUNT_ROUTE_FIELDS","error":"synthetic"}""";

// Location sharing off: nothing in the report follows from where the player stands.
await Case("S1 location sharing off: the areas the website would pick, and no estimate", async () => {
    var seen = new List<string>();
    foreach (var at in (Vector3[])[player, World(10.1f, 10.1f), World(39.0f, 2.0f)]) {
        var plugin = Fixture.Plugin(at, null);
        plugin.TravelEnabled = false;
        plugin.Planned(Fixture.Plan());
        plugin.Follow();
        await plugin.SendReports();
        var root = Json(plugin.Site.Bodies.Single());
        Fixture.Check(!root.TryGetProperty("estimate", out _), "no estimate");
        seen.Add(root.GetProperty("target").GetRawText() + root.GetProperty("points").GetRawText());
        Fixture.Check(Same(Target(root), Fixture.Most), "the target's own area is the one with the most points");
        // What changing zones, or a teleport price seen in one, would send.
        plugin.Report(HuntRouteReason.Zone);
        await plugin.SendReports();
        plugin.Report(HuntRouteReason.Quote);
        await plugin.SendReports();
        plugin.Report(HuntRouteReason.Skip);
        await plugin.SendReports();
        Fixture.Check(string.Join(' ', plugin.Site.Bodies.Select(Reason)) == "start bill bill skip", "no reason names the zone or a price seen there");
        Fixture.Check(plugin.Site.Bodies.All(body => !Json(body).TryGetProperty("estimate", out _)), "no estimate in any of them");
    }
    Fixture.Check(seen.Distinct().Count() == 1, "the same report from every place");
});
await Case("S2 location sharing on: the nearest area for the current target only", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await plugin.SendReports();
    var root = Json(plugin.Site.Bodies.Single());
    Fixture.Check(!Same(Target(root), Fixture.Most) && root.TryGetProperty("estimate", out _), "the nearest area and the estimate");
    Fixture.Check(Same(Point(root, 1), Fixture.MostLater), "a later target's area is the one with the most points");
    plugin.Report(HuntRouteReason.Zone);
    await plugin.SendReports();
    Fixture.Check(Reason(plugin.Site.Bodies[1]) == "zone", "the reason as it is");
});
await Case("S3 a waiting report made with location sharing on, sent after it was switched off", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.contact.Lost = true;
    plugin.Planned(Fixture.Plan());
    plugin.Click();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 0, "nothing goes out while contact is lost");
    plugin.Report(HuntRouteReason.Zone);
    plugin.TravelEnabled = false;
    plugin.contact.Lost = false;
    await plugin.SendReports();
    Fixture.Check(Unlocated(plugin.Site.Bodies[0]) && Reason(plugin.Site.Bodies[0]) == "bill", "made again without the location");
    Fixture.Check(plugin.Site.Bodies.Count == 1, "only once");
});
await Case("S4 contact lost until the permission ran out, then back: the area the game flags again", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.ContactIs(lost: true);
    plugin.TravelEnabled = false;
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    plugin.ContactIs(lost: false);
    plugin.TravelEnabled = true;
    await plugin.SendReports();
    var root = Json(plugin.Site.Bodies.Single());
    Fixture.Check(!Same(Target(root), Fixture.Most) && root.TryGetProperty("estimate", out _) && root.GetProperty("reason").GetString() == "contact", "made again with the location");
});
// A pin ends when the player leaves the target's zone after reaching it. With sharing off the report doesn't say so.
await Case("P1 location sharing off: a pin that ends by leaving the zone stays in the report", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.TravelEnabled = false;
    plugin.Pin(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(plugin.GamePinned && Pinned(plugin.Site.Bodies.Single()), "pinned at first");
    plugin.InAndOut(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(!plugin.GamePinned, "the pin has ended in the game");
    Fixture.Check(plugin.Site.Bodies.Count == 1, "no report about it");
    plugin.Report(HuntRouteReason.Bill);
    await plugin.SendReports();
    Fixture.Check(Pinned(plugin.Site.Bodies[1]), "a later report still says pinned");
});
await Case("P2 location sharing on: the end is reported, and switching it off doesn't bring the pin back", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Pin(Fixture.Plan());
    await plugin.SendReports();
    plugin.InAndOut(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(Pinned(plugin.Site.Bodies[0]) && !Pinned(plugin.Site.Bodies[^1]), "the end is reported");
    plugin.TravelEnabled = false;
    await plugin.SendReports();
    Fixture.Check(!Json(plugin.Site.Bodies[^1]).TryGetProperty("estimate", out _) && !Pinned(plugin.Site.Bodies[^1]), "still not pinned");
});
await Case("P3 location sharing off: a pin cleared on /hunts after its zone was left is reported", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.TravelEnabled = false;
    plugin.OnHunts(new(1, Fixture.Key, [], [], 10, 0));
    plugin.Replanned(Fixture.Plan(), RouteChange.Pin);
    plugin.InAndOut(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(Pinned(plugin.Site.Bodies.Single()), "pinned until then");
    Fixture.Check(plugin.OnHunts(new(2, Fixture.Key, [], [], 10, 0)) == RouteChange.None, "a change of something else is no choice of a pin");
    Fixture.Check(plugin.OnHunts(new(3, null, [], [], 11, 0)) == RouteChange.Skip, "the choice asks for a plan");
    plugin.Replanned(Fixture.Plan(), RouteChange.Skip);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && !Pinned(plugin.Site.Bodies[1]), "cleared by the player: reported");
});
await Case("P4 location sharing off: another target ends it", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.TravelEnabled = false;
    plugin.Pin(Fixture.Plan());
    plugin.InAndOut(Fixture.Plan());
    plugin.Replanned(Fixture.Plan(swapped: true), RouteChange.Bill);
    plugin.Replanned(Fixture.Plan(), RouteChange.Bill);
    await plugin.SendReports();
    Fixture.Check(plugin.Target == Fixture.Key && !Pinned(plugin.Site.Bodies.Single()), "the same target later is not pinned");
});
await Case("P5 location sharing off: another character ends it", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.TravelEnabled = false;
    plugin.Character(1);
    plugin.Pin(Fixture.Plan());
    plugin.InAndOut(Fixture.Plan());
    plugin.Character(2);
    plugin.Replanned(Fixture.Plan(), RouteChange.Start);
    await plugin.SendReports();
    Fixture.Check(!Pinned(plugin.Site.Bodies.Single()), "the next character has no pin");
});
await Case("P6 the zone left while contact is lost, then location sharing off: the end is not reported", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.ContactIs(lost: false);
    plugin.Pin(Fixture.Plan());
    await plugin.SendReports();
    plugin.ContactIs(lost: true);
    plugin.InAndOut(Fixture.Plan());
    await plugin.SendReports();
    plugin.TravelEnabled = false;
    plugin.ContactIs(lost: false);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && Pinned(plugin.Site.Bodies[1]) && Unlocated(plugin.Site.Bodies[1]), "the next report still says pinned");
});
// Location sharing switched off: the website gets the same plan without the area and the estimate, as the next report.
await Case("W1 switched off after a report: one more, without the location", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1 && !Unlocated(plugin.Site.Bodies[0]), "with the location before");
    plugin.TravelEnabled = false;
    await plugin.SendReports();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2, "one report at the switch");
    Fixture.Check(Unlocated(plugin.Site.Bodies[1]) && Reason(plugin.Site.Bodies[1]) == "bill", "it holds no location");
});
await Case("W2 switched off during a waiting time: nothing before it ends, then the report without the location", async () => {
    var plugin = Fixture.Plugin(player, null);
    int calls = 0;
    plugin.Site.Answer = () => ++calls == 1 ? (503, """{"ok":false,"code":"SITE_BUSY"}""", 600) : null;
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await plugin.SendReports();
    plugin.TravelEnabled = false;
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1 && plugin.WaitSeconds > 0, "the wait is kept");
    plugin.WaitOver();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && Unlocated(plugin.Site.Bodies[1]), "the next one holds no location");
});
await Case("W3 switched off while a report is under way: whatever comes of it, the next one holds no location", async () => {
    foreach (var answer in new (int, string, int)?[] { null, (500, Page, 0), (409, """{"ok":false,"code":"HUNT_ROUTE_STALE"}""", 0), (400, Refusal, 0) }) {
        var plugin = Fixture.Plugin(player, null);
        int calls = 0;
        plugin.Site.Under = () => { plugin.Site.Under = null; plugin.TravelEnabled = false; };
        plugin.Site.Answer = () => ++calls == 1 ? answer : null;
        plugin.Planned(Fixture.Plan());
        plugin.Follow();
        await plugin.SendReports();
        plugin.WaitOver();
        await plugin.SendReports();
        Fixture.Check(plugin.Site.Bodies.Count == 2 && Unlocated(plugin.Site.Bodies[1]), "one more, without the location");
    }
});
await Case("W4 switched off while contact is lost: the contact report holds no location, and nothing follows it", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.ContactIs(lost: false);
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await plugin.SendReports();
    plugin.ContactIs(lost: true);
    plugin.TravelEnabled = false;
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1, "nothing while contact is lost");
    plugin.ContactIs(lost: false);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && Unlocated(plugin.Site.Bodies[1]) && Reason(plugin.Site.Bodies[1]) == "contact", "one contact report without the location");
});
await Case("W5 switched off with the session changed under way: the resend holds no location", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Character(1);
    plugin.Site.Under = () => { plugin.Site.Under = null; plugin.Session++; plugin.TravelEnabled = false; };
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && Unlocated(plugin.Site.Bodies[1]), "one more, without the location");
});
await Case("W6 switched off with a plan too long to send: the next one goes out, also when it is the plan sent before", async () => {
    var plugin = Fixture.Plugin(World((float)Fixture.Most.X, (float)Fixture.Most.Y), null);
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    await plugin.SendReports();
    plugin.Replanned(Fixture.TooLong(), RouteChange.Bill);
    plugin.TravelEnabled = false;
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1, "a plan too long is not sent");
    plugin.Replanned(Fixture.Plan(), RouteChange.Bill);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && Unlocated(plugin.Site.Bodies[1]), "the next one without the location");
});
await Case("N1 a target without known points: no point with location sharing off, whatever aetheryte is near", async () => {
    var seen = new List<string>();
    foreach (var (at, sharing) in new[] { (new RoutePoint(12, 14), false), (new RoutePoint(33, 8), false), (new RoutePoint(33, 8), true) }) {
        var plugin = Fixture.Plugin(player, null);
        plugin.TravelEnabled = sharing;
        plugin.Planned(Fixture.PlanWithoutPoints(at));
        plugin.Follow();
        await plugin.SendReports();
        var root = Json(plugin.Site.Bodies[^1]);
        var points = root.GetProperty("points").EnumerateArray().ToArray();
        if (sharing) { Fixture.Check(points.All(point => point.ValueKind == JsonValueKind.Array && point[3].GetString() == "aetheryte") && Same(Target(root), at), "with sharing on the aetheryte"); continue; }
        Fixture.Check(points.Length == 2 && points.All(point => point.ValueKind == JsonValueKind.Null) && Same(Target(root), new(0, 0)), "no point for either target");
        seen.Add(root.GetProperty("target").GetRawText() + root.GetProperty("points").GetRawText());
    }
    Fixture.Check(seen.Distinct().Count() == 1, "the same report from every place");
});
// Answers.
await Case("A1 a 400 that is not from Gillions: the points stay on, and the same report goes out again", async () => {
    var plugin = Fixture.Plugin(player, null);
    int calls = 0;
    plugin.Site.Answer = () => ++calls == 1 ? (400, Page, 86400) : null;
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1 && plugin.ContactsProven == 0 && plugin.Failures.Count == 1, "it is no contact with Gillions");
    Fixture.Check(plugin.WaitSeconds is > 0 and < 120, "it can't set a long wait");
    plugin.WaitOver();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && plugin.Site.Bodies.All(HasPoints), "the points stay on");
});
await Case("A2 a 400 from Gillions: once more without the points, then not again", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Site.Answer = () => (400, Refusal, 0);
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    plugin.WaitOver();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Select(HasPoints).SequenceEqual([true, false]), "with the points, then without");
});
await Case("A3 a 409 is answered with a higher number; a wait Gillions asks for is kept", async () => {
    var plugin = Fixture.Plugin(player, null);
    int calls = 0;
    plugin.Site.Answer = () => ++calls switch { 1 => (409, """{"ok":false,"code":"HUNT_ROUTE_STALE"}""", 0), 2 => (503, """{"ok":false,"code":"SITE_BUSY"}""", 600), _ => null };
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1 && plugin.WaitSeconds is > 0 and <= 5, "a 409 waits as well");
    plugin.WaitOver();
    await plugin.SendReports();
    var numbers = plugin.Site.Bodies.Select(body => Json(body).GetProperty("planRevision").GetInt64()).ToArray();
    Fixture.Check(numbers.Length == 2 && numbers[1] > numbers[0] && plugin.WaitSeconds is > 590 and <= 600, "a higher number, then the wait");
});
// #1967: a PC whose clock was ahead left a number in the future with the website, which refuses lower ones until it lets that plan go.
await Case("A7 a number from the future: one report for each wait, each with the number of its own moment, and nothing red or behind", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Site.Answer = () => (409, """{"ok":false,"code":"HUNT_ROUTE_STALE"}""", 0);
    plugin.Planned(Fixture.Plan());
    var most = new[] { 5, 15, 30, 60, 60 };
    for (int i = 0; i < most.Length; i++) {
        plugin.WaitOver();
        await Task.Delay(20);
        long before = SiteClock.OffsetNow.ToUnixTimeMilliseconds();
        await plugin.SendReports();
        Fixture.Check(plugin.Site.Bodies.Count == i + 1, "one report for each wait");
        Fixture.Check(Json(plugin.Site.Bodies[i]).GetProperty("planRevision").GetInt64() >= before || i == 0, "numbered when it goes");
        Fixture.Check(plugin.WaitSeconds > most[i] - 2 && plugin.WaitSeconds <= most[i], "5, 15, 30, then 60 s");
    }
    Fixture.Check(plugin.Failures.Count == 0 && plugin.Behind == 0 && plugin.ContactsProven == most.Length, "no failure, and not behind");
    plugin.Site.Answer = () => null;
    plugin.WaitOver();
    await plugin.SendReports();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == most.Length + 1, "taken once, then nothing more");
});
await Case("A4 a 403 that switches the route off ends the report", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Site.Answer = () => (403, """{"ok":false,"code":"HUNT_ROUTE_DISABLED"}""", 0);
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1, "not sent again");
});
await Case("A6 a 403 with a reason of its own is a wait; a 403 from elsewhere is no contact", async () => {
    foreach (var (text, contacts) in new[] { ("""{"ok":false,"code":"SYNTHETIC"}""", 1), (Page, 0) }) {
        var plugin = Fixture.Plugin(player, null);
        plugin.Site.Answer = () => (403, text, 0);
        plugin.Planned(Fixture.Plan());
        await plugin.SendReports();
        Fixture.Check(plugin.Site.Bodies.Count == 1 && plugin.WaitSeconds > 0, "it waits");
        Fixture.Check(plugin.ContactsProven == contacts && plugin.Failures.Count == 1 - contacts, "it is no contact with Gillions");
    }
});
await Case("A5 contact lost and back: the newest plan goes out as contact", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.ContactIs(lost: false);
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    plugin.ContactIs(lost: true);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1, "nothing while contact is lost");
    plugin.ContactIs(lost: false);
    Fixture.Check(plugin.AwaitsContactReport, "the hand-back waits");
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && Json(plugin.Site.Bodies[1]).GetProperty("reason").GetString() == "contact" && !plugin.AwaitsContactReport, "one contact report");
});
// #1479: the "Skip FATE targets" setting goes along only to a website that names the field.
const string Named = """{"ok":true,"huntRoute":{"schemaVersion":1,"planner":"game","acceptsReports":true,"reportFields":["other","skipFateTargets"]}}""";
const string Unnamed = """{"ok":true,"huntRoute":{"schemaVersion":1,"planner":"game","acceptsReports":true}}""";
await Case("F1 a website that doesn't name the field never gets it", async () => {
    foreach (var presence in new[] { Unnamed, Named.Replace("skipFateTargets", "SkipFateTargets"), Named.Replace("""["other","skipFateTargets"]""", "\"skipFateTargets\""), Named.Replace("\"skipFateTargets\"", "7") }) {
        var plugin = Fixture.Plugin(player, null);
        plugin.Presence(presence);
        plugin.Planned(Fixture.Plan(), skipFate: true);
        await plugin.SendReports();
        Fixture.Check(plugin.Site.Bodies.Count == 1 && SkipFate(plugin.Site.Bodies[0]) is null, "the field is left out");
    }
});
await Case("F2 the first presence that names it gets the setting at once, the next ones nothing", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Presence(Unnamed);
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    plugin.Presence(Named);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Select(SkipFate).SequenceEqual([null, false]), "one report with the setting");
    plugin.Presence(Named);
    plugin.Presence(Named);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2, "and no more");
});
await Case("F3 a changed setting is sent also when the route stays the same", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Presence(Named);
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    plugin.Replanned(Fixture.Plan(), RouteChange.Bill);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1, "nothing without a change");
    plugin.Replanned(Fixture.Plan(), RouteChange.Bill, skipFate: true);
    await plugin.SendReports();
    plugin.Replanned(Fixture.Plan(), RouteChange.Bill);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Select(SkipFate).SequenceEqual([false, true, false]), "one report for each change");
});
await Case("F4 a waiting report is made again when the website stops naming the field", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Presence(Named);
    plugin.contact.Lost = true;
    plugin.Planned(Fixture.Plan(), skipFate: true);
    await plugin.SendReports();
    plugin.contact.Lost = false;
    plugin.Presence(Unnamed);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1 && SkipFate(plugin.Site.Bodies[0]) is null, "sent without it");
});
await Case("F5 refused although it is named: once more without it, with the points, and no loop", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Site.Answer = () => SkipFate(plugin.Site.Bodies[^1]) is null ? null : (400, Refusal, 0);
    plugin.Presence(Named);
    plugin.Planned(Fixture.Plan(), skipFate: true);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Select(SkipFate).SequenceEqual([true, null]) && HasPoints(plugin.Site.Bodies[1]), "once more, the points stay");
    plugin.Presence(Named);
    plugin.Replanned(Fixture.Plan(swapped: true), RouteChange.Bill, skipFate: true);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 3 && SkipFate(plugin.Site.Bodies[2]) is null, "still without it while presence goes on naming it");
    plugin.Site.Answer = null;
    plugin.Presence(Unnamed);
    plugin.Presence(Named);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 4 && SkipFate(plugin.Site.Bodies[3]) == true, "back when a website names it anew");
});
await Case("F6 refused for another reason: without the setting, then without the points, then not again", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Site.Answer = () => (400, Refusal, 0);
    plugin.Presence(Named);
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    plugin.WaitOver();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Select(body => (SkipFate(body), HasPoints(body))).SequenceEqual([(false, true), (null, true), (null, false)]), "three reports");
});
await Case("F7 contact lost and back: a refused field is tried again", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.ContactIs(lost: false);
    plugin.Site.Answer = () => SkipFate(plugin.Site.Bodies[^1]) is null ? null : (400, Refusal, 0);
    plugin.Presence(Named);
    plugin.Planned(Fixture.Plan(), skipFate: true);
    await plugin.SendReports();
    plugin.Site.Answer = null;
    plugin.ContactIs(lost: true);
    plugin.ContactIs(lost: false);
    await plugin.SendReports();
    Fixture.Check(Reason(plugin.Site.Bodies[^1]) == "contact" && SkipFate(plugin.Site.Bodies[^1]) == true, "the contact report has it");
});
await Case("F8 a 400 that is not from Gillions leaves the field on", async () => {
    var plugin = Fixture.Plugin(player, null);
    int calls = 0;
    plugin.Site.Answer = () => ++calls == 1 ? (400, Page, 0) : null;
    plugin.Presence(Named);
    plugin.Planned(Fixture.Plan(), skipFate: true);
    await plugin.SendReports();
    plugin.WaitOver();
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Select(SkipFate).SequenceEqual([true, true]), "the same report again");
});
await Case("F9 the report says what its plan was made with, not what was clicked since", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Presence(Named);
    plugin.Planned(Fixture.Plan());
    plugin.configuration.SkipHuntFateTargets = true;
    plugin.Report(HuntRouteReason.Zone);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1 && SkipFate(plugin.Site.Bodies[0]) == false, "the plan still holds its FATE targets");
});
await Case("F10 only FATE targets left and skipped: no target, and the setting says why", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Presence(Named);
    plugin.Planned(HuntRoutePlan.Empty, skipFate: true);
    await plugin.SendReports();
    var root = Json(plugin.Site.Bodies.Single());
    Fixture.Check(root.GetProperty("target").ValueKind == JsonValueKind.Null && root.GetProperty("order").GetArrayLength() == 0 && SkipFate(plugin.Site.Bodies[0]) == true, "an empty plan with the setting");
});
// Another character.
await Case("L1 a waiting report ends with a logout", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Character(1);
    plugin.contact.Lost = true;
    plugin.Planned(Fixture.Plan());
    plugin.Character(0);
    plugin.Character(2);
    plugin.contact.Lost = false;
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 0, "the next character sends nothing of it");
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1, "the next character's own plan goes out, also when it is the same");
});
await Case("L2 a report under way ends with a logout", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Character(1);
    plugin.Site.Under = () => { plugin.Site.Under = null; plugin.Character(0); plugin.Character(2); };
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 1, "it is not sent again for the next character");
});
await Case("L3 the session changes under way: the same character's report goes out again", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Character(1);
    plugin.Site.Under = () => { plugin.Site.Under = null; plugin.Session++; };
    plugin.Planned(Fixture.Plan());
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 2 && plugin.Site.Bodies[0].SequenceEqual(plugin.Site.Bodies[1]), "the same bytes once more");
});
await Case("L4 a logout while the contact report waits: the website's flags are not held back", async () => {
    var plugin = Fixture.Plugin(player, null);
    plugin.Character(1);
    plugin.ContactIs(lost: false);
    plugin.Planned(Fixture.Plan());
    plugin.ContactIs(lost: true);
    plugin.ContactIs(lost: false);
    plugin.Character(2);
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count == 0 && !plugin.AwaitsContactReport, "no plan to wait for");
});

// After a login: the overlay opened by itself, nothing is flagged yet, and the player clicks a row the route leaves out (its FATE
// is up). The click makes the overlay count as a hunts page; the followed target's own flag must not come over the clicked row.
Plugin AfterLogin(uint map) {
    var plugin = Fixture.Plugin(player, null);
    plugin.PageOpen = false;
    plugin.clientState.MapId = map;
    plugin.fateLocal.Hunts = new(new(1, 66, Fixture.Territory, 0), map, long.MaxValue, true, [new(Fixture.FateId, "FATE", 50, 0, "Running", null, fate)], "Zone");
    plugin.Planned(Fixture.Plan());
    plugin.Follow();
    Fixture.Check(plugin.huntMapGui.Flags.Count == 0, "no flag by itself after a login");
    return plugin;
}
await Case("K1 the first click after a login, the followed target in another zone", () => {
    var plugin = AfterLogin(Fixture.OtherMap);
    plugin.ClickRow(99, Fixture.OtherMap, Fixture.FateId);
    plugin.PageOpen = true;
    plugin.Follow();
    Fixture.Check(plugin.huntMapGui.Flags.Count == 1 && plugin.huntMapGui.Flags[0].MapRow == Fixture.OtherMap, "the clicked row stays marked");
    plugin.clientState.MapId = Fixture.MapId;
    plugin.Follow();
    Fixture.Check(plugin.huntMapGui.Flags.Count == 2 && plugin.huntMapGui.Flags[1].MapRow == Fixture.MapId, "reaching the followed target's zone still flags it");
    return Task.CompletedTask;
});
await Case("K2 the first click after a login, the followed target in the player's zone", () => {
    var plugin = AfterLogin(Fixture.MapId);
    plugin.ClickRow(99, Fixture.MapId, Fixture.FateId);
    plugin.Follow();
    Fixture.Check(plugin.huntMapGui.Flags.Count == 1, "the clicked row stays marked");
    return Task.CompletedTask;
});
await Case("K3 Mark only on a later target as the first click after a login", () => {
    var plugin = AfterLogin(Fixture.MapId);
    plugin.MarkOnly(leg: 1);
    plugin.Follow();
    Fixture.Check(plugin.huntMapGui.Flags.Count == 1, "the marked target stays marked");
    return Task.CompletedTask;
});
await Case("K4 a first click that finds no map point leaves the followed target its flag", () => {
    var plugin = AfterLogin(Fixture.OtherMap);
    plugin.ClickRow(99, Fixture.OtherMap, 0);
    plugin.PageOpen = true;
    plugin.Follow();
    Fixture.Check(plugin.huntMapGui.Flags.Count == 1 && plugin.huntMapGui.Flags[0].MapRow == Fixture.MapId, "the followed target is flagged");
    return Task.CompletedTask;
});
Console.WriteLine($"hunt report position tests: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static JsonElement Json(byte[] body) => JsonDocument.Parse(body).RootElement;
static string? Reason(byte[] body) => Json(body).GetProperty("reason").GetString();
static RoutePoint Point(JsonElement root, int at) => new(root.GetProperty("points")[at][1].GetDouble(), root.GetProperty("points")[at][2].GetDouble());
static bool Pinned(byte[] body) => Json(body).GetProperty("target").GetProperty("pinned").GetBoolean();
static bool Unlocated(byte[] body) => !Json(body).TryGetProperty("estimate", out _) && Same(Target(Json(body)), Fixture.Most);
static bool? SkipFate(byte[] body) => Json(body).TryGetProperty("skipFateTargets", out var setting) ? setting.GetBoolean() : null;
static bool HasPoints(byte[] body) => Json(body).TryGetProperty("points", out _);
static RoutePoint Target(JsonElement root) => new(root.GetProperty("target").GetProperty("mapX").GetDouble(), root.GetProperty("target").GetProperty("mapY").GetDouble());
static bool Same(RoutePoint a, RoutePoint b) => Math.Abs(a.X - b.X) < 0.051 && Math.Abs(a.Y - b.Y) < 0.051;
static Vector3 World(float x, float y) => new((x - 21.48f) / 0.02f, 3, (y - 21.48f) / 0.02f);

// The flag in the game stands on the position this PC read, and no report holds it: every coordinate sent is a spawn area's.
async Task Expect(Plugin plugin, Vector3 read) {
    var flag = plugin.huntMapGui.Flags.LastOrDefault();
    Fixture.Check(flag is not null && Math.Abs(flag.RawX - read.X * 1000) < 2 && Math.Abs(flag.RawY - read.Z * 1000) < 2, "the flag in the game is on the position this PC read");
    await plugin.SendReports();
    Fixture.Check(plugin.Site.Bodies.Count > 0 && plugin.Failures.Count == 0, "a report was sent");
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
    internal const uint Territory = 956, MapId = 695, OtherMap = 700, NameId = 4321, TargetId = 77;
    internal const ushort FateId = 1501;
    internal const string Key = "1:1:0:77";
    private static readonly RoutePoint[] Spawns = [new(10, 10), new(10.4, 10), new(10.2, 10.4), new(30, 31), new(30.4, 31)];
    private static readonly RoutePoint[] Later = [new(35, 12), new(35.2, 12.2), new(26, 30)]; // the last one is the nearest to the player
    internal static RoutePoint Most => HuntSpawnArea.Choose(Spawns, null)!.Value;
    internal static RoutePoint MostLater => HuntSpawnArea.Choose(Later, null)!.Value;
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
    internal static HuntRoutePlan Plan(bool swapped = false) {
        RouteLeg Leg(string key, uint target, RoutePoint[] points) =>
            new(new(key, target, "Target", "Zone", Territory, MapId, points, false), 0, null, RouteFare.Here, 0, 10);
        RouteLeg first = Leg(Key, TargetId, Spawns), second = Leg("1:1:1:78", 78, Later);
        return new(swapped ? [second, first] : [first, second], [new("Region", 0, 2)], [], 0, 0, 20, true, 2);
    }
    // Two targets a new patch added: no known points, so the flag goes to the zone's aetheryte the planner uses.
    internal static HuntRoutePlan PlanWithoutPoints(RoutePoint aetheryte) {
        var plan = Plan();
        return plan with { Legs = [.. plan.Legs.Select(leg => leg with { Stop = leg.Stop with { Points = [] }, Entry = null, Fallback = new(1, Territory, MapId, aetheryte, "Aetheryte") })] };
    }
    // More targets than a report may hold.
    internal static HuntRoutePlan TooLong() {
        var plan = Plan();
        return plan with { Legs = [plan.Legs[0], .. Enumerable.Range(0, 111).Select(i => plan.Legs[1] with { Stop = plan.Legs[1].Stop with { Key = $"2:{i}:0:{i + 100}" } })] };
    }
}
