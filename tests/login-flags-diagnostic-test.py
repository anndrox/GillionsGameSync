"""Testing 0.0.129.8, diagnostics only (PP 12-24 ruling, REVIEW-3): the sync log export answers the owner's two-character check
with fixed names, on or off, never content, names or ids (the export's writer drops any name outside SyncJournal.LoginFlagNames;
SyncReliabilityTests checks it). Source only. Every check has a mutant below that must fail it.
  L1 At each character's first frame (a switch, a relog, the first login, or a plugin load while logged in) one "loginflags" entry,
     never while logged out: the game's loaded flags (saddlebags, first retainer page, retainers, dresser, plates, armoire,
     achievements, titles, Shared FATE tabs) and the measure's start facts, after the parts are measured.
  L2 Every name the entries can carry is a fixed name the export allows, and the export allows no other: the 15 loaded flags and
     the measure's names (how the login started; for plates, each FATE tab and each saddlebag page: its state at the start and
     now, whether the previous login left data, which of its first three changes; before the first, after the first or after a
     later opening; whether the whole Shared FATE set would be sent; the measure being off).
  L3 The first-frame entry goes to the diagnostic log and the sync log export, with the measure's start facts and the FATE set.
  L4 Read only where both the Appearance and the Fate family are supported.
  L5 At each change of parts of one window (each part's first three changes in a login: the plates with the game's flag, the
     Shared FATE tabs with the set, the saddlebag pages) one entry to the export: which parts changed in that frame (did the tabs
     come together) and which change that is, after how many openings, and each part now.
  L6 The words match the measure's states in order, so a fact is never written under another fact's name: an empty part is never
     "equal", a saddlebag page not loaded and one loaded and empty have their own words (REVIEW-3 S2), and "previous none" is
     only said when a previous login was seen.
"""
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'DirectGameSnapshotCollector.cs', 'LoginLoadMeasure.cs', 'SyncJournal.cs')
BLOCK = ('            Observe("login load measure", now, static (plugin, _) => {\n', '            });\n')
GATE = ('                var game = plugin.GameBuildVersion;\n'
        '                if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game) || !NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n')
HOOK = ('                if (contentId != plugin.loginFlagsContentId) {\n'
        '                    plugin.loginFlagsContentId = contentId;\n'
        '                    if (contentId != 0) plugin.RecordLoginFlags(SharedFateCollector.LoginFlags(plugin.unlockState), fateWhole);\n'
        '                }\n')
SOURCES = ('InventoryType.SaddleBag1', 'InventoryType.SaddleBag2', 'InventoryType.PremiumSaddleBag1', 'InventoryType.PremiumSaddleBag2', 'InventoryType.RetainerPage1',
           'retainers->IsReady', 'retainers->LastSelectedRetainerId != 0', 'mirage->PrismBoxRequested', 'mirage->PrismBoxLoaded', 'mirage->GlamourPlatesRequested',
           'mirage->GlamourPlatesLoaded', 'ui->Cabinet.IsCabinetLoaded()', 'unlockState.IsAchievementListLoaded', 'unlockState.IsTitleListLoaded', 'ProbeTabs(out _, tabs);', 'Array.Exists(tabs, key => key.HasData)')
ENTRY = ('        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.LoginFlags) {\n'
         '            Route = new JournalLoginFlags(flags.Where(flag => flag.On).Select(flag => flag.Name).ToArray(), flags.Where(flag => !flag.On).Select(flag => flag.Name).ToArray()),\n'
         '        });')
RECORD = ('        var flags = native.Concat(NativeLoginLoads.StartFlags(fateSetSendable)).ToArray();\n'
          '        RecordDiagnostic("Login flags at a character\'s first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n' + ENTRY)
CHANGES = ('                if (plugin.loginPlatesChanged[0])\n                    plugin.RecordLoginChange(NativeLoginLoads.PlatesWindow, NativeLoginLoads.ChangeFlags(NativeLoginLoads.PlatesWindow, plugin.loginPlatesChanged, (NativeLoginLoads.PlatesLoaded, platesLoaded)));\n',
           '                if (fateChanged)\n                    plugin.RecordLoginChange(NativeLoginLoads.FateWindow, NativeLoginLoads.ChangeFlags(NativeLoginLoads.FateWindow, plugin.loginFateTabChanged, (NativeLoginLoads.FateSetNow, fateWhole)));\n',
           '                if (bagChanged)\n                    plugin.RecordLoginChange(NativeLoginLoads.SaddlebagWindow, NativeLoginLoads.ChangeFlags(NativeLoginLoads.SaddlebagWindow, plugin.loginSaddlebagChanged));\n')
WINDOWS = ('    internal static readonly LoginWindow PlatesWindow = new("glamour plates", ["plates"], [Plates], PartWords);\n',
           '    internal static readonly LoginWindow FateWindow = new("Shared FATE tabs", ["fate_tab1", "fate_tab2", "fate_tab3"], FateTabMeasures, PartWords);\n',
           '    internal static readonly LoginWindow SaddlebagWindow = new("saddlebag pages", ["saddlebag1", "saddlebag2", "premiumsaddlebag1", "premiumsaddlebag2"],\n        SaddlebagMeasures, PageWords);\n',
           '    internal static readonly LoginWindow[] Windows = [PlatesWindow, FateWindow, SaddlebagWindow];\n')
WORDS = {'PartWords': ['empty', None, 'equal', 'different', 'unknown'], 'PageWords': ['not_loaded', 'loaded_empty', 'equal', 'different', 'unknown'],
         'StartNames': ['login_first', 'login_switch', 'login_relog', 'login_plugin_load'],
         'OpeningNames': ['change_before_opening', 'change_after_first_opening', 'change_after_later_opening']}
CONSTANTS = ('    internal const string FateSetAtStart = "fate_set_start_sendable", FateSetNow = "fate_set_now_sendable";\n',
             '    internal const string PlatesLoaded = "plates_loaded";\n', '    internal const string Off = "login_measure_off_runtime";\n', '    internal const int ChangesLogged = 3;\n')
ENUMS = ('internal enum LoginStart : byte { None, First, Switch, Relog, PluginLoad }', 'internal enum LoginLikeness : byte { Empty, LoadedEmpty, Equal, Different, Unknown }')
COMPARE = ('    private LoginLikeness Compare(LoginPartKey key) => key.Kind switch {\n'
           '        0 => LoginLikeness.Empty,\n'
           '        1 => LoginLikeness.LoadedEmpty,\n'
           '        _ => !previousKnown ? LoginLikeness.Unknown : previousKey == key ? LoginLikeness.Equal : LoginLikeness.Different,\n'
           '    };')
MAPS = ('for (var i = 0; i < StartNames.Length; i++) flags.Add((StartNames[i], (int)start == i + 1));',
        'for (var i = 0; i < window.Words.Length; i++) if (window.Words[i] is { } word) flags.Add((part + "_" + when + "_" + word, (int)likeness == i));',
        'for (var i = 0; i < OpeningNames.Length; i++) flags.Add((OpeningNames[i], Math.Min(openings, 2) == i));',
        'for (var n = 1; n <= LoginLoadMeasure.ChangesLogged; n++) flags.Add((part + "_change_" + n, on && window.Measures[i].Change == n));',
        'flags.Add((window.Parts[i] + "_previous_data", measure.PreviousLeftData));',
        'flags.Add((window.Parts[i] + "_previous_none", measure.PreviousKnown && !measure.PreviousLeftData));',
        '    internal bool PreviousLeftData => previousKnown && previousKey.HasData;',
        '        flags.Add((FateSetAtStart, fateSetSendable));')
NAME_CODE = ('        foreach (var name in StartNames) yield return name;\n'
             '        foreach (var name in OpeningNames) yield return name;\n'
             '        yield return FateSetAtStart; yield return FateSetNow; yield return Off;\n'
             '        foreach (var window in Windows) {\n'
             '            foreach (var part in window.Parts) {\n'
             '                foreach (var word in window.Words) if (word is not null) { yield return part + "_start_" + word; yield return part + "_now_" + word; }\n'
             '                yield return part + "_previous_data";\n'
             '                yield return part + "_previous_none";\n'
             '                for (var n = 1; n <= LoginLoadMeasure.ChangesLogged; n++) yield return part + "_change_" + n;\n'
             '            }\n'
             '        }\n')


def between(text, start, end):
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return '' if stop < 0 else text[at:stop + len(end)]


def arrays(measure):
    found = {}
    for name in WORDS:
        body = between(measure, f' {name} = [', '];')
        found[name] = [None if token == 'null' else token.strip('"') for token in re.findall(r'"[a-z0-9_]+"|null', body)]
    return found


def expected_names():
    names = WORDS['StartNames'] + WORDS['OpeningNames'] + ['fate_set_start_sendable', 'fate_set_now_sendable', 'login_measure_off_runtime']
    for parts, words in ((['plates'], WORDS['PartWords']), (['fate_tab1', 'fate_tab2', 'fate_tab3'], WORDS['PartWords']),
                         (['saddlebag1', 'saddlebag2', 'premiumsaddlebag1', 'premiumsaddlebag2'], WORDS['PageWords'])):
        for p in parts:
            for w in words:
                if w:
                    names += [f'{p}_start_{w}', f'{p}_now_{w}']
            names += [f'{p}_previous_data', f'{p}_previous_none'] + [f'{p}_change_{n}' for n in (1, 2, 3)]
    return names


def check(files):
    plugin, collector, measure, journal = (files[name] for name in NAMES)
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    block = between(plugin, *BLOCK)
    need(HOOK in block and plugin.count('SharedFateCollector.LoginFlags(') == 1 and block.rfind(HOOK) > max(block.find(c) for c in CHANGES),
         'L1 one first-frame entry per character change, never while logged out, after the parts are measured')
    flags = between(collector, 'internal static unsafe (string Name, bool On)[] LoginFlags(IUnlockState unlockState) {', '\n    }\n')
    native = re.findall(r'"([a-z0-9_]+)"', flags)
    listed = between(journal, 'LoginFlagNames = new(StringComparer.Ordinal) {', '    };')
    allowed = re.findall(r'"([a-z0-9_]+)"', listed)
    expected = expected_names()
    need(all(source in flags for source in SOURCES) and len(native) == 15 and sorted(native + expected) == sorted(allowed) and len(set(allowed)) == len(allowed) == 137
         and arrays(measure) == WORDS and all(w in measure for w in WINDOWS) and all(c in measure for c in CONSTANTS)
         and NAME_CODE in measure and len(set(expected)) == len(expected) == 122 and not set(expected) & set(native),
         'L2 every name is a fixed name the export allows, and no other')
    need(RECORD in between(plugin, 'private void RecordLoginFlags((string Name, bool On)[] native, bool fateSetSendable) {', '\n    }\n'),
         'L3 the first-frame entry goes to the diagnostic log and the export, with the start facts')
    need(block.startswith(BLOCK[0] + GATE), 'L4 read only on a supported runtime for both families')
    change = between(plugin, 'private void RecordLoginChange(LoginWindow window, (string Name, bool On)[] flags) {', '\n    }\n')
    need(all(block.count(c) == 1 for c in CHANGES) and plugin.count('plugin.RecordLoginChange(') == 3 and ENTRY in change,
         'L5 each change of a window goes to the export')
    need(all(e in measure for e in ENUMS) and COMPARE in measure and all(measure.count(m) == 1 for m in MAPS),
         'L6 the words match the states in order; empty is never equal')
    return failed


def main():
    files = {name: next((ROOT / 'src').rglob(name), ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
    failed = check(files)
    if failed:
        raise SystemExit('Login flags diagnostic FAILED: ' + '; '.join(failed))
    mutants = {
        'every frame': ('Plugin.cs', '                if (contentId != plugin.loginFlagsContentId) {\n', '                {\n', 'L1'),
        'while logged out': ('Plugin.cs', 'if (contentId != 0) plugin.RecordLoginFlags(', 'plugin.RecordLoginFlags(', 'L1'),
        'never remembered': ('Plugin.cs', '                    plugin.loginFlagsContentId = contentId;\n', '', 'L1'),
        'retainer page left out': ('DirectGameSnapshotCollector.cs', ', (InventoryType.RetainerPage1, "retainerpage1")', '', 'L2'),
        'titles left out': ('DirectGameSnapshotCollector.cs', '        flags.Add(("titles_loaded", unlockState.IsTitleListLoaded));\n', '', 'L2'),
        'a name the export drops': ('DirectGameSnapshotCollector.cs', '("titles_loaded", unlockState.IsTitleListLoaded)', '("titles", unlockState.IsTitleListLoaded)', 'L2'),
        'export allows more': ('SyncJournal.cs', '        "fate_tabs_filled",\n', '        "fate_tabs_filled", "character_name",\n', 'L2'),
        'export drops a measure name': ('SyncJournal.cs', '"premiumsaddlebag2_now_loaded_empty", ', '', 'L2'),
        'a tab left out': ('LoginLoadMeasure.cs', '["fate_tab1", "fate_tab2", "fate_tab3"], FateTabMeasures', '["fate_tab1", "fate_tab2"], FateTabMeasures', 'L2'),
        'change numbers not named': ('LoginLoadMeasure.cs', '                for (var n = 1; n <= LoginLoadMeasure.ChangesLogged; n++) yield return part + "_change_" + n;\n', '', 'L2'),
        'only the first change': ('LoginLoadMeasure.cs', '    internal const int ChangesLogged = 3;\n', '    internal const int ChangesLogged = 1;\n', 'L2'),
        'the off name not listed': ('LoginLoadMeasure.cs', 'yield return FateSetNow; yield return Off;', 'yield return FateSetNow;', 'L2'),
        'pages with the plate words': ('LoginLoadMeasure.cs', '        SaddlebagMeasures, PageWords);', '        SaddlebagMeasures, PartWords);', 'L2'),
        'start facts left out': ('Plugin.cs', 'var flags = native.Concat(NativeLoginLoads.StartFlags(fateSetSendable)).ToArray();', 'var flags = native.ToArray();', 'L3'),
        'the FATE set at the start left out': ('Plugin.cs', 'StartFlags(fateSetSendable)', 'StartFlags(false)', 'L3'),
        'not in the export': ('Plugin.cs', 'first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        JournalAdd(new JournalEntry(',
                              'first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        _ = (new JournalEntry(', 'L3'),
        'Appearance gate left out': ('Plugin.cs', 'if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game) || ', 'if (', 'L4'),
        'gated on the wrong family': ('Plugin.cs', '!NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {', '!NativeCompatibility.SupportsRuntime(NativeFamily.Dashboard, game)) {', 'L4'),
        'saddlebag change not recorded': ('Plugin.cs', CHANGES[2], '                if (bagChanged) { }\n', 'L5'),
        'change entry not exported': ('Plugin.cs', 'a change of " + window.Title + ": " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        JournalAdd(new JournalEntry(',
                                      'a change of " + window.Title + ": " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        _ = (new JournalEntry(', 'L5'),
        'tabs recorded as plates': ('Plugin.cs', 'NativeLoginLoads.ChangeFlags(NativeLoginLoads.FateWindow, plugin.loginFateTabChanged,', 'NativeLoginLoads.ChangeFlags(NativeLoginLoads.PlatesWindow, plugin.loginFateTabChanged,', 'L5'),
        'plates without the game flag': ('Plugin.cs', ', (NativeLoginLoads.PlatesLoaded, platesLoaded)));', '));', 'L5'),
        'the FATE set left out of a change': ('Plugin.cs', ', (NativeLoginLoads.FateSetNow, fateWhole)));', ', (NativeLoginLoads.FateSetNow, false)));', 'L5'),
        'equal and different swapped': ('LoginLoadMeasure.cs', '["empty", null, "equal", "different", "unknown"]', '["empty", null, "different", "equal", "unknown"]', 'L2'),
        'loaded empty and not loaded swapped': ('LoginLoadMeasure.cs', '["not_loaded", "loaded_empty",', '["loaded_empty", "not_loaded",', 'L2'),
        'empty counted as equal': ('LoginLoadMeasure.cs', COMPARE, COMPARE.replace('        0 => LoginLikeness.Empty,\n', ''), 'L6'),
        'loaded empty as empty': ('LoginLoadMeasure.cs', '        1 => LoginLikeness.LoadedEmpty,\n', '        1 => LoginLikeness.Empty,\n', 'L6'),
        'start words off by one': ('LoginLoadMeasure.cs', MAPS[0], MAPS[0].replace('(int)start == i + 1', '(int)start == i'), 'L6'),
        'openings never later': ('LoginLoadMeasure.cs', MAPS[2], MAPS[2].replace('Math.Min(openings, 2) == i', 'Math.Min(openings, 1) == i'), 'L6'),
        'every change number on': ('LoginLoadMeasure.cs', MAPS[3], MAPS[3].replace('on && window.Measures[i].Change == n', 'on'), 'L6'),
        'previous none without a previous login': ('LoginLoadMeasure.cs', MAPS[5], MAPS[5].replace('measure.PreviousKnown && !measure.PreviousLeftData', '!measure.PreviousLeftData'), 'L6'),
        'previous data is what is there now': ('LoginLoadMeasure.cs', MAPS[6], MAPS[6].replace('previousKey.HasData', 'lastKey.HasData'), 'L6'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'Login flags diagnostic: mutant "{label}" does not apply')
        hit = check(dict(files, **{name: files[name].replace(old, new)}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Login flags diagnostic: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Login flags diagnostic PASS: 6 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
