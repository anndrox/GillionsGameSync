using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GillionsGameSync;

// Portrait lists never shrink (PP 2026-12-22, Testing after 0.0.129.7). Game unlocks are never taken away, so a portrait list
// that lacks an id Gillions already accepted for this character is a read the game was not ready for (the owner's Pelupelu
// Framer's Kit showed "Not obtained yet" on 12-22). The Site believes a short list and keeps the last one when a list is left
// out, so such a list is left out, named "collectibles.<key>:NotLoaded:PortraitShrunk:", until a read is whole again.
// The kept lists are the last ones Gillions accepted for this character, kept locally (per device) and keyed by game version:
// a new game version starts fresh. Way out: the same shorter list read AcceptReads times, each at least AcceptSpacing after
// the one before, in one session with every Collections list loaded, is accepted and replaces the kept one (logged locally).
// The game's own unlock test lives in the game program; types 4 and 11 of BannerCondition.UnlockType1 are not understood
// (PORTRAIT-NEVER-SHRINK-SPEC-20261222.md), which is why the guard compares lists instead of judging condition types.
public sealed class PortraitKeptLists {
    public string GameVersion { get; set; } = "";
    public Dictionary<string, long[]> Lists { get; set; } = new(StringComparer.Ordinal);
}

internal sealed record PortraitShrinkResult(string[] Withheld, string[] AcceptedShorter);

// One per game session: the shorter lists seen so far, for the way out. Reset on login, logout and character change.
internal sealed class PortraitShrinkSession {
    internal string Character { get; private set; } = "";
    internal string GameVersion { get; private set; } = "";
    internal readonly Dictionary<string, (string Hash, List<DateTime> Seen)> Candidates = new(StringComparer.Ordinal);

    internal void Reset() { Character = ""; GameVersion = ""; Candidates.Clear(); }

    internal void For(string character, string gameVersion) {
        if (Character == character && GameVersion == gameVersion) return;
        Reset();
        Character = character;
        GameVersion = gameVersion;
    }
}

internal static class PortraitShrinkGuard {
    internal static readonly string[] Keys = ["portraitBackgrounds", "portraitConditions", "portraitDecorations", "portraitFacials", "portraitFrames", "portraitPoses"];
    internal const string Source = "PortraitShrunk";
    internal const int AcceptReads = 3;
    internal static readonly TimeSpan AcceptSpacing = TimeSpan.FromMinutes(10);

    internal static string Withheld(string key) => $"{CollectibleSnapshotPolicy.PartResource(key)}:{NativeAvailability.NotLoaded}:{Source}:";

    // "Every Collections list loaded" for the way out: no Collections list was left out of this read. PC review 12-24 finding 4:
    // the titles list waits for its window (Acquired Titles), not for the game to load, so it doesn't count; a player who never
    // opens that window can still have a shorter portrait list accepted.
    internal static bool EveryListLoaded(IEnumerable<string> withheldThisRead) {
        var titles = $"{CollectibleSnapshotPolicy.PartResource("titleIds")}:{NativeAvailability.NotLoaded}:TitleList:";
        return !withheldThisRead.Any(entry => entry.StartsWith(CollectibleSnapshotPolicy.Resource, StringComparison.Ordinal)
            && !entry.StartsWith(titles, StringComparison.Ordinal));
    }

    // payload: the Collections payload about to be sent (lists as long[]); shrunk lists are removed from it. allLoaded: no
    // Collections list was left out of this read for any other reason. A character or game version that is empty never
    // compares (nothing is held).
    internal static PortraitShrinkResult Apply(Dictionary<string, object> payload, PortraitKeptLists? kept, string character, string gameVersion,
            bool allLoaded, DateTime nowUtc, PortraitShrinkSession session) {
        if (character.Length == 0 || gameVersion.Length == 0) return new([], []);
        session.For(character, gameVersion);
        if (kept is null || kept.GameVersion != gameVersion) return new([], []);
        var withheld = new List<string>();
        var accepted = new List<string>();
        foreach (var key in Keys) {
            if (!payload.TryGetValue(key, out var value) || value is not long[] read) continue;
            if (!kept.Lists.TryGetValue(key, out var keptIds) || keptIds is null) continue;
            var readSet = read.ToHashSet();
            if (keptIds.All(readSet.Contains)) {
                session.Candidates.Remove(key);
                continue;
            }
            // The candidate stays after acceptance, so a send Gillions did not take is accepted again on the next read.
            if (allLoaded && Seen(session, key, Hash(read), nowUtc) >= AcceptReads) {
                accepted.Add(key);
                continue;
            }
            payload.Remove(key);
            withheld.Add(Withheld(key));
        }
        return new([.. withheld], [.. accepted]);
    }

    // Counts one more read of the same shorter list, when it is at least AcceptSpacing after the last counted one. A
    // different shorter list starts the count again.
    private static int Seen(PortraitShrinkSession session, string key, string hash, DateTime nowUtc) {
        if (!session.Candidates.TryGetValue(key, out var candidate) || candidate.Hash != hash) {
            session.Candidates[key] = (hash, [nowUtc]);
            return 1;
        }
        if (nowUtc - candidate.Seen[^1] >= AcceptSpacing) candidate.Seen.Add(nowUtc);
        return candidate.Seen.Count;
    }

    internal static string Hash(long[] ids) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join(",", ids.Distinct().Order())))).ToLowerInvariant();

    // After Gillions accepted a Collections send: the portrait lists it carried become the kept ones. Lists the send left
    // out keep their kept copy; a new game version starts from this send alone.
    internal static PortraitKeptLists AfterAccepted(PortraitKeptLists? kept, string gameVersion, ReadOnlySpan<byte> payloadUtf8) {
        var next = new PortraitKeptLists { GameVersion = gameVersion };
        if (kept is not null && kept.GameVersion == gameVersion)
            foreach (var pair in kept.Lists) next.Lists[pair.Key] = pair.Value;
        var reader = new Utf8JsonReader(payloadUtf8);
        using var document = JsonDocument.ParseValue(ref reader);
        foreach (var key in Keys) {
            if (!document.RootElement.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array) continue;
            next.Lists[key] = list.EnumerateArray().Select(id => id.GetInt64()).ToArray();
        }
        return next;
    }
}
