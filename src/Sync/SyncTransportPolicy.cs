using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

// Control responses are bounded even when the peer omits Content-Length.
public static class SyncResponsePolicy {
    public const int MaximumBytes = 64 * 1024;
    public const int MaximumDepth = 16;
    public static readonly JsonSerializerOptions Options = new() { MaxDepth = MaximumDepth };
    public static Task<string> ReadAsync(HttpContent content, CancellationToken cancellation = default) =>
        ReadBoundedAsync(content, MaximumBytes, cancellation);

    internal static async Task<string> ReadBoundedAsync(HttpContent content, int maximumBytes, CancellationToken cancellation) {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        cancellation = deadline.Token;
        if (content.Headers.ContentLength > maximumBytes) throw new InvalidOperationException("Gillions response exceeded the size limit.");
        using var input = await content.ReadAsStreamAsync(cancellation);
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        while (true) {
            var count = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maximumBytes + 1 - output.Length)), cancellation);
            if (count == 0) break;
            output.Write(buffer, 0, count);
            if (output.Length > maximumBytes) throw new InvalidOperationException("Gillions response exceeded the size limit.");
        }
        var text = Encoding.UTF8.GetString(output.ToArray());
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaximumDepth });
        return text;
    }

    public static bool IsSnapshotReceipt(string json, string resource, bool allowEmptySnapshot = false) {
        try {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaximumDepth });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True
                || !root.TryGetProperty("unchanged", out var unchanged) || unchanged.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
            // An empty glamour snapshot can retain no prior snapshot at all.
            if (resource == "glamour_plates" && allowEmptySnapshot && unchanged.ValueKind == JsonValueKind.True
                && !root.TryGetProperty("snapshotId", out _)) return true;
            if (!root.TryGetProperty("snapshotId", out var id) || !PositiveId(id)
                || !root.TryGetProperty("receivedAt", out var received) || received.ValueKind != JsonValueKind.String) return false;
            return DateTimeOffset.TryParse(received.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _);
        } catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { return false; }
    }
    public static async Task EnsureSuccessfulAsync(HttpResponseMessage response, CancellationToken cancellation = default) {
        if (!response.IsSuccessStatusCode) throw await ReadFailureAsync(response, cancellation);
    }

    internal static async Task<GillionsHttpException> ReadFailureAsync(HttpResponseMessage response, CancellationToken cancellation) {
        var code = "";
        var detail = "";
        var siteJson = false;
        try {
            using var document = JsonDocument.Parse(await SyncResponsePolicy.ReadAsync(response.Content, cancellation));
            // Gillions answers with a JSON object carrying a code or an error text (ok:false).
            siteJson = document.RootElement.ValueKind == JsonValueKind.Object
                && (!document.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind == JsonValueKind.False)
                && (document.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
                    || document.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("code", out var value) && value.ValueKind == JsonValueKind.String)
                code = value.GetString() ?? "";
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var text) && text.ValueKind == JsonValueKind.String)
                detail = text.GetString() ?? "";
        } catch (Exception error) when (error is JsonException or InvalidOperationException or HttpRequestException or IOException
            || error is OperationCanceledException && !cancellation.IsCancellationRequested) { }
        // The Site's text only classifies a refusal; it is never displayed or logged.
        var serverCode = SiteRefusalPolicy.LogCode(code);
        // Release A defect 1: a proxy, captive portal or nginx page is not an answer from
        // Gillions, whatever its status; nor is nginx's own JSON "upstream unavailable".
        if (code == SiteRefusalPolicy.UpstreamUnavailable) siteJson = false;
        var travelBuildRejected = code is "TRAVEL_CLIENT_UNSUPPORTED" or "CLIENT_VERSION_UNSUPPORTED"
            || code == "INVALID_TRAVEL_CONTEXT"
                && detail is "Travel metadata is unsupported." or "Travel reference is not qualified." or "Travel build metadata is invalid.";
        code = SiteRefusalPolicy.Classify(code, detail);
        var status = (int)response.StatusCode;
        // #1806: the Site's one text for a location stamped further ahead of its clock than it allows.
        var travelTimeAhead = status == 400 && code == "INVALID_TRAVEL_CONTEXT" && detail == "Future/invalid travel observations are not current.";
        var huntCoverageNotCurrent = status == 400 && code == "INVALID_HUNT_COVERAGE" && detail == "Hunt coverage is not current.";
        var retry = response.Headers.RetryAfter;
        var retryAfter = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow;
        var message = code switch {
            "TRIAL_EXPIRED" => "Your Gillions trial has ended.",
            "ACCOUNT_DISABLED" => "This Gillions account is disabled.",
            _ => $"Gillions rejected the request (HTTP {status}).",
        };
        if (SiteRefusalPolicy.IsRefusal(status))
            return new GillionsSyncRejectedException(code, message, status, retryAfter) {
                ServerCode = serverCode, TravelBuildRejected = travelBuildRejected, HuntCoverageNotCurrent = huntCoverageNotCurrent, TravelTimeAhead = travelTimeAhead, SiteAnswer = siteJson,
                SiteText = siteJson ? SiteRefusalPolicy.SafeText(detail) : ""
            };
        return new GillionsHttpException(code, message, status, retryAfter) { ServerCode = serverCode, TravelBuildRejected = travelBuildRejected, SiteAnswer = siteJson };
    }

    private static bool PositiveId(JsonElement id) => id.ValueKind switch {
        JsonValueKind.Number => id.TryGetInt64(out var value) && value > 0,
        JsonValueKind.String => long.TryParse(id.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0,
        _ => false,
    };
}

// PC audit 12-24 finding 3: the website link poll (item links, Party Finder links, map flags) pauses only when Gillions itself
// refused it: 15 minutes for an endpoint it doesn't offer (404, 405, 501), 5 for a refused device (401, 403). The same status from a
// proxy, captive portal or login page is no answer from Gillions; it is a connection failure, shown and retried like one.
internal static class WebsitePollRefusal {
    internal static TimeSpan Unsupported => TimeSpan.FromMinutes(15);
    internal static TimeSpan Refused => TimeSpan.FromMinutes(5);
    internal static bool Pauses(int status) => status is 404 or 405 or 501 or 401 or 403;
    // The pause for this answer, or null when it is not one Gillions gave (the caller then treats it as a connection failure).
    internal static TimeSpan? Pause(GillionsHttpException failure) =>
        !failure.SiteAnswer ? null : failure.Status is 404 or 405 or 501 ? Unsupported : failure.Status is 401 or 403 ? Refused : null;
}

public sealed record GilLedgerEvent(string EventId, DateTime OccurredAtUtc, long GilDelta, string Kind, string Confidence, int? ItemId, int? ItemQuantity, string? RetainerId, string? RetainerName, uint? LogMessageId, int[] LogIntegerParameters, string? CharacterName = null, string? CharacterWorld = null);
public sealed record PendingRetainerSale(string SaleId, DateTime OccurredAtUtc, long Amount, int? ItemId, int ItemQuantity, string? RetainerId, string? RetainerName);

public static class GilLedgerPolicy {
    private static readonly Regex Id = new("^[A-Za-z0-9_-]{12,160}$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal) {
        "unclassified", "player_trade", "retainer_sale", "retainer_gil_receipt", "retainer_gil_deposit", "retainer_gil_withdrawal",
        "retainer_balance_increase", "retainer_balance_decrease", "vendor_purchase", "vendor_sale", "repair", "teleport", "market_purchase",
        "quest_or_leve_reward", "duty_roulette_reward", "dungeon_reward", "mob_or_chest_drop", "occult_crescent_treasure_cache_reward",
        "occult_crescent_bronze_treasure_cache_reward", "occult_crescent_gold_treasure_cache_reward"
    };
    public static bool IsValid(GilLedgerEvent entry) => Id.IsMatch(entry.EventId ?? "")
        && entry.OccurredAtUtc != default && entry.GilDelta is >= -999999999 and <= 999999999 and not 0
        && Kinds.Contains(entry.Kind) && entry.Confidence is "inferred" or "confirmed"
        && (entry.ItemId is null || entry.ItemId > 0 && entry.ItemId != 1000000)
        && (entry.ItemQuantity is null || entry.ItemQuantity is > 0 and <= 9999)
        && entry.LogIntegerParameters is { Length: <= 8 };
    public static byte[] PreparePayload(string name, string world, string sessionId, GilLedgerEvent[] entries) {
        if (!Id.IsMatch(sessionId) || entries.Length is < 1 or > 200 || entries.Any(entry => !IsValid(entry))
            || entries.Select(entry => entry.EventId).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            throw new InvalidOperationException("Pending Gil data failed validation and was preserved.");
        return JsonSerializer.SerializeToUtf8Bytes(new {
            character = new { name, world }, sessionId,
            events = entries.Select(entry => new { eventId = entry.EventId, occurredAt = entry.OccurredAtUtc, gilDelta = entry.GilDelta,
                kind = entry.Kind, confidence = entry.Confidence, itemId = entry.ItemId, itemQuantity = entry.ItemQuantity,
                retainerId = entry.RetainerId, retainerName = entry.RetainerName, logMessageId = entry.LogMessageId,
                logIntegerParameters = entry.LogIntegerParameters }).ToArray()
        }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
    }
    public static int Acknowledge(List<GilLedgerEvent> pending, GilLedgerEvent[] sent) => pending.RemoveAll(current => sent.Any(entry =>
        entry.EventId == current.EventId && entry with { LogIntegerParameters = current.LogIntegerParameters } == current
        && entry.LogIntegerParameters.SequenceEqual(current.LogIntegerParameters)));

    public static List<PendingRetainerSale> Confirm(List<PendingRetainerSale> pending, long amount, string? retainerId) {
        if (amount <= 0 || string.IsNullOrWhiteSpace(retainerId)) return [];
        var candidates = pending.Where(sale => sale.Amount > 0 && (string.IsNullOrWhiteSpace(retainerId)
            || StringComparer.Ordinal.Equals(sale.RetainerId, retainerId))).ToArray();
        var exact = candidates.Where(sale => sale.Amount == amount).ToArray();
        if (exact.Length > 1) return []; // equal-value observations do not establish which sale was paid
        if (exact.Length == 0 && candidates.Sum(sale => (decimal)sale.Amount) == amount) exact = candidates;
        var ids = exact.Select(sale => sale.SaleId).ToHashSet(StringComparer.Ordinal);
        if (ids.Count != exact.Length || pending.Any(sale => ids.Contains(sale.SaleId) && !exact.Contains(sale))) return [];
        pending.RemoveAll(sale => ids.Contains(sale.SaleId));
        return exact.ToList();
    }
}

public static class SiteRefusalPolicy {
    public const string CharacterNotLinked = "CHARACTER_NOT_LINKED";
    public const string ProductMismatch = "CLIENT_PRODUCT_MISMATCH";
    public const string CharacterMismatch = "CHARACTER_MISMATCH";
    public const string Rejected = "REJECTED";
    // Site point 4: nginx's JSON 503 when the app behind it is down. Transport, not an answer.
    public const string UpstreamUnavailable = "UPSTREAM_UNAVAILABLE";
    // Exact strings of the Sites deployed before these codes existed (Site
    // game-sync.mjs resolveSnapshotCharacter, retainer-ventures.mjs presence).
    private const string CharacterNotLinkedText = "This in-game character is not linked to your Gillions account.";
    private const string ProductMismatchText = "Retainer presence client identity does not match the authenticated product.";
    private static readonly Regex Code = new("^[A-Z][A-Z0-9_]{0,63}$", RegexOptions.CultureInvariant);
    // 0.0.121 item 2: the Site's refusal texts are source constants with field labels ("Hunt target/order catalog
    // differs."). Only text in that shape is logged: at most 160 characters of ASCII letters, digits, spaces and
    // . , : ; ' ( ) / _ - ?. Anything else (quotes, braces, @, control or non-ASCII characters) withholds the whole text.
    internal const string TextWithheld = "(text withheld)";
    private static readonly Regex SafeSiteText = new(@"^[A-Za-z0-9 .,:;'()/_?-]{1,160}$", RegexOptions.CultureInvariant);
    internal static string SafeText(string? text) {
        var trimmed = text?.Trim() ?? "";
        return trimmed.Length == 0 ? "" : SafeSiteText.IsMatch(trimmed) ? trimmed : TextWithheld;
    }
    internal static string LogCode(string code) =>
        Code.IsMatch(code) || code is "character_mismatch" or "character_not_found" ? code : Rejected;
    // 409 is a per-resource state conflict (e.g. Retainer upload not enabled),
    // retried rather than reported as a refused device.
    public static bool IsRefusal(int status) => status is >= 400 and < 500 and not 408 and not 409 and not 429;
    public static string Classify(string code, string detail) =>
        code is CharacterNotLinked or "character_not_found" || detail.StartsWith(CharacterNotLinkedText, StringComparison.Ordinal) ? CharacterNotLinked
        // Presence (and Retainer uploads) are bound to the character the device was paired with.
        : code is "character_mismatch" or CharacterMismatch ? CharacterMismatch
        : code == ProductMismatch || detail == ProductMismatchText ? ProductMismatch
        : Code.IsMatch(code) ? code : Rejected;
}

public class GillionsHttpException(string code, string message, int status, TimeSpan? retryAfter) : InvalidOperationException(message) {
    public string Code { get; } = code;
    public int Status { get; } = status;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    internal string ServerCode { get; init; } = SiteRefusalPolicy.Rejected;
    internal bool TravelBuildRejected { get; init; }
    internal bool HuntCoverageNotCurrent { get; init; }
    internal bool TravelTimeAhead { get; init; }
    // False when the body was not Gillions JSON (proxy, captive portal, nginx page).
    internal bool SiteAnswer { get; init; } = true;
    // 0.0.121 item 2: a refusal's "error" text from a Gillions JSON answer, already through SiteRefusalPolicy.SafeText
    // ("" when absent or withheld). For one dalamud.log line only: never the journal, the export or the UI.
    internal string SiteText { get; init; } = "";
}

public sealed class GillionsSyncRejectedException(string code, string message, int status = 0, TimeSpan? retryAfter = null)
    : GillionsHttpException(code, message, status, retryAfter);

// 0.0.121 item 2: the dalamud.log line for an upload Gillions did not accept, with the Site's own text (filtered by
// SiteRefusalPolicy.SafeText). Written where a response is read (personal and snapshot uploads) and in SyncFailed for
// the rest; any thread. The same line within 60 s is written once, so two read points never double it.
internal sealed class RefusalLineGate {
    internal const long CollapseMilliseconds = 60_000;
    private readonly object gate = new();
    private readonly Dictionary<string, long> last = new(StringComparer.Ordinal);
    internal static string Line(GillionsHttpException failure) {
        var text = failure.SiteText.Length > 0 ? failure.SiteText : "(no text)";
        return FormattableString.Invariant($"Gillions did not accept an upload: HTTP {failure.Status} {failure.ServerCode}: {text}");
    }
    internal string? Allow(GillionsHttpException failure, long now) {
        var line = Line(failure);
        lock (gate) {
            if (last.TryGetValue(line, out var at) && now - at < CollapseMilliseconds) return null;
            if (last.Count >= 64) last.Clear();
            last[line] = now;
        }
        return line;
    }
}

internal sealed class ResourceRetry {
    private const long SlowProbe = 300_000;
    private long until;
    private object? refusedRevision;
    private int failures;
    private long serverUntil;
    internal bool Ready(long now, object revision) => Remaining(now, revision) == TimeSpan.Zero;
    internal TimeSpan Remaining(long now, object revision) {
        var park = refusedRevision is not null && !Equals(revision, refusedRevision) ? 0 : until;
        return TimeSpan.FromMilliseconds(Math.Max(0, Math.Max(serverUntil, park) - now));
    }

    internal void Failed(long now, object revision, Exception error, bool retryableRefusal = false) {
        var serverDelay = (error as GillionsHttpException)?.RetryAfter?.TotalMilliseconds ?? 0;
        serverUntil = now + (long)Math.Max(0, serverDelay);
        if (!retryableRefusal && error is GillionsHttpException { Status: >= 400 and < 500 and not 408 and not 429, SiteAnswer: true }) {
            refusedRevision = revision;
            until = now + SlowProbe;
            TransportWait = false;
            return;
        }
        refusedRevision = null;
        if (TransportRetryPolicy.ShortServerWait(error)) {
            // A short Gillions busy (SITE_BUSY 503, 429): the short steps, not the doubling schedule.
            until = now + (long)TransportRetryPolicy.ShortServerWaitDelay(failures++, TimeSpan.FromMilliseconds(serverDelay)).TotalMilliseconds;
            TransportWait = false;
            return;
        }
        var existing = Math.Min(300_000, 5000L << Math.Min(failures, 6)) / 1000d;
        if (TransportRetryPolicy.Classify(error) != SyncFailureKind.Transport) {
            // An answer from Gillions (Retry-After, 429, a busy 5xx such as PERSONAL_CAPACITY)
            // keeps the existing schedule and the server's wait; contact back never skips it.
            until = now + (long)TransportRetryPolicy.Jittered(existing).TotalMilliseconds;
            failures++;
            TransportWait = false;
            return;
        }
        // Transport: 5, 15, 30, 60 s, then the existing 5·2^n schedule (min 60 s). A non-Gillions
        // page with Retry-After (nginx) still waits at least that long.
        var jittered = TransportRetryPolicy.Jittered(TransportRetryPolicy.Seconds(failures++, existing));
        until = now + (long)jittered.TotalMilliseconds;
        TransportWait = serverDelay <= 0;
    }

    // True while the current wait is a transport wait that contact-back or Sync now may skip.
    internal bool TransportWait { get; private set; }
    internal bool Waiting(long now) => Math.Max(serverUntil, until) > now;

    // Contact back or Sync now: skip a transport wait only; Retry-After and refusals stay.
    internal bool ClearTransportWait() {
        if (!TransportWait || refusedRevision is not null) return false;
        until = 0; failures = 0; TransportWait = false;
        return true;
    }

    // Hunt "not current" (P6): re-sample after 1 s up to 3 times, then the short steps capped at
    // 60 s, never the long schedule. A slow uplink (owner's PC link, 12-05 10:46-10:57Z) can make
    // every sample arrive late for minutes; the wait never climbs past the last short step.
    internal void NotCurrent(long now) {
        refusedRevision = null; serverUntil = 0; TransportWait = false;
        var tries = notCurrent++;
        until = now + (tries < 3 ? 1000 : (long)TransportRetryPolicy.NotCurrentWait(tries).TotalMilliseconds);
    }
    private int notCurrent;

    internal static TimeSpan WithJitter(TimeSpan delay) => delay * (1 + Random.Shared.NextDouble() / 4);

    internal void Clear() {
        until = serverUntil = 0;
        refusedRevision = null;
        failures = 0; notCurrent = 0;
        TransportWait = false;
    }
}

public static class SyncErrorPolicy {
    public static string Message(Exception error) => error switch {
        GillionsSyncRejectedException rejection when rejection.Code == "TRIAL_EXPIRED" => "Your Gillions trial has ended.",
        GillionsSyncRejectedException rejection when rejection.Code == "ACCOUNT_DISABLED" => "This Gillions account is disabled.",
        OperationCanceledException => "The connection or sync settings changed. Try again when ready.",
        _ => "Gillions could not complete the request. Pending records were kept; please try again.",
    };

}
