"""Testing 0.0.129.8 (PP 12-24 ruling): the login load measure only MEASURES. It holds nothing back, saves nothing differently and
shows no hint of its own: glamour plates, Shared FATEs and saddlebags are read and sent as in Stable 1.0.31.25. This pins that the
reads and sends don't depend on the measure in any way, so with or without it the same data is sent and saved in every sequence
(LoginLoadMeasureTests runs the sequences through the measure itself). Source only: no network, game or build.
  R1 The glamour plate read and send is Stable 1.0.31.25's, byte for byte (sha256 of the block).
  R2 The Shared FATE read and send is Stable 1.0.31.25's, byte for byte.
  R3 The inventory read, saddlebags included, is Testing's read from before the guard (d0fe4fb^), byte for byte: it differs
     from Stable 1.0.31.25 only by Testing 0.0.129.5's row slots (#1321), and reads no page as not loaded.
  M1 No read, send, store, window or report code names the measure: NativeLoginLoads and LoginLoadMeasure appear only in the
     measure's own file, its fields and frame block in Plugin.cs, the login flags entry, its four key probes and LoginFlags in
     DirectGameSnapshotCollector.cs.
  M2 The measure's frame block reads and records only: it asks for no read or send, touches no setting, no withheld list and no
     upload, and its key probes and the saddlebag window are used nowhere else.
  N1 No hint of its own: no login step sentence or login-load status in the source.
  G1 The measure reads game memory and the saddlebag window only where both the Appearance and the Fate family are supported:
     the gate comes first in its block (12-24 CI red on e88d30c: the saddlebag window read ran ungated).
  C1 The measure is a core component (FeatureRegistry): never paused, so it never misses a character switch.
  Q1 PC finding 7: a queued Sync now dropped at a logout takes its window line with it.
Every check has a mutant below that must make it fail on that check.
"""
import hashlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'DirectGameSnapshotCollector.cs', 'FeatureIsolation.cs', 'LoginLoadMeasure.cs', 'SyncJournal.cs', 'SyncSectionReport.cs')
# Pinned 12-24 against git show v1.0.31.25:DirectGameSnapshotCollector.cs (plates, Shared FATEs) and d0fe4fb^ (the inventory read).
PLATES_SHA = '101bf6c04e8e39aa4337b381810a147c186fd76293b095790cc7d95b8953d8c1'
FATES_SHA = 'c61aad37e1224cb1b3a332de13f87b85768bcbe77b6f950107bd9cfd93ff0e9a'
BAGS_SHA = '9d4a5b4b2a33324628b6e013ed0e722f713ac52a071903bb688f850662661ed8'
MEASURE = ('NativeLoginLoads', 'LoginLoadMeasure')


def between(text, start, end):
    """The text from start through the first end after it; '' if either is missing (a check then fails, it never raises)."""
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return '' if stop < 0 else text[at:stop + len(end)]


def sha(text):
    return hashlib.sha256(text.encode('utf-8')).hexdigest() if text else ''


BLOCK = ('            Observe("login load measure", now, static (plugin, _) => {\n', '            });\n')
GATE = ('            Observe("login load measure", now, static (plugin, _) => {\n'
        '                var game = plugin.GameBuildVersion;\n'
        '                if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game) || !NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) return;\n')
DROP = 'eventSends.Restart(); settingsMessage = syncNowQueue.Drop(settingsMessage); nextGilLedgerUploadUtc'
PROBES = ('GlamourPlateCollector.Probe(', 'SharedFateCollector.ProbeTabs(', 'NativeInventoryCollector.CarriedKey(', 'SaddlebagWindowShown(')


def regions(files):
    """Where the measure may be named, file by file: everything else must not name it (M1)."""
    plugin, collector = files['Plugin.cs'], files['DirectGameSnapshotCollector.cs']
    return {
        'Plugin.cs': [between(plugin, '    // Testing 0.0.129.8, diagnostics only (PP 12-24): the login load measure\'s per-frame inputs', '    private readonly IGameGui saddlebagWindowGui;\n'),
                      between(plugin, *BLOCK),
                      between(plugin, '    private void RecordLoginFlags((string Name, bool On)[] native) {', '\n    }\n')],
        'DirectGameSnapshotCollector.cs': [between(collector, '    internal static unsafe (string Name, bool On)[] LoginFlags(IUnlockState unlockState) {', '\n    }\n'),
                                           between(collector, '    internal static unsafe void ProbeTabs(out bool shown, ulong?[] keys) {', '\n    }\n'),
                                           between(collector, '    internal static unsafe ulong? Probe(out bool shown) {', '\n    }\n'),
                                           between(collector, '    // PP 12-24 (PC finding 1): the login load measure\'s key of a carried container', '        return any ? hash : null;\n    }\n')],
    }


def check(files):
    failed = []

    def need(ok, what):
        if not ok:
            failed.append(what)

    plugin, collector = files['Plugin.cs'], files['DirectGameSnapshotCollector.cs']
    plates = between(collector, '            if (plates != null) yield return', '            else withheld?.Add("glamour_plates:" + NativeAvailability.NotLoaded);\n')
    fates = between(collector, '        if (selected.Contains("shared_fates")) {', '            });\n        }\n')
    bags = between(collector, '        var reads = new List<ContainerRead>(PlayerContainers.Length);', '            reads.Add(new(location, true, rows));\n        }\n')
    need(sha(plates) == PLATES_SHA and collector.count('"glamour_plates"') == 2, 'R1 the glamour plate read and send is 1.0.31.25\'s')
    need(sha(fates) == FATES_SHA and collector.count('"shared_fates"') == 2, 'R2 the Shared FATE read and send is 1.0.31.25\'s')
    need(sha(bags) == BAGS_SHA and collector.count('reads.Add(') == 2, 'R3 the inventory read is Testing\'s read from before the guard')

    allowed = regions(files)
    stray = []
    for name, text in files.items():
        if name == 'LoginLoadMeasure.cs':
            continue
        rest = text
        for region in allowed.get(name, []):
            if not region:
                stray.append(name + ': a region is missing')
                continue
            rest = rest.replace(region, '', 1)
        stray += [name for word in MEASURE if word in rest]
    for path in sorted(ROOT.glob('*.cs')):
        if path.name not in files and any(word in path.read_text(encoding='utf-8') for word in MEASURE):
            stray.append(path.name)
    need(not stray, f'M1 only the measure\'s own places name it (stray: {sorted(set(stray))})')

    block = between(plugin, *BLOCK)
    banned = ('inventoryUploads', 'SyncAsync', 'eventSends', 'configuration', 'withheld', 'Upload', 'Send', 'Store', 'carried', 'syncNow')
    need(block and not [word for word in banned if word in block]
         and all(plugin.count(probe) == block.count(probe) == 1 for probe in PROBES[:3])
         and collector.count('GlamourPlateCollector.Probe(') == 0 and collector.count('CarriedKey(') == 3
         and collector.count('ProbeTabs(') == 2 and plugin.count('SaddlebagWindowShown(') == 2,
         'M2 the measure\'s block reads and records only, and its probes are used nowhere else')
    sources = '\n'.join(text for name, text in files.items() if name != 'LoginLoadMeasure.cs')
    need(not [word for word in ('LoginLoad =', 'PlatesStep', 'SharedFatesStep', 'after logging in to update', 'IsLoginLoad', ':LoginLoad') if word in sources],
         'N1 no hint of its own')
    need(block.startswith(GATE) and all(block.find(probe) > len(GATE) for probe in PROBES) and 'LoginFlags(' in block,
         'G1 the measure reads game memory only on a supported runtime, the gate first')
    registry = files['FeatureIsolation.cs']
    need(registry.count('Core("login load measure"),') == 1 and registry.count('"login load measure"') == 1 and plugin.count('"login load measure"') == 1,
         'C1 the measure is a core component')
    clear = between(plugin, '    private void ClearTransientState() {', '\n    }\n')
    need(clear.count(DROP) == 1 and 'syncNowQueue.Clear();' not in clear and plugin.count(DROP) == 1,
         'Q1 a queued press dropped at a logout takes its line')
    return failed


def main():
    files = {name: (ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
    failed = check(files)
    if failed:
        raise SystemExit('Login load wiring FAILED: ' + '; '.join(failed))
    plates_line = '            if (plates != null) yield return'
    bag_line = '            reads.Add(new(location, true, rows));\n'
    mutants = {
        'plates held back again': ('DirectGameSnapshotCollector.cs', plates_line,
                                   '            if (plates != null && NativeLoginLoads.Plates.Changed) withheld?.Add("glamour_plates:NotLoaded");\n            else if (plates != null) yield return', 'R1'),
        'plates sent once more': ('DirectGameSnapshotCollector.cs', 'new { character = identity, complete = true, plates });', 'new { character = identity, complete = plates.Length > 1, plates });', 'R1'),
        'Shared FATEs held back again': ('DirectGameSnapshotCollector.cs', '            if (sharedFates == null) withheld?.Add("shared_fates:" + NativeAvailability.NotLoaded);',
                                         '            if (sharedFates == null || sharedFates.Tabs.Count < 3) withheld?.Add("shared_fates:" + NativeAvailability.NotLoaded);', 'R2'),
        'a saddlebag read as not loaded': ('DirectGameSnapshotCollector.cs', bag_line,
                                           '            if (location == "SaddleBag1" && rows.Count == 0) { reads.Add(new(location, false, [])); continue; }\n' + bag_line, 'R3'),
        'the guard back in the read': ('DirectGameSnapshotCollector.cs', bag_line,
                                       '            if (location.StartsWith("SaddleBag") && LoginLoadMeasure.Seed == 0) continue;\n' + bag_line, 'R3'),
        'the measure in the reset': ('Plugin.cs', DROP, DROP.replace('eventSends.Restart();', 'eventSends.Restart(); _ = NativeLoginLoads.Plates.Changed;'), 'M1'),
        'the measure in the report': ('SyncSectionReport.cs', '    internal const string AchievementsStep',
                                      '    internal static bool Fresh => NativeLoginLoads.Plates.Changed;\n    internal const string AchievementsStep', 'M1'),
        'the measure asks for a read': ('Plugin.cs', '                var bagShown = plugin.SaddlebagWindowShown();\n',
                                        '                var bagShown = plugin.SaddlebagWindowShown();\n                if (bagShown) plugin.inventoryUploads.Changed(DateTime.UtcNow, TimeSpan.Zero);\n', 'M2'),
        'a probe used by a read': ('DirectGameSnapshotCollector.cs', plates_line, '            _ = GlamourPlateCollector.Probe(out _);\n' + plates_line, 'M2'),
        'a login step sentence': ('SyncSectionReport.cs', '    internal const string AchievementsStep',
                                  '    internal const string PlatesStep = "Open your glamour plates once after logging in to update them.";\n    internal const string AchievementsStep', 'N1'),
        'the saddlebag window ungated (CI red on e88d30c)': ('Plugin.cs', GATE, GATE.replace('                var game = plugin.GameBuildVersion;\n',
                                                             '                _ = plugin.SaddlebagWindowShown();\n                var game = plugin.GameBuildVersion;\n'), 'G1'),
        'one family only': ('Plugin.cs', ' || !NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) return;', ') return;', 'G1'),
        'measure can be paused': ('FeatureIsolation.cs', 'Core("login load measure"),', 'Feature("login load measure", "Login load measure"),', 'C1'),
        'measure not registered': ('FeatureIsolation.cs', '        Core("login load measure"),\n', '', 'C1'),
        'queued line kept': ('Plugin.cs', DROP, 'eventSends.Restart(); syncNowQueue.Clear(); nextGilLedgerUploadUtc', 'Q1'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'Login load wiring: mutant "{label}" does not apply (its text is not in {name} exactly once)')
        hit = check(dict(files, **{name: files[name].replace(old, new)}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Login load wiring: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Login load wiring PASS: 10 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
