// Hunt sync hotfix: outage, retry, pacing, outbox and journal policy fixtures.
// Synthetic in-process I/O only: no sockets, game, Dalamud or live settings.
// T1, T5, T6 and T7 run the actual extracted Plugin methods in HuntRecoveryTests;
// the FATE schedule (T19) is also checked in FateTests.
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GillionsGameSync;

var failures = new List<string>();
int assertions = 0, cases = 0;
void Check(bool ok, string why) { assertions++; if (!ok) throw new Exception(why); }
async Task Case(string name, Func<Task> run) {
    cases++;
    try { await run(); Console.WriteLine("PASS " + name); }
    catch (Exception e) { failures.Add(name + ": " + e.Message); Console.WriteLine("FAIL " + name + ": " + e.Message); }
}
static double Sec(TimeSpan t) => t.TotalSeconds;
static GillionsHttpException Http(int status, double? retryAfter = null, string code = "REJECTED", bool site = true) =>
    new(code, "synthetic", status, retryAfter is { } r ? TimeSpan.FromSeconds(r) : null) { SiteAnswer = site };

await Case("T2 reset/connection retry once, same nonce and body, only where a resend is safe", async () => {
    async Task<(int Calls, bool Threw, List<string> Bodies, List<byte[]> Bytes)> Run(HttpMethod method, bool resendable, params Exception?[] script) {
        var inner = new ScriptedHandler(script);
        using var client = new HttpClient(new RetryOnceHandler(inner));
        using var request = new HttpRequestMessage(method, "https://gillions.app/api/game-sync/sync");
        if (method != HttpMethod.Get) request.Content = new StringContent("""{"resourceType":"hunt_bills","nonce":"n0nce0000"}""", Encoding.UTF8, "application/json");
        if (resendable) request.Options.Set(GillionsHttp.Resendable, true);
        try { using var _ = await client.SendAsync(request); return (inner.Calls, false, inner.Bodies, inner.Bytes); }
        catch (HttpRequestException) { return (inner.Calls, true, inner.Bodies, inner.Bytes); }
        catch (IOException) { return (inner.Calls, true, inner.Bodies, inner.Bytes); }
    }
    var connection = new HttpRequestException(HttpRequestError.ConnectionError, "synthetic connect");
    var ended = new HttpRequestException(HttpRequestError.ResponseEnded, "synthetic reset");
    var r1 = await Run(HttpMethod.Post, false, connection, null);
    Check(r1.Calls == 2 && !r1.Threw && r1.Bodies.Distinct().Count() == 1 && r1.Bodies[0].Contains("n0nce0000"), "connection error: one retry, same nonce");
    // Site answers 409 NONCE_CONFLICT for the same nonce with a different body hash: the resend must be byte-identical.
    Check(r1.Bytes[0].AsSpan().SequenceEqual(r1.Bytes[1]) && r1.Bytes[0].Length > 0, "connection error resend not byte-identical");
    var r2 = await Run(HttpMethod.Post, false, ended, null);
    Check(r2.Calls == 1 && r2.Threw, "reset on an ordinary POST was resent");
    var r3 = await Run(HttpMethod.Post, true, ended, null);
    Check(r3.Calls == 2 && !r3.Threw && r3.Bytes[0].AsSpan().SequenceEqual(r3.Bytes[1]), "reset on a nonce upload not retried with byte-identical body");
    var r4 = await Run(HttpMethod.Get, false, new IOException("synthetic"), null);
    Check(r4.Calls == 2 && !r4.Threw, "GET poll not retried");
    var r5 = await Run(HttpMethod.Post, true, connection, connection);
    Check(r5.Calls == 2 && r5.Threw, "retried more than once");
    using var handler = GillionsHttp.CreateSocketsHandler();
    Check(handler.PooledConnectionIdleTimeout == TimeSpan.FromSeconds(15) && handler.PooledConnectionLifetime == TimeSpan.FromMinutes(5)
        && handler.ConnectTimeout == TimeSpan.FromSeconds(5) && !handler.AllowAutoRedirect && !handler.UseCookies, "handler settings");
});

await Case("T3 DNS/connect failure is transport; contact lost; only presence probes", async () => {
    var dns = new HttpRequestException(HttpRequestError.NameResolutionError, "synthetic dns");
    Check(TransportRetryPolicy.Classify(dns) == SyncFailureKind.Transport && TransportRetryPolicy.Reason(dns) == JournalReason.Dns
        && TransportRetryPolicy.IsNetwork(dns), "DNS classification");
    var contact = new ContactMonitor();
    Check(contact.Fail(1000, JournalReason.Dns) && !contact.Fail(2000, JournalReason.Dns), "lost once");
    foreach (var category in Enum.GetValues<SyncCategory>()) Check(!contact.Ready(category, 5000), category + " sent while contact lost");
    var probes = new TransportBackoff();
    var waits = Enumerable.Range(0, 7).Select(_ => Sec(probes.Next(60))).ToArray();
    double[] expected = [5, 15, 30, 60, 60, 60, 60];
    Check(waits.Zip(expected).All(p => p.First >= p.Second && p.First <= p.Second * 1.2), "presence probes: " + string.Join(",", waits.Select(w => w.ToString("F1"))));
    await Task.CompletedTask;
});

await Case("T4 non-Gillions 5xx short schedule; Gillions 503 and Retry-After are server waits; 429 60; 400 park", async () => {
    Check(TransportRetryPolicy.Classify(Http(500, site: false)) == SyncFailureKind.Transport, "non-Gillions 5xx");
    Check(TransportRetryPolicy.Classify(Http(503, code: "PERSONAL_CAPACITY")) == SyncFailureKind.ServerWait, "Gillions busy 503");
    Check(TransportRetryPolicy.Classify(Http(503, 30)) == SyncFailureKind.ServerWait, "503 Retry-After");
    Check(TransportRetryPolicy.Classify(Http(503, 30, site: false)) == SyncFailureKind.Transport, "nginx HTML 503 is transport");
    Check(TransportRetryPolicy.Classify(Http(429, 60)) == SyncFailureKind.ServerWait && TransportRetryPolicy.Classify(Http(429)) == SyncFailureKind.ServerWait, "429");
    Check(TransportRetryPolicy.Classify(Http(400)) == SyncFailureKind.Refusal && TransportRetryPolicy.Classify(Http(403)) == SyncFailureKind.Refusal, "refusal");
    Check(TransportRetryPolicy.Classify(Http(403, site: false)) == SyncFailureKind.Transport, "a proxy 403 page is not a refusal");
    // ResourceRetry: submarines, v1 hunts, ordinary sections, travel, Testing hunt lane.
    var retry = new ResourceRetry();
    retry.Failed(0, "r", Http(500, site: false)); Check(Sec(retry.Remaining(0, "r")) is >= 5 and <= 6.01 && retry.TransportWait, "5xx first wait");
    retry = new(); retry.Failed(0, "r", Http(503, code: "PERSONAL_CAPACITY"));
    Check(!retry.TransportWait && !retry.ClearTransportWait() && Sec(retry.Remaining(0, "r")) >= 5, "Gillions busy 503 skipped as transport");
    retry = new(); retry.Failed(0, "r", Http(503, 30, site: false)); Check(Sec(retry.Remaining(0, "r")) >= 30, "HTML 503 Retry-After 30");
    retry = new(); retry.Failed(0, "r", Http(403, site: false)); Check(Sec(retry.Remaining(0, "r")) < 7, "a proxy 403 page parked the category");
    retry = new(); retry.Failed(0, "r", Http(429, 60)); Check(Sec(retry.Remaining(0, "r")) >= 60, "429 Retry-After 60");
    retry = new(); retry.Failed(0, "r", Http(400)); Check(Sec(retry.Remaining(0, "r")) == 300 && retry.Remaining(0, "other") == TimeSpan.Zero, "400 park unchanged");
    await Task.CompletedTask;
});

await Case("T11 Sync now skips transport waits only", async () => {
    var transport = new ResourceRetry(); transport.Failed(0, "r", new TaskCanceledException());
    Check(transport.ClearTransportWait() && transport.Remaining(1, "r") == TimeSpan.Zero, "transport wait not skipped");
    var server = new ResourceRetry(); server.Failed(0, "r", Http(503, 30));
    Check(!server.ClearTransportWait() && Sec(server.Remaining(1, "r")) > 29, "Retry-After skipped");
    var limited = new ResourceRetry(); limited.Failed(0, "r", Http(429, 60));
    Check(!limited.ClearTransportWait() && Sec(limited.Remaining(1, "r")) > 59, "429 skipped");
    // #1806: a refusal that passes by itself waits 5, 10, 20 s and on to 300 s, also when the character has moved on.
    var passing = new ResourceRetry(); var passingWaits = new List<double>();
    for (int i = 0; i < 9; i++) { passing.Failed(0, "r" + i, Http(400), retryableRefusal: true); passingWaits.Add(Sec(passing.Remaining(0, "moved"))); }
    Check(passingWaits.Zip([5d, 10, 20, 40, 80, 160, 300, 300, 300]).All(p => p.First >= p.Second && p.First <= p.Second * 1.21), "passing refusal: " + string.Join(",", passingWaits.Select(w => w.ToString("F0"))));
    var refused = new ResourceRetry(); refused.Failed(0, "r", Http(400));
    Check(!refused.ClearTransportWait() && Sec(refused.Remaining(1, "r")) > 299, "refusal skipped");
    await Task.CompletedTask;
});

await Case("T12 contact back: hunts first, 250 ms apart, at most 20 private uploads a minute", async () => {
    var contact = new ContactMonitor(); contact.Fail(0, JournalReason.Timeout);
    var down = contact.Succeed(15_000, 0);
    Check(down == TimeSpan.FromSeconds(15) && contact.Epoch == 1, "back not reported");
    Check(contact.Ready(SyncCategory.Hunt, 15_000) && !contact.Ready(SyncCategory.Submarine, 15_000), "hunts not first");
    var order = Enum.GetValues<SyncCategory>().OrderBy(c => Enumerable.Range(0, 10_000).First(ms => contact.Ready(c, 15_000 + ms))).ToArray();
    Check(order.SequenceEqual(Enum.GetValues<SyncCategory>()), "release order " + string.Join(",", order));
    var pacer = new PersonalPacer(); var sent = new List<(long At, bool Hunt)>();
    for (long t = 0; t < 120_000; t += 50) {
        var hunt = t % 400 == 0;
        if (pacer.CanSend(t, hunt)) { pacer.Record(t); sent.Add((t, hunt)); }
    }
    Check(sent.Zip(sent.Skip(1)).All(p => p.Second.At - p.First.At >= 250), "gap under 250 ms");
    Check(sent.All(s => sent.Count(o => o.At > s.At - 60_000 && o.At <= s.At) <= 20), "over 20 a minute");
    var others = new PersonalPacer();
    for (long t = 0; t < 30_000; t += 300) if (others.CanSend(t, false)) others.Record(t);
    Check(others.InLastMinute(30_000) == 18 && others.CanSend(30_000, true), "hunt reserve not kept");
    await Task.CompletedTask;
});

await Case("T14 count safety and P5 outbox clear paths", async () => {
    var key = new string('a', 64); var other = new string('b', 64);
    var outbox = new HuntSyncOutbox();
    var hash = HuntSyncOutboxPolicy.GrantHash("g1", "d1", "explicit:g1:True:True", true, key);
    var at = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
    Check(HuntSyncOutboxPolicy.Observe(outbox, key, hash, at) && !HuntSyncOutboxPolicy.Observe(outbox, key, hash, at.AddHours(1)), "grant observe");
    Check(HuntSyncOutboxPolicy.Floor(outbox, key, hash, at.AddHours(2)) == at && HuntSyncOutboxPolicy.Floor(outbox, key, "x", at.AddHours(2)) == at.AddHours(2)
        && HuntSyncOutboxPolicy.Floor(outbox, key, null, at.AddHours(2)) == at.AddHours(2), "floor only under the same grant");
    Check(HuntSyncOutboxPolicy.Acknowledge(outbox, key, hash, [new(5, 100, 0, 4, 5)]), "ack");
    Check(!HuntSyncOutboxPolicy.Acknowledge(outbox, key, hash, [new(5, 100, 0, 4, 5)]), "unchanged ack not idempotent");
    HuntSyncOutboxPolicy.Acknowledge(outbox, key, hash, [new(5, 100, 0, 2, 5)]);
    Check(outbox.Characters[0].Acked.Single().Kills == 4, "lower same-order count replaced a higher ack");
    Check(HuntSyncOutboxPolicy.Pending(outbox, key, [new(5, 100, 0, 4, 5), new(5, 100, 1, 1, 5)]).Single().Target == 1, "pending");
    HuntSyncOutboxPolicy.Acknowledge(outbox, key, hash, [new(5, 200, 0, 1, 5)]);
    Check(outbox.Characters[0].Acked.Single().Order == 200, "new order did not replace the old order");
    Check(!HuntSyncOutboxPolicy.Acknowledge(outbox, key, "other", [new(5, 200, 0, 5, 5)]), "ack under another grant recorded");
    // Clear paths: grant change, consent revoked (character), unlink and Hunts off (all).
    HuntSyncOutboxPolicy.Observe(outbox, other, hash, at);
    Check(HuntSyncOutboxPolicy.Observe(outbox, key, "changed", at) && outbox.Characters.Single(c => c.CharacterKey == key).Acked.Count == 0, "grant change kept counts");
    Check(HuntSyncOutboxPolicy.ClearCharacter(outbox, key) && outbox.Characters.Single().CharacterKey == other, "consent revoked cleared the wrong character");
    Check(HuntSyncOutboxPolicy.ClearAll(outbox) && outbox.Characters.Count == 0 && !HuntSyncOutboxPolicy.ClearAll(outbox), "unlink / Hunts off clear");
    // Durable shape: only the grant hash, its first time and acked counts survive a round trip.
    HuntSyncOutboxPolicy.Observe(outbox, key, hash, at); HuntSyncOutboxPolicy.Acknowledge(outbox, key, hash, [new(5, 100, 0, 4, 5)]);
    var json = JsonSerializer.Serialize(outbox);
    var back = JsonSerializer.Deserialize<HuntSyncOutbox>(json)!;
    Check(HuntSyncOutboxPolicy.Valid(back) && back.Characters[0].GrantFromUtc == at && back.Characters[0].Acked[0].Kills == 4, "restart round trip");
    var names = Regex.Matches(json, "\"([A-Za-z]+)\":").Select(m => m.Groups[1].Value).Distinct().Order().ToArray();
    Check(names.SequenceEqual(["Acked", "Bill", "CharacterKey", "Characters", "GrantFromUtc", "GrantHash", "Kills", "Order", "SchemaVersion", "Target"]),
        "outbox stores more than acked counts and the grant: " + string.Join(",", names));
    var payload = """{"bills":[{"billTypeId":5,"orderId":100,"targets":[{"targetIndex":0,"requiredKills":5,"observedKills":3,"npcNameId":99}]}]}""";
    Check(HuntSyncOutboxPolicy.Counts(payload).Single() == new HuntKillCount(5, 100, 0, 3, 5) && HuntSyncOutboxPolicy.Counts("{bad").Length == 0, "payload counts");
    await Task.CompletedTask;
});

await Case("T15 behind over 60 s: one compact line, one journal line per episode, cleared on catch-up", async () => {
    var tracker = new BehindTracker();
    tracker.Pending(SyncCategory.Hunt, 0, JournalReason.Timeout);
    Check(tracker.Line(59_000, _ => null) is null && !tracker.NewlyBehind(59_000).Any(), "behind too early");
    var line = tracker.Line(80_000, _ => TimeSpan.FromSeconds(5));
    Check(line == "Behind: Hunts 1m 20s, retry in 5s (timeout)", "line: " + line);
    Check(tracker.NewlyBehind(80_000).Count() == 1 && !tracker.NewlyBehind(90_000).Any(), "behind journaled more than once");
    Check(tracker.Caught(SyncCategory.Hunt, 95_000) == 95_000 && tracker.Line(96_000, _ => null) is null, "not cleared on catch-up");
    tracker.Pending(SyncCategory.Fate, 0); Check(tracker.Caught(SyncCategory.Fate, 30_000) is null, "short episode reported");
    await Task.CompletedTask;
});

await Case("T17 journal: rotation keeps one previous file; writes off the caller thread; unload drains", async () => {
    var dir = Directory.CreateTempSubdirectory("gillions-journal-").FullName;
    try {
        var caller = Environment.CurrentManagedThreadId;
        using (var journal = new SyncJournal(dir) { FlushIntervalMilliseconds = 0 }) {
            journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Queued) { Id = "k1", Bill = 5, Kills = 1, Of = 5 });
            Check(journal.LastWriterThread == 0 || journal.LastWriterThread != caller, "wrote on the caller thread");
            for (var i = 0; i < 200 && !File.Exists(journal.CurrentPath); i++) await Task.Delay(10);
            Check(File.Exists(journal.CurrentPath) && journal.LastWriterThread != caller, "background flush missing");
            for (var round = 0; round < 6; round++) {
                for (var i = 0; i < 4000; i++) journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Acked) { Id = "u1", Queue = i, Milliseconds = 412, Status = 201, Received = DateTime.UtcNow, Unchanged = false, Receipt = "3f2a9c1e" });
                journal.Drain(TimeSpan.FromSeconds(2));
            }
            Check(File.Exists(journal.PreviousPath) && new FileInfo(journal.PreviousPath).Length <= SyncJournal.MaximumBytes
                && new FileInfo(journal.CurrentPath).Length <= SyncJournal.MaximumBytes, "rotation sizes");
            Check(Directory.GetFiles(dir).Length == 2, "more than one previous file");

        }
        var lines = File.ReadAllLines(Path.Combine(dir, SyncJournal.FileName));
        Check(lines.All(l => JsonDocument.Parse(l).RootElement.ValueKind == JsonValueKind.Object), "not one JSON object per line");
        using (var slow = new SyncJournal(dir) { FlushIntervalMilliseconds = 3_600_000 }) {
            slow.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.SyncNow) { Skipped = [SyncCategory.Hunt] });
            slow.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.SyncNow) { Skipped = [SyncCategory.Fate] });
        } // Dispose drains.
        Check(File.ReadAllText(Path.Combine(dir, SyncJournal.FileName)).Contains("\"skipped_waits\":[\"fate\"]"), "unload did not drain");
    } finally { Directory.Delete(dir, true); }
});

await Case("T18 no secrets in the journal or the export", async () => {
    string[] secrets = ["fixture-token-at-least-twenty-four", "gk_live_9f8e7d6c5b4a", "session=qz81kv77", "Bearer zz9xy8wv7",
        "Authorization", "Cookie", "player@example.com", "203.0.113.45", "2001:db8::7334", "17592186044416"];
    var contentId = 17592186044416UL; var salt = Journal.NewSalt();
    Exception[] errors = [
        new HttpRequestException("Authorization: Bearer zz9xy8wv7 to 203.0.113.45"),
        new IOException("Cookie session=qz81kv77 from 2001:db8::7334"),
        new GillionsHttpException("fixture-token-at-least-twenty-four", "player@example.com gk_live_9f8e7d6c5b4a", 401, null) { ServerCode = "gk_live_9f8e7d6c5b4a" },
        new InvalidOperationException("fixture-token-at-least-twenty-four"), new TaskCanceledException("17592186044416"),
    ];
    var dir = Directory.CreateTempSubdirectory("gillions-export-").FullName;
    try {
        string zipPath;
        using (var journal = new SyncJournal(dir) { FlushIntervalMilliseconds = 3_600_000 }) {
            foreach (var e in Enum.GetValues<JournalEvent>())
                foreach (var error in errors)
                    foreach (var secret in secrets)
                        journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, e) {
                            Id = secret, Code = secret, Receipt = secret, Character = secret, Carries = [secret, "k1"],
                            Feature = secret, ErrorType = secret, Lane = PausedLane.Hunt,
                            Reason = TransportRetryPolicy.Reason(error), Status = (error as GillionsHttpException)?.Status,
                        });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Login) { Character = Journal.CharacterHash(salt, contentId) });
            journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Dropped) { Code = "CHARACTER_MISMATCH", Reason = JournalReason.Refused });
            // Release B: the paused and slow lines carry a registry name, an exception type name and numbers only.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Paused) { Feature = "Hunt bills", ErrorType = "InvalidOperationException" });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Slow) { Feature = Journal.TotalFeature, LowMicroseconds = 2048, HighMicroseconds = 2436 });
            // Hunt routing phase 1: a Teleport-list price beside the formula, sheet row ids and gil only.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Fare) { Route = new JournalFare(1185, 1186, 216, 354, 707, 353, JournalDiscount.Favoured) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Target) { Route = new JournalRouteTarget(1234, 956, 695, RouteChangeWord.Finished, 7) });
            // Testing 0.0.128.0: a GC missions read: fixed words, item row ids and quantities, an exception type name only.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) { GcMissions = new("timers", "after_close", true, true, false,
                [5061, 0, 5062, 5063, 5064, 5065, 5066, 5067, 5111, 5112, 5113, 9999], [2, 0, 3, 1, 1, 1, 1, 1, 10, 20, 1000, 5], null) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) { GcMissions = new("supply", "open", true, false, false, [], [], null, false) });
            // 0.0.129.0: a Timers popup read names its source and its rows' jobs (capped to 11, clamped to 0-99).
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) { GcMissions = new("timers", "open", false, true, true,
                [43277, 44005], [1, 20], null, true, true, [8, 16], [1, -1], [12631, 5414]) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) { GcMissions = new("timers", "open", false, true, false,
                [5], [1], null, true, true, [-3, 150], [-5, 9, 0], []) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) { GcMissions = new("timers", "open", false, true, true,
                [7], [1], null, true, true, [8], [1, 1, 1, 0], [.. Enumerable.Range(1, 12).Select(i => (uint)i)]) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) { GcMissions = new("timers", "open", false, true, true,
                [6], [1], null, true, true, [9], [1, 1, 0], []) });
            // 0.0.129.1: a gc_missions send Gillions accepted or refused, counts only.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcUpload) { Route = new JournalGcUpload(true, 7, 0, 3) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcUpload) { Status = 400, Code = "INVALID_GC_MISSIONS", Route = new JournalGcUpload(false, 8, 3, 0) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcUpload) { Status = 503, Code = "bad code", Route = new JournalGcUpload(false, 99, -1, 50) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) { GcMissions = new("player@example.com", "Bearer", false, false, false, [], [], "Bearer zz9xy8wv7") });
            // 0.0.128.1: a GrandCompany* window opening or closing, and the Timers popup's values as fixed tokens.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcAddon) { Route = new JournalGcAddon("GrandCompanySupplyList", "setup") });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcAddon) { Route = new JournalGcAddon("player@example.com", "Bearer zz9xy8wv7") });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcValues) {
                Route = new JournalGcValues("ContentsInfoDetail", 300, ["3", "-1", "i5061", "s12", "t11", "Bearer zz9xy8wv7", "123456789012345678901", "player@example.com", "+5", " 7", "w3", "c7", "q5"]),
            });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcValues) {
                Route = new JournalGcValues("Bearer", 2, [.. Enumerable.Range(0, 500).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))]),
            });
            // #1884: one line per accepted FATE upload and per accepted location upload: kind, count and time.
            journal.Add(Journal.Upload(new DateTime(2026, 12, 28, 1, 2, 3, 456, DateTimeKind.Utc), SyncCategory.Fate, 3));
            journal.Add(Journal.Upload(new DateTime(2026, 12, 28, 1, 2, 4, DateTimeKind.Utc), SyncCategory.Travel, 1));
            journal.Add(Journal.Upload(new DateTime(2026, 12, 28, 1, 2, 5, DateTimeKind.Utc), SyncCategory.Fate, -1));
            // Testing 0.0.129.3 (Forgejo #1350): housing storage diagnostics: fixed words, counts, item row ids and an 8-hex token only.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Housing) { Route = new JournalHousing("inside", "fc", true, false, true, "0a1b2c3d", 15, null) });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Housing) {
                Route = new JournalHousing("Mist ward 12 plot 3", "player@example.com", false, true, false, "Bearer zz9xy8wv7", 500, "Bearer zz9xy8wv7") });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.HousingContainer) {
                Route = new JournalHousingContainer("HousingInteriorStoreroom1", true, 175, 12, 11, [5061, 5062, 5063, 5064, 5065, 5066], "0a1b2c3d") });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.HousingContainer) {
                Route = new JournalHousingContainer("HousingInteriorStoreroom2", false, 175, 12, 11, [5061], "0a1b2c3d") });
            // 0.0.129.5: a container the client does not hold.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.HousingContainer) {
                Route = new JournalHousingContainer("HousingExteriorStoreroom", false, 0, 0, 0, [], "0a1b2c3d") { Absent = true } });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.HousingContainer) {
                Route = new JournalHousingContainer("Housing ward 12", true, 99999, -1, 3, [], "ward-12") });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.HousingWindow) { Route = new JournalHousingWindow("HousingGoods", "setup") });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.HousingWindow) { Route = new JournalHousingWindow("player@example.com", "Bearer zz9xy8wv7") });
            // Testing 0.0.129.8: the login flags, fixed names only; an unknown name or a repeat is dropped.
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.LoginFlags) {
                Route = new JournalLoginFlags(["saddlebag1", "plates_start_equal", "player@example.com", "saddlebag1"], ["titles_loaded", "Bearer zz9xy8wv7", "17592186044416"]) });
            // Testing 0.0.129.14 (#1615): the messages that came with a Gil change, as counts.
            journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Gil, JournalEvent.GilNotes) { Route = new JournalGilNotes(1, 2, 0) });
            // Testing 0.0.129.4 (saddlebags #1349): an accepted inventory send's location names, from the payload bytes.
            var inventoryPayload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
                character = new { contentId = "12345678901234567", name = "Player Name", world = "Gilgamesh" },
                items = new[] { new { itemId = 5061, quantity = 99, location = "SaddleBag1" } },
                observedLocations = new[] { "Inventory1", "SaddleBag1", "player@example.com" },
                carriedLocations = new[] { "PremiumSaddleBag1" },
                unobservedLocations = new object[] { "SaddleBag2", 7, "Bearer zz9xy8wv7" },
                // 0.0.129.5: carried read times; a non-time, a number and an unsafe name never reach the log.
                carriedObservedAt = new Dictionary<string, object> { ["PremiumSaddleBag1"] = new DateTime(2026, 12, 13, 18, 10, 30, 123, DateTimeKind.Utc),
                    ["SaddleBag2"] = "yesterday", ["SaddleBag1"] = 7, ["player@example.com"] = new DateTime(2026, 12, 13, 1, 2, 3, DateTimeKind.Utc) } }));
            Check(Journal.InventoryLocations(inventoryPayload) is { } read && read.Observed.Length == 3 && read.Carried.Length == 1 && read.Unobserved.Length == 2,
                "inventory locations read from the payload (string entries only)");
            Check(Journal.InventoryLocations(inventoryPayload) is { CarriedAt: [("PremiumSaddleBag1", var premiumAt), ("player@example.com", _)] }
                && premiumAt == new DateTime(2026, 12, 13, 18, 10, 30, 123, DateTimeKind.Utc), "carried read times read from the payload (time strings only)");
            Check(Journal.InventoryLocations(Encoding.UTF8.GetBytes("{\"items\":[]}")) is null && Journal.InventoryLocations(Encoding.UTF8.GetBytes("not json")) is null
                && Journal.InventoryLocations(Encoding.UTF8.GetBytes("[1]")) is null, "no location lists or not JSON: no line");
            journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Inventory, JournalEvent.InventoryLocations) { Route = Journal.InventoryLocations(inventoryPayload) });
            journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Inventory, JournalEvent.InventoryLocations) {
                Route = new JournalInventoryLocations([.. Enumerable.Range(0, 80).Select(i => "Inventory" + i)], [], []) });
            // Testing 0.0.129.5 (#1321): a where lookup: ids, section words and numbers; free text becomes fixed words.
            journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Inventory, JournalEvent.ItemOrderWhere) {
                Route = new JournalItemOrderWhere([5333], [("inventory", "ok"), ("saddlebag", "count"), ("player@example.com", "Bearer zz9xy8wv7")],
                    [("inventory", "Inventory2", 12, 2, 3, 4), ("retainer", "player@example.com", 3, null, null, null)]) });
            zipPath = journal.Export(dir, new JournalHeader("1.0.31.20", "Stable", DateTime.UtcNow, "player@example.com", "Bearer zz9xy8wv7"));
        }
        using var zip = ZipFile.OpenRead(zipPath);
        Check(zip.Entries.Select(e => e.FullName).Order().SequenceEqual(["header.json", "sync-journal.jsonl"]), "zip entries");
        var text = string.Join("\n", zip.Entries.Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
        foreach (var secret in secrets)
            for (var i = 0; i + 6 <= secret.Length; i++)
                Check(!text.Contains(secret.Substring(i, 6), StringComparison.Ordinal), $"export contains part of a secret ({secret[..3]}…: {secret.Substring(i, 6)})");
        Check(!text.Contains('@') && !text.Contains("Bearer") && !text.Contains("Authorization") && !text.Contains("Cookie"), "forbidden field");
        var journalText = text[text.IndexOf("\n{\"t\"", StringComparison.Ordinal)..];
        Check(!Regex.IsMatch(journalText, @"\b\d{1,3}(\.\d{1,3}){3}\b") && !Regex.IsMatch(journalText, @"\b[0-9a-fA-F]{1,4}(:[0-9a-fA-F]{0,4}){2,7}\b"), "IP pattern in journal");
        Check(text.Contains("\"char\":\"" + Journal.CharacterHash(salt, contentId) + "\"") && text.Contains("\"code\":\"CHARACTER_MISMATCH\""), "allowed fields missing");
        Check(text.Contains("\"c\":\"feature\",\"e\":\"paused\"") && text.Contains("\"f\":\"Hunt bills\"") && text.Contains("\"error\":\"InvalidOperationException\"")
            && text.Contains("\"f\":\"all features\"") && text.Contains("\"p95_lo_us\":2048,\"p95_hi_us\":2436"), "release B fields missing");
        Check(text.Contains("\"c\":\"route\",\"e\":\"fare\",\"from\":1185,\"to\":1186,\"aeth\":216,\"quote\":354,\"est\":707,\"adj\":353,\"discount\":\"favoured\"}"), "fare line missing");
        Check(text.Split('\n').Where(line => line.Contains("\"c\":\"fate\"") || line.Contains("\"c\":\"travel\"")).Select(line => line.TrimEnd('\r')).SequenceEqual([
            "{\"t\":\"2026-12-28T01:02:03.456Z\",\"c\":\"fate\",\"e\":\"acked\",\"q\":3}",
            "{\"t\":\"2026-12-28T01:02:04.000Z\",\"c\":\"travel\",\"e\":\"acked\",\"q\":1}",
            "{\"t\":\"2026-12-28T01:02:05.000Z\",\"c\":\"fate\",\"e\":\"acked\",\"q\":0}"]), "FATE and location uploads: kind, count and time, nothing else (#1884)");
        Check(text.Contains("\"c\":\"route\",\"e\":\"target\",\"mob\":1234,\"terr\":956,\"map\":695,\"why\":\"finished\",\"stops\":7}"), "route target line missing");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcmissions\",\"win\":\"timers\",\"when\":\"after_close\",\"agent\":true,\"block\":true,\"kept\":false,\"items\":[5061,0,5062,5063,5064,5065,5066,5067,5111,5112,5113],\"qty\":[2,0,3,1,1,1,1,1,10,20,999]}"), "GC missions line missing (11 slots, quantity capped)");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcmissions\",\"win\":\"supply\",\"when\":\"open\",\"agent\":true,\"active\":false,\"block\":false,\"kept\":false,\"items\":[],\"qty\":[]}")
            && text.Split('\n').Count(l => l.Contains("\"active\":")) == 1, "GC missions inactive line (active written only when false)");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcmissions\",\"win\":\"other\",\"when\":\"other\",\"agent\":false,\"block\":false,\"kept\":false,\"items\":[],\"qty\":[]}"), "GC missions free text must become fixed words");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcmissions\",\"win\":\"timers\",\"when\":\"open\",\"agent\":false,\"block\":true,\"kept\":true,\"items\":[43277,44005],\"qty\":[1,20],\"src\":\"popup\",\"jobs\":[8,16],\"bonus\":[1,-1],\"done\":[12631,5414]}"),
            "GC missions popup line missing (src popup, jobs; 0.0.129.1: star bonus, turned-in done)");
        Check(text.Contains("\"items\":[5],\"qty\":[1],\"src\":\"popup\",\"jobs\":[0,99],\"bonus\":[-1,1,0]}"),
            "GC missions popup jobs are clamped to 0-99; stars to -1..1, no done when none (0.0.129.1)");
        Check(text.Contains("\"items\":[7],\"qty\":[1],\"src\":\"popup\",\"jobs\":[8],\"bonus\":[1,1,1,0],\"bonus_rows\":3,\"done\":[1,2,3,4,5,6,7,8,9,10,11]}"),
            "GC missions turned-in ids: supply and provisioning, at most 11; more than 2 star bonus rows named (0.0.129.1)");
        Check(text.Split('\n').Count(l => l.Contains("\"bonus_rows\"")) == 1 && text.Contains("\"items\":[6],\"qty\":[1],\"src\":\"popup\",\"jobs\":[9],\"bonus\":[1,1,0]}"), "GC missions: bonus_rows only when more than 2 rows are starred (2 is the usual day)");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcupload\",\"result\":\"accepted\",\"supply\":7,\"provisioning\":0,\"turnedin\":3}"),
            "GC missions send accepted line (0.0.129.1)");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcupload\",\"status\":400,\"code\":\"INVALID_GC_MISSIONS\",\"result\":\"refused\",\"supply\":8,\"provisioning\":3,\"turnedin\":0}"),
            "GC missions send refused line, with the Site's status and code (0.0.129.1)");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcupload\",\"status\":503,\"result\":\"refused\",\"supply\":8,\"provisioning\":0,\"turnedin\":11}"),
            "GC missions send line: counts clamped, an unsafe code dropped (0.0.129.1)");
        Check(!text.Contains("\"src\":\"popup\",\"jobs\":[]") && text.Split("\"src\"").Length == 5, "GC missions: only the popup reads name a source");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcaddon\",\"addon\":\"GrandCompanySupplyList\",\"when\":\"setup\"}"), "GC addon line missing");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcaddon\",\"addon\":\"other\",\"when\":\"other\"}"), "GC addon free text must become fixed words");
        // Testing 0.0.129.3 (Forgejo #1350): housing storage lines.
        Check(text.Contains("\"c\":\"housing\",\"e\":\"housing\",\"where\":\"inside\",\"own\":\"fc\",\"perm\":true,\"room\":true,\"house\":\"0a1b2c3d\",\"containers\":15}"), "housing line missing");
        Check(text.Contains("\"c\":\"housing\",\"e\":\"housing\",\"where\":\"none\",\"own\":\"none\",\"perm\":false,\"apt\":true,\"containers\":99}"),
            "housing free text must become fixed words; a bad token and error dropped; containers clamped");
        Check(text.Contains("\"c\":\"housing\",\"e\":\"container\",\"cont\":\"HousingInteriorStoreroom1\",\"house\":\"0a1b2c3d\",\"loaded\":true,\"size\":175,\"used\":12,\"known\":11,\"items\":[5061,5062,5063,5064,5065]}"),
            "housing container line missing (5 sample items)");
        Check(text.Contains("\"c\":\"housing\",\"e\":\"container\",\"cont\":\"HousingExteriorStoreroom\",\"house\":\"0a1b2c3d\",\"loaded\":false,\"absent\":true}"),
            "housing: an absent container is written as absent, with no counts");
        Check(text.Contains("\"c\":\"housing\",\"e\":\"container\",\"cont\":\"HousingInteriorStoreroom2\",\"house\":\"0a1b2c3d\",\"loaded\":false}"),
            "housing container not loaded: no counts, never empty");
        Check(text.Contains("\"c\":\"housing\",\"e\":\"container\",\"cont\":\"other\",\"loaded\":true,\"size\":9999,\"used\":0,\"known\":3,\"items\":[]}"),
            "housing container: a bad name becomes other, a bad token is dropped, counts clamped");
        Check(text.Contains("\"c\":\"housing\",\"e\":\"window\",\"addon\":\"HousingGoods\",\"when\":\"setup\"}")
            && text.Contains("\"c\":\"housing\",\"e\":\"window\",\"addon\":\"other\",\"when\":\"other\"}"), "housing window lines (free text becomes fixed words)");
        Check(!Regex.IsMatch(text, "ward|plot|Mist|\"world\"|\"room\":[^t]", RegexOptions.IgnoreCase), "housing: no ward, plot, district, world or room number");
        Check(text.Contains("\"c\":\"sync\",\"e\":\"loginflags\",\"on\":[\"saddlebag1\",\"plates_start_equal\"],\"off\":[\"titles_loaded\"]}"),
            "login flags: fixed names only, each once");
        Check(text.Contains("\"c\":\"gil\",\"e\":\"gilnotes\",\"changes\":1,\"teleport\":2,\"market\":0}"), "Gil notes: counts only");
        Check(text.Contains("\"c\":\"inventory\",\"e\":\"where\",\"items\":[5333],\"grids\":{\"inventory\":\"ok\",\"saddlebag\":\"count\",\"other\":\"other\"},"
            + "\"at\":[{\"sec\":\"inventory\",\"cont\":\"Inventory2\",\"slot\":12,\"tab\":2,\"row\":3,\"col\":4},{\"sec\":\"retainer\",\"cont\":\"other\",\"slot\":3}]}"),
            "item order where line (ids and numbers; free text becomes other)");
        Check(text.Contains("\"c\":\"inventory\",\"e\":\"locations\",\"seen\":[\"Inventory1\",\"SaddleBag1\",\"other\"],\"carried\":[\"PremiumSaddleBag1\"],\"unseen\":[\"SaddleBag2\",\"other\"],\"carriedAt\":{\"PremiumSaddleBag1\":\"2026-12-13T18:10:30Z\"}}"),
            "inventory locations line missing (names only; free text becomes other)");
        Check(text.Contains("\"c\":\"inventory\",\"e\":\"locations\",\"seen\":[" + string.Join(",", Enumerable.Range(0, 64).Select(i => "\"Inventory" + i + "\"")) + "],\"carried\":[],\"unseen\":[]}"),
            "inventory locations: at most 64 names a list");
        Check(!Regex.IsMatch(text, "Gilgamesh|Player Name|12345678901234567|\"quantity\"|\"itemId\""), "inventory locations: no character, item or count");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcvalues\",\"addon\":\"ContentsInfoDetail\",\"n\":300,\"v\":[3,-1,\"i5061\",\"s12\",\"t11\",\"x\",\"x\",\"x\",\"x\",\"x\",\"w3\",\"c7\",\"x\"]}"),
            "GC values line missing (numbers as numbers, fixed tokens, anything else x)");
        Check(text.Contains("\"c\":\"gc\",\"e\":\"gcvalues\",\"addon\":\"other\",\"n\":2,\"v\":[" + string.Join(",", Enumerable.Range(0, 400)) + "]}"),
            "GC values: an unknown addon is other and at most 400 values are written");
        using var header = JsonDocument.Parse(new StreamReader(zip.GetEntry("header.json")!.Open()).ReadToEnd());
        Check(header.RootElement.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(["channel", "dalamud", "exportedUtc", "game", "plugin", "schema", "selfCheck"]), "header keys");
        Check(header.RootElement.GetProperty("selfCheck").GetString() == "not yet", "header self-check without a check");
    } finally { Directory.Delete(dir, true); }
});

await Case("T19 every category's transport schedule: 5/15/30/60 s, then existing (never under 60 s)", async () => {
    // ResourceRetry: submarines, v1 hunts, ordinary sections, travel and the Testing hunt lane.
    var retry = new ResourceRetry(); var waits = new List<double>();
    long now = 0;
    for (var i = 0; i < 7; i++) { retry.Failed(now, "r", new HttpRequestException("x")); waits.Add(Sec(retry.Remaining(now, "r"))); }
    double[] expected = [5, 15, 30, 60, 80, 160, 300];
    Check(waits.Zip(expected).All(p => p.First >= p.Second && p.First <= p.Second * 1.21), "ResourceRetry: " + string.Join(",", waits.Select(w => w.ToString("F0"))));
    // Presence (60), hunt map poll (30), item-link poll (30), ordinary sync exception (10).
    foreach (var (name, existing) in new[] { ("presence", 60d), ("huntmap", 30d), ("itemlink", 30d), ("ordinary", 10d) }) {
        var backoff = new TransportBackoff();
        var seq = Enumerable.Range(0, 6).Select(_ => Sec(backoff.Next(existing))).ToArray();
        Check(seq.Zip(new double[] { 5, 15, 30, 60, 60, 60 }).All(p => p.First >= p.Second && p.First <= p.Second * 1.2), name + ": " + string.Join(",", seq.Select(w => w.ToString("F0"))));
        backoff.Clear(); Check(Sec(backoff.Next(existing)) <= 6, name + " not reset");
    }
    Check(TransportRetryPolicy.Seconds(4, 900) == 900 && TransportRetryPolicy.Seconds(4, double.NaN) == 60, "after-short rule");
    await Task.CompletedTask;
});

await Case("T20 cost: enqueue is cheap on the frame thread; 10k events stay within the rotation bound", async () => {
    var dir = Directory.CreateTempSubdirectory("gillions-cost-").FullName;
    try {
        using var journal = new SyncJournal(dir) { FlushIntervalMilliseconds = 3_600_000 };
        var entry = new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Queued) { Id = "k1f3", Queue = 2, Bill = 5, Order = 1234, Target = 1, Kills = 4, Of = 5 };
        for (var i = 0; i < 100; i++) journal.Add(entry);
        journal.Drain(TimeSpan.FromSeconds(1));
        var before = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
        for (var i = 0; i < 4000; i++) journal.Add(entry);
        watch.Stop(); var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(watch.Elapsed.TotalMilliseconds / 4000 < 0.02, $"enqueue {watch.Elapsed.TotalMilliseconds / 4000 * 1000:F2} µs");
        // The queue's own storage for the entry (a ~200 B struct in growing segments), freed after the flush.
        Check(bytes / 4000.0 < 600, $"enqueue allocates {bytes / 4000.0:F0} B");
        for (var round = 0; round < 3; round++) { journal.Drain(TimeSpan.FromSeconds(2)); for (var i = 0; i < 2000; i++) journal.Add(entry); }
        journal.Drain(TimeSpan.FromSeconds(2));
        var total = Directory.GetFiles(dir).Sum(f => new FileInfo(f).Length);
        Check(total < 2 * SyncJournal.MaximumBytes && total > 100_000, $"10k events took {total} bytes");
    } finally { Directory.Delete(dir, true); }
});

await Case("T21 health dot: green, amber, red; the tooltip lists only what isn't green", async () => {
    var contact = new ContactMonitor(); var behind = new BehindTracker(); var health = new SyncHealth();
    TimeSpan? Next(SyncCategory c) => c == SyncCategory.Presence ? TimeSpan.FromSeconds(15) : null;
    Check(health.Level(contact, behind, 0) == SyncHealthLevel.Green && health.Tooltip(contact, behind, 0, Next).StartsWith("In contact"), "green");
    contact.Fail(1_000, JournalReason.Timeout);
    Check(health.Level(contact, behind, 60_000) == SyncHealthLevel.Amber, "lost under 2 minutes is amber");
    Check(health.Level(contact, behind, 121_000) == SyncHealthLevel.Red, "lost 2 minutes is red");
    var tip = health.Tooltip(contact, behind, 121_000, Next);
    Check(tip == "Out of contact with Gillions for 2m 0s (timeout), retry in 15s.", "lost tooltip: " + tip);
    contact.Succeed(122_000);
    Check(health.Level(contact, behind, 122_000) == SyncHealthLevel.Green, "contact back is green");
    behind.Pending(SyncCategory.Hunt, 122_000, JournalReason.Timeout);
    Check(health.Level(contact, behind, 150_000) == SyncHealthLevel.Green && health.Level(contact, behind, 183_000) == SyncHealthLevel.Amber, "behind over 60 s is amber");
    health.Refused(SyncCategory.Submarine, "CHARACTER_MISMATCH");
    health.Refused(SyncCategory.Fate, "gk_live_9f8e7d6c5b4a Bearer zz9");
    tip = health.Tooltip(contact, behind, 183_000, Next);
    Check(health.Level(contact, behind, 183_000) == SyncHealthLevel.Red, "a refusal is red");
    Check(tip == "Behind: Hunts 1m 1s (timeout).\nSubmarines: paused by Gillions (CHARACTER_MISMATCH).\nFATEs: paused by Gillions.", "tooltip: " + tip);
    Check(!tip.Contains("gk_live") && !tip.Contains("Bearer"), "unsafe code shown");
    health.Accepted(SyncCategory.Submarine); health.Accepted(SyncCategory.Fate); behind.Caught(SyncCategory.Hunt, 184_000);
    Check(health.Level(contact, behind, 184_000) == SyncHealthLevel.Green, "not green after catch-up");
    Check(health.Level(contact, behind, 184_000, clockAhead: 8) == SyncHealthLevel.Amber
        && health.Tooltip(contact, behind, 184_000, Next, clockAhead: 8) == "PC clock 8 s ahead of Gillions. Hunt uploads wait until it is corrected.", "clock hint");
    health.Refused(SyncCategory.Hunt, "X"); health.Clear();
    Check(!health.AnyRefused && health.Level(contact, behind, 185_000) == SyncHealthLevel.Green, "unlink clear");
    await Task.CompletedTask;
});

await Case("T22 self-check line: supported, unsupported, unpaired, contact failed; nothing identifying", async () => {
    (string, bool)[] personal = [("Hunts", true), ("Submarines", false)];
    var ok = new SelfCheckFacts("1.0.31.20", "Stable", "2026.11.25.0000.0000", ["Hunt", "Travel", "FATE", "Submarine"], "15.0.4.2",
        true, true, 410, JournalReason.None, personal, true);
    Check(ok.Line() == "Game Sync self-check: 1.0.31.20 Stable; game 2026.11.25.0000.0000 supported (Hunt, Travel, FATE, Submarine); Dalamud 15.0.4.2; paired; contact OK 410 ms; private: Hunts on, Submarines off; journal OK.", ok.Line());
    Check((ok with { Supported = [] }).Line().Contains("; game 2026.11.25.0000.0000 not supported;"), "unsupported");
    var unpaired = (ok with { Paired = false, ContactOk = null, ContactMilliseconds = null, Private = [] }).Line();
    Check(unpaired == "Game Sync self-check: 1.0.31.20 Stable; game 2026.11.25.0000.0000 supported (Hunt, Travel, FATE, Submarine); Dalamud 15.0.4.2; not paired; journal OK.", unpaired);
    Check((ok with { ClockAheadSeconds = 8 }).Line().EndsWith("; PC clock 8 s ahead; journal OK."), "self-check clock hint");
    var failed = (ok with { ContactOk = false, ContactMilliseconds = null, ContactReason = JournalReason.Timeout, JournalOk = false }).Line();
    Check(failed.Contains("; paired; contact: not yet (timeout), retrying; private: Hunts on, Submarines off; journal unavailable."), failed);
    var hostile = new SelfCheckFacts("1.0 player@example.com", "Stable\nBearer zz9", "Cookie: session=qz81kv77", ["Hunt", "gk_live_9f8e", "Lalafell Name"],
        "Authorization: x", true, true, 5, JournalReason.None, [("Hunts", true), ("player@example.com", true)], true);
    var dir = Directory.CreateTempSubdirectory("gillions-selfcheck-").FullName;
    try {
        string text;
        using (var journal = new SyncJournal(dir) { FlushIntervalMilliseconds = 3_600_000 }) {
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.SelfCheck) { Check = ok });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.SelfCheck) { Check = hostile });
            var zip = journal.Export(dir, new JournalHeader("1.0.31.20", "Stable", DateTime.UtcNow, "2026.11.25.0000.0000", "15.0.4.2", hostile));
            using var archive = ZipFile.OpenRead(zip);
            text = hostile.Line() + "\n" + string.Join("\n", archive.Entries.Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
        }
        foreach (var bad in new[] { "@", "Bearer", "Cookie", "session=", "gk_live", "Lalafell", "Authorization", "\\n" })
            Check(!text.Contains(bad, StringComparison.Ordinal), "self-check leaked " + bad);
        var first = JsonDocument.Parse(File.ReadAllLines(Path.Combine(dir, SyncJournal.FileName))[0]).RootElement;
        Check(first.GetProperty("e").GetString() == "selfcheck", "journal event");
        var check = first.GetProperty("check");
        Check(check.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(["channel", "contact", "dalamud", "game", "journal", "ms", "paired", "plugin", "private", "supported"]), "check keys");
        Check(check.GetProperty("contact").GetString() == "ok" && check.GetProperty("ms").GetInt32() == 410 && check.GetProperty("private").GetProperty("Hunts").GetBoolean(), "check values");
    } finally { Directory.Delete(dir, true); }
});

await Case("T23 what counts as Gillions: busy 503, captive portal, redirect, nginx pages", async () => {
    static async Task<GillionsHttpException> Read(int status, string body, string type, int? retryAfter = null) {
        using var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, type) };
        if (retryAfter is { } seconds) response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        return await SyncResponsePolicy.ReadFailureAsync(response, CancellationToken.None);
    }
    var capacity = await Read(503, """{"ok":false,"code":"PERSONAL_CAPACITY","error":"Try again shortly."}""", "application/json");
    Check(capacity.SiteAnswer && TransportRetryPolicy.Classify(capacity) == SyncFailureKind.ServerWait && !TransportRetryPolicy.IsNetwork(capacity)
        && TransportRetryPolicy.SiteAnswer(capacity), "Gillions busy 503 marked contact lost");
    var refusal = await Read(400, """{"ok":false,"code":"CHARACTER_MISMATCH","error":"x"}""", "application/json");
    Check(TransportRetryPolicy.Classify(refusal) == SyncFailureKind.Refusal && TransportRetryPolicy.SiteAnswer(refusal), "refusal");
    var notCurrent = await Read(400, """{"ok":false,"code":"INVALID_HUNT_COVERAGE","error":"Hunt coverage is not current."}""", "application/json");
    Check(notCurrent.HuntCoverageNotCurrent && TransportRetryPolicy.Classify(notCurrent) != SyncFailureKind.Transport, "Hunt not current would mark contact lost");
    // Only hunt "not current" is re-sampled, so it alone journals as "retry"; every other refusal is "dropped".
    var badBody = await Read(400, """{"ok":false,"code":"INVALID_PERSONAL_BODY","error":"x"}""", "application/json");
    var timeConflict = await Read(409, """{"ok":false,"code":"OBSERVATION_TIME_CONFLICT","error":"x"}""", "application/json");
    Check(TransportRetryPolicy.Resampled(notCurrent) && !TransportRetryPolicy.Resampled(badBody) && !TransportRetryPolicy.Resampled(timeConflict)
        && !TransportRetryPolicy.Resampled(refusal) && !TransportRetryPolicy.Resampled(capacity) && !TransportRetryPolicy.Resampled(null), "re-sampled refusals");
    // The event SyncFailed journals (shared helper): a retried "not current" is never "dropped".
    // Bad body and time conflict are blocked or parked where SyncFailed runs, so they stay "dropped".
    Check(TransportRetryPolicy.FailureEvent(notCurrent) == JournalEvent.Retry && TransportRetryPolicy.FailureEvent(badBody) == JournalEvent.Dropped
        && TransportRetryPolicy.FailureEvent(timeConflict) == JournalEvent.Dropped && TransportRetryPolicy.FailureEvent(capacity) == JournalEvent.Retry
        && TransportRetryPolicy.FailureEvent(new TaskCanceledException()) == JournalEvent.Retry
        && TransportRetryPolicy.FailureEvent(refusal) == JournalEvent.Dropped, "journal event for a failure");
    var html = await Read(503, "<html><body>503 Service Temporarily Unavailable</body></html>", "text/html", 30);
    Check(!html.SiteAnswer && TransportRetryPolicy.Classify(html) == SyncFailureKind.Transport && TransportRetryPolicy.IsNetwork(html), "nginx HTML 503");
    var upstream = await Read(503, """{"ok":false,"code":"UPSTREAM_UNAVAILABLE"}""", "application/json");
    Check(!upstream.SiteAnswer && TransportRetryPolicy.Classify(upstream) == SyncFailureKind.Transport, "nginx JSON upstream 503 is an answer");
    var redirect = await Read(302, "", "text/html");
    Check(!redirect.SiteAnswer && TransportRetryPolicy.Classify(redirect) == SyncFailureKind.Transport, "302 is an answer");
    var proxy = await Read(403, "<html>Access denied by proxy</html>", "text/html");
    Check(!proxy.SiteAnswer && TransportRetryPolicy.Classify(proxy) == SyncFailureKind.Transport, "a proxy 403 page is a refusal");
    var wrongJson = await Read(500, """{"ok":true}""", "application/json");
    Check(!wrongJson.SiteAnswer, "ok:true on an error status counted as a Gillions answer");
    // A captive portal answers 200 with HTML: the body fails the schema check, so the plugin throws
    // InvalidOperationException/JsonException. That is transport, a presence blip, never contact.
    foreach (var portal in new Exception[] { new InvalidOperationException("Invalid presence response."), new JsonException("not json") })
        Check(TransportRetryPolicy.Classify(portal) == SyncFailureKind.Transport && TransportRetryPolicy.IsNetwork(portal) && !TransportRetryPolicy.SiteAnswer(portal), "captive portal 200");
    Check(TransportRetryPolicy.Reason(html) == JournalReason.NotGillions && TransportRetryPolicy.Reason(capacity) == JournalReason.ServerError, "journal reasons");
    // Site SITE_BUSY: 503 + Retry-After 2-5 s is contact plus a short wait, never a pause or a drop.
    var siteBusy = await Read(503, """{"ok":false,"code":"SITE_BUSY","error":"Gillions is busy. Try again shortly."}""", "application/json", 3);
    Check(siteBusy.SiteAnswer && TransportRetryPolicy.SiteAnswer(siteBusy) && TransportRetryPolicy.Classify(siteBusy) == SyncFailureKind.ServerWait
        && !TransportRetryPolicy.IsNetwork(siteBusy) && TransportRetryPolicy.FailureEvent(siteBusy) == JournalEvent.Retry
        && TransportRetryPolicy.Reason(siteBusy) == JournalReason.ServerWait && TransportRetryPolicy.ShortServerWait(siteBusy), "SITE_BUSY 503 is not contact plus a short wait");
    var limited = await Read(429, """{"ok":false,"code":"RATE_LIMITED","error":"x"}""", "application/json", 10);
    var longBusy = await Read(503, """{"ok":false,"code":"SITE_BUSY","error":"x"}""", "application/json", 61);
    var busyNoHint = await Read(503, """{"ok":false,"code":"PERSONAL_CAPACITY","error":"x"}""", "application/json");
    var refusalHint = await Read(400, """{"ok":false,"code":"CHARACTER_MISMATCH","error":"x"}""", "application/json", 5);
    Check(TransportRetryPolicy.ShortServerWait(limited) && !TransportRetryPolicy.ShortServerWait(longBusy) && !TransportRetryPolicy.ShortServerWait(busyNoHint)
        && !TransportRetryPolicy.ShortServerWait(refusalHint) && !TransportRetryPolicy.ShortServerWait(html) && !TransportRetryPolicy.ShortServerWait(null),
        "short server wait: only a Gillions 5xx or 429 with Retry-After <= 60 s");
    // max(Retry-After, the 5/15/30/60 s step +0-20%): the step capped at 60 s and jittered, the server's wait exact.
    foreach (var (tries, after, step) in new[] { (0, 3, 5), (0, 8, 5), (1, 3, 15), (2, 3, 30), (3, 3, 60), (9, 3, 60), (9, 60, 60), (1, 40, 15) })
        for (var i = 0; i < 20; i++) {
            var w = TransportRetryPolicy.ShortServerWaitDelay(tries, TimeSpan.FromSeconds(after)).TotalSeconds;
            Check(w >= Math.Max(after, step) && w <= Math.Max(after, step * 1.2) + 1e-9,
                $"short server wait try {tries}, Retry-After {after}: {w:F2} s, expected max({after}, {step} s +0-20%)");
        }
    // The Testing uploader (ResourceRetry): a SITE_BUSY streak waits 5, 15, 30, 60, 60 s; success resets it.
    var retry = new ResourceRetry();
    long clock = 0;
    foreach (var step in new[] { 5, 15, 30, 60, 60, 60 }) {
        retry.Failed(clock, 1, siteBusy);
        var w = retry.Remaining(clock, 1).TotalSeconds;
        Check(w >= step - 0.001 && w <= step * 1.2 + 0.001 && !retry.TransportWait, $"ResourceRetry SITE_BUSY waited {w:F2} s, expected {step} s +0-20%");
        Check(retry.Ready(clock + (long)(w * 1000) + 1, 1) && !retry.Ready(clock + 4_000, 1), "SITE_BUSY parked the revision");
        clock += (long)(w * 1000) + 1;
    }
    retry.Clear(); retry.Failed(clock, 1, siteBusy);
    Check(retry.Remaining(clock, 1).TotalSeconds is >= 5 and <= 6.001, "success did not reset the SITE_BUSY count");
    retry.Clear(); retry.Failed(clock, 1, longBusy);
    Check(retry.Remaining(clock, 1).TotalSeconds >= 61, "a Retry-After over 60 s was cut short");
});

await Case("T24 spread: +0-20% on each transport retry, 0-3 s before the flush", async () => {
    var waits = Enumerable.Range(0, 2000).Select(_ => Sec(TransportRetryPolicy.Jittered(60))).ToArray();
    Check(waits.Min() >= 60 && waits.Max() <= 72 && waits.Max() - waits.Min() > 10, $"60 s step spread {waits.Min():F1}-{waits.Max():F1}");
    var starts = Enumerable.Range(0, 2000).Select(_ => { var c = new ContactMonitor(); c.Fail(0, JournalReason.Timeout); c.Succeed(10_000); return c.BackAt - 10_000; }).ToArray();
    Check(starts.Min() >= 0 && starts.Max() <= 3000 && starts.Max() - starts.Min() > 2500, $"flush start spread {starts.Min()}-{starts.Max()} ms");
    Check(starts.Where(s => s < 3000).GroupBy(s => s / 500).Count() == 6, "flush starts not spread across the 3 s");
    var monitor = new ContactMonitor(); monitor.Fail(0, JournalReason.Timeout); monitor.Succeed(10_000, 1200);
    Check(!monitor.Ready(SyncCategory.Hunt, 11_199) && monitor.Ready(SyncCategory.Hunt, 11_200) && !monitor.Ready(SyncCategory.Submarine, 11_449)
        && monitor.Ready(SyncCategory.Submarine, 11_450), "250 ms order not kept within the spread");
    await Task.CompletedTask;
});

// ---- Outage suite (release A point 5) ----

void NoPacingBreach(OutageSim sim, string tag) {
    var sends = sim.PacedSends;
    Check(sends.Zip(sends.Skip(1)).All(p => p.Second.At - p.First.At >= PersonalPacer.GapMilliseconds), tag + ": private uploads under 250 ms apart");
    Check(sends.All(s => sends.Count(o => o.At > s.At - 60_000 && o.At <= s.At) <= PersonalPacer.PerMinute), tag + ": over 20 private uploads a minute");
}

int Count(string text, string what) => text.Split(what).Length - 1;

await Case("O1 transport faults and non-Gillions pages: nothing lost, only presence probes, paced catch-up in order", async () => {
    foreach (var fault in new[] { Fault.Timeout, Fault.ConnectReset, Fault.ResetAfterHeaders, Fault.Dns, Fault.SlowBody,
        Fault.BadGateway, Fault.Html503, Fault.Upstream, Fault.CaptivePortal, Fault.Redirect })
    foreach (var outage in new long[] { 20_000, 300_000 }) {
        var tag = $"{fault}/{outage / 1000}s";
        using var sim = new OutageSim();
        long from = 10_000, to = from + outage;
        sim.Plan = (now, _, _) => now >= from && now < to ? fault : Fault.None;
        sim.ChangeAll(); sim.Run(5_000);
        Check(sim.CaughtUp, tag + ": first sync");
        sim.Run(from + 1_000); sim.ChangeAll();
        sim.Run(from + outage / 2); sim.ChangeAll();
        sim.Run(to + 120_000);
        Check(sim.Problems.Count == 0, tag + ": " + string.Join("; ", sim.Problems));
        Check(sim.CaughtUp, tag + ": data lost");
        Check(sim.LostSpans.Count == 1 && sim.LostSpans[0].To is not null, tag + ": contact spans " + sim.LostSpans.Count);
        var back = sim.LostSpans[0].To!.Value;
        // Next presence probe (60 s after the short steps, +0-20%), the 0-3 s flush start and the release order.
        var bound = outage <= 30_000 ? 45_000 : 80_000;
        foreach (var c in OutageSim.Uploads)
            Check(sim.CaughtUpAt(c) - to <= bound, $"{tag}: {c} caught up {(sim.CaughtUpAt(c) - to) / 1000.0:F1} s after Gillions returned");
        var firsts = OutageSim.Uploads.Select(c => sim.Lanes[c].Attempts.First(a => a >= back)).ToArray();
        // nginx's Retry-After 30 on the first failing lane is still honoured, so it may come later.
        if (fault != Fault.Html503) {
            Check(firsts.Zip(firsts.Skip(1)).All(p => p.Second >= p.First), tag + ": flush order " + string.Join(",", firsts));
            Check(firsts[0] - back <= ContactMonitor.FlushSpreadMilliseconds + 100, tag + ": Hunts not first after the flush start");
        }
        NoPacingBreach(sim, tag);
        var text = sim.JournalText();
        Check(Count(text, "\"e\":\"lost\"") == 1 && Count(text, "\"e\":\"back\"") == 1, tag + ": journal lost/back lines");
        Check(!text.Contains("fixture-token") && !text.Contains("203.0.113") && !text.Contains("Bearer"), tag + ": secret in journal");
    }
    await Task.CompletedTask;
});

await Case("O2 Gillions server waits: Retry-After 30, 429 60 and a busy 503 keep their waits; no contact loss; others unaffected", async () => {
    foreach (var (fault, seconds, reason) in new[] { (Fault.Error503RetryAfter, 30, "server_wait"), (Fault.RateLimited, 60, "rate_limited"), (Fault.Busy503, 5, "server_error") }) {
        using var sim = new OutageSim();
        sim.Run(5_000);
        var hunts = 0;
        sim.Plan = (_, c, _) => c == SyncCategory.Hunt && hunts++ == 0 ? fault : Fault.None;
        sim.ChangeAll(); sim.Run(5_000 + seconds * 1000 + 20_000);
        var attempts = sim.Lanes[SyncCategory.Hunt].Attempts;
        Check(attempts.Count == 2 && attempts[1] - attempts[0] >= seconds * 1000, $"{fault}: resent after {(attempts.Count > 1 ? (attempts[1] - attempts[0]) / 1000.0 : -1):F1} s");
        Check(sim.LostSpans.Count == 0 && sim.CaughtUp && sim.Problems.Count == 0, $"{fault}: contact lost or data lost");
        foreach (var c in OutageSim.Uploads.Where(c => c != SyncCategory.Hunt)) Check(sim.CaughtUpAt(c) < 8_000, $"{fault}: {c} held by the Hunt wait");
        Check(sim.JournalText().Contains("\"reason\":\"" + reason + "\""), $"{fault}: journal reason");
    }
    await Task.CompletedTask;
});

await Case("O7 Gillions busy for 2 minutes: no lost/back flapping, no retry storm, nothing lost", async () => {
    using var sim = new OutageSim();
    sim.Run(5_000);
    long until = 125_000;
    sim.Plan = (now, c, _) => c == SyncCategory.Hunt && now < until ? Fault.Busy503 : Fault.None;
    sim.ChangeAll(); sim.Run(until);
    var attempts = sim.Lanes[SyncCategory.Hunt].Attempts;
    Check(sim.LostSpans.Count == 0, "a Gillions answer marked contact lost " + sim.LostSpans.Count + " times");
    Check(attempts.Count <= 6, $"busy 503 retried {attempts.Count} times in 2 minutes");
    Check(OutageSim.Uploads.Where(c => c != SyncCategory.Hunt).All(c => sim.CaughtUpAt(c) < 8_000), "others held by a busy Hunt lane");
    sim.Run(until + 200_000);
    Check(sim.CaughtUp && sim.Problems.Count == 0, "Hunts not delivered after Gillions stopped being busy");
    var text = sim.JournalText();
    Check(Count(text, "\"e\":\"lost\"") == 0 && Count(text, "\"e\":\"back\"") == 0, "journal shows contact flapping");
    await Task.CompletedTask;
});

await Case("O8 slow uplink for 11 minutes (link saturated for 11 minutes): nothing lost, no backoff spiral, no retry storm", async () => {
    // (a) every request 10-30 s in transit: past the 12 s hunt deadline it is a local timeout.
    // (b) requests 10-11.9 s in transit with samples 4-12 s old at dispatch: they reach Gillions
    //     15 s or more after the read and are answered "not current" (the re-sample path).
    foreach (var (variant, seed) in new[] { ("timeouts", 1205), ("timeouts", 1046), ("not current", 1057), ("not current", 1100) }) {
        var tag = $"{variant}/seed {seed}";
        using var sim = new OutageSim();
        var random = new Random(seed);
        long from = 10_000, to = from + 11 * 60_000;
        bool Slow(long now) => now >= from && now < to;
        sim.Transit = variant == "timeouts"
            ? (now, _) => Slow(now) ? random.Next(10_000, 30_001) : 0
            : (now, _) => Slow(now) ? random.Next(10_000, 11_901) : 0;
        if (variant == "not current") sim.HuntSampleAge = now => Slow(now) ? random.Next(4_000, 12_001) : 1_500;
        sim.ChangeAll(); sim.Run(5_000);
        Check(sim.CaughtUp, tag + ": first sync");
        sim.ChangeAll();
        for (var kill = from; kill < to; kill += 20_000) { sim.Run(kill); sim.Change(SyncCategory.Hunt); }
        sim.Run(to + 180_000);
        Check(sim.Problems.Count == 0, tag + ": " + string.Join("; ", sim.Problems));
        Check(sim.CaughtUp, tag + ": data lost");
        // No backoff spiral: no Hunt wait passes the last short step (60 s +20%), never 120-900 s.
        var longest = sim.Lanes[SyncCategory.Hunt].Waits.DefaultIfEmpty(TimeSpan.Zero).Max();
        Check(longest.TotalSeconds <= 72.01, $"{tag}: a Hunt wait reached {longest.TotalSeconds:F0} s (backoff spiral)");
        // Recovery once the link is clear: the longest wait (72 s) + a request still in flight (12 s) + the 0-3 s flush start.
        foreach (var c in OutageSim.Uploads)
            Check(sim.CaughtUpAt(c) - to <= 90_000, $"{tag}: {c} caught up {(sim.CaughtUpAt(c) - to) / 1000.0:F1} s after the link cleared");
        // No retry storm: one Hunt request in flight at a time, each at least 10 s in transit here, bounds any
        // rolling minute to 6 attempts; and the 1 s re-sample never runs more than 3 times in a row.
        var attempts = sim.Lanes[SyncCategory.Hunt].Attempts;
        var busiest = attempts.Max(a => attempts.Count(b => b >= a && b < a + 60_000));
        Check(busiest <= 6, $"{tag}: {busiest} Hunt attempts in one minute");
        var run = 0; var longestRun = 0;
        foreach (var wait in sim.Lanes[SyncCategory.Hunt].Waits) { run = wait.TotalSeconds <= 1.05 ? run + 1 : 0; longestRun = Math.Max(longestRun, run); }
        Check(longestRun <= 3, $"{tag}: {longestRun} quick re-samples in a row");
        NoPacingBreach(sim, tag);
        var text = sim.JournalText();
        if (variant == "not current") Check(text.Contains("\"reason\":\"not_current\""), tag + ": the not-current path never ran");
        // Point 8's clean journal: a re-sampled refusal is a retry line, never "dropped".
        Check(Count(text, "\"e\":\"dropped\"") == 0, tag + ": the journal shows dropped lines for retried uploads");
        Console.WriteLine($"  O8 {tag}: Hunt attempts {attempts.Count(a => Slow(a))} in 11 min (busiest minute {busiest}), longest wait {longest.TotalSeconds:F0} s, "
            + $"contact lost {sim.LostSpans.Count}x, Hunts caught up {(sim.CaughtUpAt(SyncCategory.Hunt) - to) / 1000.0:F1} s after the link cleared");
    }
    await Task.CompletedTask;
});

await Case("O8b Site SITE_BUSY for 11 minutes (deadlocks answer 503, Retry-After 2-5 s): contact held, short waits only, nothing lost", async () => {
    // 4 minutes of every upload answered SITE_BUSY (a deadlock storm), then 7 minutes at about half.
    // Each busy answer waits max(Retry-After, 5/15/30/60 s) +0-20%: never the 80 s+ doubling, never a pause.
    foreach (var seed in new[] { 1205, 1057 }) {
        var tag = $"seed {seed}";
        using var sim = new OutageSim();
        var random = new Random(seed);
        long from = 10_000, storm = from + 4 * 60_000, to = from + 11 * 60_000;
        sim.Server.SiteBusyRetryAfter = () => random.Next(2, 6);
        sim.Plan = (now, c, _) => c != SyncCategory.Presence && now >= from && now < to && (now < storm || random.Next(2) == 0) ? Fault.SiteBusy : Fault.None;
        sim.ChangeAll(); sim.Run(5_000);
        Check(sim.CaughtUp, tag + ": first sync");
        sim.ChangeAll();
        for (var kill = from; kill < to; kill += 20_000) { sim.Run(kill); sim.Change(SyncCategory.Hunt); }
        sim.Run(to + 180_000);
        Check(sim.Problems.Count == 0, tag + ": " + string.Join("; ", sim.Problems));
        Check(sim.CaughtUp, tag + ": data lost");
        Check(sim.LostSpans.Count == 0, $"{tag}: a Gillions busy answer marked contact lost {sim.LostSpans.Count} times");
        foreach (var c in OutageSim.Uploads) {
            var longest = sim.Lanes[c].Waits.DefaultIfEmpty(TimeSpan.Zero).Max();
            Check(longest.TotalSeconds <= 72.01, $"{tag}: a {c} wait reached {longest.TotalSeconds:F0} s (a pause, not a short wait)");
            Check(sim.CaughtUpAt(c) - to <= 90_000, $"{tag}: {c} caught up {(sim.CaughtUpAt(c) - to) / 1000.0:F1} s after Gillions stopped being busy");
        }
        // No retry storm: every busy answer waits at least 5 s (and the Retry-After), so no lane passes 12 a minute.
        var attempts = sim.Lanes[SyncCategory.Hunt].Attempts;
        var busiest = attempts.Max(a => attempts.Count(b => b >= a && b < a + 60_000));
        Check(busiest <= 12, $"{tag}: {busiest} Hunt attempts in one minute");
        NoPacingBreach(sim, tag);
        var text = sim.JournalText();
        Check(text.Contains("\"reason\":\"server_wait\"") && text.Contains("\"code\":\"SITE_BUSY\""), tag + ": journal reason or code");
        Check(Count(text, "\"e\":\"dropped\"") == 0 && Count(text, "\"e\":\"lost\"") == 0, tag + ": the journal shows dropped or lost lines for a busy Gillions");
        Console.WriteLine($"  O8b {tag}: Hunt attempts {attempts.Count(a => a >= from && a < to)} in 11 min (busiest minute {busiest}), "
            + $"longest Hunt wait {sim.Lanes[SyncCategory.Hunt].Waits.Max().TotalSeconds:F0} s, Hunts caught up {(sim.CaughtUpAt(SyncCategory.Hunt) - to) / 1000.0:F1} s after");
    }
    await Task.CompletedTask;
});

await Case("O3 refusal: that category parks and shows red; the rest sync; it recovers when Gillions accepts", async () => {
    using var sim = new OutageSim();
    var refuse = true;
    sim.Plan = (_, c, _) => c == SyncCategory.Submarine && refuse ? Fault.Refusal : Fault.None;
    sim.ChangeAll(); sim.Run(20_000);
    Check(OutageSim.Uploads.Where(c => c != SyncCategory.Submarine).All(c => sim.CaughtUpAt(c) < 5_000), "others held by a refusal");
    Check(sim.Lanes[SyncCategory.Submarine].Attempts.Count == 1 && sim.LostSpans.Count == 0, "refusal retried or treated as an outage");
    Check(sim.Health.Level(sim.Contact, sim.Behind, sim.Now) == SyncHealthLevel.Red
        && sim.Health.Tooltip(sim.Contact, sim.Behind, sim.Now, _ => null).Contains("Submarines: paused by Gillions (CHARACTER_MISMATCH)."), "health not red");
    sim.Run(250_000);
    Check(sim.Lanes[SyncCategory.Submarine].Attempts.Count == 1, "parked refusal retried early");
    refuse = false; sim.Change(SyncCategory.Submarine); sim.Run(sim.Now + 5_000);
    Check(sim.CaughtUp && sim.Health.Level(sim.Contact, sim.Behind, sim.Now) == SyncHealthLevel.Green, "no recovery after acceptance");
    var text = sim.JournalText();
    Check(text.Contains("\"e\":\"dropped\"") && text.Contains("\"code\":\"CHARACTER_MISMATCH\""), "journal refusal line");
    await Task.CompletedTask;
});

await Case("O4 one reset: the single resend recovers resend-safe uploads at once; others take the short step", async () => {
    foreach (var (category, fault, resent) in new[] {
        (SyncCategory.Hunt, Fault.ConnectReset, true), (SyncCategory.Retainer, Fault.ConnectReset, true),
        (SyncCategory.Hunt, Fault.ResetAfterHeaders, true), (SyncCategory.Retainer, Fault.ResetAfterHeaders, false) }) {
        var tag = $"{category}/{fault}";
        using var sim = new OutageSim();
        sim.Run(5_000);
        var first = -1;
        sim.Plan = (_, c, call) => { if (c == category && first < 0) first = call; return c == category && call == first ? fault : Fault.None; };
        sim.Change(category); sim.Run(40_000);
        var attempts = sim.Lanes[category].Attempts;
        Check(sim.CaughtUp && sim.Problems.Count == 0, tag + ": not delivered");
        if (resent) Check(attempts.Count == 1 && sim.LostSpans.Count == 0, tag + ": the one resend did not recover it");
        else Check(attempts.Count == 2 && attempts[1] - attempts[0] >= 5_000, tag + ": an unsafe POST was resent");
    }
    await Task.CompletedTask;
});

await Case("O5 relog and plugin restart mid-queue: nothing lost, counts never go back", async () => {
    foreach (var restart in new[] { false, true }) {
        var tag = restart ? "restart" : "relog";
        using var sim = new OutageSim();
        long from = 10_000, to = 70_000;
        sim.Plan = (now, _, _) => now >= from && now < to ? Fault.Timeout : Fault.None;
        sim.ChangeAll(); sim.Run(from + 1_000); sim.ChangeAll(); sim.Run(40_000);
        if (restart) sim.Restart(); else sim.Relog();
        sim.ChangeAll(); sim.Run(to + 90_000);
        Check(sim.Problems.Count == 0 && sim.CaughtUp, tag + ": " + string.Join("; ", sim.Problems));
        foreach (var c in OutageSim.Uploads) Check(sim.CaughtUpAt(c) - to <= 70_000, $"{tag}: {c} slow");
        NoPacingBreach(sim, tag);
    }
    await Task.CompletedTask;
});

await Case("O6 client clock 2 s ahead: held samples never reach Gillions from its future", async () => {
    var random = new Random(7);
    foreach (var ahead in new[] { 2.0, 0.31, -0.31, 4.5 }) {
        var skew = new ClockSkew();
        var server = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 8; i++) {
            server = server.AddSeconds(15 + random.NextDouble());
            var date = new DateTimeOffset(server.Ticks - server.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero); // HTTP Date has whole seconds
            skew.Observe(server.AddSeconds(ahead + random.NextDouble() * 0.08), date);
        }
        for (var i = 0; i < 1000; i++) {
            var local = server.AddSeconds(ahead + i * 0.37);
            var observed = local.AddMilliseconds(-random.Next(0, 300));
            var dispatch = local + skew.Hold(observed, local);
            var arrives = dispatch.AddSeconds(-ahead).AddMilliseconds(random.Next(5, 80));
            Check(observed <= arrives, $"ahead {ahead}: sample from Gillions' future by {(observed - arrives).TotalMilliseconds:F0} ms");
        }
        // Date has whole seconds, so the estimate errs high by under a second; never more.
        Check(skew.Offset <= TimeSpan.FromSeconds(Math.Max(0, ahead) + 1.1), $"ahead {ahead}: held {skew.Offset.TotalSeconds:F2} s");
    }
    await Task.CompletedTask;
});

// 0.0.129.6 (cause confirmed): a PC 3.58 s fast held every Hunt sample, silently. The notice says so.
static ClockSkew SkewAt(double ahead, int seed) {
    var random = new Random(seed);
    var skew = new ClockSkew();
    var server = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
    for (var i = 0; i < 8; i++) {
        server = server.AddSeconds(15 + random.NextDouble());
        var date = new DateTimeOffset(server.Ticks - server.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
        skew.Observe(server.AddSeconds(ahead + random.NextDouble() * 0.08), date);
    }
    return skew;
}
// The 0.0.129.5 lane: a new sample every 3 s, the hold checked on the newest (TickHuntSplit). Ticks of 100 ms for
// `minutes`; returns how many ticks found the newest sample ready, and drives the notice as the plugin does.
static (int Ready, List<(long At, HuntClockChange Change)> Changes) NewestSampleLane(ClockSkew skew, HuntClockNotice notice, double minutes, bool enabled = true) {
    var start = new DateTime(2026, 12, 16, 10, 42, 12, DateTimeKind.Utc);
    var changes = new List<(long, HuntClockChange)>();
    int ready = 0;
    for (long ms = 0; ms <= (long)(minutes * 60_000); ms += 100) {
        var now = start.AddMilliseconds(ms);
        var newest = start.AddMilliseconds(ms - ms % 3000);
        if (enabled) {
            if (skew.Hold(newest, now) > TimeSpan.Zero) notice.Held(ms);
            else { ready++; notice.Sent(now); }
        }
        if (ms % 1000 == 0 && notice.Update(skew.AheadSeconds, enabled, ms) is var change && change != HuntClockChange.None) changes.Add((ms, change));
    }
    return (ready, changes);
}

await Case("HC1 0.0.129.6: a PC 3.58 s fast with 3 s reads, is held and the notice says so", async () => {
    var skew = SkewAt(3.58, 11);
    Check(skew.AheadSeconds is >= 3.5 and < 4.6, $"ahead {skew.AheadSeconds}");
    var notice = new HuntClockNotice();
    var (ready, changes) = NewestSampleLane(skew, notice, 10);
    Check(ready == 0, $"0.0.129.5 lane sent {ready} times in 10 minutes; that PC sent none");
    Check(changes.Count == 2 && changes[0] == (0, HuntClockChange.Started), "starts at once (3.6 s is 2 s or more): " + string.Join(",", changes));
    Check(changes[1].Change == HuntClockChange.Stalled && changes[1].At == HuntClockNotice.HeldMilliseconds, "held after 15 s: " + string.Join(",", changes));
    Check(notice.Showing && notice.Stalled(600_000), "still showing and held after 10 minutes");
    var text = HuntClockNotice.Text(skew.AheadSeconds!.Value, true, null);
    Check(Regex.IsMatch(text.Short, @"^PC clock 3\.[5-9] s fast: Hunt uploads held$"), "short: " + text.Short);
    Check(text.Full.Contains("ahead of Gillions, so Hunt uploads are held. Correct the Windows clock: " + HuntClockNotice.FixText)
        && text.Full.EndsWith("you don't need to take bills again."), "full: " + text.Full);
    await Task.CompletedTask;
});

await Case("HC2 0.0.129.6: notice thresholds — 2 s ahead shows, under it stays quiet unless uploads are held 15 s", async () => {
    foreach (var (ahead, show) in new[] { (0.0, false), (0.5, false), (1.5, false), (2.2, true), (4.5, true) }) {
        var notice = new HuntClockNotice();
        var skew = SkewAt(ahead, 3);
        // A lane that sends at its first chance: whatever the offset, the notice only follows the clock here.
        for (long ms = 0; ms <= 60_000; ms += 1000) { notice.Sent(DateTime.UtcNow); notice.Update(skew.AheadSeconds, true, ms); }
        Check(notice.Showing == show, $"ahead {ahead}: showing {notice.Showing}, measured {skew.AheadSeconds:F2}");
    }
    // Measured under 2 s but held 15 s anyway (any other cause of a clock hold): shown and held.
    var held = new HuntClockNotice();
    var changes = new List<HuntClockChange>();
    for (long ms = 0; ms <= 20_000; ms += 1000) { held.Held(ms); if (held.Update(1.2, true, ms) is var c && c != HuntClockChange.None) changes.Add(c); }
    Check(changes.SequenceEqual([HuntClockChange.Stalled]) && held.Showing, "held 15 s at 1.2 s: " + string.Join(",", changes));
    Check(HuntClockNotice.Text(1.2, true, new DateTime(2026, 12, 16, 3, 5, 0)).Full.Contains("Hunt uploads are held, none sent since 03:05."), "last sent named");
    var delayed = HuntClockNotice.Text(2.2, false, null);
    Check(delayed.Short == "PC clock 2.2 s fast: Hunt uploads delayed", "delayed short: " + delayed.Short);
    Check(delayed.Full == "Your PC clock is about 2.2 s ahead of Gillions, so Hunt uploads wait a few seconds before sending."
        + " Correct the Windows clock to remove the delay. Settings > Time & language > Date & time: turn on Set time automatically,"
        + " then press Sync now. If it is still fast, see the Gillions help page: gillions.app/help/pc-clock", "delayed full: " + delayed.Full);
    // Hunts off: nothing shows, and an old hold doesn't count once they're back on.
    var off = new HuntClockNotice();
    off.Held(0);
    Check(off.Update(3.6, false, 20_000) == HuntClockChange.None && !off.Showing, "Hunts off: nothing");
    Check(off.Update(1.0, true, 21_000) == HuntClockChange.None && !off.Showing, "Hunts back on: the old hold was dropped");
    await Task.CompletedTask;
});

await Case("HC3 0.0.129.6: correcting the clock ends the notice with one journal line; the journal names each step", async () => {
    var notice = new HuntClockNotice();
    var log = new List<JournalEntry>();
    var at = new DateTime(2026, 12, 16, 13, 54, 57, DateTimeKind.Utc);
    void Tick(double ahead, long ms, bool held) {
        if (held) notice.Held(ms); else notice.Sent(at.AddMilliseconds(ms));
        var shown = notice.ShownMilliseconds(ms);
        switch (notice.Update(ahead, true, ms)) {
            case HuntClockChange.Started: log.Add(new(at.AddMilliseconds(ms), SyncCategory.Hunt, JournalEvent.ClockWait) { Wait = ahead }); break;
            case HuntClockChange.Stalled: log.Add(new(at.AddMilliseconds(ms), SyncCategory.Hunt, JournalEvent.ClockHeld) { Wait = ahead }); break;
            case HuntClockChange.Ended: log.Add(new(at.AddMilliseconds(ms), SyncCategory.Hunt, JournalEvent.ClockOk) { Milliseconds = (int)shown }); break;
        }
    }
    for (long ms = 0; ms < 240_000; ms += 1000) Tick(3.584, ms, held: true);
    for (long ms = 240_000; ms < 300_000; ms += 1000) Tick(0.005, ms, held: false);
    Check(!notice.Showing && log.Count == 3, $"{log.Count} journal lines");
    var lines = log.Select(e => {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) Journal.Write(writer, e);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }).ToArray();
    Check(lines[0].Contains("\"c\":\"hunt\"") && lines[0].Contains("\"e\":\"clockwait\"") && lines[0].Contains("\"wait\":3.6"), lines[0]);
    Check(lines[1].Contains("\"e\":\"clockheld\"") && lines[1].Contains("\"t\":\"2026-12-16T13:55:12.000Z\""), lines[1]);
    Check(lines[2].Contains("\"e\":\"clockok\"") && lines[2].Contains("\"ms\":240000"), lines[2]);
    await Task.CompletedTask;
});

await Case("HC4 6 s fast, past the 5 s clamp, uploads still leave and Site refuses each one: the notice says held and refused at once", async () => {
    var skew = SkewAt(6, 5);
    Check(skew.TooFarAheadSeconds == 6, $"the setup: past the clamp ({skew.TooFarAheadSeconds})");
    var notice = new HuntClockNotice();
    var changes = new List<(long, HuntClockChange)>();
    var start = new DateTime(2026, 12, 19, 1, 0, 0, DateTimeKind.Utc);
    // The 0.0.129.6 lane at 6 s: held 5.25 s, then sent (and refused by Site), every 15 s or so.
    for (long ms = 0; ms <= 120_000; ms += 1000) {
        if (ms % 15_000 < 6_000) notice.Held(ms); else notice.Sent(start.AddMilliseconds(ms));
        if (notice.Update(skew.AheadSeconds, true, ms, skew.TooFarAheadSeconds is not null) is var change && change != HuntClockChange.None) changes.Add((ms, change));
    }
    Check(changes.SequenceEqual([(0L, HuntClockChange.Stalled)]), "held at once, journaled once: " + string.Join(",", changes));
    var text = HuntClockNotice.Text(skew.AheadSeconds!.Value, notice.Stalled(120_000), start, refused: true);
    Check(text.Short == "PC clock " + HuntClockNotice.Seconds(skew.AheadSeconds!.Value) + " s fast: Hunt uploads held", "short: " + text.Short);
    Check(text.Full.Contains("more than Game Sync can wait for, so Gillions refuses Hunt uploads until the clock is corrected. Correct the Windows clock: "
        + HuntClockNotice.FixText) && text.Full.EndsWith("you don't need to take bills again."), "full: " + text.Full);
    Check(!text.Full.Contains("remove the delay"), "never the delayed wording past the clamp");
    Check(HuntClockNotice.FixText.EndsWith("see the Gillions help page: gillions.app/help/pc-clock") && HuntClockNotice.HelpUrl == "https://gillions.app/help/pc-clock",
        "the help page is named (Site)");
    await Task.CompletedTask;
});

await Case("HC5 a PC 0.5 s fast, a short clock hold, then 20 s of lost contact: no notice (that wait is not clock time)", async () => {
    var notice = new HuntClockNotice();
    var changes = new List<HuntClockChange>();
    for (long ms = 0; ms <= 60_000; ms += 100) {
        if (ms < 1_000) notice.Held(ms);           // the prepared sample waits 0.75 s for the clock
        else notice.Released();                    // TickHuntSplit returns: contact lost, no sample, the pacer: not the clock
        if (ms % 1000 == 0 && notice.Update(0.5, true, ms) is var c && c != HuntClockChange.None) changes.Add(c);
    }
    Check(changes.Count == 0 && !notice.Showing, "no notice: " + string.Join(",", changes));
    // A real stall still counts: held through 15 s is held, whatever came before.
    for (long ms = 60_000; ms <= 80_000; ms += 100) { notice.Held(ms); if (ms % 1000 == 0) notice.Update(0.5, true, ms); }
    Check(notice.Showing && notice.Stalled(80_000), "a 15 s clock hold still shows held");
    await Task.CompletedTask;
});

await Case("T24 0.0.121 item 2: a refusal's Site text is logged only in the safe shape, once per minute per line", async () => {
    static async Task<GillionsHttpException> Read(int status, string body, string type) {
        using var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, type) };
        return await SyncResponsePolicy.ReadFailureAsync(response, CancellationToken.None);
    }
    // A real refusal, reproduced offline: the line names the cause.
    var catalog = await Read(400, """{"ok":false,"code":"INVALID_PERSONAL_OBSERVATION","error":"Hunt target/order catalog differs."}""", "application/json");
    Check(RefusalLineGate.Line(catalog) == "Gillions did not accept an upload: HTTP 400 INVALID_PERSONAL_OBSERVATION: Hunt target/order catalog differs.",
        "line: " + RefusalLineGate.Line(catalog));
    foreach (var (text, want) in new (string?, string)[] {
        ("Hunt target/order catalog differs.", "Hunt target/order catalog differs."), ("  Unknown current world.  ", "Unknown current world."),
        (null, ""), ("", ""), ("   ", ""), (new string('a', 160), new string('a', 160)), (new string('a', 161), SiteRefusalPolicy.TextWithheld),
        ("Character \"Name Surname\" differs.", SiteRefusalPolicy.TextWithheld), ("owner@example.com", SiteRefusalPolicy.TextWithheld),
        ("{\"token\":\"x\"}", SiteRefusalPolicy.TextWithheld), ("Café", SiteRefusalPolicy.TextWithheld), ("line one\nline two", SiteRefusalPolicy.TextWithheld),
        ("https://gillions.app/x?token=1", SiteRefusalPolicy.TextWithheld), ("a=b", SiteRefusalPolicy.TextWithheld),
    }) Check(SiteRefusalPolicy.SafeText(text) == want, $"SafeText({text}) = {SiteRefusalPolicy.SafeText(text)}");
    var page = await Read(502, "<html><body>nginx private page</body></html>", "text/html");
    Check(page.SiteText == "" && RefusalLineGate.Line(page).EndsWith(": (no text)", StringComparison.Ordinal), "a non-Gillions page logged text: " + RefusalLineGate.Line(page));
    var noText = await Read(400, """{"ok":false,"code":"CHARACTER_MISMATCH"}""", "application/json");
    Check(noText.SiteText == "" && RefusalLineGate.Line(noText).EndsWith("CHARACTER_MISMATCH: (no text)", StringComparison.Ordinal), "no error field");
    var gate = new RefusalLineGate();
    Check(gate.Allow(catalog, 1_000) is not null && gate.Allow(catalog, 1_000 + RefusalLineGate.CollapseMilliseconds - 1) is null, "the same line within 60 s was written twice");
    Check(gate.Allow(noText, 1_500) is not null, "a different line was collapsed");
    Check(gate.Allow(catalog, 1_000 + RefusalLineGate.CollapseMilliseconds) is not null, "the same line after 60 s was not written again");
    for (var i = 0; i < 200; i++) gate.Allow(new GillionsSyncRejectedException("X" + i, "x", 400) { ServerCode = "X" + i }, 2_000);
    var shared = new RefusalLineGate();
    var allowed = 0;
    await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => { if (shared.Allow(catalog, 5_000) is not null) Interlocked.Increment(ref allowed); })));
    Check(allowed == 1, $"16 threads wrote the same line {allowed} times");
});

Console.WriteLine($"Sync reliability fixtures: {cases - failures.Count}/{cases} passed, {assertions} assertions. Synthetic, not live network evidence.");
return failures.Count == 0 ? 0 : 1;

sealed class ScriptedHandler(Exception?[] script) : HttpMessageHandler {
    internal int Calls;
    internal readonly List<string> Bodies = [];
    internal readonly List<byte[]> Bytes = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        var step = script[Math.Min(Calls, script.Length - 1)]; Calls++;
        var bytes = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(token);
        Bytes.Add(bytes); Bodies.Add(Encoding.UTF8.GetString(bytes));
        if (step is not null) throw step;
        return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("""{"ok":true}""") };
    }
}
