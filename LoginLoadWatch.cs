using System;
using System.Collections.Generic;

namespace GillionsGameSync;

// PP 12-24 (PC audit 3; the PC's review of f1faae27, findings 1-5): some game memory has no owner. MirageManager's 20 glamour
// plates, each of AgentFateProgress's three Shared FATE tabs and each saddlebag container carry no character id, so after a
// character switch they may still hold the previous character's data. One watch per part (the plates; each FATE tab; each
// saddlebag container) decides whether the data on screen is this character's. "An older state is better than a wrong one":
// when it is not clear, nothing is sent or stored for that part and Gillions keeps what it had.
//
// The watch remembers, for this plugin session, whose each set of data is: the character it was first in memory for. That is
// the character on screen when it was loaded, the character that left it in memory at a switch (kept across that character's
// relog), or, for data that arrives while logged out, the character that just logged out (finding 4). Data already there at the
// plugin's first frame has no known owner until a switch.
// The data counts for the character on screen when, in this order:
//   1. it is the set that last counted for this character in this plugin session (its own data, unchanged: finding 5);
//   2. never while it is another character's;
//   3. it appeared in this login (no data, then data), or changed after an opening of the window the watch saw;
//   4. an opening the watch saw is SettleMilliseconds old, open or closed by then, with the same data, and the data is this
//      character's, or has no known owner while no other character is known: none seen in this plugin session and none in this
//      PC's settings (OtherKnownOnThisPc). A player with one character is never stuck after a plugin reload; with two, data of
//      unknown owner never counts by time, since after a reload it may be the other character's with a slow answer (finding 2).
// A window already open at the first frame of a character (or of the plugin) has to be opened again. The key is null when there
// is nothing loaded to read, so every rule needs the game's loaded flag where it has one. Two characters with the same data in a
// part keep the second stale for that part in this plugin session, until it changes or loads again.
// Observed every frame on the framework thread; a content id is only compared, never shown or sent.
internal sealed class LoginLoadWatch {
    internal const long SettleMilliseconds = 10000;
    // What one plugin session remembers. Past a bound that memory starts again: a forgotten set has no known owner, and that
    // never counts by time while another character is known (stale, never another's).
    internal const int KeysMax = 256, CharactersMax = 64;
    private bool started, lastSignal, signalRose, fresh;
    private ulong contentId, lastCharacter;
    private ulong? lastKey;
    private long roseAt;
    private readonly Dictionary<ulong, ulong> owners = new();
    private readonly Dictionary<ulong, ulong> freshKeys = new();
    private readonly HashSet<ulong> characters = new();
    private Func<ulong, bool> otherKnown = static _ => false;

    // Set by the plugin: whether this PC's settings know a character other than the given one.
    internal Func<ulong, bool> OtherKnownOnThisPc { set => otherKnown = value ?? (static _ => false); }

    // nowMilliseconds: Environment.TickCount64. True when, for the character on screen, the data differs from the last frame's.
    internal bool Observe(ulong currentContentId, bool signal, ulong? key, long nowMilliseconds) {
        if (!started || currentContentId != contentId) {
            if (started && contentId != 0) {
                lastCharacter = contentId;
                if (lastKey is { } left) Own(left, contentId); // what a character leaves in memory is never the next one's
            }
            started = true; contentId = currentContentId; lastSignal = signal; lastKey = key; signalRose = false; fresh = false;
            if (currentContentId != 0) Remember(currentContentId);
            else if (key is { } outKey && lastCharacter != 0) Own(outKey, lastCharacter);
            return false;
        }
        if (contentId == 0) {
            // Logged out: data that arrives now is the answer to the character that just left (finding 4).
            if (key is { } late && lastCharacter != 0) Own(late, lastCharacter);
            lastSignal = signal; lastKey = key;
            return false;
        }
        var changed = key != lastKey;
        if (!lastSignal && signal) { signalRose = true; roseAt = nowMilliseconds; }
        if (key is not { } k) fresh = false;
        else if (freshKeys.TryGetValue(contentId, out var mine) && mine == k) fresh = true;
        else if (owners.TryGetValue(k, out var owner) && owner != contentId) fresh = false;
        else if (lastKey is null) fresh = true;
        else if (signalRose && changed) fresh = true;
        else if (signalRose && nowMilliseconds - roseAt >= SettleMilliseconds && (owners.ContainsKey(k) || !OtherCharacter())) fresh = true;
        if (fresh && key is { } counted) {
            Own(counted, contentId);
            if (!freshKeys.ContainsKey(contentId) && freshKeys.Count >= CharactersMax) freshKeys.Clear();
            freshKeys[contentId] = counted;
        }
        lastSignal = signal; lastKey = key;
        return changed;
    }

    private void Own(ulong key, ulong character) {
        if (owners.ContainsKey(key)) return;
        if (owners.Count >= KeysMax) owners.Clear();
        owners[key] = character;
    }

    private void Remember(ulong character) {
        if (characters.Count >= CharactersMax && !characters.Contains(character)) characters.Clear();
        characters.Add(character);
    }

    private bool OtherCharacter() {
        foreach (var character in characters) if (character != contentId) return true;
        return otherKnown(contentId);
    }

    // The data just read (its key) counts for this character, and is what the watch saw last. (fresh is false before the first
    // frame, while logged out and while there is no data: Observe clears it in each.)
    internal bool Fresh(ulong? key) => fresh && key == lastKey;

    // Diagnostics only (no content id, no data): the owner's two-character check reads these.
    internal bool HoldsPrevious => contentId != 0 && lastKey is { } k && owners.TryGetValue(k, out var owner) && owner != contentId;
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

internal static class NativeLoginLoads {
    internal const int FateTabs = 3;
    // InventoryObservationPolicy.CarriedLocations, in its order.
    internal static readonly string[] SaddlebagLocations = ["SaddleBag1", "SaddleBag2", "PremiumSaddleBag1", "PremiumSaddleBag2"];
    internal static readonly LoginLoadWatch Plates = new();
    internal static readonly LoginLoadWatch[] FateTabWatches = [new(), new(), new()];
    internal static readonly LoginLoadWatch[] SaddlebagWatches = [new(), new(), new(), new()];
    private static readonly HashSet<string> heldSaddlebags = new(StringComparer.Ordinal);
    internal const string Source = "LoginLoad";

    internal static Func<ulong, bool> OtherKnownOnThisPc {
        set {
            Plates.OtherKnownOnThisPc = value;
            foreach (var watch in FateTabWatches) watch.OtherKnownOnThisPc = value;
            foreach (var watch in SaddlebagWatches) watch.OtherKnownOnThisPc = value;
        }
    }

    // The Shared FATE set counts only when every tab with data counts, and one has data (PC finding 3: one new tab is not the set).
    internal static bool SharedFatesFresh(ReadOnlySpan<ulong?> tabs) {
        var any = false;
        for (var i = 0; i < FateTabs; i++) {
            var key = i < tabs.Length ? tabs[i] : null;
            if (key is null) continue;
            any = true;
            if (!FateTabWatches[i].Fresh(key)) return false;
        }
        return any;
    }

    internal static LoginLoadWatch? SaddlebagWatch(string location) {
        var index = Array.IndexOf(SaddlebagLocations, location);
        return index < 0 ? null : SaddlebagWatches[index];
    }

    // PP 12-24 (PC finding 1): a loaded saddlebag container is taken only when its watch counts it for this character, or when it
    // equals this character's own stored copy (nothing new for Gillions then). Otherwise it is read as not loaded: neither stored
    // in this character's carried store nor sent, and the stored copy goes out as before. Framework thread only.
    internal static bool AcceptSaddlebag(string location, ulong? key, IReadOnlyList<InventoryRow> rows, InventoryContainerObservation? stored) {
        var accepted = SaddlebagWatch(location)?.Fresh(key) == true || SameAsStored(rows, stored);
        if (accepted) heldSaddlebags.Remove(location); else heldSaddlebags.Add(location);
        return accepted;
    }

    // The rows read equal the stored copy: same items, quantities and HQ quantities, in the same order.
    internal static bool SameAsStored(IReadOnlyList<InventoryRow> rows, InventoryContainerObservation? stored) {
        if (stored?.Items is not { } items || items.Count != rows.Count) return false;
        for (var i = 0; i < rows.Count; i++) {
            var item = items[i];
            if (item is null || item.ItemId != rows[i].ItemId || item.Quantity != rows[i].Quantity || item.HqQuantity != rows[i].HqQuantity) return false;
        }
        return true;
    }

    internal static bool SaddlebagsHeld => heldSaddlebags.Count > 0;

    // The withheld entry: "glamour_plates:NotLoaded:LoginLoad". SyncSectionReport keeps the wire reason not_opened and adds the
    // window's sentence (PlatesStep, SharedFatesStep).
    internal static string Withheld(string resource) => resource + ":" + nameof(NativeAvailability.NotLoaded) + ":" + Source;
    internal static bool IsLoginLoad(string entry) => entry.EndsWith(":" + nameof(NativeAvailability.NotLoaded) + ":" + Source, StringComparison.Ordinal);

    // The watches as fixed flag names (Testing 0.0.129.8's login flags entry, SyncJournal.LoginFlagNames). At a character's first
    // frame, "previous_character" says the part still holds what the character before left in memory: it survived the switch.
    internal static (string Name, bool On)[] Flags() {
        var flags = new List<(string Name, bool On)> { ("plates_previous_character", Plates.HoldsPrevious), ("plates_fresh", Plates.IsFresh) };
        for (var i = 0; i < FateTabs; i++) {
            flags.Add(($"fate_tab{i + 1}_previous_character", FateTabWatches[i].HoldsPrevious));
            flags.Add(($"fate_tab{i + 1}_fresh", FateTabWatches[i].IsFresh));
        }
        for (var i = 0; i < SaddlebagLocations.Length; i++)
            flags.Add(($"{SaddlebagLocations[i].ToLowerInvariant()}_previous_character", SaddlebagWatches[i].HoldsPrevious));
        flags.Add(("saddlebags_held", SaddlebagsHeld));
        return flags.ToArray();
    }

    // Diagnostics only (PP 12-24: do the FATE tabs fill together?): at a login's first Shared FATE change, which tabs changed in
    // that frame and which have data. Fixed flag names.
    internal static (string Name, bool On)[] FateChangeFlags(ReadOnlySpan<bool> changed, ReadOnlySpan<ulong?> tabs) {
        var flags = new (string Name, bool On)[2 * FateTabs];
        for (var i = 0; i < FateTabs; i++) {
            flags[2 * i] = ($"fate_tab{i + 1}_changed", i < changed.Length && changed[i]);
            flags[2 * i + 1] = ($"fate_tab{i + 1}_filled", i < tabs.Length && tabs[i] is not null);
        }
        return flags;
    }

    internal static string Describe() =>
        $"Login load watch: glamour plates {Plates.State}; Shared FATE tabs {string.Join(" | ", Array.ConvertAll(FateTabWatches, watch => watch.State))}; "
        + $"saddlebags {string.Join(" | ", Array.ConvertAll(SaddlebagWatches, watch => watch.State))}; {(SaddlebagsHeld ? "a saddlebag held back" : "no saddlebag held back")}.";
}
