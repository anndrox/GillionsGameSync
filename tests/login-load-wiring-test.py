"""Testing 0.0.129.8 (PP 12-24 ruling): the login load measure only MEASURES. It holds nothing back, saves nothing differently and
shows no hint of its own: glamour plates, Shared FATEs and saddlebags are read and sent as in Stable 1.0.31.25. This pins that the
reads and sends don't depend on the measure in any way, so with or without it the same data is sent and saved in every sequence
(LoginLoadMeasureTests runs the sequences through the measure itself). Source only: no network, game or build.
  R1 The glamour plate read and send is Stable 1.0.31.25's, byte for byte (sha256 of the block).
  R2 The Shared FATE read and send is Stable 1.0.31.25's, byte for byte.
  R3 The inventory read, saddlebags included, is Testing's read from before the guard (d0fe4fb^), byte for byte: it differs
     from Stable 1.0.31.25 only by Testing 0.0.129.5's row slots (#1321), and the rule for empty pages (#1781) comes after it.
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
  K1 PP 12-24 (REVIEW-3): the measure is built from exactly what the reads send. Each "READ COPY" block in
     LoginLoadReadModelTests.cs, which runs a read and the key on the same made-up memory, is that read's own text ("->" as "."),
     so the model test tests the real rules.
  K2 The probes only copy game memory into LoginLoadKeys and add no rule of their own: no early return beyond a missing manager or
     agent (REVIEW-3 S1: the plates' loaded flag is logged, never a reason for "empty"), a saddlebag page is "not loaded" by the
     read's own Loaded(), and the plate copy loop is the one the model test runs.
  O1 On an unchecked runtime the measure says so once per login (a fixed line), so its silence is no "nothing seen".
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
MEASURE = ('NativeLoginLoads', 'LoginLoadMeasure', 'LoginLoadKeys', 'LoginPartKey', 'LoginWindow', 'FateZoneRaw', 'BagSlotRaw')
MODEL = 'tests/GillionsGameSync.ItemLinkTests/LoginLoadReadModelTests.cs'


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
        '                if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game) || !NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n'
        '                    var offId = plugin.frameworkTickContentId ?? 0;\n'
        '                    if (offId != plugin.loginFlagsContentId) {\n'
        '                        plugin.loginFlagsContentId = offId;\n'
        '                        if (offId != 0) plugin.RecordLoginMeasureOff();\n'
        '                    }\n'
        '                    return;\n'
        '                }\n')
OFF = ('    private void RecordLoginMeasureOff() {\n'
       '        RecordDiagnostic("Login load measure: off, this game version isn\'t checked for the plates or Shared FATEs.");\n'
       '        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.LoginFlags) {\n'
       '            Route = new JournalLoginFlags([NativeLoginLoads.Off], []),\n'
       '        });\n'
       '    }\n')
PLATE_PROBE = ("    // PP 12-24 (PC audit 3, REVIEW-3 S1): the login load measure's view of the plates", '        return LoginLoadKeys.PlatesKey(itemIds, stain0, stain1);\n    }\n')
FATE_PROBE = ("    // PP 12-24 (REVIEW-3 S3): the login load measure's view of the Shared FATE window", '        return fateSendable;\n    }\n')
BAG_PROBE = ("    // PP 12-24 (PC finding 1, REVIEW-3 S2): the login load measure's key of a carried container", '        return LoginLoadKeys.BagKey(true, slots);\n    }\n')
FATE_COPY = '                copy[i] = new FateZoneRaw(zone.TerritoryTypeId, zone.CurrentRank, zone.MaxRank, zone.FateProgress, zone.NeededFates);\n'
# The reads' own text, and where LoginLoadReadModelTests copies it (K1).
READS = {
    'plates': ('        if (manager == null) return null;\n        var result = new List<object>();\n', '        return result.Count > 0 ? result.ToArray() : null;\n'),
    'fates': ('            var nativeTabs = new List<IReadOnlyCollection<SharedFateZoneProgress>>();\n', '            return tabs is null ? null : new SharedFateRead(tabs);\n'),
    'bag row': ('                var item = container->Items[index];\n                if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) return (false, null!);\n',
                '                return (true, row);\n'),
    'bag loaded': ('        container != null && container->IsLoaded && container->Items != null && container->Size > 0;\n', ''),
}


def lines(text):
    return [line.strip() for line in text.replace('->', '.').split('\n') if line.strip()]


def copy_of(model, label):
    text = between(model, '// READ COPY BEGIN ' + label + '\n', '// READ COPY END ' + label + '\n')
    return lines(text)[1:-1] if text else None
DROP = 'eventSends.Restart(); settingsMessage = syncNowQueue.Drop(settingsMessage); nextGilLedgerUploadUtc'
PROBES = ('GlamourPlateCollector.Probe(', 'SharedFateCollector.ProbeTabs(', 'NativeInventoryCollector.CarriedKey(', 'SaddlebagWindowShown(')


def regions(files):
    """Where the measure may be named, file by file: everything else must not name it (M1)."""
    plugin, collector = files['Plugin.cs'], files['DirectGameSnapshotCollector.cs']
    return {
        'Plugin.cs': [between(plugin, '    // Testing 0.0.129.8, diagnostics only (PP 12-24): the login load measure\'s per-frame inputs', '    private readonly IGameGui saddlebagWindowGui;\n'),
                      between(plugin, *BLOCK),
                      between(plugin, '    private void RecordLoginChange(LoginWindow window, (string Name, bool On)[] flags) {', '\n    }\n'),
                      OFF if plugin.count(OFF) == 1 else '',
                      between(plugin, '    private void RecordLoginFlags((string Name, bool On)[] native, bool fateSetSendable) {', '\n    }\n')],
        'DirectGameSnapshotCollector.cs': [between(collector, '    internal static unsafe (string Name, bool On)[] LoginFlags(IUnlockState unlockState) {', '\n    }\n'),
                                           between(collector, *FATE_PROBE),
                                           between(collector, *PLATE_PROBE),
                                           between(collector, *BAG_PROBE)],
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
        if name in ('LoginLoadMeasure.cs', MODEL):
            continue
        rest = text
        for region in allowed.get(name, []):
            if not region:
                stray.append(name + ': a region is missing')
                continue
            rest = rest.replace(region, '', 1)
        stray += [name for word in MEASURE if word in rest]
    for path in sorted((ROOT / 'src').rglob('*.cs')):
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
    sources = '\n'.join(text for name, text in files.items() if name not in ('LoginLoadMeasure.cs', MODEL))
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

    model = files[MODEL]
    wrong = [label for label, (start, end) in READS.items()
             if collector.count(start) != 1 or not between(collector, start, end) or copy_of(model, label) != lines(between(collector, start, end))]
    need(not wrong, f'K1 the model test runs the reads\' own text (differs: {wrong})')
    plate_probe, fate_probe, bag_probe = (between(collector, *probe) for probe in (PLATE_PROBE, FATE_PROBE, BAG_PROBE))
    plate_loop = between(plate_probe, '        Span<uint> itemIds', '        return LoginLoadKeys.PlatesKey(itemIds, stain0, stain1);\n')
    bag_copy = '            slots[index] = new BagSlotRaw(item.ItemId, item.Quantity, item.IsSymbolic, (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0);\n'
    need(plate_probe.count('return ') == 2 and '        if (manager == null) return LoginPartKey.Nothing;\n' in plate_probe
         and plate_probe.count('GlamourPlatesLoaded') == 1 and '        loadedFlag = manager != null && manager->GlamourPlatesLoaded;\n' in plate_probe
         and plate_loop and lines(plate_loop) == lines(between(model, '        Span<uint> itemIds', '        return LoginLoadKeys.PlatesKey(itemIds, stain0, stain1);\n'))
         and fate_probe.count('return ') == 2 and '        if (agent == null) { Array.Fill(keys, LoginPartKey.Nothing); return false; }\n' in fate_probe
         and fate_probe.count(FATE_COPY) == 1 and model.count(FATE_COPY) == 1
         and '            fateSendable = LoginLoadKeys.FateKeys(FateMemory, position, FateKeys);\n' in fate_probe
         and bag_probe.count('return ') == 4 and '        if (!Loaded(container)) return LoginLoadKeys.BagKey(false, []);\n' in bag_probe
         and bag_probe.count(bag_copy) == 1 and model.count(bag_copy.replace('item.ItemId, ', 'item.ItemId, ')) == 1,
         'K2 the probes copy memory into LoginLoadKeys and add no rule of their own')
    need(block.startswith(GATE) and plugin.count(OFF) == 1 and plugin.count('RecordLoginMeasureOff()') == 2,
         'O1 an unchecked runtime says once per login that nothing was measured')
    return failed


def main():
    files = {name: next((ROOT / 'src').rglob(name), ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES + (MODEL,)}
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
        'a probe used by a read': ('DirectGameSnapshotCollector.cs', plates_line, '            _ = GlamourPlateCollector.Probe(out _, out _);\n' + plates_line, 'M2'),
        'the model copy of the plate read leaves out less': (MODEL, '                if (itemId == 0) continue;\n', '                if (itemId == 0 && slotIndex > 11) continue;\n', 'K1'),
        'the plate read changed, its copy not': ('DirectGameSnapshotCollector.cs', '                if (itemId == 0) continue;\n                slots.Add(', '                if (itemId == 0 && plateIndex > 0) continue;\n                slots.Add(', 'K1'),
        'the FATE copy keeps zone 0': (MODEL, '                if (zone.TerritoryTypeId == 0) {\n                    zeroTerritories++;\n                    continue;\n                }\n', '', 'K1'),
        'the bag row copy keeps symbolic rows': (MODEL, '        if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) return (false, null!);', '        if (item.ItemId == 0 || item.Quantity <= 0) return (false, null!);', 'K1'),
        'the bag loaded rule copy changed': (MODEL, '        container != null && container.IsLoaded && container.Items != null && container.Size > 0;', '        container != null && container.Items != null && container.Size > 0;', 'K1'),
        'the plates flag back as "empty" (REVIEW-3 S1)': ('DirectGameSnapshotCollector.cs', '        if (manager == null) return LoginPartKey.Nothing;\n        Span<uint>',
                                                         '        if (manager == null) return LoginPartKey.Nothing;\n        if (!manager->GlamourPlatesLoaded) return LoginPartKey.Nothing;\n        Span<uint>', 'K2'),
        'the plate probe skips dyes the model keeps': ('DirectGameSnapshotCollector.cs', '                stain1[at] = plate.Stain1Ids[slotIndex];\n            }\n        }\n        return LoginLoadKeys.PlatesKey',
                                                       '                stain1[at] = plate.ItemIds[slotIndex] == 0 ? (byte)0 : plate.Stain1Ids[slotIndex];\n            }\n        }\n        return LoginLoadKeys.PlatesKey', 'K2'),
        'the FATE probe only while the window is open': ('DirectGameSnapshotCollector.cs', '        shown = agent->IsAddonShown();\n        var hash = LoginLoadMeasure.Seed;',
                                                         '        shown = agent->IsAddonShown();\n        if (!shown) return false;\n        var hash = LoginLoadMeasure.Seed;', 'K2'),
        'the FATE probe copies the rank it wants': ('DirectGameSnapshotCollector.cs', FATE_COPY, FATE_COPY.replace('zone.MaxRank', '(byte)3'), 'K2'),
        'a bag page "not loaded" by its own rule': ('DirectGameSnapshotCollector.cs', '        if (!Loaded(container)) return LoginLoadKeys.BagKey(false, []);\n',
                                                    '        if (!Loaded(container) || !container->IsLoaded) return LoginLoadKeys.BagKey(false, []);\n', 'K2'),
        'the off line gone': ('Plugin.cs', '                        if (offId != 0) plugin.RecordLoginMeasureOff();\n', '', 'O1'),
        'the off line every frame': ('Plugin.cs', '                    if (offId != plugin.loginFlagsContentId) {\n                        plugin.loginFlagsContentId = offId;\n',
                                     '                    if (true) {\n                        plugin.loginFlagsContentId = offId;\n', 'O1'),
        'a login step sentence': ('SyncSectionReport.cs', '    internal const string AchievementsStep',
                                  '    internal const string PlatesStep = "Open your glamour plates once after logging in to update them.";\n    internal const string AchievementsStep', 'N1'),
        'the saddlebag window ungated (CI red on e88d30c)': ('Plugin.cs', GATE, GATE.replace('                var game = plugin.GameBuildVersion;\n',
                                                             '                _ = plugin.SaddlebagWindowShown();\n                var game = plugin.GameBuildVersion;\n'), 'G1'),
        'one family only': ('Plugin.cs', ' || !NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n                    var offId', ') {\n                    var offId', 'G1'),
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
    print(f'Login load wiring PASS: 13 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
