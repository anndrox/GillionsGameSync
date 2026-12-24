"""Testing 0.0.129.8, diagnostics only (PP 12-24, PC audit 3): at each character's first frame the diagnostic log and the sync log
export (a "loginflags" entry) get the loaded flags of game memory that has no owner (saddlebags, the first retainer page, the
retainer manager, dresser and plates, armoire, achievements, titles, Shared FATE tabs) and what the login load watch and the
saddlebag guard see, so one two-character check shows which flags survive a switch. Fixed names, on or off: no ids, items or names
(the export's writer drops any name outside SyncJournal.LoginFlagNames; SyncReliabilityTests checks it). Source only.
Every check has a mutant below that must fail it.
"""
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'DirectGameSnapshotCollector.cs', 'LoginLoadWatch.cs', 'SyncJournal.cs')
HOOK = ('                if (contentId != plugin.loginFlagsContentId && NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)\n'
        '                    && NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n'
        '                    plugin.loginFlagsContentId = contentId;\n'
        '                    if (contentId != 0) plugin.RecordLoginFlags(SharedFateCollector.LoginFlags(plugin.unlockState));\n'
        '                }\n')
SOURCES = ('InventoryType.SaddleBag1', 'InventoryType.SaddleBag2', 'InventoryType.PremiumSaddleBag1', 'InventoryType.PremiumSaddleBag2', 'InventoryType.RetainerPage1',
           'retainers->IsReady', 'retainers->LastSelectedRetainerId != 0', 'mirage->PrismBoxRequested', 'mirage->PrismBoxLoaded', 'mirage->GlamourPlatesRequested',
           'mirage->GlamourPlatesLoaded', 'ui->Cabinet.IsCabinetLoaded()', 'unlockState.IsAchievementListLoaded', 'unlockState.IsTitleListLoaded', 'Probe(out _) is not null')
RECORD = ('        var flags = native.Concat(NativeLoginLoads.Flags()).ToArray();\n'
          '        RecordDiagnostic("Login flags at a character\'s first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");\n'
          '        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.LoginFlags) {\n'
          '            Route = new JournalLoginFlags(flags.Where(flag => flag.On).Select(flag => flag.Name).ToArray(), flags.Where(flag => !flag.On).Select(flag => flag.Name).ToArray()),\n'
          '        });\n')


def between(text, start, end):
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return text[at:stop if stop >= 0 else len(text)]


def check(files):
    plugin, collector, watch, journal = (files[name] for name in NAMES)
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    frame = between(plugin, 'Observe("login load watch", now, static (plugin, _) => {', '            });\n')
    need(HOOK in frame and plugin.count('SharedFateCollector.LoginFlags(') == 1, 'L1 one entry per character change, never while logged out')
    # It reads dresser, plates, armoire and the FATE agent: only where both families are supported (no unchecked layout).
    need('NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)\n                    && NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {' in frame
         and 0 <= frame.find('var game = plugin.GameBuildVersion;') < frame.find('plugin.loginFlagsContentId &&'), 'L4 read only on a supported runtime for both families')
    flags = between(collector, 'internal static unsafe (string Name, bool On)[] LoginFlags(IUnlockState unlockState) {', '\n    }\n')
    native = re.findall(r'"([a-z0-9_]+)"', flags)
    own = re.findall(r'\("([a-z0-9_]+)",', between(watch, 'internal static (string Name, bool On)[] Flags() => [', '];'))
    allowed = re.findall(r'"([a-z0-9_]+)"', between(journal, 'LoginFlagNames = new(StringComparer.Ordinal) {', '};'))
    need(all(source in flags for source in SOURCES) and len(native) == 15 and sorted(native + own) == sorted(allowed) and len(set(allowed)) == len(allowed) == 20,
         'L2 every flag the owner check reads, by a fixed name the export allows, and no other name')
    need(RECORD.rstrip('\n') in between(plugin, 'private void RecordLoginFlags((string Name, bool On)[] native) {', '\n    }\n'),
         'L3 the flags go to the diagnostic log and the sync log export, with the watch and saddlebag flags')
    return failed


def main():
    files = {name: (ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
    failed = check(files)
    if failed:
        raise SystemExit('Login flags diagnostic FAILED: ' + '; '.join(failed))
    mutants = {
        'every frame': ('Plugin.cs', 'if (contentId != plugin.loginFlagsContentId && ', 'if (', 'L1'),
        'flags without the Appearance gate': ('Plugin.cs', 'plugin.loginFlagsContentId && NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)\n', 'plugin.loginFlagsContentId\n', 'L4'),
        'flags without the Fate gate': ('Plugin.cs', '                    && NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n                    plugin.loginFlagsContentId', '                    ) {\n                    plugin.loginFlagsContentId', 'L4'),
        'flags gated on the wrong family': ('Plugin.cs', '                    && NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n                    plugin.loginFlagsContentId', '                    && NativeCompatibility.SupportsRuntime(NativeFamily.Dashboard, game)) {\n                    plugin.loginFlagsContentId', 'L4'),
        'while logged out': ('Plugin.cs', 'if (contentId != 0) plugin.RecordLoginFlags(', 'plugin.RecordLoginFlags(', 'L1'),
        'never remembered': ('Plugin.cs', '                    plugin.loginFlagsContentId = contentId;\n', '', 'L1'),
        'retainer page left out': ('DirectGameSnapshotCollector.cs', ', (InventoryType.RetainerPage1, "retainerpage1")', '', 'L2'),
        'titles left out': ('DirectGameSnapshotCollector.cs', '        flags.Add(("titles_loaded", unlockState.IsTitleListLoaded));\n', '', 'L2'),
        'a name the export drops': ('DirectGameSnapshotCollector.cs', '("titles_loaded", unlockState.IsTitleListLoaded)', '("titles", unlockState.IsTitleListLoaded)', 'L2'),
        'export allows more': ('SyncJournal.cs', '"fates_fresh", "saddlebags_held",', '"fates_fresh", "saddlebags_held", "character_name",', 'L2'),
        'not in the export': ('Plugin.cs', '        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.LoginFlags) {\n', '        _ = (new JournalEntry(DateTime.UtcNow, null, JournalEvent.LoginFlags) {\n', 'L3'),
        'watch flags left out': ('Plugin.cs', 'var flags = native.Concat(NativeLoginLoads.Flags()).ToArray();', 'var flags = native.ToArray();', 'L3'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'Login flags diagnostic: mutant "{label}" does not apply')
        hit = check(dict(files, **{name: files[name].replace(old, new)}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Login flags diagnostic: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Login flags diagnostic PASS: 4 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
