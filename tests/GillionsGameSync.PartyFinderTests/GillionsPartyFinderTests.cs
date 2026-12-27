using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using GillionsGameSync;

internal static class GillionsPartyFinderTests {
    internal static byte[] ContractFixture() => JsonSerializer.SerializeToUtf8Bytes(new {
        schemaVersion = 1, observedAtUtc = "2026-09-30T12:00:00.000Z", listings = new[] { Listing(101, 120, true) }
    });
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private sealed class Source : IPartyFinderContributionSource {
        public event Action<PartyFinderContributionListing>? ListingReceived;
        public void Emit(uint id = 1, ushort seconds = 120, bool large = false) => ListingReceived?.Invoke(Listing(id, seconds, large));
        public void Dispose() { ListingReceived = null; }
    }
    private static PartyFinderContributionListing Listing(uint id, ushort seconds, bool large) => new(new(
        id, 99, new byte[large ? 128 : 3], new byte[large ? 1024 : 4], 57, 57, 57, 1, 100, 1, true, seconds,
        700, 1, 7, 1700000000, 1, 0, 0, 0, 1,
        large ? Enumerable.Repeat(uint.MaxValue, 48).ToArray() : [1u], large ? Enumerable.Repeat((byte)255, 48).ToArray() : [(byte)19]));
    private sealed class Harness : IDisposable {
        internal DateTime Now = new(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);
        internal bool Enabled;
        internal string? Key = "session-a";
        internal string AuthorizationKey = "pair-a";
        internal string BlockedGeneration = "";
        internal CancellationTokenSource Lifetime = new();
        internal readonly Source Source = new();
        internal readonly List<byte[]> Requests = [];
        internal readonly List<DateTime> RequestTimes = [];
        internal readonly List<string> Reports = [];
        internal Func<byte[], CancellationToken, Task<HttpResponseMessage>>? Handler;
        internal GillionsPartyFinderContributor Contributor;
        internal Harness() { Contributor = Create(); }
        internal void Reload() { Contributor.Dispose(); Contributor = Create(); }
        private GillionsPartyFinderContributor Create() => new(Source, () => Key is null ? null : Capture(), () => Enabled, Reports.Add, () => Now, () => 1);
        private GillionsPartyFinderSession Capture() {
            var capturedAuthorization = AuthorizationKey;
            return new(Key!, capturedAuthorization, BlockedGeneration == capturedAuthorization, Lifetime.Token, () => {
                if (AuthorizationKey == capturedAuthorization) BlockedGeneration = capturedAuthorization;
                return Task.CompletedTask;
            }, async (body, token) => {
                token.ThrowIfCancellationRequested(); Requests.Add(body); RequestTimes.Add(Now);
                return Handler is null ? Ack(body) : await Handler(body, token);
            });
        }
        internal async Task Flush(int seconds = 10) { Now = Now.AddSeconds(seconds); Contributor.Tick(Now); await Contributor.WhenIdleAsync(); }
        public void Dispose() { Contributor.Dispose(); Lifetime.Dispose(); }
    }
    private static string Stamp(byte[] body) => JsonDocument.Parse(body).RootElement.GetProperty("observedAtUtc").GetString()!;
    private static uint[] Ids(byte[] body) => JsonDocument.Parse(body).RootElement.GetProperty("listings").EnumerateArray()
        .Select(row => row.GetProperty("id").GetUInt32()).ToArray();
    private static HttpResponseMessage Ack(byte[] body, bool wrong = false, int? count = null) {
        using var doc = JsonDocument.Parse(body);
        var accepted = doc.RootElement.GetProperty("listings").EnumerateArray().Select(row => new {
            listingKey = wrong ? "wrong" : $"{row.GetProperty("created_world")}:{row.GetProperty("last_server_restart")}:{row.GetProperty("id")}", status = "inserted"
        }).ToArray();
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new {
            ok = true, schemaVersion = 1, receivedAtUtc = "2026-09-30T12:00:00.000Z", accepted, currentCount = count ?? accepted.Length
        })) };
    }
    private static HttpResponseMessage Error(HttpStatusCode status, string code, int retry = 0) {
        var response = new HttpResponseMessage(status) { Content = new StringContent(JsonSerializer.Serialize(new { ok = false, code, retryAfterSeconds = retry })) };
        if (retry > 0) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(retry));
        return response;
    }
    internal static async Task Run() {
        Check(GillionsPartyFinderContributor.SessionEndpoint("https://test.gillions.app") == GillionsPartyFinderContributor.Endpoint, "Bound TEST origin not used.");
        foreach (var origin in new[] { "https://gillions.app", "http://test.gillions.app", "https://10.10.2.1", "https://test.gillions.app/", "https://example.com" }) {
            bool rejected = false;
            try { GillionsPartyFinderContributor.SessionEndpoint(origin); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "Unapproved Testing session origin accepted.");
        }
        Check(XivpfEndpointPolicy.RequireBuildSafe(GillionsPartyFinderContributor.Endpoint, true) == GillionsPartyFinderContributor.Endpoint, "Testing HTTPS intake rejected.");
        foreach (var url in new[] { "http://127.0.0.1:8000/contribute/multiple", "https://xivpf.com/contribute/multiple", "https://example.com/api/game-sync/party-finder/contribute", "https://gillions.app/api/game-sync/party-finder/contribute?x=1" }) {
            bool refused = false;
            try { XivpfEndpointPolicy.RequireBuildSafe(new(url), true); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "Testing intake accepted another destination.");
        }
        using (var h = new Harness()) {
            h.Source.Emit(); await h.Flush(); Check(h.Requests.Count == 0, "Off-by-default captured or sent.");
            h.Enabled = true; h.Key = null; h.Source.Emit(); await h.Flush(); Check(h.Contributor.PendingCount == 0, "Unpaired data queued.");
            h.Key = "session-a"; h.Source.Emit(); h.Source.Emit(); h.Source.Emit(2); await h.Flush();
            using var doc = JsonDocument.Parse(h.Requests.Single());
            Check(doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet().SetEquals(["schemaVersion", "observedAtUtc", "listings"]), "Wrapper has extra fields.");
            Check(doc.RootElement.GetProperty("listings").GetArrayLength() == 2 && h.Reports.Count == 1, "Deduplication or acknowledgement failed.");
            Check(!h.Reports[0].Contains("1700000000"), "Diagnostics exposed identities.");
        }
        using (var h = new Harness { Enabled = true }) {
            for (uint i = 1; i <= 1000; i++) h.Source.Emit(i, 3600, large: true);
            h.Source.Emit(1001, 3600, large: true);
            Check(h.Contributor.PendingCount == 1000, "Pending bound changed.");
            for (int i = 0; i < 7; i++) await h.Flush();
            Check(h.Requests.All(body => body.Length <= 262144 && JsonDocument.Parse(body).RootElement.GetProperty("listings").GetArrayLength() <= 100), "Body or batch ceiling exceeded.");
            Check(h.RequestTimes.All(end => h.RequestTimes.Count(time => time <= end && time > end.AddMinutes(-1)) <= 6), "Rolling request ceiling exceeded.");
        }
        using (var h = new Harness { Enabled = true }) {
            h.Handler = (body, _) => Task.FromResult(Error(HttpStatusCode.TooManyRequests, "RATE_LIMITED", 45));
            h.Source.Emit(); await h.Flush(); var original = h.Requests.Single();
            h.Source.Emit(2); await h.Flush(44); Check(h.Requests.Count == 1, "Fresh observations bypassed Retry-After.");
            // The retried burst keeps its original stamp; the newer burst within the
            // pack window travels with it under that older stamp.
            await h.Flush(2); Check(h.Requests.Count == 2 && Stamp(original) == Stamp(h.Requests[1])
                && Ids(h.Requests[1]).SequenceEqual([1u, 2u]), "Retry regenerated timestamp or dropped the retried listing.");
        }
        using (var h = new Harness { Enabled = true }) {
            // Region-wide Party Finder: several native bursts fill one upload.
            h.Source.Emit(1); h.Now = h.Now.AddSeconds(3); h.Source.Emit(2); h.Now = h.Now.AddSeconds(3); h.Source.Emit(3);
            await h.Flush();
            Check(h.Requests.Count == 1 && Ids(h.Requests[0]).SequenceEqual([1u, 2u, 3u]) && Stamp(h.Requests[0]) == "2026-09-30T12:00:00.000Z",
                "Bursts within the pack window were not sent together under the oldest stamp.");
        }
        using (var h = new Harness { Enabled = true }) {
            h.Source.Emit(1); h.Now = h.Now.AddSeconds(31); h.Source.Emit(2);
            await h.Flush(); await h.Flush();
            Check(h.Requests.Count == 2 && Ids(h.Requests[0]).SequenceEqual([1u]) && Ids(h.Requests[1]).SequenceEqual([2u])
                && Stamp(h.Requests[1]) == "2026-09-30T12:00:31.000Z", "A burst outside the pack window was stamped with an older time.");
        }
        using (var h = new Harness { Enabled = true }) {
            // A raised Site cap (above 6000) is a valid acknowledgement.
            h.Handler = (body, _) => Task.FromResult(Ack(body, count: 24000));
            h.Source.Emit(); await h.Flush();
            Check(h.Contributor.PendingCount == 0 && h.Reports.Any(s => s.Contains("accepted 1")), "A current count above 6000 was treated as invalid.");
        }
        foreach (var failure in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound }) {
            using var h = new Harness { Enabled = true };
            h.Handler = (_, _) => Task.FromResult(Error(failure, "PARTY_FINDER_PERMISSION_REQUIRED"));
            h.Source.Emit(); await h.Flush(); h.Source.Emit(2); await h.Flush(60);
            Check(h.Requests.Count == 1 && h.Contributor.PendingCount == 0, "A refused pairing or an address Gillions does not know did not stop.");
            Check(h.Contributor.EndpointStopped == (failure == HttpStatusCode.NotFound) && h.Contributor.Stopped != h.Contributor.EndpointStopped,
                "The window cannot tell a refused pairing from an unknown address.");
            h.Key = "epoch-and-character-b"; h.Source.Emit(3); await h.Flush(); Check(h.Requests.Count == 1, "Runtime epoch or character reset a stop.");
            h.Key = null; await h.Flush(); h.Key = "login-c"; h.Source.Emit(4); await h.Flush(); Check(h.Requests.Count == 1, "Logout/login reset a stop.");
            h.Enabled = false; h.Contributor.SetEnabled(false); h.Key = null; await h.Flush();
            h.Enabled = true; h.Key = "login-d"; h.Source.Emit(5); await h.Flush(); Check(h.Requests.Count == 1, "Local off/on reset a stop.");
            h.AuthorizationKey = "new-explicit-pair"; h.Key = "new-runtime"; h.Source.Emit(6); await h.Flush();
            bool authorizationFailure = failure is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
            Check(h.Requests.Count == (authorizationFailure ? 2 : 1), "Fresh pairing reset an endpoint stop or failed to reset an authorization stop.");
            if (authorizationFailure) {
                h.Reload(); h.Source.Emit(7); await h.Flush(); Check(h.Requests.Count == 2, "Reload forgot persistent authorization stop.");
                h.AuthorizationKey = "fresh-after-reload"; h.Key = "fresh-runtime"; h.Handler = null;
                h.Source.Emit(8); await h.Flush(); Check(h.Requests.Count == 3, "Fresh enrollment failed after reload.");
            }
        }
        foreach (bool newPair in new[] { false, true }) {
            using var h = new Harness { Enabled = true };
            var started = new TaskCompletionSource();
            var response = new TaskCompletionSource<HttpResponseMessage>();
            h.Handler = (_, _) => { started.SetResult(); return response.Task; };
            h.Source.Emit(); h.Now = h.Now.AddSeconds(10); h.Contributor.Tick(h.Now); await started.Task;
            h.Key = null; h.Contributor.Tick(h.Now); h.Enabled = false; h.Contributor.SetEnabled(false);
            if (newPair) h.AuthorizationKey = "pair-b";
            response.SetResult(Error(HttpStatusCode.Forbidden, "PARTY_FINDER_PERMISSION_REQUIRED"));
            await h.Contributor.WhenIdleAsync();
            Check(h.BlockedGeneration == (newPair ? "" : "pair-a"), "Concurrent invalidation lost denial or applied it to a fresh enrollment.");
            h.Reload(); h.Enabled = true; h.Key = "new-epoch-character"; h.Handler = null;
            h.Source.Emit(2); await h.Flush();
            Check(h.Requests.Count == (newPair ? 2 : 1), "Reload did not preserve concurrent-denial isolation.");
        }
        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden }) {
            // A real refusal counts even when the player logs out while its content is still on the way.
            using var h = new Harness { Enabled = true };
            var slow = new SlowContent("{\"ok\":false,\"code\":\"DEVICE_INVALID\"}");
            h.Handler = (_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = slow });
            h.Source.Emit(); h.Now = h.Now.AddSeconds(10); h.Contributor.Tick(h.Now); await slow.Asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
            h.Lifetime.Cancel(); h.Key = null; h.Contributor.Tick(h.Now); slow.Go.SetResult(); await h.Contributor.WhenIdleAsync();
            Check(h.BlockedGeneration == "pair-a", $"A logout lost a real HTTP {(int)status}.");
        }
        using (var h = new Harness { Enabled = true }) {
            h.Handler = (_, _) => throw new HttpRequestException();
            h.Source.Emit(seconds: 15); await h.Flush(); await h.Flush(20);
            Check(h.Requests.Count == 1 && h.Contributor.PendingCount == 0, "Expired observations retried.");
            h.Source.Emit(2, 3600); await h.Flush(); await h.Flush(301);
            Check(h.Contributor.PendingCount == 0, "Five-minute stale observations retained.");
        }
        using (var h = new Harness { Enabled = true }) {
            h.Handler = (body, _) => Task.FromResult(Ack(body, wrong: true));
            h.Source.Emit(); await h.Flush();
            Check(h.Contributor.PendingCount == 1 && !h.Reports.Any(s => s.Contains("accepted 1")), "Wrong acknowledgement claimed success.");
            h.Enabled = false; h.Contributor.SetEnabled(false); Check(h.Contributor.PendingCount == 0, "Opt-out retained data.");
        }
        using (var h = new Harness { Enabled = true }) {
            h.Source.Emit(); h.Key = "session-b"; await h.Flush(); Check(h.Requests.Count == 0 && h.Contributor.PendingCount == 0, "Queued data crossed paired sessions.");
            var started = new TaskCompletionSource();
            h.Handler = async (_, token) => { started.SetResult(); await Task.Delay(Timeout.Infinite, token); return Ack([]); };
            h.Source.Emit(2); h.Now = h.Now.AddSeconds(10); h.Contributor.Tick(h.Now); await started.Task;
            h.Lifetime.Cancel(); h.Key = null; h.Contributor.Tick(h.Now); await h.Contributor.WhenIdleAsync();
            Check(h.Reports.Count == 0 && h.Contributor.PendingCount == 0, "Cancelled session reported or retried success.");
        }
        // A failing server, and an answer that did not come from Gillions: the same listings go out again.
        foreach (var (status, content) in new (int, string?)[] { (408, null), (500, null), (502, null), (503, null), (504, null), (520, "<html>"),
            (302, ""), (307, "<html>login</html>"), (404, "<html>not found</html>"), (404, ""), (404, "[]"), (404, "{\"ok\":true}"), (404, new string('x', 40000)), (405, "<html>"),
            (401, ""), (401, "<html>login</html>"), (403, "<html>blocked</html>"), (403, "{\"error\":\"Forbidden\"}"), (403, "{\"ok\":false,\"error\":\"" + new string('x', 40000) + "\"}") }) {
            using var h = new Harness { Enabled = true };
            h.Handler = (body, _) => Task.FromResult(h.Requests.Count > 1 ? Ack(body)
                : content is null ? Error((HttpStatusCode)status, "INTAKE_UNAVAILABLE") : new((HttpStatusCode)status) { Content = new StringContent(content) });
            h.Source.Emit(); await h.Flush(); var first = h.Requests.Single();
            Check(h.Contributor.PendingCount == 1 && !h.Contributor.Stopped && !h.Contributor.EndpointStopped, $"HTTP {status} dropped the listings or stopped sharing: {content?[..Math.Min(60, content.Length)]}");
            await h.Flush(10); Check(h.Requests.Count == 1, $"HTTP {status} was retried without a wait.");
            await h.Flush(2); Check(h.Requests.Count == 2 && h.Requests[1].SequenceEqual(first) && h.Contributor.PendingCount == 0, $"HTTP {status} was not retried unchanged.");
        }
        // A refusal of Gillions that ends by itself: sharing goes on, but later each time. One hour with a new listing every 5 seconds.
        foreach (var code in new[] { "HTTPS_ORIGIN_REQUIRED", "TESTING_PRODUCT_REQUIRED", "ACCOUNT_UNAVAILABLE" })
        foreach (var (asked, expected) in new (int, int[])[] { (0, [0, 1, 3, 7, 15, 31]), (600, [0, 10, 20, 30, 40, 56]), (3600, [0]) }) {
            using var h = new Harness { Enabled = true }; uint id = 0; bool over = false;
            h.Handler = (body, _) => Task.FromResult(over ? Ack(body) : Error(HttpStatusCode.Forbidden, code, asked));
            async Task Run(int steps) { for (var i = 0; i < steps; i++) { h.Source.Emit(++id, 3600); await h.Flush(5); } }
            await Run(720);
            var minutes = h.RequestTimes.Select(at => (int)Math.Round((at - h.RequestTimes[0]).TotalMinutes)).ToArray();
            Check(minutes.SequenceEqual(expected), $"{code}, Retry-After {asked}: one hour sent at minutes {string.Join(' ', minutes)}.");
            Check(h.BlockedGeneration == "" && !h.Contributor.Stopped, $"{code} ended sharing.");
            // A logout, Off and On, or another login of the same pairing doesn't shorten the wait; a new pairing or choice does.
            var before = h.Requests.Count; h.Key = null; h.Contributor.Tick(h.Now); h.Enabled = false; h.Contributor.Tick(h.Now); h.Enabled = true; h.Key = "session-b"; if (asked < 3600) await Run(6);
            Check(h.Requests.Count == before, $"{code}, Retry-After {asked}: a new login shortened the wait.");
            h.Key = "session-c"; h.AuthorizationKey = "pair-b"; await Run(8); Check(h.Requests.Count == before + 1, $"{code}: a new pairing had to wait.");
            // Once Gillions accepts again, the usual pace is back, and the next refusal starts at the first wait.
            over = true; h.Now = h.Now.AddSeconds(asked + 60); await Run(24); Check(h.Requests.Count >= before + 4, $"{code}, Retry-After {asked}: still held back after a success.");
            over = false; var count = h.Requests.Count; while (h.Requests.Count == count) await Run(1);
            var refused = h.RequestTimes[^1]; over = true; await Run(12 + asked / 5 + 8); var next = h.RequestTimes.Append(DateTime.MaxValue).First(at => at > refused);
            Check((next - refused).TotalSeconds is var gap && gap >= Math.Max(60, asked) && gap <= Math.Max(60, asked) + 30, $"{code}: the next refusal waited {gap} seconds.");
        }
        // How long an answer may hold sharing back: half an hour when it isn't from Gillions, a day when it is.
        foreach (var (status, content, asked, least, most) in new (int, string, int, int, int)[] {
            (503, "<html>busy</html>", 86400, 1800, 1900), (302, "", 86400, 1800, 1900), (403, "<html>login</html>", 86400, 1800, 1900), (503, "<html>busy</html>", 300, 300, 400),
            (503, "{\"ok\":false,\"code\":\"INTAKE_BUSY\"}", 7200, 7200, 7300), (429, "{\"ok\":false,\"code\":\"RATE_LIMITED\"}", 864000, 86400, 86500) }) {
            using var h = new Harness { Enabled = true };
            h.Handler = (body, _) => {
                if (h.Requests.Count > 1) return Task.FromResult(Ack(body));
                var answer = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(content) };
                answer.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(asked));
                return Task.FromResult(answer);
            };
            h.Source.Emit(); await h.Flush();
            for (uint i = 0; i < 9000 && h.Requests.Count < 2; i++) { h.Source.Emit(i % 5 + 2, 3600); await h.Flush(20); }
            Check(h.Requests.Count == 2 && (h.RequestTimes[1] - h.RequestTimes[0]).TotalSeconds is var gap && gap >= least && gap <= most, $"HTTP {status}, {asked} seconds asked: waited {(h.RequestTimes[^1] - h.RequestTimes[0]).TotalSeconds}.");
        }
        // A retryAfterSeconds that is no number says nothing, and must not cost a passing refusal its own wait.
        foreach (var odd in new[] { "null", "\"60\"", "{}", "1.5", "99999999999" }) {
            using var h = new Harness { Enabled = true };
            h.Handler = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{\"ok\":false,\"code\":\"ACCOUNT_UNAVAILABLE\",\"retryAfterSeconds\":" + odd + "}") });
            for (uint i = 1; i <= 120; i++) { h.Source.Emit(i, 3600); await h.Flush(5); }
            Check(h.Requests.Count == 4 && h.BlockedGeneration == "", $"retryAfterSeconds {odd}: {h.Requests.Count} requests in ten minutes, not at 0, 1, 3 and 7.");
        }
        using (var h = new Harness { Enabled = true }) {
            h.Handler = (_, _) => Task.FromResult(Error(HttpStatusCode.Forbidden, "TESTING_PRODUCT_REQUIRED", 600));
            h.Source.Emit(); await h.Flush(); h.Key = "session-b";
            for (uint i = 0; i < 115; i++) { h.Source.Emit(i + 2, 3600); await h.Flush(5); }
            Check(h.Requests.Count == 1, "A new login shortened the wait Gillions asked for.");
        }
        using (var h = new Harness { Enabled = true }) {
            // A refresh every 5 s: the upload leaves 30 s after the first listing, then every 10 s or later.
            for (uint i = 0; i < 24; i++) { h.Source.Emit(i % 3 + 1); await h.Flush(5); }
            Check(h.Requests.Count >= 4 && (h.RequestTimes[0] - new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc)).TotalSeconds == 30, "Frequent refreshes hold sending back.");
            Check(h.RequestTimes.Zip(h.RequestTimes.Skip(1), (a, b) => (b - a).TotalSeconds).All(gap => gap >= 10), "Uploads left closer together than 10 s.");
        }
        using (var h = new Harness { Enabled = true }) {
            // The first listing after a quiet time waits for its own burst, not for the time of an older one.
            h.Source.Emit(); await h.Flush(); h.Now = h.Now.AddMinutes(4);
            h.Source.Emit(2); h.Now = h.Now.AddSeconds(4); h.Source.Emit(3); await h.Flush(9); Check(h.Requests.Count == 1, "A new burst was not collected.");
            await h.Flush(1); Check(h.Requests.Count == 2 && Ids(h.Requests[1]).SequenceEqual([2u, 3u]), "A new burst did not go out together after 10 s.");
        }
        using (var h = new Harness { Enabled = true }) {
            h.Handler = (_, _) => Task.FromResult(Error(HttpStatusCode.TooManyRequests, "RATE_LIMITED", 120));
            h.Source.Emit(seconds: 3600); await h.Flush();
            for (uint i = 0; i < 24; i++) { h.Source.Emit(i % 3 + 1, 3600); await h.Flush(5); }
            Check(h.Requests.Count == 1, "The cap shortened the wait Gillions asked for.");
        }
        foreach (var code in new[] { HttpStatusCode.BadRequest, HttpStatusCode.MethodNotAllowed, HttpStatusCode.UnsupportedMediaType }) {
            using var h = new Harness { Enabled = true };
            h.Handler = (_, _) => Task.FromResult(Error(code, "INVALID_PARTY_FINDER_REQUEST"));
            h.Source.Emit(); await h.Flush(); await h.Flush(60); Check(h.Requests.Count == 1, "Malformed data retried unchanged.");
        }
        Console.WriteLine("Authenticated Gillions Party Finder contract, batching, session, retry and acknowledgement fixtures passed.");
    }
}
// Content that arrives only when the test lets it, and then only for a reader that has not given up.
sealed class SlowContent(string text) : HttpContent {
    internal readonly TaskCompletionSource Asked = new(TaskCreationOptions.RunContinuationsAsynchronously), Go = new(TaskCreationOptions.RunContinuationsAsynchronously);
    protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken token) {
        Asked.TrySetResult(); await Go.Task.WaitAsync(token); return new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
    }
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new NotSupportedException();
    protected override bool TryComputeLength(out long length) { length = 0; return false; }
}
