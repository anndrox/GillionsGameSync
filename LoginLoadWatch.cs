using System;
using System.Collections.Generic;

namespace GillionsGameSync;

// PP 12-24 (PC audit 3): some game memory has no owner: MirageManager's 20 glamour plates and AgentFateProgress's three Shared
// FATE tabs carry no character id and no loaded-for flag, so after a character switch they may still hold the previous
// character's data. Such data counts only once the game has loaded it again in this login: after a login, a character change or
// a plugin start, a read waits until the watch has seen, for this character,
//   - the data go from not there to there (key null, then a key), or
//   - the window open (plates: the glamour plate window; Shared FATEs: the Shared FATE window), then the data change.
// The opening must be one the watch saw: a window already open at the first frame of a character (or of the plugin) has to be
// opened again, so a plugin started after a switch from A to B never takes A's data in memory for B's.
// Data equal to what was last seen under the previous character in this plugin session never counts, however it arrived: a slow
// answer after a switch leaves the old data in memory. When no other character was seen in between (a plugin started
// mid-login, or the same character back after a logout), time counts too: data loaded SettleMilliseconds after an opening the
// watch saw, open or closed by then, is this character's; and the same character back with the data it had when it was fresh
// is fresh again at once (PP 12-24, the relog). The key is null when there is nothing loaded to read (plates:
// GlamourPlatesLoaded off, or every plate empty), so every rule needs the game's loaded flag where it has one. Two characters
// with the same Shared FATE progress stay stale: fine.
// Until then the section is withheld as not loaded (NativeLoginLoads.Withheld) and Gillions keeps what it had: stale, never
// another character's. Observed every frame on the framework thread; a content id is only compared, never shown or sent.
internal sealed class LoginLoadWatch {
    internal const long SettleMilliseconds = 10000;
    private bool started, lastSignal, signalRose, fresh, hadCharacter;
    private ulong contentId, previousCharacter;
    private ulong? lastKey, characterKey, previousKey, previousFreshKey;
    private long roseAt;

    // nowMilliseconds: Environment.TickCount64.
    internal void Observe(ulong currentContentId, bool signal, ulong? key, long nowMilliseconds) {
        if (!started || currentContentId != contentId) {
            if (started && contentId != 0) {
                hadCharacter = true; previousCharacter = contentId; previousKey = characterKey;
                previousFreshKey = fresh ? lastKey : null; // what this character had when it left, if it was its own
            }
            started = true; contentId = currentContentId; lastSignal = signal; lastKey = key; signalRose = false; fresh = false;
            characterKey = currentContentId == 0 ? null : key;
            return;
        }
        if (contentId == 0) return;
        var otherCharacter = hadCharacter && previousCharacter != contentId;
        if (!lastSignal && signal) { signalRose = true; roseAt = nowMilliseconds; }
        if (key is null) fresh = false;
        else if (otherCharacter && key == previousKey) fresh = false;
        else if (lastKey is null) fresh = true;
        else if (signalRose && key != lastKey) fresh = true;
        else if (!otherCharacter && hadCharacter && key == previousFreshKey) fresh = true;
        else if (!otherCharacter && signalRose && nowMilliseconds - roseAt >= SettleMilliseconds) fresh = true;
        if (key is not null) characterKey = key;
        lastSignal = signal; lastKey = key;
    }

    // The data just read (its key) was loaded for this character in this login, and is what the watch saw last. (fresh is false
    // before the first frame, while logged out and while there is no data: Observe clears it in each.)
    internal bool Fresh(ulong? key) => fresh && key == lastKey;

    // Diagnostics only (no content id, no data): the owner's two-character check reads these.
    internal bool HoldsPrevious => contentId != 0 && hadCharacter && previousCharacter != contentId && lastKey is not null && lastKey == previousKey;
    internal bool IsFresh => fresh;
    internal string State => !started ? "not observed" : contentId == 0 ? "logged out"
        : $"signal={(lastSignal ? "on" : "off")}, rose={(signalRose ? "yes" : "no")}, data={(lastKey is null ? "none" : "present")}, "
          + $"previous character's={(HoldsPrevious ? "yes" : "no")}, fresh={(fresh ? "yes" : "no")}";

    // FNV-1a over the values read, so the watch and the read compare the same data without keeping it.
    internal const ulong Seed = 14695981039346656037UL;
    internal static ulong Mix(ulong hash, ulong value) {
        for (var i = 0; i < 8; i++) { hash ^= (byte)(value >> (i * 8)); hash *= 1099511628211UL; }
        return hash;
    }
}

// PP 12-24 (PC audit 3): a saddlebag container may stay loaded across a character change with the previous character's items.
// After a change, a non-empty saddlebag equal to the one last seen under the previous character in this plugin session is read as
// not loaded (so it is neither remembered in the new character's carried store nor sent) until it differs once. Nothing waits at
// an ordinary login, a relog to the same character or a plugin start. Framework thread only (inventory reads).
internal sealed class CarriedCharacterGuard {
    private ulong character, previousCharacter;
    private Dictionary<string, ulong> seen = new(StringComparer.Ordinal), previous = new(StringComparer.Ordinal);
    private readonly HashSet<string> differed = new(StringComparer.Ordinal), held = new(StringComparer.Ordinal);

    // True when this loaded read of a carried container may be remembered and sent.
    internal bool Accept(ulong contentId, string location, ulong key, bool empty) {
        if (contentId == 0) return false;
        if (contentId != character) {
            if (character != 0) { previousCharacter = character; previous = seen; seen = new(StringComparer.Ordinal); }
            character = contentId; differed.Clear(); held.Clear();
        }
        seen[location] = key;
        // After a change previousCharacter is the character before this one (never this one); 0 until the first change.
        var other = previousCharacter != 0 && previous.ContainsKey(location);
        if (other && !empty && previous[location] == key && !differed.Contains(location)) { held.Add(location); return false; }
        if (other) differed.Add(location);
        held.Remove(location);
        return true;
    }

    internal static ulong Key(IEnumerable<InventoryRow> rows) {
        var hash = LoginLoadWatch.Seed;
        foreach (var row in rows) hash = LoginLoadWatch.Mix(LoginLoadWatch.Mix(LoginLoadWatch.Mix(hash, row.ItemId), (ulong)row.Quantity), (ulong)row.HqQuantity);
        return hash;
    }

    internal bool Holding => held.Count > 0;
    internal string State => held.Count == 0 ? "none held" : "held: " + string.Join(", ", held);
}

internal static class NativeLoginLoads {
    internal static readonly LoginLoadWatch Plates = new(), SharedFates = new();
    internal static readonly CarriedCharacterGuard Saddlebags = new();
    internal const string Source = "LoginLoad";
    // The withheld entry: "glamour_plates:NotLoaded:LoginLoad". SyncSectionReport keeps the wire reason not_opened and adds the
    // window's sentence (PlatesStep, SharedFatesStep).
    internal static string Withheld(string resource) => resource + ":" + nameof(NativeAvailability.NotLoaded) + ":" + Source;
    internal static bool IsLoginLoad(string entry) => entry.EndsWith(":" + nameof(NativeAvailability.NotLoaded) + ":" + Source, StringComparison.Ordinal);
    // The watch and guard as fixed flag names (Testing 0.0.129.8's login flags entry, SyncJournal.LoginFlagNames).
    internal static (string Name, bool On)[] Flags() => [
        ("plates_previous_character", Plates.HoldsPrevious), ("plates_fresh", Plates.IsFresh),
        ("fates_previous_character", SharedFates.HoldsPrevious), ("fates_fresh", SharedFates.IsFresh), ("saddlebags_held", Saddlebags.Holding)];
    internal static string Describe() => $"Login load watch: glamour plates {Plates.State}; Shared FATEs {SharedFates.State}; saddlebags {Saddlebags.State}.";
}
