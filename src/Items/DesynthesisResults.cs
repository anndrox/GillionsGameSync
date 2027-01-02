#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GillionsGameSync;

internal static class DesynthesisResults {
    internal const string Permission = "desynthesisResults";
    internal const string Resource = "desynthesis_results";
    internal const string Capability = "desynthesis_results_v1";
    internal const string Schema = "desynthesis-results-v1";
    internal const string Label = "Desynthesis results";
    internal const string Description = "Your desynthesis results are added to totals on item pages. Only totals are shown, never who got what, and only once enough results are in. You can turn this off at any time.";
    internal const int Capacity = 500;
    internal const int BatchSize = 250;
    internal const string Unusable = "INVALID_DESYNTHESIS_RESULTS"; // Gillions refuses a whole batch for one result in it
    internal const long AsideMilliseconds = 600_000;
    internal const int RefusedInARow = 3; // then the rest waits too, instead of one upload for each

    // The results a success leaves out ("skipped", one entry with the event ID for each). Whatever the reason: they wait.
    internal static HashSet<string> LeftOut(string receipt) {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(receipt);
        if (document.RootElement.TryGetProperty("skipped", out var skipped) && skipped.ValueKind == JsonValueKind.Array)
            foreach (var entry in skipped.EnumerateArray())
                if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("eventId", out var id) && id.ValueKind == JsonValueKind.String)
                    ids.Add(id.GetString()!);
        return ids;
    }

    internal static bool Compatible(string json, string origin) {
        if (!NativeProduct.TransportOrigin(origin)) return false;
        try {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            if (root.GetProperty("ok").ValueKind != JsonValueKind.True
                || root.GetProperty("acceptedClientProduct").GetString() != NativeProduct.Name) return false;
            var ack = root.GetProperty("personalObservations");
            if (ack.GetProperty("contractVersion").GetInt32() != 1
                || ack.GetProperty("endpoint").GetString() != origin + "/api/game-sync/sync") return false;
            var entries = ack.GetProperty("resources").EnumerateArray()
                .Where(row => row.GetProperty("resourceType").GetString() == Resource).ToArray();
            return entries.Length == 1 && entries[0].GetProperty("schemaVersion").GetInt32() == 1
                && entries[0].GetProperty("collectorSchema").GetString() == Schema
                && entries[0].GetProperty("capability").GetString() == Capability
                && entries[0].GetProperty("maxPayloadBytes").GetInt32() == PersonalSyncPolicy.MaximumPayloadBytes;
        } catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) {
            return false;
        }
    }

    internal static DesynthesisObservation? Create(uint source, int? job, DateTime observedAtUtc, ReadOnlySpan<DesynthesisOutput> outputs) {
        if (source == 0 || job is < 8 or > 15 || observedAtUtc.Kind != DateTimeKind.Utc
            || observedAtUtc > SiteClock.UtcNow.AddMinutes(2) || outputs.Length is < 1 or > 3) return null;
        foreach (var output in outputs)
            if (output.ItemId == 0 || output.ItemId == source || output.Quantity is < 1 or > 999) return null;
        var copy = outputs.ToArray();
        if (copy.Select(output => output.ItemId).Distinct().Count() != copy.Length) return null;
        return new(Guid.NewGuid().ToString("N"), source, job, observedAtUtc, copy);
    }

    internal static byte[] Encode(DesynthesisObservation[] observations) =>
        JsonSerializer.SerializeToUtf8Bytes(new { schema = Schema, observations });
}

internal readonly record struct DesynthesisOutput(
    [property: JsonPropertyName("itemId")] uint ItemId,
    [property: JsonPropertyName("quantity")] int Quantity);

internal sealed record DesynthesisObservation(
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("sourceItemId")] uint SourceItemId,
    [property: JsonPropertyName("desynthJobId")] int? DesynthJobId,
    [property: JsonPropertyName("observedAtUtc")] DateTime ObservedAtUtc,
    [property: JsonPropertyName("outputs")] DesynthesisOutput[] Outputs);

internal sealed class DesynthesisBatch(DesynthesisObservation[] observations) {
    internal string Nonce { get; } = Guid.NewGuid().ToString("N");
    internal byte[] Payload { get; } = DesynthesisResults.Encode(observations);
    internal string LastEventId { get; } = observations[^1].EventId;
    internal int Count { get; } = observations.Length;
}

// The queue and its currently prepared prefix have one framework-thread owner.
// Overflow retires the prepared prefix because it would contain an evicted row.
// Results Gillions can't take now (an item it doesn't know yet, or a time ahead of its clock) are set aside, so that newer
// ones go on. They are offered again when nothing else waits: after 10 minutes, then each time after twice as long. After
// three refused one by one with no success between, all the others wait with them, and go first when it is their time.
internal sealed class DesynthesisQueue {
    private readonly Queue<DesynthesisObservation> pending = new();
    private readonly List<DesynthesisObservation> aside = [];
    private DesynthesisBatch? batch;
    private int limit = DesynthesisResults.BatchSize, offers, refusedAlone;
    private long asideUntil;
    internal bool Enabled { get; private set; }

    internal void SetEnabled(bool enabled) {
        Enabled = enabled;
        if (enabled) return;
        pending.Clear();
        aside.Clear();
        batch = null;
        limit = DesynthesisResults.BatchSize;
        offers = refusedAlone = 0;
    }

    internal bool Capture(uint source, int? job, DateTime now, ReadOnlySpan<DesynthesisOutput> outputs) {
        if (!Enabled || DesynthesisResults.Create(source, job, now, outputs) is not { } result) return false;
        if (pending.Count + aside.Count == DesynthesisResults.Capacity) {
            // No more than 500 results are kept: one set aside goes first, then the oldest.
            if (aside.Count > 0) aside.RemoveAt(0);
            else {
                pending.Dequeue();
                batch = null;
            }
        }
        pending.Enqueue(result);
        return true;
    }

    internal DesynthesisBatch? Prepare() => !Enabled || pending.Count == 0 ? null
        : batch ??= new(pending.Take(limit).ToArray());

    // Before a batch is prepared: the results set aside join again once their time has come and nothing else waits.
    internal void Offer(long clock) {
        if (pending.Count > 0 || aside.Count == 0 || clock < asideUntil) return;
        foreach (var result in aside) pending.Enqueue(result);
        aside.Clear();
        offers++;
        refusedAlone = 0;
    }

    // Gillions refused the whole batch for something in it: half of it goes next. One result refused alone is set aside.
    internal void Refused(DesynthesisBatch refused, long clock) {
        if (!ReferenceEquals(batch, refused)) return;
        batch = null;
        if (refused.Count > 1) { limit = refused.Count / 2; return; }
        SetAside(pending.Dequeue(), clock);
        if (++refusedAlone < DesynthesisResults.RefusedInARow) return;
        aside.InsertRange(0, pending); // before the refused ones: next time these are tried first
        pending.Clear();
    }

    // A success that left some results out. Before Acknowledge, which removes the whole batch.
    internal void KeepLeftOut(DesynthesisBatch accepted, HashSet<string> eventIds, long clock) {
        if (!ReferenceEquals(batch, accepted) || eventIds.Count == 0) return;
        foreach (var result in pending.Take(accepted.Count))
            if (eventIds.Contains(result.EventId)) SetAside(result, clock);
    }

    private void SetAside(DesynthesisObservation result, long clock) {
        if (aside.Count == 0) asideUntil = clock + (DesynthesisResults.AsideMilliseconds << Math.Min(offers, 6));
        aside.Add(result);
    }

    internal void Acknowledge(DesynthesisBatch accepted) {
        if (!ReferenceEquals(batch, accepted)) return;
        while (pending.Dequeue().EventId != accepted.LastEventId) { }
        batch = null;
        refusedAlone = 0;
        limit = Math.Min(DesynthesisResults.BatchSize, limit * 2);
    }
}
#endif
