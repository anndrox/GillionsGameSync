using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GillionsGameSync;

// Hunt sync hotfix (12-05), P5. Durable record of what Gillions has acknowledged,
// so a final count is not lost when a bill is turned in, the player relogs or the
// plugin restarts before the ack. Per the PP's conditions it stores only:
//   - the grant hash (pairing generation, device, Site decision, local toggle,
//     character key) and the time that grant was first seen;
//   - acknowledged kill counts per bill, order and target.
// It is cleared on unlink, on consent revoked, on the Hunts setting off and on any
// grant change. Retained bills observed under the same grant may be resent; bills
// observed before it, or under another grant, never are.
public sealed class HuntSyncOutbox {
    public int SchemaVersion { get; set; } = 1;
    public List<HuntSyncGrant> Characters { get; set; } = [];
}

public sealed class HuntSyncGrant {
    public string CharacterKey { get; set; } = "";
    public string GrantHash { get; set; } = "";
    public DateTime GrantFromUtc { get; set; }
    public List<HuntAckedCount> Acked { get; set; } = [];
}

public sealed class HuntAckedCount {
    public int Bill { get; set; }
    public long Order { get; set; }
    public int Target { get; set; }
    public int Kills { get; set; }
}

internal readonly record struct HuntKillCount(int Bill, long Order, int Target, int Kills, int Required);

internal static class HuntSyncOutboxPolicy {
    internal const int MaximumCharacters = 16;
    internal const int MaximumCounts = 22 * 8;

    internal static string GrantHash(string generation, string deviceId, string identity, bool localToggle, string characterKey) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Join("\n", "hunt-grant-v1", generation, deviceId, identity, localToggle ? "on" : "off", characterKey))));

    // A grant is usable only while Site's decision is current (not "unavailable").
    internal static bool Usable(string identity) => identity.StartsWith("explicit:", StringComparison.Ordinal) || identity == "legacy";

    // The upload floor: under the same grant, rows observed since the grant was first
    // seen; otherwise the session's own fresh-from time.
    internal static DateTime Floor(HuntSyncOutbox outbox, string characterKey, string? currentHash, DateTime freshFrom) {
        if (currentHash is null) return freshFrom;
        var grant = outbox.Characters.SingleOrDefault(c => c.CharacterKey == characterKey);
        return grant is not null && grant.GrantHash == currentHash && grant.GrantFromUtc < freshFrom ? grant.GrantFromUtc : freshFrom;
    }

    // Records the current grant. A different hash clears that character's counts.
    // Returns true when the durable state changed.
    internal static bool Observe(HuntSyncOutbox outbox, string characterKey, string hash, DateTime grantFromUtc) {
        var grant = outbox.Characters.SingleOrDefault(c => c.CharacterKey == characterKey);
        if (grant is not null && grant.GrantHash == hash) return false;
        if (grant is not null) outbox.Characters.Remove(grant);
        while (outbox.Characters.Count >= MaximumCharacters) outbox.Characters.RemoveAt(0);
        outbox.Characters.Add(new HuntSyncGrant { CharacterKey = characterKey, GrantHash = hash, GrantFromUtc = grantFromUtc });
        return true;
    }

    internal static bool ClearCharacter(HuntSyncOutbox outbox, string characterKey) =>
        outbox.Characters.RemoveAll(c => c.CharacterKey == characterKey) > 0;

    internal static bool ClearAll(HuntSyncOutbox outbox) {
        if (outbox.Characters.Count == 0) return false;
        outbox.Characters.Clear();
        return true;
    }

    internal static bool Valid(HuntSyncOutbox? outbox) => outbox is { SchemaVersion: 1, Characters: not null }
        && outbox.Characters.Count <= MaximumCharacters
        && outbox.Characters.All(c => c is not null && Hex64(c.CharacterKey)
            && c.GrantHash.Length == 64 && c.Acked is not null && c.Acked.Count <= MaximumCounts
            && c.Acked.All(a => a is not null && a.Kills >= 0));

    private static bool Hex64(string? value) => value is { Length: 64 } && value.All(c => c is >= 'a' and <= 'f' or >= '0' and <= '9');

    // Kill counters carried by a hunt payload (v1 "bills" rows; the v2 coverage body
    // carries the same rows). Unknown shapes give an empty list.
    internal static HuntKillCount[] Counts(string? payload) {
        if (payload is null) return [];
        try {
            using var doc = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 16 });
            if (!doc.RootElement.TryGetProperty("bills", out var bills) || bills.ValueKind != JsonValueKind.Array) return [];
            var result = new List<HuntKillCount>();
            foreach (var bill in bills.EnumerateArray()) {
                if (!TryInt(bill, "billTypeId", out var type) || !bill.TryGetProperty("orderId", out var orderValue)
                    || !orderValue.TryGetInt64(out var order) || !bill.TryGetProperty("targets", out var targets)
                    || targets.ValueKind != JsonValueKind.Array) continue;
                foreach (var target in targets.EnumerateArray())
                    if (TryInt(target, "targetIndex", out var index) && TryInt(target, "observedKills", out var kills)
                        && TryInt(target, "requiredKills", out var required))
                        result.Add(new(type, order, index, kills, required));
            }
            return [.. result];
        } catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return []; }
    }

    private static bool TryInt(JsonElement element, string name, out int value) {
        value = 0;
        return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out value);
    }

    // Counts above what Gillions has acknowledged for this character.
    internal static HuntKillCount[] Pending(HuntSyncOutbox outbox, string characterKey, IEnumerable<HuntKillCount> retained) {
        var acked = outbox.Characters.SingleOrDefault(c => c.CharacterKey == characterKey)?.Acked;
        return retained.Where(k => k.Kills > (acked?.SingleOrDefault(a => a.Bill == k.Bill && a.Order == k.Order && a.Target == k.Target)?.Kills ?? 0)).ToArray();
    }

    // Records an ack. Never lowers a same-order count (count safety).
    internal static bool Acknowledge(HuntSyncOutbox outbox, string characterKey, string hash, IEnumerable<HuntKillCount> sent) {
        var grant = outbox.Characters.SingleOrDefault(c => c.CharacterKey == characterKey);
        if (grant is null || grant.GrantHash != hash) return false;
        var changed = false;
        foreach (var count in sent) {
            // A new order for the bill replaces the old order's counts.
            changed |= grant.Acked.RemoveAll(a => a.Bill == count.Bill && a.Order != count.Order) > 0;
            var known = grant.Acked.SingleOrDefault(a => a.Bill == count.Bill && a.Order == count.Order && a.Target == count.Target);
            if (known is null) {
                if (grant.Acked.Count >= MaximumCounts) continue;
                grant.Acked.Add(new HuntAckedCount { Bill = count.Bill, Order = count.Order, Target = count.Target, Kills = count.Kills });
                changed = true;
            } else if (count.Kills > known.Kills) { known.Kills = count.Kills; changed = true; }
        }
        return changed;
    }
}

// RAM only: local ids for queued kill changes, so the journal can say which upload
// carried which change. Never persisted.
internal sealed class HuntKillLedger {
    private readonly Dictionary<(int Bill, long Order, int Target), (int Kills, string Id)> queued = [];
    private readonly Dictionary<(int Bill, long Order, int Target), int> seen = [];
    private int nextId;

    internal int Count => queued.Count;

    // New increments since the last call; each gets a local id.
    internal List<(HuntKillCount Count, string Id)> Observe(IEnumerable<HuntKillCount> pending, IEnumerable<HuntKillCount> retained) {
        var added = new List<(HuntKillCount, string)>();
        foreach (var count in retained) seen[(count.Bill, count.Order, count.Target)] = count.Kills;
        foreach (var count in pending) {
            var key = (count.Bill, count.Order, count.Target);
            if (queued.TryGetValue(key, out var known) && known.Kills >= count.Kills) continue;
            var id = "k" + (++nextId & 0xffff).ToString("x");
            queued[key] = (count.Kills, id);
            added.Add((count, id));
        }
        return added;
    }

    internal string[] Carried(IEnumerable<HuntKillCount> sent) =>
        sent.Select(c => queued.TryGetValue((c.Bill, c.Order, c.Target), out var q) && c.Kills >= q.Kills ? q.Id : null)
            .Where(id => id is not null).Select(id => id!).Distinct().Take(32).ToArray();

    internal void Acknowledged(IEnumerable<HuntKillCount> sent) {
        foreach (var c in sent)
            if (queued.TryGetValue((c.Bill, c.Order, c.Target), out var q) && c.Kills >= q.Kills) queued.Remove((c.Bill, c.Order, c.Target));
    }

    internal void Clear() { queued.Clear(); seen.Clear(); }
}
