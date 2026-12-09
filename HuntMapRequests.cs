#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_HUNT_MAP_TESTS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

// RAM-only claim; deliberately no generated ToString containing its token.
internal sealed class HuntMapRequest {
    internal required string RequestId { get; init; }
    internal required string ClaimToken { get; init; }
    internal required string Revision { get; init; }
    internal required string CandidateId { get; init; }
    internal uint TargetId { get; init; }
    internal required string TargetName { get; init; }
    internal uint TerritoryId { get; init; }
    internal uint MapId { get; init; }
    internal float MapX { get; init; }
    internal float MapY { get; init; }
    internal int CandidateIndex { get; init; }
    internal int CandidateCount { get; init; }
    internal DateTime ExpiresAtUtc { get; init; }
    internal required string Classification { get; init; }
    internal uint? FateId { get; init; }
    internal string? FateName { get; init; }
    internal int ContractVersion { get; init; } = 1;
    internal string? CandidateKind { get; init; }
    internal DateTime? WalkExpiresAtUtc { get; init; }
    internal bool CandidateSetTruncated { get; init; }
    internal uint? RecommendedAetheryteId { get; init; }
    internal string? RecommendedAetheryteName { get; init; }
    // 0.0.123 hunt routing (Site agreement df90d714): the followed plan this flag was built from; null for an explicit
    // "Show in FFXIV" click or the Site's own picker. Sent only to clients that report plans (hunt_route_report_v1).
    internal long? PlanRevision { get; init; }
    // 0.0.127.1 (PP ruling 12-08): optional "source". "click" marks a website "Show in FFXIV" click, which is shown even while
    // the game follows its route; "automatic" (the Site's picker) or no source is not shown while following. Other values refused.
    internal bool ExplicitClick { get; init; }
    internal string Capability => ContractVersion == 2 ? HuntMapPolicy.CapabilityV2 : HuntMapPolicy.Capability;
    internal string Guidance {
        get {
            var name = HuntMonsterName.Display(TargetName);
            // One chat line: where, then one short caveat in brackets.
            var marked = CandidateKind == "DISCRETE_SPAWN_LOCATIONS"
                ? $"possible location {CandidateIndex + 1} of {CandidateCount} marked on your map"
                : "usual area marked on your map";
            var detail = Classification switch {
                "FATE_REQUIRED" => $"appears during {FateName ?? "a FATE"}, which may not be active",
                "CONDITIONAL" => "appears only under certain conditions",
                "UNKNOWN" => "spawn timing unknown",
                _ => "not a live sighting",
            };
            return $"{name}: {marked} ({detail}).";
        }
    }
}

internal static class HuntMapPolicy {
    internal const string Origin = "https://test.gillions.app";
    internal const string Capability = "native_hunt_map_v1";
    internal const string CapabilityV2 = "native_hunt_map_v2";
    internal const string Permission = "server:game-sync:receive:hunt-map:v1";
    internal const string RequestType = "hunt_map";
    internal const int MaximumResponseBytes = 4096;
    internal static bool Admit(bool consent, bool paired, string origin, bool current) => consent && paired && current && NativeProduct.TransportOrigin(origin);
    internal static bool Exact(JsonElement value, params string[] names) {
        if (value.ValueKind != JsonValueKind.Object) return false;
        var keys = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var p in value.EnumerateObject()) if (!keys.Remove(p.Name)) return false;
        return keys.Count == 0;
    }
    internal static bool Hex(string? value, int length) => value is not null && value.Length == length
        && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static bool Text(string? value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit
        && value == value.Trim() && !value.Any(c => char.IsControl(c)
            || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse);
    internal static bool Valid(HuntMapRequest r, DateTime now) => now.Kind == DateTimeKind.Utc
        && Guid.TryParseExact(r.RequestId, "D", out var id) && id != Guid.Empty
        && r.ClaimToken.Length is >= 16 and <= 100 && r.ClaimToken.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
        && Hex(r.Revision, 64) && Hex(r.CandidateId, 24) && r.TargetId > 0 && Text(r.TargetName, 120)
        && r.TerritoryId > 0 && r.MapId > 0 && float.IsFinite(r.MapX) && float.IsFinite(r.MapY)
        && r.MapX is >= 0 and <= 100 && r.MapY is >= 0 and <= 100
        && (r.ContractVersion == 1 ? r.CandidateIndex == 0 && r.CandidateCount > 0 && r.CandidateKind is null
            && r.WalkExpiresAtUtc is null && !r.CandidateSetTruncated && r.RecommendedAetheryteId is null && r.RecommendedAetheryteName is null
            : ValidV2(r))
        && r.ExpiresAtUtc.Kind == DateTimeKind.Utc && r.ExpiresAtUtc > now && r.ExpiresAtUtc - now <= TimeSpan.FromSeconds(90)
        && r.Classification is "ALWAYS_AVAILABLE" or "FATE_REQUIRED" or "CONDITIONAL" or "UNKNOWN"
        && (r.FateId is null ? r.FateName is null && r.Classification != "FATE_REQUIRED" : r.FateId > 0 && Text(r.FateName, 160))
        && (r.Classification != "ALWAYS_AVAILABLE" || r.FateId is null);
    private static bool ValidV2(HuntMapRequest r) => r.ContractVersion == 2
        && r.CandidateCount is >= 1 and <= 128 && r.CandidateIndex >= 0 && r.CandidateIndex < r.CandidateCount
        // Walk timestamps are presentation metadata, NOT cursor lifetime/authority.
        && r.WalkExpiresAtUtc is { Kind: DateTimeKind.Utc }
        // Geography and availability are separate. Site B-rank references can
        // honestly have UNKNOWN/CONDITIONAL availability, not guaranteed live.
        && (r.CandidateKind == "DISCRETE_SPAWN_LOCATIONS" ? r.Classification != "FATE_REQUIRED" && r.FateId is null
            : r.CandidateKind == "ORDINARY_AREA" ? r.CandidateIndex == 0 && r.CandidateCount == 1 && r.Classification != "FATE_REQUIRED"
            : r.CandidateKind == "FATE_REQUIRED" && r.CandidateIndex == 0 && r.CandidateCount == 1 && r.Classification == "FATE_REQUIRED")
        && (r.RecommendedAetheryteId is null ? r.RecommendedAetheryteName is null
            : r.RecommendedAetheryteId > 0 && Text(r.RecommendedAetheryteName, 120));
    internal static bool Utc(string? text, out DateTime result) {
        result = default;
        return text is not null && text.EndsWith('Z') && DateTime.TryParseExact(text,
            ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"], CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out result);
    }
    internal static HuntMapRequest? Parse(string json, DateTime now) {
        return TryPoll(json, now, Capability, out var request) ? request : null;
    }
    internal static bool TryPoll(string json, DateTime now, string capability, out HuntMapRequest? request) =>
        TryPollResponse(json, now, capability, out request, null, out _);

    internal static bool TryDeferPoll(string json, DateTime now, HuntDeferAction action, out HuntMapRequest? request, out DateTime? deferredUntil) =>
        TryPollResponse(json, now, CapabilityV2, out request, action, out deferredUntil);

    private static bool TryPollResponse(string json, DateTime now, string capability, out HuntMapRequest? request,
        HuntDeferAction? action, out DateTime? deferredUntil) {
        request = null;
        deferredUntil = null;
        var v2 = capability == CapabilityV2;
        if (capability != Capability && !v2 || now.Kind != DateTimeKind.Utc) return false;
        if (Encoding.UTF8.GetByteCount(json) > MaximumResponseBytes) return false;
        try {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 5 });
            var root = doc.RootElement;
            // Site's actual v1 acknowledgment is just ok + request, NOT PF's nativeRequests descriptor.
            if (!(v2 ? Exact(root, "ok", "request", "progression") : Exact(root, "ok", "request"))
                || root.GetProperty("ok").ValueKind != JsonValueKind.True) return false;
            if (v2) {
                var progression = root.GetProperty("progression");
                if (action is null ? progression.ValueKind != JsonValueKind.Null
                    : !action.TryProgression(progression, now, out deferredUntil)) return false;
            }
            var r = root.GetProperty("request");
            if (r.ValueKind == JsonValueKind.Null) return true;
            string[] fields = ["requestType", "requestId", "claimToken", "huntTargetId", "huntTargetName", "availability",
                "territoryId", "mapId", "mapX", "mapY", "candidateId", "revision", "candidateIndex", "candidateCount", "expiresAt"];
            long? planRevision = null;
            if (r.TryGetProperty("planRevision", out var plan)) { // optional (0.0.123); a whole number 1 to 2^53-1
                if (plan.ValueKind != JsonValueKind.Number || !plan.TryGetInt64(out var number) || number is < 1 or > (1L << 53) - 1) return false;
                planRevision = number;
                fields = [.. fields, "planRevision"];
            }
            bool explicitClick = false;
            if (r.TryGetProperty("source", out var source)) { // optional (0.0.127.1): "click" (a website click) or "automatic"
                if (source.ValueKind != JsonValueKind.String || source.GetString() is not ("click" or "automatic")) return false;
                explicitClick = source.GetString() == "click";
                fields = [.. fields, "source"];
            }
            if (!Exact(r, v2 ? [..fields, "contractVersion", "candidateKind", "walkExpiresAt", "candidateSetTruncated", "recommendedAetheryte"] : fields)
                || r.GetProperty("requestType").GetString() != RequestType) return false;
            var a = r.GetProperty("availability");
            if (!Exact(a, "classification", "fateId", "fateName", "activity") || a.GetProperty("activity").GetString() != "UNKNOWN") return false;
            var date = r.GetProperty("expiresAt").GetString();
            if (date is null || !date.EndsWith('Z') || !DateTime.TryParseExact(date,
                ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"], CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var expiry)) return false;
            DateTime? walkExpiry = null; uint? recommendedId = null; string? recommendedName = null;
            if (v2) {
                if (!Utc(r.GetProperty("walkExpiresAt").GetString(), out var walk)) return false;
                walkExpiry = walk;
                var recommended = r.GetProperty("recommendedAetheryte");
                if (recommended.ValueKind != JsonValueKind.Null) {
                    if (!Exact(recommended, "aetheryteId", "name")) return false;
                    recommendedId = recommended.GetProperty("aetheryteId").GetUInt32(); recommendedName = recommended.GetProperty("name").GetString();
                }
            }
            var result = new HuntMapRequest {
                RequestId = r.GetProperty("requestId").GetString() ?? "", ClaimToken = r.GetProperty("claimToken").GetString() ?? "",
                Revision = r.GetProperty("revision").GetString() ?? "", CandidateId = r.GetProperty("candidateId").GetString() ?? "",
                TargetId = r.GetProperty("huntTargetId").GetUInt32(), TargetName = r.GetProperty("huntTargetName").GetString() ?? "",
                TerritoryId = r.GetProperty("territoryId").GetUInt32(), MapId = r.GetProperty("mapId").GetUInt32(),
                MapX = r.GetProperty("mapX").GetSingle(), MapY = r.GetProperty("mapY").GetSingle(),
                CandidateIndex = r.GetProperty("candidateIndex").GetInt32(), CandidateCount = r.GetProperty("candidateCount").GetInt32(),
                ExpiresAtUtc = expiry, Classification = a.GetProperty("classification").GetString() ?? "",
                FateId = a.GetProperty("fateId").ValueKind == JsonValueKind.Null ? null : a.GetProperty("fateId").GetUInt32(),
                FateName = a.GetProperty("fateName").GetString(),
                ContractVersion = v2 ? r.GetProperty("contractVersion").GetInt32() : 1,
                CandidateKind = v2 ? r.GetProperty("candidateKind").GetString() : null,
                WalkExpiresAtUtc = walkExpiry,
                CandidateSetTruncated = v2 && r.GetProperty("candidateSetTruncated").GetBoolean(),
                RecommendedAetheryteId = recommendedId, RecommendedAetheryteName = recommendedName,
                PlanRevision = planRevision, ExplicitClick = explicitClick,
            };
            if (!Valid(result, now)) return false;
            request = result; return true;
        } catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException) { return false; }
    }
    internal static bool Consumed(string json) {
        if (Encoding.UTF8.GetByteCount(json) > MaximumResponseBytes) return false;
        try {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
            return Exact(doc.RootElement, "ok", "consumed") && doc.RootElement.GetProperty("ok").ValueKind == JsonValueKind.True
                && doc.RootElement.GetProperty("consumed").ValueKind == JsonValueKind.True;
        } catch (JsonException) { return false; }
    }
}

internal static class HuntMapTransport {
    internal const int RequestTimeoutSeconds = 15;
    internal const int BodyTimeoutSeconds = 10;
    internal static CancellationTokenSource Deadline(CancellationToken session, CancellationToken feature, DateTime? expiry = null, DateTime? referenceUtc = null) {
        var source = CancellationTokenSource.CreateLinkedTokenSource(session, feature);
        var remaining = expiry is null ? TimeSpan.FromSeconds(RequestTimeoutSeconds) : expiry.Value - (referenceUtc ?? DateTime.UtcNow);
        if (remaining <= TimeSpan.Zero) source.Cancel();
        else source.CancelAfter(remaining < TimeSpan.FromSeconds(RequestTimeoutSeconds) ? remaining : TimeSpan.FromSeconds(RequestTimeoutSeconds));
        return source;
    }
    internal static async Task<string> ReadAsync(HttpContent content, CancellationToken cancellation) {
        // ResponseHeadersRead ends HttpClient.Timeout at headers. Bound actual
        // body reads independently, including chunked/slow/stalled responses.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(BodyTimeoutSeconds));
        var token = deadline.Token;
        if (content.Headers.ContentLength > HuntMapPolicy.MaximumResponseBytes) throw new InvalidOperationException("Hunt response too large.");
        using var stream = await content.ReadAsStreamAsync(token);
        var bytes = new byte[HuntMapPolicy.MaximumResponseBytes + 1];
        var length = 0;
        while (length < bytes.Length) {
            var read = await stream.ReadAsync(bytes.AsMemory(length), token);
            if (read == 0) break;
            length += read;
        }
        if (length > HuntMapPolicy.MaximumResponseBytes) throw new InvalidOperationException("Hunt response too large.");
        return new UTF8Encoding(false, true).GetString(bytes, 0, length);
    }
}

internal sealed class HuntMapProcessor {
    private readonly HashSet<string> attempted = new(StringComparer.Ordinal);
    private readonly Queue<string> order = new();
    private readonly object gate = new();
    internal bool TryBegin(string requestId) {
        lock (gate) {
            if (!attempted.Add(requestId)) return false;
            order.Enqueue(requestId);
            while (order.Count > 128) attempted.Remove(order.Dequeue());
            return true;
        }
    }
    internal async Task<string> ProcessAsync(HuntMapRequest? request, Func<DateTime> now, Func<Task<bool>> permitted,
        Func<HuntMapRequest, Task<bool>> consume, Func<HuntMapRequest, Task<bool>> present) {
        if (request is null || !HuntMapPolicy.Valid(request, now())) return "No valid current Hunt request";
        if (!await permitted()) return "Hunt map disabled or stale session";
        if (!TryBegin(request.RequestId)) return "Hunt request already attempted";
        // Revision is opaque, NOT sortable. Site atomically checks it at consume.
        // Same revision + new authorized request ID is the manual Show fallback.
        // Never retry a lost consume response. Single polling owner serializes presentations.
        if (!await consume(request)) return "Hunt request rejected; no map opened";
        if (!HuntMapPolicy.Valid(request, now()) || !await permitted()) return "Hunt request cancelled after consume";
        return await present(request) ? "Current Hunt reference map shown" : "Map unavailable; use Site Show in FFXIV to retry";
    }
}
#endif
