using System;
using System.Collections.Generic;

namespace GillionsGameSync;

// Testing 0.0.129.8, diagnostics only (PP 12-24 ruling, replacing the login load watch): some game memory has no owner. MirageManager's
// 20 glamour plates, each of AgentFateProgress's three Shared FATE tabs and each saddlebag container carry no character id, so after a
// character switch they might still hold the previous character's data. Nobody has seen that in the game. Until the owner's
// two-character check answers it, Game Sync only MEASURES: it holds nothing back, saves nothing differently and shows no hint of its
// own; plates, Shared FATEs and saddlebags are read and sent exactly as in Stable 1.0.31.25. No read, send or store calls this file.
//
// For each part (the plates, each FATE tab, each saddlebag page) the measure gives fixed facts, never content, names or ids:
//   - at a login's first frame: how the login started (the first login of this plugin session, a switch, a relog, or a plugin
//     load while logged in), and whether the part is empty, equal to or different from what the previous login left in memory,
//     or unknown (no previous login seen);
//   - at the part's first change in that login: after how many openings of its window, and its state then, by the same words.
// "Equal" compares a key of the data (Mix): an empty part is "empty", never "equal". The parts of one window change in the same
// frame or not: that says whether the Shared FATE tabs and the saddlebag pages come together.
// Observed every frame on the framework thread; a content id is only compared, never kept past the next login, shown or sent.
internal enum LoginStart : byte { None, First, Switch, Relog, PluginLoad }
internal enum LoginLikeness : byte { Empty, Equal, Different, Unknown }

internal sealed class LoginLoadMeasure {
    private bool started, lastSignal, changeSeen, previousKnown;
    private ulong contentId, previousCharacter;
    private ulong? lastKey, previousKey;
    private int openings;

    internal LoginStart Start { get; private set; }
    internal LoginLikeness AtStart { get; private set; }
    // The openings of the part's window in this login before its first change (meaningful once Changed is true).
    internal int OpeningsBeforeChange { get; private set; }
    internal bool Changed => changeSeen;
    internal LoginLikeness Now => contentId == 0 ? LoginLikeness.Unknown : Compare(lastKey);

    // True only at the frame of the part's first change in this login, for the character on screen.
    internal bool Observe(ulong currentContentId, bool signal, ulong? key) {
        if (!started || currentContentId != contentId) {
            var first = !started;
            if (started && contentId != 0) { previousCharacter = contentId; previousKey = lastKey; previousKnown = true; }
            started = true; contentId = currentContentId; lastKey = key; lastSignal = signal;
            changeSeen = false; openings = 0; OpeningsBeforeChange = 0;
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
        if (!changed || changeSeen) return false;
        changeSeen = true; OpeningsBeforeChange = openings;
        return true;
    }

    private LoginLikeness Compare(ulong? key) => key is not { } k ? LoginLikeness.Empty : !previousKnown ? LoginLikeness.Unknown
        : previousKey == k ? LoginLikeness.Equal : LoginLikeness.Different;

    // FNV-1a over the values read, so the measure compares data without keeping it.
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
    internal static readonly LoginLoadMeasure Plates = new();
    internal static readonly LoginLoadMeasure[] FateTabMeasures = [new(), new(), new()];
    internal static readonly LoginLoadMeasure[] SaddlebagMeasures = [new(), new(), new(), new()];
    internal static readonly LoginLoadMeasure[] PlatesMeasures = [Plates];
    internal static readonly string[] PlatesNames = ["plates"];
    internal static readonly string[] FateTabNames = ["fate_tab1", "fate_tab2", "fate_tab3"];
    internal static readonly string[] SaddlebagNames = ["saddlebag1", "saddlebag2", "premiumsaddlebag1", "premiumsaddlebag2"];
    internal static readonly string[] LikenessWords = ["empty", "equal", "different", "unknown"];
    internal static readonly string[] StartNames = ["login_first", "login_switch", "login_relog", "login_plugin_load"];
    internal static readonly string[] OpeningNames = ["change_before_opening", "change_after_first_opening", "change_after_later_opening"];

    // Every fixed name the measure can give (SyncJournal.LoginFlagNames holds them all).
    internal static IEnumerable<string> Names() {
        foreach (var name in StartNames) yield return name;
        foreach (var name in OpeningNames) yield return name;
        foreach (var part in Parts()) {
            foreach (var word in LikenessWords) { yield return part + "_start_" + word; yield return part + "_now_" + word; }
            yield return part + "_changed";
        }
    }

    private static IEnumerable<string> Parts() {
        yield return "plates";
        foreach (var name in FateTabNames) yield return name;
        foreach (var name in SaddlebagNames) yield return name;
    }

    private static void Start(List<(string Name, bool On)> flags, LoginStart start) {
        for (var i = 0; i < StartNames.Length; i++) flags.Add((StartNames[i], (int)start == i + 1));
    }

    private static void Likeness(List<(string Name, bool On)> flags, string part, string when, LoginLikeness likeness) {
        for (var i = 0; i < LikenessWords.Length; i++) flags.Add((part + "_" + when + "_" + LikenessWords[i], (int)likeness == i));
    }

    // At a character's first frame (the login flags entry): how the login started, and each part's state then.
    internal static (string Name, bool On)[] StartFlags() {
        var flags = new List<(string Name, bool On)>();
        Start(flags, Plates.Start);
        Likeness(flags, "plates", "start", Plates.AtStart);
        for (var i = 0; i < FateTabs; i++) Likeness(flags, FateTabNames[i], "start", FateTabMeasures[i].AtStart);
        for (var i = 0; i < SaddlebagNames.Length; i++) Likeness(flags, SaddlebagNames[i], "start", SaddlebagMeasures[i].AtStart);
        return flags.ToArray();
    }

    // At the frame where parts of one window change for the first time in this login: which changed in that frame (changed[i]),
    // after how many openings, and the state of every part of that window now. names and measures are one window's parts.
    internal static (string Name, bool On)[] ChangeFlags(string[] names, LoginLoadMeasure[] measures, ReadOnlySpan<bool> changed) {
        var flags = new List<(string Name, bool On)>();
        var openings = 0;
        for (var i = 0; i < measures.Length; i++) if (i < changed.Length && changed[i]) openings = Math.Max(openings, measures[i].OpeningsBeforeChange);
        Start(flags, measures.Length > 0 ? measures[0].Start : LoginStart.None);
        for (var i = 0; i < OpeningNames.Length; i++) flags.Add((OpeningNames[i], Math.Min(openings, 2) == i));
        for (var i = 0; i < measures.Length; i++) {
            flags.Add((names[i] + "_changed", i < changed.Length && changed[i]));
            Likeness(flags, names[i], "now", measures[i].Now);
        }
        return flags.ToArray();
    }
}
