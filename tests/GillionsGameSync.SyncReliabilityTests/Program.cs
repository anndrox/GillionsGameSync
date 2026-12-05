// Hunt sync hotfix (12-05): outage, retry, pacing, outbox and journal policy fixtures.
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
static GillionsHttpException Http(int status, double? retryAfter = null, string code = "REJECTED") =>
    new(code, "synthetic", status, retryAfter is { } r ? TimeSpan.FromSeconds(r) : null);

await Case("T2 reset/connection retry once, same nonce and body, only where a resend is safe", async () => {
    async Task<(int Calls, bool Threw, List<string> Bodies)> Run(HttpMethod method, bool resendable, params Exception?[] script) {
        var inner = new ScriptedHandler(script);
        using var client = new HttpClient(new RetryOnceHandler(inner));
        using var request = new HttpRequestMessage(method, "https://gillions.app/api/game-sync/sync");
        if (method != HttpMethod.Get) request.Content = new StringContent("""{"resourceType":"hunt_bills","nonce":"n0nce0000"}""", Encoding.UTF8, "application/json");
        if (resendable) request.Options.Set(GillionsHttp.Resendable, true);
        try { using var _ = await client.SendAsync(request); return (inner.Calls, false, inner.Bodies); }
        catch (HttpRequestException) { return (inner.Calls, true, inner.Bodies); }
        catch (IOException) { return (inner.Calls, true, inner.Bodies); }
    }
    var connection = new HttpRequestException(HttpRequestError.ConnectionError, "synthetic connect");
    var ended = new HttpRequestException(HttpRequestError.ResponseEnded, "synthetic reset");
    var r1 = await Run(HttpMethod.Post, false, connection, null);
    Check(r1.Calls == 2 && !r1.Threw && r1.Bodies.Distinct().Count() == 1 && r1.Bodies[0].Contains("n0nce0000"), "connection error: one retry, same nonce");
    var r2 = await Run(HttpMethod.Post, false, ended, null);
    Check(r2.Calls == 1 && r2.Threw, "reset on an ordinary POST was resent");
    var r3 = await Run(HttpMethod.Post, true, ended, null);
    Check(r3.Calls == 2 && !r3.Threw && r3.Bodies[0] == r3.Bodies[1], "reset on a nonce upload not retried with the same body");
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
    Check(waits.Zip(expected).All(p => p.First >= p.Second && p.First <= p.Second * 1.1), "presence probes: " + string.Join(",", waits.Select(w => w.ToString("F1"))));
    await Task.CompletedTask;
});

await Case("T4 5xx short schedule; HTML 503 Retry-After 30; 429 60; 400 park, for every category", async () => {
    Check(TransportRetryPolicy.Classify(Http(500)) == SyncFailureKind.Transport, "5xx");
    Check(TransportRetryPolicy.Classify(Http(503, 30)) == SyncFailureKind.ServerWait, "503 Retry-After");
    Check(TransportRetryPolicy.Classify(Http(429, 60)) == SyncFailureKind.ServerWait && TransportRetryPolicy.Classify(Http(429)) == SyncFailureKind.ServerWait, "429");
    Check(TransportRetryPolicy.Classify(Http(400)) == SyncFailureKind.Refusal && TransportRetryPolicy.Classify(Http(403)) == SyncFailureKind.Refusal, "refusal");
    // ResourceRetry: submarines, v1 hunts, ordinary sections, travel, Testing hunt lane.
    var retry = new ResourceRetry();
    retry.Failed(0, "r", Http(500)); Check(Sec(retry.Remaining(0, "r")) is >= 5 and <= 5.6, "5xx first wait");
    retry = new(); retry.Failed(0, "r", Http(503, 30)); Check(Sec(retry.Remaining(0, "r")) >= 30, "HTML 503 Retry-After 30");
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
    var refused = new ResourceRetry(); refused.Failed(0, "r", Http(400));
    Check(!refused.ClearTransportWait() && Sec(refused.Remaining(1, "r")) > 299, "refusal skipped");
    await Task.CompletedTask;
});

await Case("T12 contact back: hunts first, 250 ms apart, at most 20 private uploads a minute", async () => {
    var contact = new ContactMonitor(); contact.Fail(0, JournalReason.Timeout);
    var down = contact.Succeed(15_000);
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
                            Reason = TransportRetryPolicy.Reason(error), Status = (error as GillionsHttpException)?.Status,
                        });
            journal.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Login) { Character = Journal.CharacterHash(salt, contentId) });
            journal.Add(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Dropped) { Code = "CHARACTER_MISMATCH", Reason = JournalReason.Refused });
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
        using var header = JsonDocument.Parse(new StreamReader(zip.GetEntry("header.json")!.Open()).ReadToEnd());
        Check(header.RootElement.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(["channel", "dalamud", "exportedUtc", "game", "plugin", "schema"]), "header keys");
    } finally { Directory.Delete(dir, true); }
});

await Case("T19 every category's transport schedule: 5/15/30/60 s, then existing (never under 60 s)", async () => {
    // ResourceRetry: submarines, v1 hunts, ordinary sections, travel and the Testing hunt lane.
    var retry = new ResourceRetry(); var waits = new List<double>();
    long now = 0;
    for (var i = 0; i < 7; i++) { retry.Failed(now, "r", new HttpRequestException("x")); waits.Add(Sec(retry.Remaining(now, "r"))); }
    double[] expected = [5, 15, 30, 60, 80, 160, 300];
    Check(waits.Zip(expected).All(p => p.First >= p.Second && p.First <= p.Second * 1.11), "ResourceRetry: " + string.Join(",", waits.Select(w => w.ToString("F0"))));
    // Presence (60), hunt map poll (30), item-link poll (30), ordinary sync exception (10).
    foreach (var (name, existing) in new[] { ("presence", 60d), ("huntmap", 30d), ("itemlink", 30d), ("ordinary", 10d) }) {
        var backoff = new TransportBackoff();
        var seq = Enumerable.Range(0, 6).Select(_ => Sec(backoff.Next(existing))).ToArray();
        Check(seq.Zip(new double[] { 5, 15, 30, 60, 60, 60 }).All(p => p.First >= p.Second && p.First <= p.Second * 1.1), name + ": " + string.Join(",", seq.Select(w => w.ToString("F0"))));
        backoff.Clear(); Check(Sec(backoff.Next(existing)) < 6, name + " not reset");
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

Console.WriteLine($"Sync reliability fixtures: {cases - failures.Count}/{cases} passed, {assertions} assertions. Synthetic, not live network evidence.");
return failures.Count == 0 ? 0 : 1;

sealed class ScriptedHandler(Exception?[] script) : HttpMessageHandler {
    internal int Calls;
    internal readonly List<string> Bodies = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        var step = script[Math.Min(Calls, script.Length - 1)]; Calls++;
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(token));
        if (step is not null) throw step;
        return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("""{"ok":true}""") };
    }
}
