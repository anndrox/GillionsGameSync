using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Dalamud.Plugin.Services;
using Dalamud.Game.Network.Structures;
using GillionsGameSync;

int checks = 0;
void Check(bool value, string why) { checks++; if (!value) throw new Exception(why); }
var now = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
var world = (ushort)74;
MarketObservation Observation() => MarketObservation.ListingsPacket(world, 5333, [new("12345678901234567890", true, 7, 1500, 1)], now);
MarketObservation HistoryObservation() => MarketObservation.HistoryPacket(world, 5333, [new(false, 2, 600, now.AddMinutes(-1), false)], now);
HttpResponseMessage Receipt(byte[] body, string status = "accepted") {
    var row = JsonSerializer.Deserialize<JsonElement>(body);
    return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new {
        ok = true, schemaVersion = 1, observationId = row.GetProperty("observationId").GetString(),
        worldId = row.GetProperty("worldId").GetUInt16(), itemId = row.GetProperty("itemId").GetUInt32(),
        kind = row.GetProperty("kind").GetString(), status, receivedAtUtc = "2026-10-01T12:00:03.000Z"
    })) };
}
MarketContributionSession Session(Func<byte[], CancellationToken, Task<HttpResponseMessage>> send,
    string key = "synthetic-epoch", CancellationToken token = default, Func<Task>? deny = null, bool blocked = false)
    => new(key, "synthetic-pairing", blocked, world, token, deny ?? (() => Task.CompletedTask), send);
var sent = new List<byte[]>();
Task<HttpResponseMessage> Accept(byte[] body, CancellationToken token) { token.ThrowIfCancellationRequested(); sent.Add(body); return Task.FromResult(Receipt(body)); }
var contributor = new MarketContributor(_ => {}, () => now);
Check(contributor.Enabled, "Gillions setting must default on.");
Check(!contributor.Observe(Observation()), "Unpaired/incompatible capture admitted.");
Check(!MarketContributor.Compatible("{}") && !MarketContributor.Compatible("not JSON"), "Missing/malformed capability accepted.");
Check(MarketContributor.Compatible("{\"marketContribution\":{\"contractVersion\":1,\"enabled\":true,\"acceptedClientProduct\":\"GillionsGameSyncTest\"}}"), "Exact capability rejected.");
Check(!MarketContributor.Compatible("{\"marketContribution\":{\"contractVersion\":2,\"enabled\":true,\"acceptedClientProduct\":\"GillionsGameSyncTest\"}}"), "Unknown contract accepted.");
Check(!MarketContributor.Compatible("{\"marketContribution\":{\"contractVersion\":1,\"enabled\":true,\"acceptedClientProduct\":\"GillionsGameSync\"}}"), "Stable permission accepted.");
contributor.RefreshSession(Session(Accept));
// Mirror the complete common scope/time/null validation surface for both kinds.
foreach (var good in new[] { Observation(), HistoryObservation() }) {
    Check(good.Valid, "Valid listing/history packet rejected.");
    foreach (var bad in new[] {
        good with { ObservationId = "not-a-guid" }, good with { ObservationId = null! },
        good with { WorldId = 0 }, good with { ItemId = 0 }, good with { ItemId = 1000000 },
        good with { ItemId = uint.MaxValue }, good with { Kind = "complete" }, good with { Kind = null! },
        good with { ClientObservedAtUtc = default },
        good with { ClientObservedAtUtc = DateTime.SpecifyKind(now, DateTimeKind.Local) },
        good with { ClientObservedAtUtc = DateTime.SpecifyKind(now, DateTimeKind.Unspecified) },
        good with { ClientObservedAtUtc = DateTime.UnixEpoch.AddTicks(-1) },
        good with { ClientObservedAtUtc = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc) },
        good with { Listings = null! }, good with { Sales = null! }
    }) {
        Check(!bad.Valid, $"Common validation bypassed for {good.Kind}.");
        Check(!contributor.Observe(bad), $"Malformed {good.Kind} packet queued.");
    }
    Check(!contributor.Observe(good with { ClientObservedAtUtc = now.AddSeconds(6) }), "Future observation admitted.");
    Check(!contributor.Observe(good with { ClientObservedAtUtc = now.AddMinutes(-2).AddTicks(-1) }), "Stale observation admitted.");
}
foreach (var bad in new[] {
    HistoryObservation() with { Sales = [] },
    HistoryObservation() with { Sales = Enumerable.Repeat(HistoryObservation().Sales[0], 21).ToArray() },
    HistoryObservation() with { Listings = Observation().Listings },
    HistoryObservation() with { Sales = [null!] },
    HistoryObservation() with { Sales = [new(false, 0, 1, now, false)] },
    HistoryObservation() with { Sales = [new(false, 1, 0, now, false)] },
    HistoryObservation() with { Sales = [new(false, 1, 1, default, false)] },
    HistoryObservation() with { Sales = [new(false, 1, 1, DateTime.SpecifyKind(now, DateTimeKind.Local), false)] },
    HistoryObservation() with { Sales = [new(false, 1, 1, DateTime.SpecifyKind(now, DateTimeKind.Unspecified), false)] },
    HistoryObservation() with { Sales = [new(false, 1, 1, DateTime.UnixEpoch.AddTicks(-1), false)] },
    HistoryObservation() with { Sales = [new(false, 1, 1, now.AddMinutes(5).AddTicks(1), false)] },
    Observation() with { Sales = HistoryObservation().Sales },
    Observation() with { Listings = [null!] },
    Observation() with { Listings = Enumerable.Repeat(Observation().Listings[0], 11).ToArray() },
    Observation() with { Listings = [new("1", false, 1, 1, 0)] },
    Observation() with { Listings = [new("1", false, 1, 1, 9)] }
}) Check(!contributor.Observe(bad), "Invalid kind-specific rows/wrong-side arrays admitted.");
Check((HistoryObservation() with { Sales = Enumerable.Repeat(HistoryObservation().Sales[0], 20).ToArray() }).Valid,
    "Twenty history rows including ambiguous repeated trades must preserve multiplicity.");
Check((HistoryObservation() with { Sales = [new(false, uint.MaxValue, uint.MaxValue, now.AddMinutes(5), true)] }).Valid,
    "Supported history numeric/time upper boundary rejected.");
Check(!contributor.Observe(Observation() with { WorldId = 75 }), "Cross-world observation admitted.");
foreach (var bad in new[] {
    Observation() with { ItemId = 0 }, Observation() with { ItemId = 1000000 },
    Observation() with { Listings = [] }, Observation() with { Kind = "complete" },
    Observation() with { ClientObservedAtUtc = DateTime.MaxValue },
    Observation() with { ClientObservedAtUtc = DateTime.SpecifyKind(now, DateTimeKind.Unspecified) },
    Observation() with { Listings = [new("0", true, 1, 1, null)] },
    Observation() with { Listings = [new("01", true, 1, 1, null)] },
    Observation() with { Listings = [new("1", true, 0, 1, null)] },
    Observation() with { Listings = [new("1", true, 1, 0, null)] },
    Observation() with { Listings = [new("1", true, 1, 1, null), new("1", true, 1, 1, null)] }
}) Check(!contributor.Observe(bad), "Malformed/empty observation admitted.");
Check(contributor.Observe(Observation()), "Sanitized listing observation rejected.");
now = now.AddSeconds(3); contributor.Tick(now); await contributor.WhenIdleAsync();
Check(sent.Count == 1, "Observed listing was not sent.");
var acceptedStatus = contributor.Status;
contributor.RefreshSession(Session(Accept));
Check(contributor.Status == acceptedStatus, "Same ready session erased acceptance status.");
var payload = JsonSerializer.Deserialize<JsonElement>(sent[0]);
Check(payload.GetProperty("completeness").GetString() == "partial" && payload.GetProperty("worldEvidence").GetString() == "current-world-context", "Partial/context limits omitted.");
Check(payload.GetProperty("sourceSnapshotAtUtc").ValueKind == JsonValueKind.Null && !payload.TryGetProperty("receivedAtUtc", out _), "Snapshot/receiver timestamp fabricated.");
Check(payload.GetProperty("listings")[0].GetProperty("listingId").GetString() == "12345678901234567890", "Listing ID lost precision.");
Check(contributor.Observe(Observation()), "Repeated valid packet cannot be safely processed.");
now = now.AddSeconds(3); contributor.Tick(now); await contributor.WhenIdleAsync();
Check(sent.Count == 1, "Identical recent packet was uploaded twice unnecessarily.");
contributor.SetEnabled(false);
Check(!contributor.Observe(Observation()) && contributor.PendingCount == 0, "Opt-out admitted new data.");
contributor.Tick(now); await contributor.WhenIdleAsync(); Check(sent.Count == 1, "Opt-out sent market data.");
contributor.SetEnabled(true);

// Actual public Dalamud interface adapter fixtures. Identity getters throw if read.
var source = new FakeMarketBoard();
using var adapter = new MarketContributionSource(source, contributor, () => Session(Accept), () => now);
source.Listings(new Packet([new Listing()]));
now = now.AddSeconds(3); contributor.Tick(now); await contributor.WhenIdleAsync();
Check(sent.Count == 2 && JsonSerializer.Deserialize<JsonElement>(sent[^1]).GetProperty("listings")[0].GetProperty("pricePerUnit").GetUInt32() == 700, "Public event projection failed.");
source.History(new HistoryPacket());
now = now.AddSeconds(3); contributor.Tick(now); await contributor.WhenIdleAsync();
var sales = JsonSerializer.Deserialize<JsonElement>(sent[^1]);
Check(sent.Count == 3 && sales.GetProperty("sales")[0].GetProperty("soldAtUtc").GetDateTime().Kind == DateTimeKind.Utc, "Source sale timestamp lost.");
Check(!System.Text.Encoding.UTF8.GetString(sent[^1]).Contains("buyer", StringComparison.OrdinalIgnoreCase), "History contains buyer identity.");
foreach (var bad in new[] {
    new HistoryPacket(0), new HistoryPacket(1000000), new HistoryPacket(uint.MaxValue),
    new HistoryPacket(rows: []), new HistoryPacket(rows: [null!]),
    new HistoryPacket(rows: Enumerable.Repeat<IMarketBoardHistoryListing>(new Sale(), 21).ToArray()),
    new HistoryPacket(rows: [new Sale(quantity: 0)]), new HistoryPacket(rows: [new Sale(price: 0)]),
    new HistoryPacket(rows: [new Sale(at: DateTime.SpecifyKind(now, DateTimeKind.Unspecified))]),
    new HistoryPacket(rows: [new Sale(at: now.AddMinutes(6))])
}) { source.History(bad); Check(contributor.PendingCount == 0, "Malformed public history event was not dropped atomically."); }
source.Listings(new Packet([])); Check(contributor.PendingCount == 0, "Empty packet fabricated zero listings.");
source.Listings(new Packet([new Listing(), new Listing(5334)])); Check(contributor.PendingCount == 0, "Mixed item packet admitted.");
contributor.SetEnabled(false); source.History(new HistoryPacket()); Check(contributor.PendingCount == 0, "Disabled native event admitted.");
adapter.Dispose(); Check(source.ListingSubscriptions == 0 && source.HistorySubscriptions == 0, "Event handlers leaked on disposal.");

// Bounded network/server retries retain original observation ID/time/body.
now = new(2026, 10, 1, 13, 0, 0, DateTimeKind.Utc);
int calls = 0; var retryBodies = new List<byte[]>();
using var retry = new MarketContributor(_ => {}, () => now);
retry.RefreshSession(Session((body, _) => { calls++; retryBodies.Add(body); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }));
retry.Observe(Observation());
for (int i = 0; i < 5; i++) { now = now.AddSeconds(30); retry.Tick(now); await retry.WhenIdleAsync(); }
Check(calls == 3 && retry.PendingCount == 0, "Retries not bounded to three attempts.");
Check(retryBodies.All(b => b.SequenceEqual(retryBodies[0])), "Retry changed observation ID/timestamp/body.");
using var throttled = new MarketContributor(_ => {}, () => now);
int rateCalls = 0;
throttled.RefreshSession(Session((_, _) => { rateCalls++; var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests); r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90)); return Task.FromResult(r); }));
throttled.Observe(Observation()); now = now.AddSeconds(3); throttled.Tick(now); await throttled.WhenIdleAsync();
now = now.AddSeconds(30); throttled.Tick(now); await throttled.WhenIdleAsync(); Check(rateCalls == 1, "Retry-After ignored.");

HttpResponseMessage Refusal(HttpStatusCode status) => new(status) { Content = new StringContent("{\"ok\":false,\"code\":\"MARKET_PERMISSION_REQUIRED\",\"error\":\"synthetic\",\"retryable\":false}") };
using var denied = new MarketContributor(_ => {}, () => now);
int deniedCalls = 0, denials = 0;
var denialSession = Session((_, _) => { deniedCalls++; return Task.FromResult(Refusal(HttpStatusCode.Forbidden)); }, deny: () => { denials++; return Task.CompletedTask; });
denied.RefreshSession(denialSession); denied.Observe(Observation()); now = now.AddSeconds(3); denied.Tick(now); await denied.WhenIdleAsync();
denied.RefreshSession(denialSession); denied.Observe(Observation()); now = now.AddSeconds(30); denied.Tick(now); await denied.WhenIdleAsync();
Check(deniedCalls == 1 && denials == 1, "Auth denial did not stop enrollment or request durable stop.");
using var reloadDenied = new MarketContributor(_ => {}, () => now);
reloadDenied.RefreshSession(Session(Accept, blocked: true)); Check(!reloadDenied.Observe(Observation()), "Persisted enrollment denial ignored.");

// A real refusal counts even when the player logs out while its content is still on the way. Off for good only for that pairing.
foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden }) {
    using var late = new MarketContributor(_ => {}, () => now); using var login = new CancellationTokenSource(); int stored = 0;
    var slow = new SlowContent("{\"ok\":false,\"code\":\"DEVICE_INVALID\"}");
    late.RefreshSession(new("late", "late-pair", false, world, login.Token, () => { stored++; return Task.CompletedTask; }, (_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = slow })));
    late.Observe(Observation()); now = now.AddSeconds(3); late.Tick(now); await slow.Asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
    login.Cancel(); late.RefreshSession(null); slow.Go.SetResult(); await late.WhenIdleAsync();
    Check(stored == 1, $"A logout lost a real HTTP {(int)status}.");
    late.RefreshSession(new("later", "late-pair", false, world, default, () => Task.CompletedTask, Accept)); Check(!late.Observe(Observation()), $"Sharing went on after HTTP {(int)status}.");
}
using var absent = new MarketContributor(_ => {}, () => now);
int absentCalls = 0;
absent.RefreshSession(Session((_, _) => { absentCalls++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"ok\":false,\"error\":\"Unknown game-sync endpoint.\"}") }); }));
absent.Observe(Observation()); now = now.AddSeconds(3); absent.Tick(now); await absent.WhenIdleAsync();
absent.Observe(Observation()); now = now.AddSeconds(10); absent.Tick(now); await absent.WhenIdleAsync(); Check(absentCalls == 1, "Missing endpoint retried uncontrollably.");
absent.RefreshSession(Session(Accept)); absent.SetEnabled(false); absent.SetEnabled(true);
Check(absent.EndpointStopped && absent.Status.Contains("stopped until the plugin is reloaded") && !absent.Observe(Observation()), "Refresh/toggle falsely reported stopped endpoint ready.");

// A failing server, and an answer that did not come from Gillions: the same observation goes out again.
foreach (var (status, content) in new (int, string)[] { (408, ""), (500, ""), (502, ""), (503, ""), (504, ""), (520, "<html>"), (302, ""), (307, "<html>login</html>"),
    (404, "<html>not found</html>"), (404, ""), (404, "[]"), (404, "{\"ok\":true}"), (404, new string('x', 9000)), (405, "<html>"),
    (401, ""), (401, "<html>login</html>"), (403, "<html>blocked</html>"), (403, "{\"error\":\"Forbidden\"}"), (403, "{\"ok\":false,\"error\":\"" + new string('x', 9000) + "\"}") }) {
    using var elsewhere = new MarketContributor(_ => {}, () => now); var bodies = new List<byte[]>();
    elsewhere.RefreshSession(Session((body, _) => { bodies.Add(body); return Task.FromResult(bodies.Count > 1 ? Receipt(body) : new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(content) }); }));
    elsewhere.Observe(Observation()); now = now.AddSeconds(3); elsewhere.Tick(now); await elsewhere.WhenIdleAsync();
    Check(bodies.Count == 1 && elsewhere.PendingCount == 1 && !elsewhere.EndpointStopped, $"HTTP {status} dropped the observation or stopped sharing: {content[..Math.Min(60, content.Length)]}");
    now = now.AddSeconds(11); elsewhere.Tick(now); await elsewhere.WhenIdleAsync();
    Check(bodies.Count == 2 && bodies[0].SequenceEqual(bodies[1]) && elsewhere.PendingCount == 0 && elsewhere.Status.Contains("accepted"), $"HTTP {status} was not retried unchanged.");
}

// A refusal of Gillions that ends by itself: sharing goes on, but later each time. One hour with a new observation every 5 seconds.
foreach (var code in new[] { "HTTPS_ORIGIN_REQUIRED", "TESTING_PRODUCT_REQUIRED", "ACCOUNT_UNAVAILABLE" })
foreach (var (asked, expected) in new (int, int[])[] { (0, [0, 1, 3, 7, 15, 31]), (600, [0, 10, 20, 30, 40, 56]), (3600, [0]) }) {
    using var passing = new MarketContributor(_ => {}, () => now); var sentAt = new List<DateTime>(); bool over = false; int denies = 0; string key = "pair-a", login = "a"; uint price = 0;
    MarketContributionSession Passing() => new(login, key, false, world, default, () => { denies++; return Task.CompletedTask; }, (body, _) => {
        sentAt.Add(now); if (over) return Task.FromResult(Receipt(body));
        var refusal = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{\"ok\":false,\"code\":\"" + code + "\"}") };
        if (asked > 0) refusal.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(asked)); return Task.FromResult(refusal); });
    async Task Run(int steps) { for (var i = 0; i < steps; i++) { passing.RefreshSession(Passing()); passing.Observe(MarketObservation.ListingsPacket(world, 5333, [new("12345678901234567890", true, 7, ++price, 1)], now)); now = now.AddSeconds(5); passing.Tick(now); await passing.WhenIdleAsync(); } }
    await Run(720);
    var minutes = sentAt.Select(at => (int)Math.Round((at - sentAt[0]).TotalMinutes)).ToArray();
    Check(minutes.SequenceEqual(expected), $"{code}, Retry-After {asked}: one hour sent at minutes {string.Join(' ', minutes)}.");
    Check(denies == 0 && passing.PendingCount <= 25, $"{code} ended sharing or let old observations pile up.");
    // A logout, Off and On, or another login of the same pairing doesn't shorten the wait; a new pairing or choice does.
    var before = sentAt.Count; passing.RefreshSession(null); passing.SetEnabled(false); passing.SetEnabled(true); login = "b"; if (asked < 3600) await Run(6);
    Check(sentAt.Count == before, $"{code}, Retry-After {asked}: a new login shortened the wait.");
    key = "pair-b"; await Run(2); Check(sentAt.Count == before + 1, $"{code}: a new pairing had to wait.");
    // Once Gillions accepts again, the usual pace is back, and the next refusal starts at the first wait.
    over = true; now = now.AddSeconds(asked + 60); await Run(12); Check(sentAt.Count >= before + 4, $"{code}, Retry-After {asked}: still held back after a success.");
    over = false; await Run(1); var refused = sentAt[^1]; over = true; await Run(12 + asked / 5 + 1); var next = sentAt.Append(DateTime.MaxValue).First(at => at > refused);
    Check((next - refused).TotalSeconds is var gap && gap >= Math.Max(60, asked) && gap <= Math.Max(60, asked) + 10, $"{code}: the next refusal waited {gap} seconds.");
}

using var bounded = new MarketContributor(_ => {}, () => now); bounded.RefreshSession(Session(Accept));
for (int i = 0; i < 64; i++) Check(bounded.Observe(Observation()), "Queue full before bound.");
Check(!bounded.Observe(Observation()) && bounded.PendingCount == 64, "Queue growth unbounded.");
var fullStatus = bounded.Status; bounded.RefreshSession(Session(Accept));
Check(bounded.Status == fullStatus, "Same ready refresh erased queue-full outcome.");
now = now.AddMinutes(3); bounded.Tick(now); Check(bounded.PendingCount == 0, "Stale observations retained indefinitely.");
using var network = new MarketContributor(_ => {}, () => now);
int networkCalls = 0;
network.RefreshSession(Session((_, _) => { networkCalls++; throw new HttpRequestException("SYNTHETIC-PRIVATE-ERROR"); }));
network.Observe(Observation());
for (int i = 0; i < 4; i++) { now = now.AddSeconds(25); network.Tick(now); await network.WhenIdleAsync(); }
Check(networkCalls == 3 && network.PendingCount == 0 && !network.Status.Contains("SYNTHETIC"), "Network failure not bounded/sanitized.");
using var badReceipt = new MarketContributor(_ => {}, () => now);
int receiptCalls = 0;
badReceipt.RefreshSession(Session((_, _) => { receiptCalls++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true}") }); }));
badReceipt.Observe(Observation()); now = now.AddSeconds(3); badReceipt.Tick(now); await badReceipt.WhenIdleAsync();
Check(receiptCalls == 1 && badReceipt.PendingCount == 1 && !badReceipt.Status.Contains("accepted"), "Malformed receipt falsely acknowledged.");
var retryStatus = badReceipt.Status;
badReceipt.RefreshSession(Session((body, _) => Task.FromResult(Receipt(body))));
Check(badReceipt.Status == retryStatus, "Same ready refresh erased retry/error outcome.");

// Complete readiness transitions; refreshes must never claim no uploads when armed.
using var transitions = new MarketContributor(_ => {}, () => now);
transitions.RefreshSession(null);
Check(transitions.Status.Contains("No market uploads"), "Null/incompatible context must report no uploads.");
var readySession = Session(Accept);
transitions.RefreshSession(readySession);
Check(transitions.Status.Contains("intake ready") && !transitions.Status.Contains("No market uploads"), "Waiting-to-ready status remained misleading.");
var readyStatus = transitions.Status;
transitions.RefreshSession(readySession);
Check(transitions.Status == readyStatus, "Repeated readiness refresh changed status.");
transitions.Observe(Observation());
transitions.RefreshSession(new("world-75", "synthetic-pairing", false, 75, default, () => Task.CompletedTask, Accept));
Check(transitions.PendingCount == 0 && transitions.Status.Contains("intake ready"), "World transition kept old queue/waiting status.");
Check(!transitions.Observe(Observation()), "World transition admitted former-world data.");
Check(transitions.Observe(Observation() with { WorldId = 75 }), "New world was not ready.");
transitions.RefreshSession(null);
Check(transitions.PendingCount == 0 && transitions.Status.Contains("No market uploads") && !transitions.Observe(Observation()), "Ready-to-null transition remained armed/misleading.");
using var transitionCancellation = new CancellationTokenSource();
transitions.RefreshSession(Session(Accept, token: transitionCancellation.Token));
transitionCancellation.Cancel(); transitions.RefreshSession(Session(Accept, token: transitionCancellation.Token));
Check(transitions.Status.Contains("No market uploads"), "Cancelled context reported ready.");
transitions.SetEnabled(false); transitions.RefreshSession(readySession);
Check(transitions.Status.StartsWith("Off;") && !transitions.Observe(Observation()), "Compatible refresh overrode OFF.");
transitions.SetEnabled(true);
Check(transitions.Status.Contains("intake ready"), "Re-enable with compatible context did not report ready.");
transitions.RefreshSession(Session(Accept, blocked: true));
Check(transitions.Status.Contains("authorization denied") && !transitions.Observe(Observation()), "Blocked same-key context reported ready.");
transitions.SetEnabled(false); transitions.SetEnabled(true);
Check(transitions.Status.Contains("authorization denied"), "Local toggle falsely reset denied status.");
transitions.RefreshSession(new("fresh-runtime", "fresh-enrollment", false, world, default, () => Task.CompletedTask, Accept));
Check(transitions.Status.Contains("intake ready") && transitions.Observe(Observation()), "Fresh enrollment remained stale-denied.");

using var cancelled = new MarketContributor(_ => {}, () => now);
var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
bool cancellationObserved = false;
cancelled.RefreshSession(Session(async (_, token) => {
    started.SetResult();
    try { await Task.Delay(Timeout.Infinite, token); } catch (OperationCanceledException) { cancellationObserved = true; throw; }
    throw new Exception("Unreachable");
}));
cancelled.Observe(Observation()); now = now.AddSeconds(3); cancelled.Tick(now);
await started.Task.WaitAsync(TimeSpan.FromSeconds(5)); cancelled.SetEnabled(false);
await cancelled.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
Check(cancellationObserved && cancelled.PendingCount == 0, "Opt-out failed to cancel in-flight work.");
using var switched = new MarketContributor(_ => {}, () => now);
switched.RefreshSession(Session(Accept)); switched.Observe(Observation());
switched.RefreshSession(Session(Accept, key: "new-world-epoch"));
Check(switched.PendingCount == 0, "World/enrollment/session change carried old queue.");
using var rateBound = new MarketContributor(_ => {}, () => now);
int limitedCalls = 0;
rateBound.RefreshSession(Session((body, _) => { limitedCalls++; return Task.FromResult(Receipt(body)); }));
for (int i = 0; i < 7; i++) {
    rateBound.Observe(Observation() with { Listings = [new((i + 1).ToString(), false, 1, (uint)(i + 1), null)] });
    now = now.AddSeconds(3); rateBound.Tick(now); await rateBound.WhenIdleAsync();
}
Check(limitedCalls == 6, "More than six market HTTP attempts per minute.");
using var worker = new MarketContributor(_ => {}, () => now);
using var workerEntered = new ManualResetEventSlim(); using var workerRelease = new ManualResetEventSlim();
var callerThread = Environment.CurrentManagedThreadId; int dispatchThread = callerThread;
worker.RefreshSession(Session((body, _) => {
    dispatchThread = Environment.CurrentManagedThreadId; workerEntered.Set();
    if (!workerRelease.Wait(TimeSpan.FromSeconds(5))) throw new Exception("Tick blocked synchronous worker startup.");
    return Task.FromResult(Receipt(body));
}));
worker.Observe(Observation()); now = now.AddSeconds(3); worker.Tick(now);
Check(workerEntered.Wait(TimeSpan.FromSeconds(5)) && dispatchThread != callerThread, "HTTP startup ran on event/framework caller.");
workerRelease.Set(); await worker.WhenIdleAsync();
using var staleDenial = new MarketContributor(_ => {}, () => now);
var oldStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var oldReply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
staleDenial.RefreshSession(new("old-runtime", "old-enrollment", false, world, default, () => Task.CompletedTask,
    (_, _) => { oldStarted.SetResult(); return oldReply.Task; }));
staleDenial.Observe(Observation()); now = now.AddSeconds(3); staleDenial.Tick(now);
await oldStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
staleDenial.RefreshSession(new("new-runtime", "new-enrollment", true, world, default, () => Task.CompletedTask, Accept));
oldReply.SetResult(Refusal(HttpStatusCode.Forbidden)); await staleDenial.WhenIdleAsync();
Check(!staleDenial.Observe(Observation()), "Old late denial cleared a newer enrollment's stop.");
contributor.Dispose();
Console.WriteLine($"Market passive public-event/allowlist/partial/consent/bounded transport fixtures passed: {checks}; no native game reads or live traffic.");

// Content that arrives only when the test lets it, and then only for a reader that has not given up.
sealed class SlowContent(string text) : HttpContent {
    internal readonly TaskCompletionSource Asked = new(TaskCreationOptions.RunContinuationsAsynchronously), Go = new(TaskCreationOptions.RunContinuationsAsynchronously);
    protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken token) {
        Asked.TrySetResult(); await Go.Task.WaitAsync(token); return new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
    }
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new NotSupportedException();
    protected override bool TryComputeLength(out long length) { length = 0; return false; }
}
sealed class FakeMarketBoard : IMarketBoard {
    private IMarketBoard.OfferingsReceivedDelegate? listings;
    private IMarketBoard.HistoryReceivedDelegate? history;
    public int ListingSubscriptions { get; private set; }
    public int HistorySubscriptions { get; private set; }
    public event IMarketBoard.OfferingsReceivedDelegate OfferingsReceived { add { listings += value; ListingSubscriptions++; } remove { listings -= value; ListingSubscriptions--; } }
    public event IMarketBoard.HistoryReceivedDelegate HistoryReceived { add { history += value; HistorySubscriptions++; } remove { history -= value; HistorySubscriptions--; } }
    public event IMarketBoard.ItemPurchasedDelegate ItemPurchased { add => throw new Exception("Not a supported observation source"); remove => throw new Exception(); }
    public event IMarketBoard.PurchaseRequestedDelegate PurchaseRequested { add => throw new Exception("Do not track purchases"); remove => throw new Exception(); }
    public event IMarketBoard.TaxRatesReceivedDelegate TaxRatesReceived { add => throw new Exception("Do not request taxes"); remove => throw new Exception(); }
    public void Listings(IMarketBoardCurrentOfferings packet) => listings?.Invoke(packet);
    public void History(IMarketBoardHistory packet) => history?.Invoke(packet);
}
sealed record Packet(IReadOnlyList<IMarketBoardItemListing> ItemListings) : IMarketBoardCurrentOfferings { public int RequestId => throw new Exception("No request identity needed"); }
sealed class Listing(uint item = 5333) : IMarketBoardItemListing {
    public uint ItemId => item; public bool IsHq => false; public uint ItemQuantity => 3; public uint PricePerUnit => 700;
    public ulong ListingId => 111; public int RetainerCityId => 0;
    public ulong RetainerId => throw new Exception("Identity read"); public string RetainerName => throw new Exception("Identity read");
    public ulong ArtisanId => throw new Exception("Identity read");
    public IReadOnlyList<IItemMateria> Materia => throw new Exception(); public int MateriaCount => throw new Exception();
    public bool OnMannequin => throw new Exception(); public int Stain1Id => throw new Exception(); public int Stain2Id => throw new Exception(); public uint TotalTax => throw new Exception();
}
sealed class HistoryPacket(uint item = 5333, IReadOnlyList<IMarketBoardHistoryListing>? rows = null) : IMarketBoardHistory {
    public uint ItemId => item;
    public IReadOnlyList<IMarketBoardHistoryListing> HistoryListings => rows ?? [new Sale()];
}
sealed class Sale(uint quantity = 2, uint price = 600, DateTime? at = null) : IMarketBoardHistoryListing {
    public string BuyerName => throw new Exception("Identity read"); public bool IsHq => false; public bool OnMannequin => false;
    public DateTime PurchaseTime => at ?? new(2026, 10, 1, 11, 0, 0, DateTimeKind.Utc); public uint Quantity => quantity; public uint SalePrice => price;
}
