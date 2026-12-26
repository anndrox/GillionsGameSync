using System.Text;
using System.Text.Json;
using GillionsGameSync;

// Portrait lists never shrink (PP 12-22). Ids are public BannerCondition rows from the 2026.11.25 game data (767 is the
// Pelupelu Framer's Kit's condition); they are catalog examples, never a real character's ownership.
internal static class PortraitShrinkGuardTests {
    internal static void Run() {
        var checks = 0;
        void Check(bool value, string why) { checks++; if (!value) throw new Exception("Portrait shrink guard: " + why); }
        const string version = "2026.11.25.0000.0000", character = "100";
        var t0 = new DateTime(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc);
        long[] whole = [156, 185, 767], early = [156, 185];
        Dictionary<string, object> Payload(long[] conditions) => new(StringComparer.Ordinal) {
            ["character"] = new { name = "Fixture" }, ["complete"] = true, ["mounts"] = new long[] { 7 },
            ["portraitConditions"] = conditions, ["portraitBackgrounds"] = new long[] { 269 },
        };
        byte[] Json(Dictionary<string, object> payload) => JsonSerializer.SerializeToUtf8Bytes(payload);
        // A list as sent or kept, or null when it is not there: a missing list fails its named check, never a lookup.
        long[]? Sent(Dictionary<string, object> payload, string key) => payload.TryGetValue(key, out var value) ? value as long[] : null;
        long[]? KeptList(PortraitKeptLists lists, string key) => lists.Lists.TryGetValue(key, out var value) ? value : null;
        var kept = PortraitShrinkGuard.AfterAccepted(null, version, Json(Payload(whole)));
        Check(kept.GameVersion == version && KeptList(kept, "portraitConditions")?.SequenceEqual(whole) == true && KeptList(kept, "portraitBackgrounds")?.SequenceEqual([269L]) == true
            && !kept.Lists.ContainsKey("mounts"), "an accepted send keeps its portrait lists, and only those");

        // 1. An early short read is held: left out and named, the other lists still go.
        var session = new PortraitShrinkSession();
        var payload = Payload(early);
        var result = PortraitShrinkGuard.Apply(payload, kept, character, version, allLoaded: true, t0, session);
        Check(!payload.ContainsKey("portraitConditions") && payload.ContainsKey("portraitBackgrounds") && payload.ContainsKey("mounts"),
            "a shorter portraitConditions is left out, the rest is sent");
        Check(result.Withheld.SequenceEqual(["collectibles.portraitConditions:NotLoaded:PortraitShrunk:"]) && result.AcceptedShorter.Length == 0,
            "the left-out list is named with source PortraitShrunk");
        var statuses = SyncSectionReport.Build(["collectibles"], new HashSet<string>(StringComparer.Ordinal) { "collectibles" }, result.Withheld,
            new Dictionary<string, SyncSectionPark>(), t0, new Dictionary<string, DateTime>());
        Check(statuses.Single().Reason == SyncSectionReport.ListsNotReady && statuses.Single().Lists.Single() is { Key: "portraitConditions", Source: "PortraitShrunk", Row: null },
            "the section status says portrait conditions were held back");

        // 2. A whole read after it is sent, and clears the candidate.
        payload = Payload(whole);
        result = PortraitShrinkGuard.Apply(payload, kept, character, version, true, t0.AddMinutes(5), session);
        Check(Sent(payload, "portraitConditions")?.SequenceEqual(whole) == true && result.Withheld.Length == 0, "a whole read is sent");
        Check(session.Candidates.Count == 0, "a whole read forgets the shorter one");
        payload = Payload([767, 185, 156, 999]);
        Check(PortraitShrinkGuard.Apply(payload, kept, character, version, true, t0.AddMinutes(6), session).Withheld.Length == 0
            && payload.ContainsKey("portraitConditions"), "a longer read, in any order, is sent");

        // 3. A genuinely shorter list is accepted in the end: the same list, 3 reads at least 10 minutes apart, all loaded.
        session = new PortraitShrinkSession();
        bool Held(DateTime at, bool allLoaded = true, long[]? read = null) {
            var p = Payload(read ?? early);
            var r = PortraitShrinkGuard.Apply(p, kept, character, version, allLoaded, at, session);
            return !p.ContainsKey("portraitConditions") && r.Withheld.Length == 1 && r.AcceptedShorter.Length == 0;
        }
        Check(Held(t0), "first shorter read held");
        Check(Held(t0.AddMinutes(9)), "a read under 10 minutes later does not count");
        Check(Held(t0.AddMinutes(10)), "second counted read held");
        Check(Held(t0.AddMinutes(25), allLoaded: false), "a read with another list not loaded is held and does not count");
        Check(Held(t0.AddMinutes(19)), "a read 9 minutes after the last counted one does not count");
        payload = Payload(early);
        result = PortraitShrinkGuard.Apply(payload, kept, character, version, true, t0.AddMinutes(20), session);
        Check(Sent(payload, "portraitConditions")?.SequenceEqual(early) == true && result.AcceptedShorter.SequenceEqual(["portraitConditions"])
            && result.Withheld.Length == 0, "the third counted read, 10 minutes after the second, is accepted");
        payload = Payload(early);
        Check(PortraitShrinkGuard.Apply(payload, kept, character, version, true, t0.AddMinutes(21), session).AcceptedShorter.Length == 1
            && payload.ContainsKey("portraitConditions"), "until Gillions takes it, the accepted shorter list stays accepted");
        var replaced = PortraitShrinkGuard.AfterAccepted(kept, version, Json(Payload(early)));
        Check(KeptList(replaced, "portraitConditions")?.SequenceEqual(early) == true && KeptList(replaced, "portraitBackgrounds")?.SequenceEqual([269L]) == true,
            "once Gillions accepts it, the shorter list replaces the kept one");
        payload = Payload(early);
        Check(PortraitShrinkGuard.Apply(payload, replaced, character, version, true, t0.AddMinutes(22), new PortraitShrinkSession()).Withheld.Length == 0,
            "after replacement the shorter list is whole");
        session = new PortraitShrinkSession();
        Check(Held(t0) && Held(t0.AddMinutes(10)) && Held(t0.AddMinutes(20), read: [156]), "a different shorter list starts the count again");

        // 4. A character switch: another character's reads never count toward this one, and a switch starts a new count.
        session = new PortraitShrinkSession();
        Check(Held(t0) && Held(t0.AddMinutes(10)), "two counted reads for character 100");
        var other = Payload(early);
        PortraitShrinkGuard.Apply(other, kept, "200", version, true, t0.AddMinutes(15), session);
        Check(session.Character == "200" && session.Candidates.Count <= 1, "a switch to character 200 starts its own session");
        Check(Held(t0.AddMinutes(20)), "back on character 100, the count started again: the third read is held");
        Check(PortraitShrinkGuard.Apply(Payload(early), null, "200", version, true, t0, new PortraitShrinkSession()).Withheld.Length == 0,
            "a character with no kept lists sends as read");
        Check(PortraitShrinkGuard.Apply(Payload(early), kept, "", version, true, t0, new PortraitShrinkSession()).Withheld.Length == 0
            && PortraitShrinkGuard.Apply(Payload(early), kept, character, "", true, t0, new PortraitShrinkSession()).Withheld.Length == 0,
            "no character or no game version never holds");
        var versionless = new PortraitKeptLists { GameVersion = "", Lists = { ["portraitConditions"] = whole } };
        Check(PortraitShrinkGuard.Apply(Payload(early), versionless, character, "", true, t0, new PortraitShrinkSession()).Withheld.Length == 0,
            "an unknown game version never holds, even against lists kept without one");

        // 5. A game version change: kept lists from another version are not compared, and the next accepted send starts fresh.
        const string next = "2026.12.20.0000.0000";
        payload = Payload(early);
        Check(PortraitShrinkGuard.Apply(payload, kept, character, next, true, t0, new PortraitShrinkSession()).Withheld.Length == 0
            && payload.ContainsKey("portraitConditions"), "a new game version sends as read");
        var fresh = PortraitShrinkGuard.AfterAccepted(kept, next, Json(new Dictionary<string, object> { ["portraitConditions"] = early }));
        Check(fresh.GameVersion == next && fresh.Lists.Count == 1 && KeptList(fresh, "portraitConditions")?.SequenceEqual(early) == true,
            "a new game version keeps only what was accepted under it");
        var sameVersion = PortraitShrinkGuard.AfterAccepted(kept, version, Json(new Dictionary<string, object> { ["portraitConditions"] = whole }));
        Check(KeptList(sameVersion, "portraitBackgrounds")?.SequenceEqual([269L]) == true, "a send that left a list out keeps that list's kept copy");
        PortraitKeptLists? nullList;
        try { nullList = PortraitShrinkGuard.AfterAccepted(kept, version, Encoding.UTF8.GetBytes("{\"portraitConditions\":null,\"portraitPoses\":{}}")); }
        catch (InvalidOperationException) { nullList = null; }
        Check(nullList is not null && KeptList(nullList, "portraitConditions")?.SequenceEqual(whole) == true && KeptList(nullList, "portraitPoses") is null,
            "a portrait key that is not an array changes no kept list");

        // Every portrait list is guarded, and nothing else is.
        foreach (var key in PortraitShrinkGuard.Keys) {
            var k = new PortraitKeptLists { GameVersion = version, Lists = { [key] = [1, 2] } };
            var p = new Dictionary<string, object>(StringComparer.Ordinal) { [key] = new long[] { 1 } };
            Check(PortraitShrinkGuard.Apply(p, k, character, version, true, t0, new PortraitShrinkSession()).Withheld.Single().Contains(key) && !p.ContainsKey(key),
                key + " is guarded");
        }
        Check(PortraitShrinkGuard.Keys.Length == 6 && PortraitShrinkGuard.Keys.All(key => key.StartsWith("portrait", StringComparison.Ordinal)), "six portrait lists");
        var mountsKept = new PortraitKeptLists { GameVersion = version, Lists = { ["mounts"] = [7, 8] } };
        var mountsPayload = new Dictionary<string, object>(StringComparer.Ordinal) { ["mounts"] = new long[] { 7 } };
        Check(PortraitShrinkGuard.Apply(mountsPayload, mountsKept, character, version, true, t0, new PortraitShrinkSession()).Withheld.Length == 0
            && mountsPayload.ContainsKey("mounts"), "a non-portrait list is never held");
        Check(PortraitShrinkGuard.Hash([3, 1, 2, 2]) == PortraitShrinkGuard.Hash([1, 2, 3]), "the same list in another order is the same list");
        Console.WriteLine($"Portrait shrink guard: {checks} checks passed.");
    }
}
