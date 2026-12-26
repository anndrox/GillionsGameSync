using System;
using System.Collections.Generic;

namespace GillionsGameSync;

// Testing 0.0.129.8, diagnostics only (PP 12-24 ruling, replacing the login load watch): some game memory has no owner. MirageManager's
// 20 glamour plates, each of AgentFateProgress's three Shared FATE tabs and each saddlebag container carry no character id, so after a
// character switch they might still hold the previous character's data. Nobody has seen that in the game. Until the owner's
// two-character check answers it, Game Sync only MEASURES: it holds nothing back, saves nothing differently and shows no hint of its
// own; plates, Shared FATEs and saddlebags are read and sent as before (the plates and Shared FATEs as in Stable 1.0.31.25). No read,
// send or store calls this file.
//
// PP 12-24 (REVIEW-3): the measure is built from exactly the data the real read would send at that moment, not from a view of its
// own. LoginLoadKeys takes the read's rules (what it leaves out, what it replaces, when it sends nothing at all), and
// LoginLoadReadModelTests runs a copy of each read and the key on the same made-up memory: the key changes exactly when the sent data
// changes (tests/login-load-wiring-test.py checks that the copies are the reads' own text).
//
// For each part (the plates, each FATE tab, each saddlebag page) the measure gives fixed facts, never content, names or ids:
//   - at a login's first frame: how the login started (the first login of this plugin session, a switch, a relog, or a plugin
//     load while logged in); whether the previous login left data in the part; and whether the part would send nothing ("empty";
//     for a saddlebag page "not_loaded": the stored copy is sent), an empty page ("loaded_empty": it replaces the stored copy only by the rules in EmptyContainerReads.cs),
//     or data equal to or different from what the previous login left, or unknown (no previous login seen);
//   - at each of the part's first three changes in that login: the change's number, after how many openings of its window, and
//     its state then, by the same words.
// "Equal" compares a key of the data (Mix): an empty part is never "equal". The parts of one window change in the same frame or not:
// that says whether the Shared FATE tabs and the saddlebag pages come together.
// Observed every frame on the framework thread; a content id is only compared, never kept past the next login, shown or sent.
internal enum LoginStart : byte { None, First, Switch, Relog, PluginLoad }
internal enum LoginLikeness : byte { Empty, LoadedEmpty, Equal, Different, Unknown }

// What one part would send now: nothing, an empty list (only a loaded saddlebag page with no row), or data (by its key).
internal readonly record struct LoginPartKey(byte Kind, ulong Hash) {
    internal static readonly LoginPartKey Nothing = new(0, 0);
    internal static readonly LoginPartKey SentEmpty = new(1, 0);
    internal static LoginPartKey Data(ulong hash) => new(2, hash);
    internal bool HasData => Kind == 2;
}

internal sealed class LoginLoadMeasure {
    // PP 12-24 (REVIEW-3 5): the first three changes per login, so a part that is cleared and then filled shows both.
    internal const int ChangesLogged = 3;
    private bool started, lastSignal, previousKnown;
    private ulong contentId, previousCharacter;
    private LoginPartKey lastKey, previousKey;
    private int openings, changes;

    internal LoginStart Start { get; private set; }
    internal LoginLikeness AtStart { get; private set; }
    // Whether a previous login was seen, and whether it left data in this part.
    internal bool PreviousKnown => previousKnown;
    internal bool PreviousLeftData => previousKnown && previousKey.HasData;
    // The number of the latest change in this login (0: none yet), and the openings of the part's window before it.
    internal int Change => changes;
    internal int OpeningsBeforeChange { get; private set; }
    internal bool Changed => changes > 0;
    internal LoginLikeness Now => contentId == 0 ? LoginLikeness.Unknown : Compare(lastKey);

    // True at the frame of each of the part's first three changes in this login, for the character on screen.
    internal bool Observe(ulong currentContentId, bool signal, LoginPartKey key) {
        if (!started || currentContentId != contentId) {
            var first = !started;
            if (started && contentId != 0) { previousCharacter = contentId; previousKey = lastKey; previousKnown = true; }
            started = true; contentId = currentContentId; lastKey = key; lastSignal = signal;
            changes = 0; openings = 0; OpeningsBeforeChange = 0;
            if (currentContentId == 0) { Start = LoginStart.None; return false; }
            Start = first ? LoginStart.PluginLoad : !previousKnown ? LoginStart.First
                : currentContentId == previousCharacter ? LoginStart.Relog : LoginStart.Switch;
            AtStart = Compare(key);
            return false;
        }
        if (contentId == 0) { lastKey = key; lastSignal = signal; return false; }
        if (!lastSignal && signal) openings++;
        var changed = key != lastKey;
        lastKey = key; lastSignal = signal;
        if (!changed || changes >= ChangesLogged) return false;
        changes++; OpeningsBeforeChange = openings;
        return true;
    }

    private LoginLikeness Compare(LoginPartKey key) => key.Kind switch {
        0 => LoginLikeness.Empty,
        1 => LoginLikeness.LoadedEmpty,
        _ => !previousKnown ? LoginLikeness.Unknown : previousKey == key ? LoginLikeness.Equal : LoginLikeness.Different,
    };

    // FNV-1a over the values read, so the measure compares data without keeping it.
    internal const ulong Seed = 14695981039346656037UL;
    internal static ulong Mix(ulong hash, ulong value) {
        for (var i = 0; i < 8; i++) { hash ^= (byte)(value >> (i * 8)); hash *= 1099511628211UL; }
        return hash;
    }
}

// One Shared FATE zone and one container slot as the game holds them (copied from memory by the probes).
internal readonly record struct FateZoneRaw(uint TerritoryTypeId, byte CurrentRank, byte MaxRank, ushort FateProgress, ushort NeededFates);
internal readonly record struct BagSlotRaw(uint ItemId, int Quantity, bool IsSymbolic, bool HighQuality);

// PP 12-24 (REVIEW-3): the keys, by each read's own rules.
internal static class LoginLoadKeys {
    internal const int Plates = 20, PlateSlots = 12;

    // The glamour plates as GlamourPlateCollector.Read sends them: every slot with an item, with its plate, slot, item and both dyes;
    // a slot without an item is left out with its dyes. No slot with an item: the read sends nothing. The game's loaded flag is not
    // looked at, as the read doesn't (it is logged as plates_loaded).
    internal static LoginPartKey PlatesKey(ReadOnlySpan<uint> itemIds, ReadOnlySpan<byte> stain0, ReadOnlySpan<byte> stain1) {
        var hash = LoginLoadMeasure.Seed;
        var any = false;
        for (var plateIndex = 0; plateIndex < Plates; plateIndex++) {
            for (var slotIndex = 0; slotIndex < PlateSlots; slotIndex++) {
                var at = plateIndex * PlateSlots + slotIndex;
                var itemId = itemIds[at];
                if (itemId == 0) continue;
                any = true;
                hash = LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(hash,
                    (ulong)plateIndex), (ulong)slotIndex), itemId), stain0[at]), stain1[at]);
            }
        }
        return any ? LoginPartKey.Data(hash) : LoginPartKey.Nothing;
    }

    // The Shared FATE tabs as SharedFateCollector.ReadComplete builds them: a zone with territory 0 is left out, the game's highest
    // rank is replaced by the tab's fixed one, and the zones keep their order. keys[i] is tab i's (nothing for a tab without a zone).
    // Returns whether the whole set would be sent, by the read's own rule (ProgressionSnapshotPolicy.BuildCompleteSharedFateSnapshot):
    // the read sends all three tabs or nothing. Allocates; the probe calls it only when the memory changed.
    internal static bool FateKeys(IReadOnlyList<FateZoneRaw[]> tabs, int tabCount, LoginPartKey[] keys) {
        var nativeTabs = new List<IReadOnlyCollection<SharedFateZoneProgress>>();
        Array.Fill(keys, LoginPartKey.Nothing);
        for (var position = 0; position < tabCount; position++) {
            var zones = new List<SharedFateZoneProgress>();
            foreach (var zone in tabs[position]) {
                if (zone.TerritoryTypeId == 0) continue;
                var maximumRank = ProgressionSnapshotPolicy.NormalizeSharedFateMaximumRank(position, zone.MaxRank);
                zones.Add(new SharedFateZoneProgress(zone.TerritoryTypeId, zone.CurrentRank, maximumRank, zone.FateProgress, zone.NeededFates));
            }
            nativeTabs.Add(zones);
            if (position < keys.Length) keys[position] = ZonesKey(zones);
        }
        return ProgressionSnapshotPolicy.BuildCompleteSharedFateSnapshot(nativeTabs) is not null;
    }

    private static LoginPartKey ZonesKey(List<SharedFateZoneProgress> zones) {
        if (zones.Count == 0) return LoginPartKey.Nothing;
        var hash = LoginLoadMeasure.Seed;
        for (var i = 0; i < zones.Count; i++) {
            var zone = zones[i];
            hash = LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(hash, (ulong)i), zone.TerritoryTypeId),
                (ulong)zone.Rank << 40 | (ulong)zone.MaxRank << 32 | (ulong)zone.CompletedFates << 16 | zone.NeededFates);
        }
        return LoginPartKey.Data(hash);
    }

    // A saddlebag page as NativeInventoryCollector.ReadAllContainers takes it. Not loaded: nothing is read, and the stored copy is sent
    // ("not_loaded"). Loaded with no row ("loaded_empty"): sent as empty only by the rules in EmptyContainerReads.cs. Otherwise every row
    // the read takes (an item, a quantity, not symbolic), with its slot, item, and NQ and HQ quantity.
    internal static LoginPartKey BagKey(bool loaded, ReadOnlySpan<BagSlotRaw> slots) {
        if (!loaded) return LoginPartKey.Nothing;
        var hash = LoginLoadMeasure.Seed;
        var any = false;
        for (var index = 0; index < slots.Length; index++) {
            var item = slots[index];
            if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) continue;
            any = true;
            hash = LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(hash, (ulong)index), item.ItemId),
                item.HighQuality ? 0 : (ulong)item.Quantity), item.HighQuality ? (ulong)item.Quantity : 0);
        }
        return any ? LoginPartKey.Data(hash) : LoginPartKey.SentEmpty;
    }
}

// One window's parts and the words for their states (by LoginLikeness; null: that state can't occur for this window).
internal sealed record LoginWindow(string Title, string[] Parts, LoginLoadMeasure[] Measures, string?[] Words);

internal static class NativeLoginLoads {
    internal const int FateTabs = 3;
    // InventoryObservationPolicy.CarriedLocations, in its order.
    internal static readonly string[] SaddlebagLocations = ["SaddleBag1", "SaddleBag2", "PremiumSaddleBag1", "PremiumSaddleBag2"];
    internal static readonly LoginLoadMeasure Plates = new();
    internal static readonly LoginLoadMeasure[] FateTabMeasures = [new(), new(), new()];
    internal static readonly LoginLoadMeasure[] SaddlebagMeasures = [new(), new(), new(), new()];
    internal static readonly string?[] PartWords = ["empty", null, "equal", "different", "unknown"];
    internal static readonly string?[] PageWords = ["not_loaded", "loaded_empty", "equal", "different", "unknown"];
    internal static readonly LoginWindow PlatesWindow = new("glamour plates", ["plates"], [Plates], PartWords);
    internal static readonly LoginWindow FateWindow = new("Shared FATE tabs", ["fate_tab1", "fate_tab2", "fate_tab3"], FateTabMeasures, PartWords);
    internal static readonly LoginWindow SaddlebagWindow = new("saddlebag pages", ["saddlebag1", "saddlebag2", "premiumsaddlebag1", "premiumsaddlebag2"],
        SaddlebagMeasures, PageWords);
    internal static readonly LoginWindow[] Windows = [PlatesWindow, FateWindow, SaddlebagWindow];
    internal static readonly string[] StartNames = ["login_first", "login_switch", "login_relog", "login_plugin_load"];
    internal static readonly string[] OpeningNames = ["change_before_opening", "change_after_first_opening", "change_after_later_opening"];
    // PP 12-24 (REVIEW-3 3): whether the whole Shared FATE set would be sent, at the login's first frame and at a change of its tabs.
    internal const string FateSetAtStart = "fate_set_start_sendable", FateSetNow = "fate_set_now_sendable";
    // The game's own plate flag at a plate change (the login flags entry has it as plates_loaded too).
    internal const string PlatesLoaded = "plates_loaded";
    // PP 12-24 (REVIEW-3 4): a login where nothing is measured, because the runtime isn't checked, says so; silence is no "nothing seen".
    internal const string Off = "login_measure_off_runtime";

    // Every fixed name the measure can give (SyncJournal.LoginFlagNames holds them all; plates_loaded is one of the loaded flags).
    internal static IEnumerable<string> Names() {
        foreach (var name in StartNames) yield return name;
        foreach (var name in OpeningNames) yield return name;
        yield return FateSetAtStart; yield return FateSetNow; yield return Off;
        foreach (var window in Windows) {
            foreach (var part in window.Parts) {
                foreach (var word in window.Words) if (word is not null) { yield return part + "_start_" + word; yield return part + "_now_" + word; }
                yield return part + "_previous_data";
                yield return part + "_previous_none";
                for (var n = 1; n <= LoginLoadMeasure.ChangesLogged; n++) yield return part + "_change_" + n;
            }
        }
    }

    private static void Start(List<(string Name, bool On)> flags, LoginStart start) {
        for (var i = 0; i < StartNames.Length; i++) flags.Add((StartNames[i], (int)start == i + 1));
    }

    private static void Likeness(List<(string Name, bool On)> flags, LoginWindow window, string part, string when, LoginLikeness likeness) {
        for (var i = 0; i < window.Words.Length; i++) if (window.Words[i] is { } word) flags.Add((part + "_" + when + "_" + word, (int)likeness == i));
    }

    // At a character's first frame (the login flags entry): how the login started, and each part's state then and what the previous
    // login left in it (both words off when no previous login was seen).
    internal static (string Name, bool On)[] StartFlags(bool fateSetSendable) {
        var flags = new List<(string Name, bool On)>();
        Start(flags, Plates.Start);
        foreach (var window in Windows) {
            for (var i = 0; i < window.Parts.Length; i++) {
                var measure = window.Measures[i];
                Likeness(flags, window, window.Parts[i], "start", measure.AtStart);
                flags.Add((window.Parts[i] + "_previous_data", measure.PreviousLeftData));
                flags.Add((window.Parts[i] + "_previous_none", measure.PreviousKnown && !measure.PreviousLeftData));
            }
        }
        flags.Add((FateSetAtStart, fateSetSendable));
        return flags.ToArray();
    }

    // At a frame where parts of one window change (each part's first three changes in this login): which changed in that frame
    // (changed[i]) and which of its changes that is, after how many openings, and the state of every part of that window now.
    internal static (string Name, bool On)[] ChangeFlags(LoginWindow window, ReadOnlySpan<bool> changed, params (string Name, bool On)[] extras) {
        var flags = new List<(string Name, bool On)>();
        var openings = 0;
        for (var i = 0; i < window.Measures.Length; i++) if (i < changed.Length && changed[i]) openings = Math.Max(openings, window.Measures[i].OpeningsBeforeChange);
        Start(flags, window.Measures.Length > 0 ? window.Measures[0].Start : LoginStart.None);
        for (var i = 0; i < OpeningNames.Length; i++) flags.Add((OpeningNames[i], Math.Min(openings, 2) == i));
        for (var i = 0; i < window.Measures.Length; i++) {
            var part = window.Parts[i];
            var on = i < changed.Length && changed[i];
            for (var n = 1; n <= LoginLoadMeasure.ChangesLogged; n++) flags.Add((part + "_change_" + n, on && window.Measures[i].Change == n));
            Likeness(flags, window, part, "now", window.Measures[i].Now);
        }
        flags.AddRange(extras);
        return flags.ToArray();
    }
}
