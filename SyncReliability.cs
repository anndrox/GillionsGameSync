using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

// Hunt sync hotfix (12-05). Pure policy: no I/O, no game reads, no clock of its own.
// Callers pass Environment.TickCount64 (milliseconds) so tests can drive time.

internal enum SyncFailureKind { Transport, ServerWait, Refusal, Local }

// Categories that report into contact, pacing and the behind marker. The order is
// the flush priority after contact returns: hunts first, FATE and polls last.
internal enum SyncCategory { Hunt, Submarine, Travel, Retainer, Gil, Inventory, Sections, Fate, Presence, HuntMap, ItemLink }

internal static class TransportRetryPolicy {
    // Owner rule: transport failures retry at 5, 15, 30 and 60 s, then the category's
    // existing schedule, never sooner than the last short step.
    internal static readonly int[] ShortSeconds = [5, 15, 30, 60];
    internal const int AfterShortFloorSeconds = 60;

    internal static double Seconds(int transportFailureIndex, double existingSeconds) =>
        transportFailureIndex >= 0 && transportFailureIndex < ShortSeconds.Length ? ShortSeconds[transportFailureIndex]
            : Math.Max(AfterShortFloorSeconds, double.IsFinite(existingSeconds) ? existingSeconds : AfterShortFloorSeconds);

    // Small spread so many players don't retry on the same second; never shortens a step.
    internal static TimeSpan Jittered(double seconds) => TimeSpan.FromSeconds(seconds * (1 + Random.Shared.NextDouble() / 10));

    // Retry-After and 429 are the server asking for a wait; other 4xx are refusals
    // (hunt "not current" included: it has its own quick re-sample). Timeouts,
    // resets, DNS, 5xx without Retry-After and unreadable answers are transport.
    internal static SyncFailureKind Classify(Exception? error) => error switch {
        null => SyncFailureKind.Transport,
        GillionsHttpException { Status: 429 } => SyncFailureKind.ServerWait,
        GillionsHttpException { RetryAfter: not null } => SyncFailureKind.ServerWait,
        GillionsHttpException { Status: >= 500 or 408 } => SyncFailureKind.Transport,
        GillionsHttpException => SyncFailureKind.Refusal,
        HttpRequestException or IOException or SocketException or TimeoutException or OperationCanceledException
            or JsonException or InvalidOperationException => SyncFailureKind.Transport,
        _ => SyncFailureKind.Local,
    };

    // Did the request fail to get any answer (timeout, reset, DNS, 5xx/408 without
    // Retry-After)? A malformed answer or a refusal is an answer, not a blip.
    internal static bool IsNetwork(Exception? error) => error switch {
        GillionsHttpException { RetryAfter: null, Status: >= 500 or 408 } => true,
        GillionsHttpException => false,
        HttpRequestException or IOException or SocketException or TimeoutException or OperationCanceledException => true,
        _ => false,
    };

    internal static JournalReason Reason(Exception? error) => error switch {
        null => JournalReason.InvalidResponse,
        GillionsHttpException { HuntCoverageNotCurrent: true } => JournalReason.NotCurrent,
        GillionsHttpException { Status: 429 } => JournalReason.RateLimited,
        GillionsHttpException { RetryAfter: not null } => JournalReason.ServerWait,
        GillionsHttpException { Status: >= 500 } => JournalReason.ServerError,
        GillionsHttpException { Status: 408 } => JournalReason.Timeout,
        GillionsHttpException => JournalReason.Refused,
        OperationCanceledException or TimeoutException => JournalReason.Timeout,
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => JournalReason.Dns,
        HttpRequestException or IOException or SocketException => JournalReason.Connection,
        JsonException or InvalidOperationException => JournalReason.InvalidResponse,
        _ => JournalReason.Local,
    };
}

// Contact with Gillions, shared by every category. Lost on a transport failure,
// back on any successful answer. While lost only presence probes; on return the
// categories are released in priority order, 250 ms apart.
internal sealed class ContactMonitor {
    internal const long StepMilliseconds = 250;
    internal bool Lost { get; private set; }
    internal long LostAt { get; private set; }
    internal long BackAt { get; private set; } = long.MinValue / 2;
    internal int Epoch { get; private set; }
    internal JournalReason LostReason { get; private set; }

    internal bool Fail(long now, JournalReason reason) {
        if (Lost) return false;
        Lost = true; LostAt = now; LostReason = reason;
        return true;
    }

    // Returns how long contact was lost, or null when it wasn't.
    internal TimeSpan? Succeed(long now) {
        if (!Lost) return null;
        Lost = false; BackAt = now; Epoch++;
        return TimeSpan.FromMilliseconds(Math.Max(0, now - LostAt));
    }

    internal bool Ready(SyncCategory category, long now) =>
        !Lost && now >= BackAt + (long)category * StepMilliseconds;

    internal void Reset() { Lost = false; BackAt = long.MinValue / 2; LostReason = JournalReason.None; }
}

// Client-side cap on private uploads (Site allows 30 per user per minute, shared).
// Hunts keep two slots that other categories cannot use.
internal sealed class PersonalPacer {
    internal const int PerMinute = 20;
    internal const int HuntReserve = 2;
    internal const long GapMilliseconds = 250;
    private readonly Queue<long> sent = new();
    private long last = long.MinValue / 2;

    internal bool CanSend(long now, bool hunt) {
        while (sent.Count > 0 && now - sent.Peek() >= 60_000) sent.Dequeue();
        return sent.Count < (hunt ? PerMinute : PerMinute - HuntReserve) && now - last >= GapMilliseconds;
    }

    internal void Record(long now) { sent.Enqueue(now); last = now; }
    internal int InLastMinute(long now) { CanSend(now, true); return sent.Count; }
}

// Site's clock offset, from presence Date headers. Each sample (local receive time
// minus Date) is an upper bound on how far the PC is ahead; the smallest of the last
// eight is the tightest. Clamped to 0-5 s. Hunt samples are held until they are
// older than the offset (plus 250 ms), so Site never sees one "from the future".
internal sealed class ClockSkew {
    private readonly double[] samples = new double[8];
    private int count, next;

    internal void Observe(DateTime localReceiveUtc, DateTimeOffset? serverDate) {
        if (serverDate is not { } date) return;
        var ahead = (localReceiveUtc - date.UtcDateTime).TotalSeconds;
        if (!double.IsFinite(ahead) || ahead is < -60 or > 60) return;
        samples[next] = ahead; next = (next + 1) % samples.Length; count = Math.Min(count + 1, samples.Length);
    }

    internal TimeSpan Offset => count == 0 ? TimeSpan.Zero
        : TimeSpan.FromSeconds(Math.Clamp(samples.Take(count).Min(), 0, 5));

    internal TimeSpan Hold(DateTime observedUtc, DateTime nowUtc) {
        var offset = Offset;
        if (offset <= TimeSpan.Zero) return TimeSpan.Zero;
        var ready = observedUtc + offset + TimeSpan.FromMilliseconds(250);
        return ready > nowUtc ? ready - nowUtc : TimeSpan.Zero;
    }

    internal void Clear() { count = 0; next = 0; }
}

// Oldest pending change per category. After 60 s the main window shows one compact
// line and the journal gets one "behind" line per episode.
internal sealed class BehindTracker {
    internal const long AfterMilliseconds = 60_000;
    private readonly Dictionary<SyncCategory, long> since = [];
    private readonly HashSet<SyncCategory> reported = [];
    private readonly Dictionary<SyncCategory, JournalReason> reasons = [];

    internal void Pending(SyncCategory category, long now, JournalReason reason = JournalReason.None) {
        since.TryAdd(category, now);
        if (reason != JournalReason.None) reasons[category] = reason;
    }

    // Returns the episode length when the category had been reported behind.
    internal long? Caught(SyncCategory category, long now) {
        if (!since.Remove(category, out var start)) return null;
        reasons.Remove(category);
        return reported.Remove(category) ? now - start : null;
    }

    internal IEnumerable<(SyncCategory Category, long Milliseconds)> NewlyBehind(long now) {
        foreach (var (category, start) in since)
            if (now - start >= AfterMilliseconds && reported.Add(category)) yield return (category, now - start);
    }

    internal bool Any(long now) => since.Values.Any(start => now - start >= AfterMilliseconds);

    internal string? Line(long now, Func<SyncCategory, TimeSpan?> nextTry) {
        var behind = since.Where(p => now - p.Value >= AfterMilliseconds).OrderBy(p => p.Key).ToArray();
        if (behind.Length == 0) return null;
        var parts = behind.Select(p => {
            var text = Label(p.Key) + " " + Duration(now - p.Value);
            if (nextTry(p.Key) is { } wait && wait > TimeSpan.Zero) text += ", retry in " + Duration((long)wait.TotalMilliseconds);
            if (reasons.TryGetValue(p.Key, out var reason)) text += " (" + Journal.ReasonText(reason) + ")";
            return text;
        });
        return "Behind: " + string.Join("; ", parts);
    }

    internal void Clear() { since.Clear(); reported.Clear(); reasons.Clear(); }

    internal static string Label(SyncCategory category) => category switch {
        SyncCategory.Hunt => "Hunts", SyncCategory.Submarine => "Submarines", SyncCategory.Travel => "Routing location",
        SyncCategory.Retainer => "Retainers", SyncCategory.Gil => "Gil", SyncCategory.Inventory => "Inventory",
        SyncCategory.Sections => "Sync", SyncCategory.Fate => "FATEs", SyncCategory.Presence => "Connection",
        SyncCategory.HuntMap => "Hunt maps", SyncCategory.ItemLink => "Item links", _ => "Sync",
    };

    internal static string Duration(long milliseconds) {
        var seconds = Math.Max(0, (int)Math.Ceiling(milliseconds / 1000d));
        return seconds >= 60 ? $"{seconds / 60}m {seconds % 60}s" : $"{seconds}s";
    }
}

// Per-category short-schedule state for paths that don't use ResourceRetry.
internal sealed class TransportBackoff {
    internal int Failures { get; private set; }
    internal TimeSpan Next(double existingSeconds) => TransportRetryPolicy.Jittered(TransportRetryPolicy.Seconds(Failures++, existingSeconds));
    internal void Clear() => Failures = 0;
}

// P8: Gillions HTTP. Idle pooled connections close after 15 s (below common proxy
// idle limits), live at most 5 minutes, and connect within 5 s. Redirects and cookies
// stay off. One immediate retry:
//  - a connection error (nothing was sent): any request;
//  - a reset or a response that ended early: only GET polls and nonce-carrying
//    private uploads, which Site answers with the original receipt when replayed.
internal static class GillionsHttp {
    internal static readonly HttpRequestOptionsKey<bool> Resendable = new("Gillions.Resendable");

    internal static SocketsHttpHandler CreateSocketsHandler() => new() {
        AllowAutoRedirect = false, UseCookies = false,
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(5),
    };

    internal static HttpClient CreateClient() =>
        new(new RetryOnceHandler(CreateSocketsHandler())) { Timeout = TimeSpan.FromSeconds(30) };

    internal static bool MayResend(HttpRequestMessage request) =>
        request.Method == HttpMethod.Get || request.Options.TryGetValue(Resendable, out var resendable) && resendable;

    internal static bool RetryOnce(HttpRequestMessage request, Exception error, CancellationToken token) =>
        !token.IsCancellationRequested && error switch {
            HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => true,
            HttpRequestException { HttpRequestError: HttpRequestError.ResponseEnded } => MayResend(request),
            HttpRequestException { InnerException: IOException } => MayResend(request),
            IOException => MayResend(request),
            _ => false,
        };
}

internal sealed class RetryOnceHandler(HttpMessageHandler inner) : DelegatingHandler(inner) {
    internal int Retries { get; private set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        byte[]? body = null;
        if (request.Content is not null) {
            await request.Content.LoadIntoBufferAsync(token).ConfigureAwait(false);
            body = await request.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }
        try {
            return await base.SendAsync(request, token).ConfigureAwait(false);
        } catch (Exception error) when (GillionsHttp.RetryOnce(request, error, token)) {
            Retries++;
            using var again = Clone(request, body);
            var response = await base.SendAsync(again, token).ConfigureAwait(false);
            response.RequestMessage = request;
            return response;
        }
    }

    private static HttpRequestMessage Clone(HttpRequestMessage request, byte[]? body) {
        var copy = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version, VersionPolicy = request.VersionPolicy };
        foreach (var header in request.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
        foreach (var option in request.Options) ((IDictionary<string, object?>)copy.Options)[option.Key] = option.Value;
        if (body is not null) {
            copy.Content = new ByteArrayContent(body);
            foreach (var header in request.Content!.Headers) copy.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        return copy;
    }
}
