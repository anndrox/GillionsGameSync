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
// HuntRoute (0.0.123, appended): the hunt route plan report. It is sent as soon as contact returns, not by this order.
internal enum SyncCategory { Hunt, Submarine, Travel, Retainer, Gil, Inventory, Sections, Fate, Presence, HuntMap, ItemLink, HuntRoute }

internal static class TransportRetryPolicy {
    // Owner rule: transport failures retry at 5, 15, 30 and 60 s, then the category's
    // existing schedule, never sooner than the last short step.
    internal static readonly int[] ShortSeconds = [5, 15, 30, 60];
    internal const int AfterShortFloorSeconds = 60;

    internal static double Seconds(int transportFailureIndex, double existingSeconds) =>
        transportFailureIndex >= 0 && transportFailureIndex < ShortSeconds.Length ? ShortSeconds[transportFailureIndex]
            : Math.Max(AfterShortFloorSeconds, double.IsFinite(existingSeconds) ? existingSeconds : AfterShortFloorSeconds);

    // Spread (PP 12-05, Reviewer defect 2): +0-20% so players cut off by one Site outage
    // don't retry in lockstep; never shortens a step.
    internal const double JitterFraction = 0.2;
    internal static TimeSpan Jittered(double seconds) => TimeSpan.FromSeconds(seconds * (1 + Random.Shared.NextDouble() * JitterFraction));

    // Hunt "not current" after the three 1 s re-samples (tries counts from 0): the short steps,
    // capped at the last one (60 s), never the long schedule. A slow uplink can make every sample
    // arrive late for minutes (PP 12-05: the owner's PC link, 10:46-10:57Z); hunts must resume
    // within about a minute of it recovering.
    // The one Gillions refusal the plugin re-samples on a timer (hunt "not current", P6): the journal
    // writes "retry", never "dropped" (point 8's clean journal), and the health dot stays amber at most.
    // Every other refusal that reaches SyncFailed is parked or blocked (PersonalSync.TerminalStatus,
    // ResourceRetry's per-revision park), so it stays "dropped" and red (Reviewer 12-05, round 3).
    internal static bool Resampled(Exception? error) => error is GillionsHttpException { HuntCoverageNotCurrent: true };

    // The journal event for a failure: "dropped" only for a refusal the category parks.
    internal static JournalEvent FailureEvent(Exception? error) =>
        Classify(error) == SyncFailureKind.Refusal && !Resampled(error) ? JournalEvent.Dropped : JournalEvent.Retry;

    internal static TimeSpan NotCurrentWait(int tries) =>
        Jittered(ShortSeconds[Math.Clamp(tries - 3, 0, ShortSeconds.Length - 1)]);

    // A short server wait (PP 12-05, Site SITE_BUSY: a deadlock retried out gives 503 with
    // Retry-After 2-5 s): a Gillions 5xx or 429 naming a Retry-After of at most 60 s waits
    // max(Retry-After, the 5, 15, 30, 60 s step +0-20%): the step is capped at the last one and
    // jittered, the server's own wait is kept exact; never the long schedule. The caller's counter resets on success. A longer Retry-After keeps the
    // existing schedule; a non-Gillions page is transport.
    internal const int ShortServerWaitLimitSeconds = 60;
    internal static bool ShortServerWait(Exception? error) =>
        error is GillionsHttpException { SiteAnswer: true, Status: >= 500 or 429, RetryAfter: { } after }
            && after <= TimeSpan.FromSeconds(ShortServerWaitLimitSeconds);
    internal static TimeSpan ShortServerWaitDelay(int tries, TimeSpan retryAfter) {
        var step = Jittered(ShortSeconds[Math.Clamp(tries, 0, ShortSeconds.Length - 1)]);
        return retryAfter > step ? retryAfter : step;
    }

    // Release A defect 1 (Reviewer, PP 12-05): a Gillions JSON answer is never transport,
    // whatever its status: Retry-After, 429 and a busy 5xx (PERSONAL_CAPACITY) are server
    // waits; other answers are refusals (hunt "not current" included: it re-samples).
    // No answer, or anything that isn't Gillions JSON (proxy or captive-portal page, a
    // redirect, nginx's upstream page, a broken body), is transport, whatever its status.
    internal static SyncFailureKind Classify(Exception? error) => error switch {
        null => SyncFailureKind.Transport,
        GillionsHttpException { SiteAnswer: false } => SyncFailureKind.Transport,
        GillionsHttpException { Status: 429 } => SyncFailureKind.ServerWait,
        GillionsHttpException { RetryAfter: not null } => SyncFailureKind.ServerWait,
        GillionsHttpException { Status: >= 500 or 408 } => SyncFailureKind.ServerWait,
        GillionsHttpException => SyncFailureKind.Refusal,
        HttpRequestException or IOException or SocketException or TimeoutException or OperationCanceledException
            or JsonException or InvalidOperationException => SyncFailureKind.Transport,
        _ => SyncFailureKind.Local,
    };

    // No answer from Gillions (P3 presence blip): the lease and acceptance are kept.
    internal static bool IsNetwork(Exception? error) => error is not null && Classify(error) == SyncFailureKind.Transport;

    // Gillions answered, but only that it can't right now: no decision about this PC or its permissions.
    internal static bool ServerError(Exception? error) => error is GillionsHttpException { Status: >= 500 or 408 or 429 };

    // Any Gillions JSON answer, success or failure, proves contact (PP 12-05).
    internal static bool SiteAnswer(Exception? error) => error is GillionsHttpException { SiteAnswer: true };

    internal static JournalReason Reason(Exception? error) => error switch {
        null => JournalReason.InvalidResponse,
        GillionsHttpException { HuntCoverageNotCurrent: true } => JournalReason.NotCurrent,
        GillionsHttpException { SiteAnswer: false } => JournalReason.NotGillions,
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

    // A random 0-3 s start before the flush (PP 12-05) so clients cut off together don't
    // return together; the 250 ms release order runs from that start.
    internal const long FlushSpreadMilliseconds = 3000;

    // Returns how long contact was lost, or null when it wasn't.
    internal TimeSpan? Succeed(long now, long? spreadMilliseconds = null) {
        if (!Lost) return null;
        Lost = false; Epoch++;
        BackAt = now + Math.Clamp(spreadMilliseconds ?? Random.Shared.NextInt64(0, FlushSpreadMilliseconds + 1), 0, FlushSpreadMilliseconds);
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

    internal const double MaximumSeconds = 5;
    internal TimeSpan Offset => count == 0 ? TimeSpan.Zero
        : TimeSpan.FromSeconds(Math.Clamp(samples.Take(count).Min(), 0, MaximumSeconds));

    // Reviewer condition (P6): past the 5 s clamp Hunt samples keep being refused, so the
    // self-check and the health tooltip name it. Whole seconds, or null when within reach.
    internal int? TooFarAheadSeconds => count > 0 && samples.Take(count).Min() is var ahead && ahead > MaximumSeconds
        ? (int)Math.Round(ahead) : null;

    internal TimeSpan Hold(DateTime observedUtc, DateTime nowUtc) {
        var offset = Offset;
        if (offset <= TimeSpan.Zero) return TimeSpan.Zero;
        var ready = observedUtc + offset + TimeSpan.FromMilliseconds(250);
        return ready > nowUtc ? ready - nowUtc : TimeSpan.Zero;
    }

    // 0.0.129.6: how far ahead the PC is, unclamped (the smallest sample), or null before the first sample.
    internal double? AheadSeconds => count == 0 ? null : samples.Take(count).Min();

    internal void Clear() { count = 0; next = 0; }
}

// 0.0.129.6 (owner 12-16, PP 12-19): Hunt uploads waiting for the PC clock are said, never silent. On 12-16 a PC
// 3.58 s fast held every Hunt sample and nothing said so for hours. The notice shows while the PC is NoticeAheadSeconds
// or more ahead of Gillions, or while Hunt uploads have waited for the clock HeldMilliseconds or more. The journal gets
// one line when it starts, one when uploads have been held 15 s, and one when it ends.
internal enum HuntClockChange { None, Started, Stalled, Ended }

internal sealed class HuntClockNotice {
    internal const double NoticeAheadSeconds = 2;
    internal const long HeldMilliseconds = 15_000;
    private long? heldSince;
    private long? shownSince;
    private bool stallReported;
    internal DateTime? LastSentUtc { get; private set; }

    // A Hunt upload was due and waits for the clock.
    internal void Held(long clock) => heldSince ??= clock;
    // A Hunt upload left: it no longer waits for the clock.
    internal void Sent(DateTime nowUtc) { heldSince = null; LastSentUtc = nowUtc; }
    // R1 F1(b): the lane returned for any reason but the clock (the hold released its preparation, a pacer wait, contact
    // lost, no sample): that time is not clock time, so the 15 s count starts again at the next clock hold.
    internal void Released() => heldSince = null;
    internal bool Stalled(long clock) => heldSince is { } since && clock - since >= HeldMilliseconds;
    internal bool Showing => shownSince is not null;
    internal long ShownMilliseconds(long clock) => shownSince is { } since ? clock - since : 0;

    // Once a second. `ahead` is ClockSkew.AheadSeconds; `enabled` is the Hunt lane; `refused` is ClockSkew.TooFarAheadSeconds
    // set (R1 F1(a): past the 5 s clamp uploads still leave, and Site refuses each one). Started: the notice shows (the PC is
    // 2 s or more ahead); Stalled: uploads have waited 15 s or more, or are refused (once per episode, also when it starts
    // that way); Ended: the notice goes. The caller reads ShownMilliseconds before Update for Ended.
    internal HuntClockChange Update(double? ahead, bool enabled, long clock, bool refused = false) {
        if (!enabled) heldSince = null;
        bool stalled = Stalled(clock) || refused;
        bool show = enabled && (ahead >= NoticeAheadSeconds || stalled);
        if (!show) {
            if (!Showing) return HuntClockChange.None;
            shownSince = null; stallReported = false;
            return HuntClockChange.Ended;
        }
        bool started = !Showing;
        shownSince ??= clock;
        if (stalled && !stallReported) { stallReported = true; return HuntClockChange.Stalled; }
        return started ? HuntClockChange.Started : HuntClockChange.None;
    }

    internal void Clear() { heldSince = null; shownSince = null; stallReported = false; }

    internal static string Seconds(double ahead) => Math.Max(0, ahead).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    // PP 12-19 wording. Delayed: 2 s or more ahead, uploads still going. Held: none sent for 15 s or more, or (R1 F1(a))
    // refused past the 5 s clamp. The help page (Site, public) has the w32tm steps.
    internal const string HelpUrl = "https://gillions.app/help/pc-clock";
    internal const string FixText = "Settings > Time & language > Date & time: turn on Set time automatically, then press Sync now."
        + " If it is still fast, see the Gillions help page: gillions.app/help/pc-clock";

    // Short line for the Hunts page and Status; Full for their tooltips and the health dot. `lastSent` is local time,
    // null when no Hunt upload left this session.
    internal static (string Short, string Full) Text(double ahead, bool stalled, DateTime? lastSent, bool refused = false) {
        var seconds = Seconds(ahead);
        if (refused)
            return ($"PC clock {seconds} s fast: Hunt uploads held",
                $"Your PC clock is about {seconds} s ahead of Gillions, more than Game Sync can wait for, so Gillions refuses Hunt"
                + $" uploads until the clock is corrected. Correct the Windows clock: {FixText} Your Hunt bills then upload by"
                + " themselves; you don't need to take bills again.");
        if (!stalled)
            return ($"PC clock {seconds} s fast: Hunt uploads delayed",
                $"Your PC clock is about {seconds} s ahead of Gillions, so Hunt uploads wait a few seconds before sending."
                + $" Correct the Windows clock to remove the delay. {FixText}");
        var since = lastSent is { } at ? ", none sent since " + at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "";
        return ($"PC clock {seconds} s fast: Hunt uploads held",
            $"Your PC clock is about {seconds} s ahead of Gillions, so Hunt uploads are held{since}. Correct the Windows clock:"
            + $" {FixText} Your Hunt bills then upload by themselves; you don't need to take bills again.");
    }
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

    // The user switched the category off: nothing is behind, and nothing is journaled.
    internal void Forget(SyncCategory category) { since.Remove(category); reported.Remove(category); reasons.Remove(category); }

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
        SyncCategory.HuntMap => "Hunt maps", SyncCategory.ItemLink => "Item links", SyncCategory.HuntRoute => "Hunt route", _ => "Sync",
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

// Release A point 3 (plugin half): one dot in the main window header.
//  - Green: in contact, nothing behind.
//  - Amber: a category behind for over 60 s, or contact lost under 2 minutes.
//  - Red: out of contact for 2 minutes or more, or Gillions refused a category.
// The level is a few comparisons; the tooltip text is built only on hover.
internal enum SyncHealthLevel { Green, Amber, Red }

internal sealed class SyncHealth {
    internal const long RedAfterMilliseconds = 120_000;
    internal const string AllClear = "In contact with Gillions. Nothing is waiting to sync.";
    private readonly SortedDictionary<SyncCategory, string?> refused = [];

    // A Site refusal for a category (never "not current", which re-samples).
    internal void Refused(SyncCategory category, string? code) => refused[category] = Journal.SafeCode(code);
    internal bool Accepted(SyncCategory category) => refused.Remove(category);
    internal void Clear() => refused.Clear();
    internal bool AnyRefused => refused.Count > 0;

    // Release B point 6: a feature paused for this session. `shown` is its permission; a paused feature whose
    // permission is off drops out of the level and the tooltip. Kept until reload.
    private readonly List<(string Label, string Cause, Func<bool>? Shown)> paused = [];
    internal void Paused(string label, string cause, Func<bool>? shown) {
        if (!paused.Exists(entry => entry.Label == label)) paused.Add((label, cause, shown));
    }
    private bool AnyPausedShown() {
        foreach (var entry in paused) if (Shown(entry.Shown)) return true;
        return false;
    }
    private static bool Shown(Func<bool>? shown) {
        try { return shown?.Invoke() ?? true; } catch (Exception) { return true; }
    }

    internal SyncHealthLevel Level(ContactMonitor contact, BehindTracker behind, long now, int? clockAhead = null) =>
        refused.Count > 0 || AnyPausedShown() || contact.Lost && now - contact.LostAt >= RedAfterMilliseconds ? SyncHealthLevel.Red
        : contact.Lost || behind.Any(now) || clockAhead is not null ? SyncHealthLevel.Amber
        : SyncHealthLevel.Green;

    // Only the categories that aren't green, with their reason and next try.
    internal string Tooltip(ContactMonitor contact, BehindTracker behind, long now, Func<SyncCategory, TimeSpan?> nextTry, int? clockAhead = null) {
        var lines = new List<string>();
        if (clockAhead is { } ahead) lines.Add($"PC clock {ahead} s ahead of Gillions. Hunt uploads wait until it is corrected.");
        if (contact.Lost) {
            var line = "Out of contact with Gillions for " + BehindTracker.Duration(now - contact.LostAt);
            if (contact.LostReason != JournalReason.None) line += " (" + Journal.ReasonText(contact.LostReason) + ")";
            if (nextTry(SyncCategory.Presence) is { } wait && wait > TimeSpan.Zero) line += ", retry in " + BehindTracker.Duration((long)wait.TotalMilliseconds);
            lines.Add(line + ".");
        }
        if (behind.Line(now, nextTry) is { } behindLine) lines.Add(behindLine + ".");
        foreach (var (category, code) in refused)
            lines.Add(BehindTracker.Label(category) + ": paused by Gillions" + (code is null ? "." : " (" + code + ")."));
        foreach (var (label, cause, shown) in paused)
            if (Shown(shown)) lines.Add(label + ": paused for this session (" + cause + ").");
        return lines.Count == 0 ? AllClear : string.Join('\n', lines);
    }
}
