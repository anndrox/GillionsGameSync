"""Testing 0.0.129.8, diagnostics only (PP 12-24 ruling): the sync log export answers the owner's two-character check with fixed
names, on or off, never content, names or ids (the export's writer drops any name outside SyncJournal.LoginFlagNames;
SyncReliabilityTests checks it). Source only. Every check has a mutant below that must fail it.
  L1 At each character's first frame (a switch, a relog, the first login, or a plugin load while logged in) one "loginflags" entry,
     never while logged out: the game's loaded flags (saddlebags, first retainer page, retainers, dresser, plates, armoire,
     achievements, titles, Shared FATE tabs) and the measure's start facts.
  L2 Every name the entries can carry is a fixed name the export allows, and the export allows no other: the 15 loaded flags and
     the measure's names (how the login started; for plates, each FATE tab and each saddlebag page: empty, equal, different or
     unknown at the start and now; changed; before the first, after the first or after a later opening).
  L3 The first-frame entry goes to the diagnostic log and the sync log export, with the measure's start facts.
  L4 Read only where both the Appearance and the Fate family are supported.
  L5 At the first change of parts of one window in a login (the plates, the Shared FATE tabs, the saddlebag pages) one entry to the
     export: which parts changed in that frame (did the tabs come together), after how many openings, and each part now.
  L6 The words match the measure's states in order, so a fact is never written under another fact's name; an empty part is
     "empty", never "equal".
"""
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'DirectGameSnapshotCollector.cs', 'LoginLoadMeasure.cs', 'SyncJournal.cs')
BLOCK = ('            Observe("login load measure", now, static (plugin, _) => {\n', '            });\n')
GATE = ('                var game = plugin.GameBuildVersion;\n'
        '                if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game) || !NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) return;\n')
HOOK = ('                if (contentId != plugin.loginFlagsContentId) {\n'
        '                    plugin.loginFlagsContentId = contentId;\n'
        '                    if (contentId != 0) plugin.RecordLoginFlags(SharedFateCollector.LoginFlags(plugin.unlockState));\n'
        '                }\n')
SOURCES = ('InventoryType.SaddleBag1', 'InventoryType.SaddleBag2', 'InventoryType.PremiumSaddleBag1', 'InventoryType.PremiumSaddleBag2', 'InventoryType.RetainerPage1',
           'retainers->IsReady', 'retainers->LastSelectedRetainerId != 0', 'mirage->PrismBoxRequested', 'mirage->PrismBoxLoaded', 'mirage->GlamourPlatesRequested',
           'mirage->GlamourPlatesLoaded', 'ui->Cabinet.IsCabinetLoaded()', 'unlockState.IsAchievementListLoaded', 'unlockState.IsTitleListLoaded', 'ProbeTabs(out _, tabs);', 'Array.Exists(tabs, key => key is not null)')
ENTRY = ('        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.LoginFlags) {\n'
         '            Route = new JournalLoginFlags(flags.Where(flag => flag.On).Select(flag => flag.Name).ToArray(), flags.Where(flag => !flag.On).Select(flag => flag.Name).ToArray()),\n'
         '        });')
RECORD = ('        var flags = native.Concat(NativeLoginLoads.StartFlags()).ToArray();\n'
          '        RecordDiagnostic("Login flags at a character\'s first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n' + ENTRY)
CHANGES = ('if (plugin.loginPlatesChanged[0]) plugin.RecordLoginChange("glamour plates", NativeLoginLoads.ChangeFlags(NativeLoginLoads.PlatesNames, NativeLoginLoads.PlatesMeasures, plugin.loginPlatesChanged));',
           'if (fateChanged) plugin.RecordLoginChange("Shared FATE tabs", NativeLoginLoads.ChangeFlags(NativeLoginLoads.FateTabNames, NativeLoginLoads.FateTabMeasures, plugin.loginFateTabChanged));',
           'if (bagChanged) plugin.RecordLoginChange("saddlebag pages", NativeLoginLoads.ChangeFlags(NativeLoginLoads.SaddlebagNames, NativeLoginLoads.SaddlebagMeasures, plugin.loginSaddlebagChanged));')
WORDS = {'LikenessWords': ['empty', 'equal', 'different', 'unknown'], 'StartNames': ['login_first', 'login_switch', 'login_relog', 'login_plugin_load'],
         'OpeningNames': ['change_before_opening', 'change_after_first_opening', 'change_after_later_opening'],
         'FateTabNames': ['fate_tab1', 'fate_tab2', 'fate_tab3'], 'SaddlebagNames': ['saddlebag1', 'saddlebag2', 'premiumsaddlebag1', 'premiumsaddlebag2'], 'PlatesNames': ['plates']}
ENUMS = ('internal enum LoginStart : byte { None, First, Switch, Relog, PluginLoad }', 'internal enum LoginLikeness : byte { Empty, Equal, Different, Unknown }')
COMPARE = ('    private LoginLikeness Compare(ulong? key) => key is not { } k ? LoginLikeness.Empty : !previousKnown ? LoginLikeness.Unknown\n'
           '        : previousKey == k ? LoginLikeness.Equal : LoginLikeness.Different;')
MAPS = ('for (var i = 0; i < StartNames.Length; i++) flags.Add((StartNames[i], (int)start == i + 1));',
        'for (var i = 0; i < LikenessWords.Length; i++) flags.Add((part + "_" + when + "_" + LikenessWords[i], (int)likeness == i));',
        'for (var i = 0; i < OpeningNames.Length; i++) flags.Add((OpeningNames[i], Math.Min(openings, 2) == i));')
NAME_CODE = ('        foreach (var name in StartNames) yield return name;\n'
             '        foreach (var name in OpeningNames) yield return name;\n'
             '        foreach (var part in Parts()) {\n'
             '            foreach (var word in LikenessWords) { yield return part + "_start_" + word; yield return part + "_now_" + word; }\n'
             '            yield return part + "_changed";\n'
             '        }\n')


def between(text, start, end):
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return '' if stop < 0 else text[at:stop + len(end)]


def arrays(measure):
    return {name: re.findall(r'"([a-z0-9_]+)"', between(measure, f'internal static readonly string[] {name} = [', '];')) for name in WORDS}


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
    found = arrays(measure)
    parts = ['plates'] + WORDS['FateTabNames'] + WORDS['SaddlebagNames']
    expected = WORDS['StartNames'] + WORDS['OpeningNames'] + [f'{p}_{w}_{x}' for p in parts for w in ('start', 'now') for x in WORDS['LikenessWords']] + [f'{p}_changed' for p in parts]
    need(all(source in flags for source in SOURCES) and len(native) == 15 and sorted(native + expected) == sorted(allowed) and len(set(allowed)) == len(allowed) == 94 and found == WORDS
         and NAME_CODE in measure and len(set(expected)) == len(expected) == 79 and not set(expected) & set(native),
         'L2 every name is a fixed name the export allows, and no other')
    need(RECORD in between(plugin, 'private void RecordLoginFlags((string Name, bool On)[] native) {', '\n    }\n'),
         'L3 the first-frame entry goes to the diagnostic log and the export, with the start facts')
    need(block.startswith(BLOCK[0] + GATE), 'L4 read only on a supported runtime for both families')
    change = between(plugin, 'private void RecordLoginChange(string window, (string Name, bool On)[] flags) {', '\n    }\n')
    need(all(block.count(c) == 1 for c in CHANGES) and plugin.count('plugin.RecordLoginChange(') == 3 and ENTRY in change,
         'L5 the first change of each window goes to the export')
    need(all(e in measure for e in ENUMS) and COMPARE in measure and all(m in measure for m in MAPS), 'L6 the words match the states in order; empty is never equal')
    return failed


def main():
    files = {name: (ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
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
        'export drops a measure name': ('SyncJournal.cs', '"plates_start_unknown", ', '', 'L2'),
        'a tab left out': ('LoginLoadMeasure.cs', '["fate_tab1", "fate_tab2", "fate_tab3"]', '["fate_tab1", "fate_tab2"]', 'L2'),
        'changed not named': ('LoginLoadMeasure.cs', '            yield return part + "_changed";\n', '', 'L2'),
        'start facts left out': ('Plugin.cs', 'var flags = native.Concat(NativeLoginLoads.StartFlags()).ToArray();', 'var flags = native.ToArray();', 'L3'),
        'not in the export': ('Plugin.cs', 'first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        JournalAdd(new JournalEntry(',
                              'first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        _ = (new JournalEntry(', 'L3'),
        'Appearance gate left out': ('Plugin.cs', 'if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game) || ', 'if (', 'L4'),
        'gated on the wrong family': ('Plugin.cs', '!NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) return;', '!NativeCompatibility.SupportsRuntime(NativeFamily.Dashboard, game)) return;', 'L4'),
        'saddlebag change not recorded': ('Plugin.cs', CHANGES[2], 'if (bagChanged) { }', 'L5'),
        'change entry not exported': ('Plugin.cs', 'first change of " + window + ": " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        JournalAdd(new JournalEntry(',
                                      'first change of " + window + ": " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n        _ = (new JournalEntry(', 'L5'),
        'tabs recorded as plates': ('Plugin.cs', 'NativeLoginLoads.ChangeFlags(NativeLoginLoads.FateTabNames, NativeLoginLoads.FateTabMeasures,', 'NativeLoginLoads.ChangeFlags(NativeLoginLoads.PlatesNames, NativeLoginLoads.FateTabMeasures,', 'L5'),
        'equal and different swapped': ('LoginLoadMeasure.cs', '["empty", "equal", "different", "unknown"]', '["empty", "different", "equal", "unknown"]', 'L2'),
        'empty counted as equal': ('LoginLoadMeasure.cs', COMPARE, COMPARE.replace('key is not { } k ? LoginLikeness.Empty : !previousKnown', '!previousKnown').replace('previousKey == k', 'previousKey == key'), 'L6'),
        'start words off by one': ('LoginLoadMeasure.cs', MAPS[0], MAPS[0].replace('(int)start == i + 1', '(int)start == i'), 'L6'),
        'openings never later': ('LoginLoadMeasure.cs', MAPS[2], MAPS[2].replace('Math.Min(openings, 2) == i', 'Math.Min(openings, 1) == i'), 'L6'),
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
