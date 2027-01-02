// Release A point 5: the outage suite. Every uploading category plus presence runs on a
// fake clock through one scenario list, using the shipped policy objects (ContactMonitor,
// ResourceRetry, TransportBackoff, PersonalPacer, BehindTracker, SyncHealth, SyncJournal)
// and the shipped HTTP retry handler over a fault-injecting fake server.
// The Plugin wiring itself (presence blip inside the lease, outage longer than the lease,
// relog and restart through the real methods) is covered in HuntRecoveryTests T1, T5-T10.
using System.Net;
using System.Text;
using GillionsGameSync;

// Transport: no answer, or a page that isn't Gillions JSON (whatever its status).
// Server answers: Gillions JSON with a code (busy 503, Retry-After 503, 429, refusal).
internal enum Fault {
    None, Timeout, ConnectReset, ResetAfterHeaders, Dns, SlowBody, BadGateway, Html503, Upstream, CaptivePortal, Redirect,
    Busy503, Error503RetryAfter, RateLimited, Refusal, NotCurrent, SiteBusy,
}

// Tidying up is no check: on Windows another program, such as a virus scanner, can still hold a file a case has just written.
internal static class TestFolder {
    internal static void Clear(string folder) {
        try { Directory.Delete(folder, true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            Console.WriteLine($"Could not delete the temporary folder {Path.GetFileName(folder)}; the test result stands.");
        }
    }
}

internal sealed class FaultServer : HttpMessageHandler {
    // Exception text carries secrets on purpose: none may reach the journal.
    internal const string Secret = "Authorization: Bearer fixture-token-at-least-twenty-four from 203.0.113.45";
    internal Func<HttpRequestMessage, int, Fault> Plan = (_, _) => Fault.None;
    internal int Calls;
    // Site SITE_BUSY: a deadlock retried out answers 503 with Retry-After 2-5 s.
    internal Func<int> SiteBusyRetryAfter = () => 3;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        var fault = Plan(request, Calls++);
        return fault switch {
            Fault.Timeout or Fault.SlowBody => throw new TaskCanceledException(Secret),
            Fault.ConnectReset => throw new HttpRequestException(HttpRequestError.ConnectionError, Secret),
            Fault.ResetAfterHeaders => throw new HttpRequestException(HttpRequestError.ResponseEnded, Secret),
            Fault.Dns => throw new HttpRequestException(HttpRequestError.NameResolutionError, Secret),
            Fault.BadGateway => Task.FromResult(Answer(502, null, "text/html", "<html><body>502 Bad Gateway</body></html>")),
            Fault.Html503 => Task.FromResult(Answer(503, 30, "text/html", "<html><body>503 Service Temporarily Unavailable</body></html>")),
            Fault.Upstream => Task.FromResult(Answer(503, null, "application/json", """{"ok":false,"code":"UPSTREAM_UNAVAILABLE"}""")),
            Fault.CaptivePortal => Task.FromResult(Answer(200, null, "text/html", "<html><body>Sign in to the hotel Wi-Fi</body></html>")),
            Fault.Redirect => Task.FromResult(Answer(302, null, "text/html", "")),
            Fault.Busy503 => Task.FromResult(Answer(503, null, "application/json", """{"ok":false,"code":"PERSONAL_CAPACITY","error":"Try again shortly."}""")),
            Fault.Error503RetryAfter => Task.FromResult(Answer(503, 30, "application/json", """{"ok":false,"code":"UNAVAILABLE","error":"Maintenance."}""")),
            Fault.RateLimited => Task.FromResult(Answer(429, 60, "application/json", """{"ok":false,"code":"RATE_LIMITED","error":"Slow down."}""")),
            Fault.Refusal => Task.FromResult(Answer(400, null, "application/json", """{"ok":false,"code":"CHARACTER_MISMATCH","error":"Wrong character."}""")),
            Fault.NotCurrent => Task.FromResult(Answer(400, null, "application/json", """{"ok":false,"code":"INVALID_HUNT_COVERAGE","error":"Hunt coverage is not current."}""")),
            Fault.SiteBusy => Task.FromResult(Answer(503, SiteBusyRetryAfter(), "application/json", """{"ok":false,"code":"SITE_BUSY","error":"Gillions is busy. Try again shortly."}""")),
            _ => Task.FromResult(Answer(201, null, "application/json", """{"ok":true}""")),
        };
    }

    private static HttpResponseMessage Answer(int status, int? retryAfter, string type, string body) {
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, type) };
        if (retryAfter is { } seconds) response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        return response;
    }
}

internal sealed class OutageSim : IDisposable {
    internal static readonly SyncCategory[] Uploads =
        [SyncCategory.Hunt, SyncCategory.Submarine, SyncCategory.Travel, SyncCategory.Retainer, SyncCategory.Gil, SyncCategory.Inventory, SyncCategory.Sections, SyncCategory.Fate];
    private static bool Paced(SyncCategory c) => c is SyncCategory.Hunt or SyncCategory.Submarine or SyncCategory.Travel;

    internal sealed class Lane {
        internal ResourceRetry Retry = new();
        internal int Local, Server;
        internal readonly List<long> Attempts = [];
        internal readonly List<(long At, int Version)> Accepted = [];
        internal readonly List<TimeSpan> Waits = [];
    }

    internal long Now;
    internal readonly FaultServer Server = new();
    private readonly HttpClient http;
    internal ContactMonitor Contact = new();
    internal PersonalPacer Pacer = new();
    internal readonly BehindTracker Behind = new();
    internal readonly SyncHealth Health = new();
    private TransportBackoff presenceBackoff = new();
    private long nextPresence;
    internal readonly Dictionary<SyncCategory, Lane> Lanes = Uploads.ToDictionary(c => c, _ => new Lane());
    internal readonly List<(long At, SyncCategory Category)> PacedSends = [];
    internal readonly List<(long From, long? To)> LostSpans = [];
    internal readonly List<string> Problems = [];
    internal readonly SyncJournal Log;
    internal readonly string Folder;
    // (now, category, handler call index): the fault the fake server answers with.
    internal Func<long, SyncCategory, int, Fault> Plan = (_, _, _) => Fault.None;
    private SyncCategory current;
    private long attemptCall;

    // Slow uplink (a PC's link saturated by a large copy for 11 minutes):
    // each request spends Transit ms on the way out. Past the category's own deadline it is a
    // local timeout; a hunt sample that reaches Gillions 15 s or more after it was read is
    // answered "not current", as Site does (hunt-bill-coverage.mjs:43). 0 = answered at once.
    internal Func<long, SyncCategory, long> Transit = (_, _) => 0;
    internal static long Deadline(SyncCategory c) => c switch { SyncCategory.Hunt => 12_000, SyncCategory.Presence => 25_000, _ => 30_000 };
    // Age of the hunt sample when it leaves the PC (reads every 3 s; the dispatch gate allows up to 13 s).
    internal Func<long, long> HuntSampleAge = _ => 1_500;
    internal const long HuntFreshLimit = 15_000;
    private readonly Dictionary<SyncCategory, (long Done, int Version, Exception? Error)> inFlight = [];
    private Fault? forced;

    internal OutageSim() {
        Folder = Directory.CreateTempSubdirectory("gillions-outage-").FullName;
        Log = new SyncJournal(Folder) { FlushIntervalMilliseconds = 3_600_000 };
        Server.Plan = (_, call) => forced ?? Plan(Now, current, call);
        http = new HttpClient(new RetryOnceHandler(Server));
    }

    internal void Change(SyncCategory category) {
        Lanes[category].Local++;
        Behind.Pending(category, Now);
    }

    internal void ChangeAll() { foreach (var c in Uploads) Change(c); }

    // Plugin restart: RAM state is new; acked counts (outbox) and Site state survive.
    internal void Restart() {
        Contact = new(); Pacer = new(); presenceBackoff = new(); nextPresence = Now; inFlight.Clear();
        foreach (var lane in Lanes.Values) lane.Retry = new();
    }

    // Relog: a new session proves contact with its own presence straight away.
    internal void Relog() => nextPresence = Now;

    internal void Run(long untilMilliseconds) {
        for (; Now < untilMilliseconds; Now += 50) Tick();
    }

    private void Tick() {
        foreach (var (c, f) in inFlight.Where(e => e.Value.Done <= Now).ToList()) { inFlight.Remove(c); Complete(c, f.Version, f.Error); }
        if (Now >= nextPresence && !inFlight.ContainsKey(SyncCategory.Presence)) Start(SyncCategory.Presence, 0, resendable: false);
        foreach (var category in Uploads) {
            var lane = Lanes[category];
            if (inFlight.ContainsKey(category) || lane.Local <= lane.Server || !Contact.Ready(category, Now) || !lane.Retry.Ready(Now, lane.Local)) continue;
            if (Paced(category)) { if (!Pacer.CanSend(Now, category == SyncCategory.Hunt)) continue; Pacer.Record(Now); PacedSends.Add((Now, category)); }
            if (Contact.Lost) Problems.Add($"{category} sent at {Now} while contact was lost");
            lane.Attempts.Add(Now);
            Start(category, lane.Local, Paced(category));
        }
    }

    private void Start(SyncCategory category, int version, bool resendable) {
        var transit = Transit(Now, category);
        if (transit >= Deadline(category)) forced = Fault.Timeout;
        else if (category == SyncCategory.Hunt && HuntSampleAge(Now) + transit >= HuntFreshLimit) forced = Fault.NotCurrent;
        Exception? error;
        try { error = Send(category, resendable); } finally { forced = null; }
        var done = Now + Math.Min(transit, Deadline(category));
        if (done > Now) inFlight[category] = (done, version, error); else Complete(category, version, error);
    }

    private void Complete(SyncCategory category, int version, Exception? error) {
        if (category == SyncCategory.Presence) {
            if (error is null) { presenceBackoff.Clear(); Succeeded(SyncCategory.Presence); nextPresence = Now + 15_000; } // SitePresenceInterval
            else {
                var wait = TransportRetryPolicy.Classify(error) == SyncFailureKind.Transport ? presenceBackoff.Next(60)
                    : (error as GillionsHttpException)?.RetryAfter ?? TimeSpan.FromSeconds(60);
                Failed(SyncCategory.Presence, error, wait);
                nextPresence = Now + (long)wait.TotalMilliseconds;
            }
            return;
        }
        var lane = Lanes[category];
        if (error is null) {
            if (version < lane.Server) Problems.Add($"{category} count went backwards ({lane.Server} -> {version})");
            lane.Server = Math.Max(lane.Server, version); lane.Accepted.Add((Now, version));
            lane.Retry.Clear(); Succeeded(category);
        } else {
            // The shipped Testing hunt lane (PluginHuntSplit): "not current" re-samples; the rest use Failed.
            if (category == SyncCategory.Hunt && error is GillionsHttpException { HuntCoverageNotCurrent: true }) lane.Retry.NotCurrent(Now);
            else lane.Retry.Failed(Now, version, error);
            var wait = lane.Retry.Remaining(Now, version);
            lane.Waits.Add(wait);
            Failed(category, error, wait);
        }
    }

    private Exception? Send(SyncCategory category, bool resendable) {
        current = category; attemptCall++;
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://gillions.app/api/game-sync/sync") {
            Content = new StringContent($$"""{"resource":"{{Journal.CategoryText(category)}}","nonce":"n{{attemptCall:x}}"}""", Encoding.UTF8, "application/json"),
        };
        if (resendable) request.Options.Set(GillionsHttp.Resendable, true);
        try {
            using var response = http.SendAsync(request).GetAwaiter().GetResult();
            // The shipped reader decides what an error answer is (Gillions JSON or not).
            if (!response.IsSuccessStatusCode) return SyncResponsePolicy.ReadFailureAsync(response, CancellationToken.None).GetAwaiter().GetResult();
            // A 2xx must still be Gillions' schema; a captive portal's 200 page is not.
            var body = SyncResponsePolicy.ReadAsync(response.Content, CancellationToken.None).GetAwaiter().GetResult();
            using var document = System.Text.Json.JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind != System.Text.Json.JsonValueKind.True)
                return new InvalidOperationException("Invalid response. " + FaultServer.Secret);
            return null;
        } catch (System.Text.Json.JsonException error) {
            return error;
        } catch (Exception error) when (error is HttpRequestException or TaskCanceledException or IOException) {
            return error;
        }
    }

    // Contact is back on any Gillions JSON answer, with a random 0-3 s flush start.
    private void ContactProven() {
        if (Contact.Succeed(Now) is not { } down) return;
        LostSpans[^1] = (LostSpans[^1].From, Now);
        var skipped = new List<SyncCategory>();
        foreach (var (c, lane) in Lanes) if (lane.Retry.ClearTransportWait()) skipped.Add(c);
        presenceBackoff.Clear();
        Log.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Back) { DownSeconds = (int)down.TotalSeconds, Skipped = [.. skipped] });
    }

    private void Succeeded(SyncCategory category) {
        ContactProven();
        Health.Accepted(category);
        if (Behind.Caught(category, Now) is { } episode)
            Log.Add(new JournalEntry(DateTime.UtcNow, category, JournalEvent.CaughtUp) { Seconds = (int)(episode / 1000) });
    }

    private void Failed(SyncCategory category, Exception error, TimeSpan wait) {
        var kind = TransportRetryPolicy.Classify(error);
        var reason = TransportRetryPolicy.Reason(error);
        if (kind == SyncFailureKind.Transport && Contact.Fail(Now, reason)) {
            LostSpans.Add((Now, null));
            Log.Add(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Lost) { Reason = reason });
        }
        if (TransportRetryPolicy.SiteAnswer(error)) ContactProven();
        if (kind != SyncFailureKind.Local) Behind.Pending(category, Now, reason);
        // As SyncFailed: a refusal the category re-samples is a retry, not a drop.
        var dropped = TransportRetryPolicy.FailureEvent(error) == JournalEvent.Dropped;
        if (dropped) Health.Refused(category, (error as GillionsHttpException)?.ServerCode);
        Log.Add(new JournalEntry(DateTime.UtcNow, category, dropped ? JournalEvent.Dropped : JournalEvent.Retry) {
            Reason = reason, Code = (error as GillionsHttpException)?.ServerCode, Status = (error as GillionsHttpException)?.Status,
            Wait = wait.TotalSeconds,
        });
    }

    internal bool CaughtUp => Lanes.Values.All(l => l.Server == l.Local);

    // When each lane last reached its local count.
    internal long CaughtUpAt(SyncCategory category) =>
        Lanes[category].Accepted.Where(a => a.Version == Lanes[category].Local).Select(a => a.At).DefaultIfEmpty(long.MaxValue).Min();

    internal string JournalText() {
        Log.Drain(TimeSpan.FromSeconds(2));
        var path = Path.Combine(Folder, SyncJournal.FileName);
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }

    public void Dispose() {
        http.Dispose(); Log.Dispose();
        TestFolder.Clear(Folder);
    }
}
