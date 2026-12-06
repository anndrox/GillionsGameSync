// Release B (12-06): design v2 tests for point 6 (the breaker) and point 9 (frame-time budgets), plus the pre-JIT skips.
// A fake monotonic clock and synthetic costs; no game, Dalamud, sockets or live settings.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using GillionsGameSync;

Console.OutputEncoding = Encoding.UTF8; // "µs" in names and the overhead line.
var failures = new List<string>();
int assertions = 0, cases = 0;
void Check(bool ok, string why) { assertions++; if (!ok) throw new Exception(why); }
void Case(string name, Action run) {
    cases++;
    try { run(); Console.WriteLine("PASS " + name); }
    catch (Exception e) { failures.Add(name + ": " + e.Message); Console.WriteLine("FAIL " + name + ": " + e.Message); }
}

// ---- point 6: episodes ----

Case("F1 three consecutive failing frames, then a success: one episode, not paused", () => {
    var h = new Harness();
    foreach (var t in new long[] { 0, 16, 32 }) h.Fail("Hunt bills", t);
    h.Ok("Hunt bills", 48);
    Check(!h.Iso.IsPaused("Hunt bills") && h.Notes.Count == 0, "a single short fault paused the feature");
});

Case("F2 three separate episodes within 60 s: paused, the note written once, other features still called", () => {
    var h = new Harness();
    foreach (var t in new long[] { 0, 5_000, 10_000 }) { h.Fail("Hunt bills", t); h.Ok("Hunt bills", t + 16); }
    Check(h.Iso.IsPaused("Hunt bills"), "3 episodes in 60 s did not pause");
    Check(h.Notes.Count == 1 && h.Notes[0] == "Hunt bills|None|InvalidOperationException", "note: " + string.Join(";", h.Notes));
    for (var t = 20_000L; t < 40_000; t += 1_000) { h.Fail("Hunt bills", t); h.Ok("Hunt bills", t + 16); }
    Check(h.Notes.Count == 1, "the note was written more than once");
    Check(h.Gate("Hunt focus", 50_000) == FeatureIsolation.Gate.Run && h.Gate("travel upload", 50_000) == FeatureIsolation.Gate.Run, "other features stopped");
});

Case("F3 two episodes: not paused", () => {
    var h = new Harness();
    foreach (var t in new long[] { 0, 5_000 }) { h.Fail("Hunt bills", t); h.Ok("Hunt bills", t + 16); }
    Check(!h.Iso.IsPaused("Hunt bills"), "2 episodes paused");
});

Case("F4 three episodes spread over more than 60 s: not paused", () => {
    var h = new Harness();
    foreach (var t in new long[] { 0, 31_000, 62_000, 93_000, 124_000 }) { h.Fail("Hunt bills", t); h.Ok("Hunt bills", t + 16); }
    Check(!h.Iso.IsPaused("Hunt bills"), "episodes 31 s apart paused");
});

Case("F5 a 10 s unbroken episode with 3 or more failing ticks: paused", () => {
    var h = new Harness();
    foreach (var t in new long[] { 0, 5_000, 10_000 }) h.Fail("Retainer ventures", t);
    Check(h.Iso.IsPaused("Retainer ventures") && h.Notes.Count == 1, "a deterministic failure did not pause");
});

Case("F6 a 10 s episode of only 2 failing ticks: not paused", () => {
    var g = new Harness();
    g.Fail("Retainer ventures", 0); g.Fail("Retainer ventures", 10_000);
    Check(!g.Iso.IsPaused("Retainer ventures"), "2 ticks over 10 s paused");
});

Case("F7 load flicker (Reviewer): fail/ok/fail/ok/fail inside 100 ms is one episode, so no pause", () => {
    var h = new Harness();
    h.Fail("Hunt bills", 0); h.Ok("Hunt bills", 20); h.Fail("Hunt bills", 40); h.Ok("Hunt bills", 60); h.Fail("Hunt bills", 80); h.Ok("Hunt bills", 100);
    Check(!h.Iso.IsPaused("Hunt bills"), "flicker inside 100 ms paused");
    // The join is 1 s, not wider: the same pattern 2 s apart is three episodes and pauses.
    var g = new Harness();
    foreach (var t in new long[] { 0, 2_000, 4_000 }) { g.Fail("Hunt bills", t); g.Ok("Hunt bills", t + 20); }
    Check(g.Iso.IsPaused("Hunt bills"), "episodes 2 s apart were joined");
    // A flicker that lasts 10 s is one long episode with many failing ticks, and pauses.
    var f = new Harness();
    for (var t = 0L; t <= 10_000; t += 40) { f.Fail("Hunt bills", t); f.Ok("Hunt bills", t + 20); }
    Check(f.Iso.IsPaused("Hunt bills"), "a 10 s flicker never paused");
});

// ---- exclusions ----

Case("X1 OperationCanceledException and SyncNotStartedException never count", () => {
    foreach (var error in new Exception[] { new OperationCanceledException(), new TaskCanceledException(), new SyncNotStartedLike("Game Sync is shutting down.") }) {
        var h = new Harness();
        for (var t = 0L; t < 60_000; t += 1_000) { h.Fail("Hunt bills", t, error); if (t % 3_000 == 0) h.Ok("Hunt bills", t + 16); }
        for (var t = 60_000L; t < 80_000; t += 1_000) h.Fail("Hunt bills", t, error);
        Check(!h.Iso.IsPaused("Hunt bills") && h.Notes.Count == 0, error.GetType().Name + " counted");
    }
});

Case("X2 ObjectDisposedException never counts after dispose, but counts before", () => {
    var before = new Harness();
    foreach (var t in new long[] { 0, 5_000, 10_000 }) before.Fail("Hunt bills", t, new ObjectDisposedException("x"));
    Check(before.Iso.IsPaused("Hunt bills"), "ObjectDisposedException before dispose did not count");
    var after = new Harness(disposed: true);
    for (var t = 0L; t < 60_000; t += 1_000) after.Fail("Hunt bills", t, new ObjectDisposedException("x"));
    Check(!after.Iso.IsPaused("Hunt bills"), "ObjectDisposedException after dispose counted");
});

// ---- core and registry ----

Case("C1 a core component failing for 60 s is never paused; nor a container", () => {
    var h = new Harness();
    foreach (var name in new[] { "sync reliability", "presence", "sharing permissions", "private permission changes", "Hunt coverage reset", "framework update", "status display" })
        for (var t = 0L; t < 60_000; t += 100) h.Fail(name, t);
    Check(h.Notes.Count == 0, "core or container paused: " + string.Join(";", h.Notes));
});

Case("C2 an unregistered name is core at runtime; registry names are unique and flagged as designed", () => {
    var h = new Harness();
    for (var t = 0L; t < 60_000; t += 100) h.Fail("no such component", t);
    Check(!h.Iso.IsPaused("no such component") && h.Notes.Count == 0, "unregistered name paused");
    var spec = FeatureRegistry.Find("no such component");
    Check(spec.Kind == ComponentKind.Core && !spec.Deferrable, "unregistered fallback is not core and never deferred");
    Check(FeatureRegistry.All.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count() == FeatureRegistry.All.Length && FeatureRegistry.All.Length >= 52, "registry");
    string[] deferrable = ["presence", "FATE observation", "Watched FATEs", "Hunt awareness", "dashboard", "market", "Hunt map requests", "website links",
        "website item links", "Hunts tab", "Hunt progress display", "appearance status", "Hunt route"];
    Check(FeatureRegistry.All.Where(s => s.Deferrable).Select(s => s.Name).Order(StringComparer.Ordinal).SequenceEqual(deferrable.Order(StringComparer.Ordinal)), "deferrable set");
    Check(FeatureRegistry.Find("presence").Kind == ComponentKind.Core, "presence must stay core");
});

// ---- while paused ----

Case("W1 a paused feature's tick count stays 0 over 1,000 further ticks; the warning is logged once", () => {
    var clock = new Clock();
    var iso = new FeatureIsolation(() => clock.T);
    var warnings = 0;
    var observation = new BackgroundObservation((_, _) => warnings++, iso);
    var calls = 0;
    foreach (var t in new long[] { 0, 5_000, 10_000 }) {
        clock.T = t;
        observation.Run("Hunt focus", 0, DateTime.UtcNow, (_, _) => { calls++; throw new InvalidOperationException("synthetic"); });
    }
    Check(iso.IsPaused("Hunt focus") && calls == 3 && warnings == 1, $"setup: paused {iso.IsPaused("Hunt focus")}, calls {calls}, warnings {warnings}");
    var ran = 0;
    for (var i = 0; i < 1_000; i++) {
        clock.T += 16;
        if (observation.Run("Hunt focus", 0, DateTime.UtcNow, (_, _) => ran++)) throw new Exception("a paused Run returned true");
    }
    Check(ran == 0, $"a paused feature ran {ran} times");
    Check(observation.Run("Hunt map requests", 0, DateTime.UtcNow, (_, _) => { }), "other features stopped");
    Check(observation.Run("Hunt observation", 0, DateTime.UtcNow, (_, _) => true, false), "the value overload lost its result");
});

// ---- the refusal half ----

Case("R1 3 x CLIENT_VERSION_UNSUPPORTED on Travel pauses travel upload only", () => {
    var h = new Harness();
    h.Iso.Refused(SyncCategory.Travel, "CLIENT_VERSION_UNSUPPORTED"); h.Iso.Refused(SyncCategory.Travel, "CLIENT_VERSION_UNSUPPORTED");
    Check(!h.Iso.IsPaused("travel upload"), "2 refusals paused");
    Check(h.Iso.Refused(SyncCategory.Travel, "CLIENT_VERSION_UNSUPPORTED"), "the third refusal did not pause");
    Check(h.Iso.IsPaused("travel upload") && !h.Iso.IsPaused("travel observation") && !h.Iso.IsPaused("FATE upload")
        && !h.Iso.LanePaused(PausedLane.Hunt) && !h.Iso.LanePaused(PausedLane.Submarine), "travel refusal paused more than travel upload");
    for (var i = 0; i < 5; i++) h.Iso.Refused(SyncCategory.Travel, "CLIENT_VERSION_UNSUPPORTED");
    Check(h.Notes.SequenceEqual(["travel upload|None|CLIENT_VERSION_UNSUPPORTED"]), "notes: " + string.Join(";", h.Notes));
});

Case("R2 3 x HUNT_COVERAGE_CAPABILITY_REQUIRED pauses the hunt lane while Submarines still send", () => {
    var h = new Harness();
    for (var i = 0; i < 3; i++) h.Iso.Refused(SyncCategory.Hunt, "HUNT_COVERAGE_CAPABILITY_REQUIRED");
    Check(h.Iso.LanePaused(PausedLane.Hunt) && !h.Iso.LanePaused(PausedLane.Submarine), "lanes");
    Check(!h.Iso.IsPaused("private uploads") && h.Gate("private uploads", 0) == FeatureIsolation.Gate.Run, "the whole private uploads component paused");
    Check(h.Notes.SequenceEqual(["private uploads|Hunt|HUNT_COVERAGE_CAPABILITY_REQUIRED"]), "notes: " + string.Join(";", h.Notes));
    for (var i = 0; i < 3; i++) h.Iso.Refused(SyncCategory.Submarine, "CLIENT_VERSION_UNSUPPORTED");
    Check(h.Iso.LanePaused(PausedLane.Submarine) && h.Notes.Count == 2, "submarine lane");
});

Case("R3 3 x FATE_SCHEMA_UNSUPPORTED pauses FATE upload", () => {
    var h = new Harness();
    for (var i = 0; i < 3; i++) h.Iso.Refused(SyncCategory.Fate, "FATE_SCHEMA_UNSUPPORTED");
    Check(h.Iso.IsPaused("FATE upload") && !h.Iso.IsPaused("FATE observation"), "FATE upload");
});

Case("R4 FATE_SOURCE_UNSUPPORTED, 503, 429 and other refusals never pause", () => {
    var h = new Harness();
    foreach (var category in Enum.GetValues<SyncCategory>())
        foreach (var code in new string?[] { "FATE_SOURCE_UNSUPPORTED", null, "SITE_BUSY", "RATE_LIMITED", "TESTING_PRODUCT_REQUIRED", "HUNT_CAPABILITY_REQUIRED",
                     "PERMISSION_REQUIRED", "FATE_STALE", "CHARACTER_MISMATCH", "client_version_unsupported" })
            for (var i = 0; i < 5; i++) Check(!h.Iso.Refused(category, code), $"{category} {code} paused");
    Check(h.Notes.Count == 0, "notes: " + string.Join(";", h.Notes));
});

Case("R5 a category with no row pauses nothing (desynthesis-style CLIENT_VERSION_UNSUPPORTED)", () => {
    var h = new Harness();
    foreach (var category in new[] { SyncCategory.Retainer, SyncCategory.Gil, SyncCategory.Inventory, SyncCategory.Sections, SyncCategory.Presence, SyncCategory.HuntMap, SyncCategory.ItemLink })
        for (var i = 0; i < 5; i++) Check(!h.Iso.Refused(category, "CLIENT_VERSION_UNSUPPORTED"), category + " paused");
    Check(h.Notes.Count == 0 && FeatureRegistry.All.All(s => !h.Iso.IsPaused(s.Name)), "something paused");
});

Case("R6 refusals from several threads pause once and write one note", () => {
    var notes = 0;
    var iso = new FeatureIsolation(() => 0) { Paused = (_, _, _) => Interlocked.Increment(ref notes) };
    Parallel.For(0, 64, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => iso.Refused(SyncCategory.Travel, "TRAVEL_CLIENT_UNSUPPORTED"));
    Check(iso.IsPaused("travel upload") && notes == 1, $"notes {notes}");
});

// ---- answer 1: permission off while paused ----

Case("A1 permission off while paused: the same clears and cancels as unpaused", () => {
    (string Consent, string Feature)[] pairs = [
        ("private permission changes", "private uploads"), ("private permission changes", "Hunt bills"), ("appearance permission", "character appearance"),
        ("travel permission", "travel upload"), ("travel permission", "travel observation"), ("market permission", "market"),
        ("Party Finder permission", "Party Finder"), ("sharing permissions", "Hunt focus"), ("private upload cancellation", "private uploads"),
    ];
    foreach (var (consent, feature) in pairs) {
        int Cleared(bool paused, bool lanePaused) {
            var clock = new Clock();
            var iso = new FeatureIsolation(() => clock.T);
            var observation = new BackgroundObservation((_, _) => { }, iso);
            if (paused) foreach (var t in new long[] { 0, 5_000, 10_000 }) { clock.T = t; observation.Run(feature, 0, DateTime.UtcNow, (_, _) => throw new InvalidOperationException()); }
            if (lanePaused) for (var i = 0; i < 3; i++) iso.Refused(SyncCategory.Hunt, "HUNT_COVERAGE_CAPABILITY_REQUIRED");
            Check(iso.IsPaused(feature) == paused, $"{feature} setup");
            var permission = true; var cleared = 0;
            for (var frame = 0; frame < 20; frame++) {
                clock.T += 16;
                iso.BeginFrame();
                if (frame == 10) permission = false; // The fake permission source turns off.
                observation.Run(consent, 0, DateTime.UtcNow, (_, _) => { if (!permission) cleared++; });
                observation.Run(feature, 0, DateTime.UtcNow, (_, _) => { });
                iso.EndFrame();
            }
            return cleared;
        }
        var unpaused = Cleared(false, false);
        Check(unpaused == 10 && Cleared(true, false) == unpaused && Cleared(false, true) == unpaused, $"{consent} did not run while {feature} was paused");
    }
});

// ---- reload, journal and health ----

Case("J1 a reload (a new breaker) is not paused; the journal paused line holds no message text", () => {
    var h = new Harness();
    foreach (var t in new long[] { 0, 5_000, 10_000 }) h.Fail("Hunt bills", t);
    Check(h.Iso.IsPaused("Hunt bills"), "setup");
    var reloaded = new FeatureIsolation(() => 0);
    Check(FeatureRegistry.All.All(s => !reloaded.IsPaused(s.Name)) && !reloaded.LanePaused(PausedLane.Hunt), "a reload stayed paused");
    var secret = new InvalidOperationException(@"C:\Users\someone\token=fixture-secret-0123 player@example.com");
    var line = JournalLine(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Paused) { Feature = "Hunt bills", ErrorType = secret.GetType().Name });
    Check(line.Contains("\"c\":\"feature\",\"e\":\"paused\"") && line.Contains("\"f\":\"Hunt bills\"") && line.Contains("\"error\":\"InvalidOperationException\""), line);
    Check(!line.Contains("someone") && !line.Contains("fixture") && !line.Contains('@'), line);
    var bad = JournalLine(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Paused) { Feature = "Hunt bills player@example.com", ErrorType = "List`1", Code = "secret token" });
    Check(!bad.Contains("\"f\"") && !bad.Contains("\"error\"") && !bad.Contains("\"code\""), bad);
    Check(Journal.SafeErrorType("Authorization") is null && Journal.SafeErrorType("Cookie") is null && Journal.SafeErrorType("HttpRequestException") == "HttpRequestException", "type name filter");
    var slow = JournalLine(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Slow) { Feature = "market", LowMicroseconds = 512, HighMicroseconds = 609 });
    var back = JournalLine(new JournalEntry(DateTime.UtcNow, null, JournalEvent.UnderBudget) { Feature = Journal.TotalFeature });
    Check(slow.Contains("\"e\":\"slow\",\"f\":\"market\",\"p95_lo_us\":512,\"p95_hi_us\":609") && back.Contains("\"e\":\"underbudget\",\"f\":\"all features\""), slow + " " + back);
});

Case("J2 the health dot: a paused feature is Red with one tooltip line; its permission off drops it", () => {
    var health = new SyncHealth();
    var permission = true;
    health.Paused("Hunt uploads", "HUNT_COVERAGE_CAPABILITY_REQUIRED", () => permission);
    health.Paused("Hunt uploads", "HUNT_COVERAGE_CAPABILITY_REQUIRED", () => permission);
    var contact = new ContactMonitor(); var behind = new BehindTracker();
    Check(health.Level(contact, behind, 0) == SyncHealthLevel.Red, "not red");
    var tooltip = health.Tooltip(contact, behind, 0, _ => null);
    Check(tooltip == "Hunt uploads: paused for this session (HUNT_COVERAGE_CAPABILITY_REQUIRED).", tooltip);
    permission = false;
    Check(health.Level(contact, behind, 0) == SyncHealthLevel.Green && !health.Tooltip(contact, behind, 0, _ => null).Contains("paused"), "permission off still shown");
});

// ---- point 9: budgets ----

Case("B1 a slow deferrable feature (1 ms) runs every other frame after one minute", () => {
    var b = new Budget();
    var first = b.Minutes(1, ("FATE observation", 1_000));
    Check(first["FATE observation"] == b.FramesPerMinute, "deferred before a minute had passed");
    Check(b.Iso.IsOver("FATE observation") && b.Slow.SequenceEqual(["FATE observation"]), "slow: " + string.Join(";", b.Slow));
    var next = b.Frames(100, ("FATE observation", 1_000));
    Check(next["FATE observation"] == 50, $"called {next["FATE observation"]} of 100 frames");
});

Case("B2 a never-deferred feature 4x over budget is called every frame and reported", () => {
    var b = new Budget();
    var calls = b.Minutes(3, ("Hunt bills", 2_048));
    // Alone at 2 ms it also puts the frame total over budget, so the total has its own line.
    Check(calls["Hunt bills"] == 3 * b.FramesPerMinute && b.Iso.IsOver("Hunt bills") && b.Slow.SequenceEqual(["Hunt bills", "total"]), "never-deferred: " + string.Join(";", b.Slow));
    Check(b.Iso.Report.Any(row => row.Label == "Hunt bills" && row.Over && row.LowMicroseconds == 2048), "the Advanced tab row");
});

Case("B3 a fast feature is called every frame and not reported", () => {
    var b = new Budget();
    var calls = b.Minutes(3, ("FATE observation", 50), ("Hunt focus", 50));
    Check(calls["FATE observation"] == 3 * b.FramesPerMinute && calls["Hunt focus"] == 3 * b.FramesPerMinute && b.Slow.Count == 0 && !b.Iso.IsOver("FATE observation"), "fast");
});

Case("B4 bucket edges: a 0.45 ms p95 is under and a 0.55 ms p95 is over, for one feature and for the total", () => {
    var under = new Budget(); under.Minutes(1, ("Hunt bills", 450));
    var over = new Budget(); over.Minutes(1, ("Hunt bills", 550));
    Check(!under.Iso.IsOver("Hunt bills") && over.Iso.IsOver("Hunt bills"), "feature edge");
    string[] four = ["Hunt bills", "Hunt focus", "Gil ledger", "Retainer listings"];
    var totalUnder = new Budget(); totalUnder.Minutes(1, [.. four.Select(n => (n, 450.0))]);
    var totalOver = new Budget(); totalOver.Minutes(1, [.. four.Select(n => (n, 550.0))]);
    Check(!totalUnder.Iso.TotalOver && totalOver.Iso.TotalOver, "total at 1.8 / 2.2 ms");
    // At the 2048 µs edge itself, with every feature under its own budget: 5 x 400 is under, 5 x 410 is over.
    string[] five = ["Hunt bills", "Hunt focus", "Gil ledger", "Retainer listings", "Retainer ventures"];
    var edgeUnder = new Budget(); edgeUnder.Minutes(1, [.. five.Select(n => (n, 400.0))]);
    var edgeOver = new Budget(); edgeOver.Minutes(1, [.. five.Select(n => (n, 410.0))]);
    Check(!edgeUnder.Iso.TotalOver && edgeOver.Iso.TotalOver && five.All(n => !edgeOver.Iso.IsOver(n)), "total edge");
});

(string, double)[] heavy = [("Hunt bills", 450), ("Hunt focus", 450), ("Gil ledger", 450), ("Retainer listings", 450),
    ("FATE observation", 300), ("Watched FATEs", 300), ("dashboard", 300)];

Case("B5 a total over 2 ms defers the deferrables, even those under their own budget", () => {
    var b = new Budget();
    b.Minutes(1, heavy);
    Check(b.Iso.TotalOver && !b.Iso.IsOver("FATE observation") && !b.Iso.IsOver("dashboard"), "setup");
    var calls = b.Frames(100, heavy);
    Check(calls["FATE observation"] == 50 && calls["dashboard"] == 50 && calls["Hunt bills"] == 100, $"FATE {calls["FATE observation"]}, dashboard {calls["dashboard"]}");
    // Spread by slot index: neighbours in the registry (FATE observation, Watched FATEs) run on alternate frames.
    Check(b.SameFrames("FATE observation", "Watched FATEs") == 0, "deferrables all landed on the same frames");
});

Case("B6 no flap: an over-2-ms load stays deferred and writes exactly one slow line over 30 minutes", () => {
    // Mostly deferrable: if deferred features counted as zero, the total would fall to about 1.35 ms (under 80%) and flap.
    (string, double)[] deferrableHeavy = [("Hunt bills", 300), ("Hunt focus", 300), ("FATE observation", 250), ("Watched FATEs", 250),
        ("Hunt awareness", 250), ("dashboard", 250), ("market", 250), ("Hunt map requests", 250)];
    var b = new Budget();
    b.Minutes(30, deferrableHeavy);
    Check(b.Slow.SequenceEqual(["total"]) && b.Back.Count == 0 && b.Iso.TotalOver, "slow " + string.Join(";", b.Slow) + " back " + string.Join(";", b.Back));
});

Case("B7 an alternating load (one minute just over, one just under 80%) changes nothing after its first", () => {
    var b = new Budget();
    for (var minute = 0; minute < 12; minute++) b.Minutes(1, ("Hunt bills", minute % 2 == 0 ? 550 : 350));
    Check(b.Slow.SequenceEqual(["Hunt bills"]) && b.Back.Count == 0 && b.Iso.IsOver("Hunt bills"), "slow " + string.Join(";", b.Slow) + " back " + string.Join(";", b.Back));
});

Case("B8 coming back: 2 minutes under 80% restores every frame and writes back under budget once; 1 minute does not", () => {
    var b = new Budget();
    b.Minutes(1, ("FATE observation", 1_000));
    b.Minutes(1, ("FATE observation", 100));
    Check(b.Iso.IsOver("FATE observation") && b.Back.Count == 0, "1 minute under came back");
    Check(b.Frames(100, ("FATE observation", 100))["FATE observation"] == 50, "still deferred after 1 minute under");
    b.Minutes(1, ("FATE observation", 100));
    Check(!b.Iso.IsOver("FATE observation") && b.Back.SequenceEqual(["FATE observation"]), "back: " + string.Join(";", b.Back));
    Check(b.Frames(100, ("FATE observation", 100))["FATE observation"] == 100, "not every frame after coming back");
    b.Minutes(5, ("FATE observation", 100));
    Check(b.Back.Count == 1 && b.Slow.Count == 1, "more than one pair");
    // 80% is the bucket's upper edge: 362 µs (the 304-362 bucket) comes back, 400 µs (362-430) does not.
    var near = new Budget();
    near.Minutes(1, ("Hunt bills", 550)); near.Minutes(3, ("Hunt bills", 400));
    Check(near.Iso.IsOver("Hunt bills") && near.Back.Count == 0, "400 µs counted as under 80%");
});

Case("B9 measurement 2: the frame breakdown names the top components only", () => {
    var b = new Budget();
    b.Frames(1, ("Hunt bills", 900), ("Hunt focus", 100), ("market", 300));
    var line = b.Iso.FrameBreakdown(2);
    Check(line == "Hunt bills 0.9 ms, market 0.3 ms", line);
});

Case("B10 overhead: Run with 20 features adds under 5 µs per frame and allocates nothing", () => {
    var clock = new Clock();
    var iso = new FeatureIsolation(() => clock.T);
    var observation = new BackgroundObservation((_, _) => { }, iso);
    var names = FeatureRegistry.All.Where(s => s.Kind == ComponentKind.Feature).Select(s => s.Name).Take(20).ToArray();
    Check(names.Length == 20, "20 features");
    var sink = new Sink();
    Action<Sink, DateTime> tick = static (s, _) => s.Count++;
    var now = DateTime.UtcNow;
    void Gated() { iso.BeginFrame(); foreach (var name in names) observation.Run(name, sink, now, tick); iso.EndFrame(); }
    void Direct() { foreach (var _ in names) tick(sink, now); }
    for (var i = 0; i < 2_000; i++) { Gated(); Direct(); }
    // 0.0.121: a tiered-JIT promotion inside one window can allocate once (12,336 bytes in about 1 run in 3, only with tiered
    // PGO on; 0 in every run with it off). A per-frame allocation shows in every window, so the least of three is the measure.
    var allocated = long.MaxValue;
    for (var window = 0; window < 3; window++) {
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) Gated();
        allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
    }
    const int frames = 100_000;
    var added = new double[frames];
    for (var i = 0; i < frames; i++) {
        var a = Stopwatch.GetTimestamp(); Gated(); var b = Stopwatch.GetTimestamp(); Direct(); var c = Stopwatch.GetTimestamp();
        added[i] = ((b - a) - (c - b)) * 1_000_000.0 / Stopwatch.Frequency;
    }
    Array.Sort(added);
    var median = added[frames / 2];
    Console.WriteLine($"  Overhead: median {median:0.000} µs added per frame for 20 features ({frames:N0} frames), {allocated} bytes allocated over 10,000 frames.");
    Check(allocated == 0, $"allocated {allocated} bytes");
    Check(median < 5, $"median {median:0.000} µs");
});

// ---- item 2(a): pre-JIT skips (D3) ----

Case("P1 pre-JIT skips generic, abstract, bodiless and [UnmanagedCallersOnly] methods; cancel stops it; it never throws", () => {
    MethodBase M(Type type, string name) => type.GetMethod(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    Check(!PreJit.Preparable(M(typeof(Samples), nameof(Samples.Generic))), "generic method");
    Check(!PreJit.Preparable(M(typeof(Samples), "GetTickCount")), "P/Invoke");
    Check(!PreJit.Preparable(M(typeof(Samples), nameof(Samples.Callback))), "UnmanagedCallersOnly");
    Check(!PreJit.Preparable(M(typeof(AbstractSample), nameof(AbstractSample.Shape))), "abstract");
    Check(!PreJit.Preparable(M(typeof(Func<int>), "Invoke")), "runtime-implemented delegate member");
    Check(PreJit.Preparable(M(typeof(Samples), nameof(Samples.Plain))), "a plain method was skipped");
    Check(PreJit.Methods(typeof(Samples).Assembly).All(m => !m.DeclaringType!.ContainsGenericParameters), "a method of an open generic type");
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    var stopped = PreJit.Run(typeof(Samples).Assembly, canceled.Token);
    Check(stopped.Canceled && stopped.Prepared == 0, "cancel did not stop it");
    var result = PreJit.Run(typeof(FeatureIsolation).Assembly, CancellationToken.None);
    Check(!result.Canceled && result.Prepared > 100 && result.Failed == 0 && result.Prepared == result.Total, $"prepared {result.Prepared}/{result.Total}, failed {result.Failed}");
});

// ---- 0.0.121 item 4: the load hold, the stagger and the sheet warm-up ----

Case("L1 the hold: held until the warm-up finishes, then released once with the held frame count", () => {
    var hold = new LoadHold(1_000);
    var held = 0;
    for (var t = 1_000L; t < 2_000; t += 16) { Check(hold.Hold(t, out var none) && none is null, "not held before the warm-up finished"); held++; }
    Check(!hold.Warmed(), "the worker was told the hold had already ended");
    Check(!hold.Hold(2_000, out var release) && release is { Capped: false } r && r.HeldFrames == held && r.HeldMilliseconds == 1_000,
        $"release: {release}");
    for (var t = 2_016L; t < 10_000; t += 16) Check(!hold.Hold(t, out var again) && again is null, "released twice or held again");
    Check(hold.HeldFrames == held, "frames counted after the release");
});

Case("L2 the 5 s cap: a hung warm-up still releases, as capped; the worker then writes the late line itself", () => {
    // Literal times: the cap is the design's 5 s, not whatever the constant says.
    var hold = new LoadHold(0);
    Check(hold.Hold(4_999, out _), "released before the cap");
    Check(!hold.Hold(5_000, out var release) && release is { Capped: true, HeldFrames: 1 }, $"cap release at 5 s: {release}");
    Check(hold.Warmed(), "the worker finishing after the cap was not told to write the late line");
    Check(!hold.Hold(5_016, out var again) && again is null, "a second release");
    var late = new LoadHold(0);
    Check(!late.Warmed(), "worker told late before any cap");
    Check(!late.Hold(5_500, out var normal) && normal is { Capped: false }, "warmed before the frame saw the cap: not a normal release");
});

Case("L3 the cap race: the worker and the frame settle on exactly one outcome line, 2,000 races", () => {
    for (var i = 0; i < 2_000; i++) {
        var hold = new LoadHold(0);
        var workerLate = false;
        using var go = new ManualResetEventSlim();
        var worker = Task.Run(() => { go.Wait(); workerLate = hold.Warmed(); });
        go.Set();
        hold.Hold(LoadHold.CapMilliseconds, out var release);
        worker.Wait();
        Check(release is not null && release.Value.Capped == workerLate,
            $"race {i}: capped {release?.Capped}, worker late {workerLate} (one line each way, never two or none)");
    }
});

Case("L4 the stagger: frame 1 runs all but the Hunt and presence groups; Hunt and its readers on 2; presence senders (private uploads too) on 3", () => {
    var iso = new FeatureIsolation(() => 0);
    string[] hunt = ["Hunt observation", "Hunt bills", "Hunt awareness", "dashboard", "Hunts tab", "Hunt progress display", "Hunt route"];
    string[] presence = ["presence", "Hunt focus", "travel upload", "private uploads"];
    string[] first = ["session context", "sharing permissions", "private permission changes", "Hunt observation reset", "duty state",
        "FATE observation", "market", "Party Finder", "Retainer ventures", "settings save", "status display"];
    iso.BeginFrame(); iso.EndFrame(); // a frame before the hold ended (held frames never begin one; this proves an earlier frame is harmless)
    iso.ReleaseHold();
    for (var f = 1; f <= 5; f++) {
        iso.BeginFrame();
        Check(iso.StaggerFrameNow == (f <= FeatureRegistry.StaggerFrames ? f : 0), $"frame {f}: stagger frame {iso.StaggerFrameNow}");
        foreach (var name in first) Check(iso.Enter(name, out _) == FeatureIsolation.Gate.Run, $"frame {f}: {name} did not run");
        foreach (var name in hunt) Check(iso.Enter(name, out _) == (f >= 2 ? FeatureIsolation.Gate.Run : FeatureIsolation.Gate.Deferred), $"frame {f}: {name}");
        foreach (var name in presence) Check(iso.Enter(name, out _) == (f >= 3 ? FeatureIsolation.Gate.Run : FeatureIsolation.Gate.Deferred), $"frame {f}: {name}");
        iso.EndFrame();
    }
    var fresh = new FeatureIsolation(() => 0);
    fresh.BeginFrame();
    Check(fresh.Enter("Hunt observation", out _) == FeatureIsolation.Gate.Run && fresh.Enter("presence", out _) == FeatureIsolation.Gate.Run,
        "no stagger without a hold release");
});

Case("L5 the stagger groups: session context and sharing permissions are never staggered; no other core is; every name is registered", () => {
    Check(!FeatureRegistry.StaggerFrame.ContainsKey("session context") && !FeatureRegistry.StaggerFrame.ContainsKey("sharing permissions"),
        "session context and sharing permissions must run on frame 1 (Reviewer condition d)");
    foreach (var (name, frame) in FeatureRegistry.StaggerFrame) {
        Check(FeatureRegistry.IsRegistered(name), name + " is not a registered component");
        Check(frame is >= 2 and <= FeatureRegistry.StaggerFrames, name + " has frame " + frame);
        var spec = FeatureRegistry.Find(name);
        Check(spec.Kind == ComponentKind.Feature || name == "presence", name + " is core or a container: only presence may be staggered");
    }
    Check(FeatureRegistry.StaggerFrame["Hunt observation"] == FeatureRegistry.StaggerFrame.Where(p => p.Value < 3).Min(p => p.Value),
        "a Hunt reader is staggered before Hunt observation");
});

Case("L6 a staggered tick is a skip, not a failure: Hunt observation reads unchanged, nothing pauses, no budget charge", () => {
    var warnings = 0;
    var iso = new FeatureIsolation(() => 0);
    var observation = new BackgroundObservation((_, _) => warnings++, iso);
    iso.ReleaseHold();
    iso.BeginFrame();
    var called = 0;
    Check(!observation.Run("Hunt observation", 0, DateTime.UtcNow, (_, _) => { called++; return true; }, false), "a staggered observation read as changed");
    Check(observation.Run("presence", 0, DateTime.UtcNow, (_, _) => called++), "a staggered tick read as a failure");
    Check(called == 0 && warnings == 0 && !iso.IsPaused("Hunt observation") && !iso.IsPaused("presence"), "a staggered tick ran, warned or paused");
    iso.EndFrame();
    iso.BeginFrame();
    Check(observation.Run("Hunt observation", 0, DateTime.UtcNow, (_, _) => { called++; return true; }, false) && called == 1, "frame 2: Hunt observation did not run");
});

Case("L7 the sheet warm-up: per-step ms, a failing step is counted and named, cancel stops before the next step and reports nothing", () => {
    var ran = new List<string>();
    var result = PreJit.WarmUp([
        new("A", () => ran.Add("A")), new("B", () => throw new InvalidOperationException("fixture")), new("C", () => ran.Add("C")),
    ], CancellationToken.None);
    Check(!result.Canceled && result.Failed == 1 && ran.SequenceEqual(["A", "C"]), $"result {result}");
    Check(System.Text.RegularExpressions.Regex.IsMatch(result.Steps, @"^A \d+, B \d+ failed, C \d+$"), "steps: " + result.Steps);
    using var cancel = new CancellationTokenSource();
    ran.Clear();
    var stopped = PreJit.WarmUp([new("A", () => { ran.Add("A"); cancel.Cancel(); }), new("B", () => ran.Add("B"))], cancel.Token);
    Check(stopped.Canceled && stopped.Steps == "" && ran.SequenceEqual(["A"]), $"cancel: {stopped}, ran {string.Join(",", ran)}");
});

Console.WriteLine($"Feature isolation fixtures: {cases - failures.Count}/{cases} passed, {assertions} assertions. Synthetic, fake clock.");
return failures.Count == 0 ? 0 : 1;

static string JournalLine(JournalEntry entry) {
    using var stream = new MemoryStream();
    using (var writer = new Utf8JsonWriter(stream)) Journal.Write(writer, entry);
    return Encoding.UTF8.GetString(stream.ToArray());
}

sealed class Clock { public long T; }
sealed class Sink { public long Count; }

// SyncNotStartedException (Plugin.cs) derives from OperationCanceledException; the plugin type itself is not linked here.
sealed class SyncNotStartedLike(string message) : OperationCanceledException(message);

// The breaker driven by single ticks at fake times.
sealed class Harness {
    private readonly Clock clock = new();
    internal readonly List<string> Notes = [];
    internal readonly FeatureIsolation Iso;
    internal Harness(bool disposed = false) =>
        Iso = new FeatureIsolation(() => clock.T) { Paused = (spec, lane, cause) => Notes.Add($"{spec.Name}|{lane}|{cause}"), Disposed = () => disposed };
    internal FeatureIsolation.Gate Gate(string name, long at) {
        clock.T = at;
        var gate = Iso.Enter(name, out var handle);
        if (gate == FeatureIsolation.Gate.Run) Iso.Succeeded(handle, 10);
        return gate;
    }
    internal void Fail(string name, long at, Exception? error = null) {
        clock.T = at;
        if (Iso.Enter(name, out var handle) == FeatureIsolation.Gate.Run) Iso.Failed(handle, 10, error ?? new InvalidOperationException("synthetic"));
    }
    internal void Ok(string name, long at) => Gate(name, at);
}

// Frames at 100 ms of fake clock with synthetic per-call costs.
sealed class Budget {
    internal const long FrameMilliseconds = 100;
    internal int FramesPerMinute => (int)(FeatureIsolation.MinuteMilliseconds / FrameMilliseconds);
    private readonly Clock clock = new();
    internal readonly List<string> Slow = [], Back = [];
    internal readonly FeatureIsolation Iso;
    private readonly Dictionary<string, List<long>> ranOn = [];
    private long frame;
    internal Budget() => Iso = new FeatureIsolation(() => clock.T) {
        Slow = (spec, _, _) => Slow.Add(spec?.Name ?? "total"),
        BackUnder = spec => Back.Add(spec?.Name ?? "total"),
    };
    internal Dictionary<string, int> Minutes(int minutes, params (string Name, double Microseconds)[] load) => Frames(minutes * FramesPerMinute, load);
    internal Dictionary<string, int> Frames(int frames, params (string Name, double Microseconds)[] load) {
        var calls = load.ToDictionary(item => item.Name, _ => 0);
        for (var i = 0; i < frames; i++) {
            frame++;
            clock.T += FrameMilliseconds;
            Iso.BeginFrame();
            foreach (var (name, microseconds) in load) {
                if (Iso.Enter(name, out var handle) != FeatureIsolation.Gate.Run) continue;
                calls[name]++;
                (ranOn.TryGetValue(name, out var list) ? list : ranOn[name] = []).Add(frame);
                Iso.Succeeded(handle, Histogram.TicksFromMicroseconds(microseconds));
            }
            Iso.EndFrame();
        }
        return calls;
    }
    internal int SameFrames(string a, string b) => ranOn[a].TakeLast(50).Intersect(ranOn[b].TakeLast(50)).Count();
}

static class Samples {
    internal static int Plain() => 1;
    internal static T Generic<T>(T value) => value;
    [DllImport("kernel32.dll")] internal static extern uint GetTickCount();
    [UnmanagedCallersOnly] internal static void Callback() { }
}

abstract class AbstractSample { internal abstract int Shape(); }
