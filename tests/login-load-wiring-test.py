"""PP 12-24 (PC audit 3): glamour plates and Shared FATEs have no owner in game memory, so they count only once the game loaded
them for this character in this login (LoginLoadWatch; LoginLoadWatchTests runs the sequences). This pins where the plugin uses it.
Source only: no network, game state or build.
  F1 Every frame, after the session context, both watches see the character, the signal and the data's key.
  G1 Game memory is read only on a qualified runtime: each probe behind its family's SupportsRuntime (PP 12-24).
  R1 A plates read that the watch can't vouch for is withheld as the watch's entry, never sent.
  R2 The same for complete Shared FATE tabs.
  P1 The plates probe: the glamour plate window shown is the signal (PP 12-24); no key unless the plates are loaded and not all empty.
  P2 The Shared FATE probe: the window shown is the signal; no key unless a zone is filled.
  S1 A saddlebag read the saddlebag guard holds back is read as not loaded: neither remembered nor sent (CarriedCharacterGuard).
  D1 A watch withhold, or a held saddlebag, writes the watch's state to the diagnostic log.
  C1 The watch is a core component (FeatureRegistry): never paused, so it never misses a character switch.
Every check has a mutant below that must make it fail on that check.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'DirectGameSnapshotCollector.cs', 'FeatureIsolation.cs')


def between(text, start, end):
    """The text from start to the first end after it; '' if start is missing (a check then fails, it never raises)."""
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return text[at:stop if stop >= 0 else len(text)]


SESSION = ('            if (!Observe("session context", now, static (plugin, _) => {\n'
           '                plugin.frameworkTickContentId = plugin.CurrentContentId();\n'
           '                plugin.RefreshSessionContext();\n'
           '            })) return;\n')
FRAME = ('            // PP 12-24 (PC audit 3): glamour plates and Shared FATEs count only once loaded for this character in this login.\n'
         '            // Game memory is read only on a qualified runtime (SupportsRuntime); elsewhere the watch sees nothing, so plates and\n'
         '            // Shared FATEs are withheld and Gillions keeps what it had (PP 12-24: stale on a patch day, never an unchecked layout).\n'
         '            Observe("login load watch", now, static (plugin, _) => {\n'
         '                var contentId = plugin.frameworkTickContentId ?? 0;\n'
         '                var game = plugin.GameBuildVersion;\n')
PLATES_GATED = ('                if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)) {\n'
                '                    var plates = GlamourPlateCollector.Probe(out var platesShown);\n'
                '                    NativeLoginLoads.Plates.Observe(contentId, platesShown, plates, Environment.TickCount64);\n'
                '                }\n')
FATES_GATED = ('                if (NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n'
               '                    var fates = SharedFateCollector.Probe(out var shown);\n'
               '                    NativeLoginLoads.SharedFates.Observe(contentId, shown, fates, Environment.TickCount64);\n'
               '                }\n')
PLATES = ('            if (plates != null && !NativeLoginLoads.Plates.Fresh(GlamourPlateCollector.Probe(out _))) withheld?.Add(NativeLoginLoads.Withheld("glamour_plates"));\n'
          '            else if (plates != null) yield return new GameSnapshot("glamour_plates", new { character = identity, complete = true, plates });\n')
FATES = ('            if (sharedFates != null && !NativeLoginLoads.SharedFates.Fresh(SharedFateCollector.Probe(out _))) withheld?.Add(NativeLoginLoads.Withheld("shared_fates"));\n'
         '            else if (sharedFates == null) withheld?.Add("shared_fates:" + NativeAvailability.NotLoaded);\n'
         '            else yield return new GameSnapshot("shared_fates", new {\n')
PLATE_PROBE = ('        var agent = AgentMiragePrismMiragePlate.Instance();\n'
               '        shown = agent != null && agent->IsAddonShown();\n'
               '        var manager = MirageManager.Instance();\n'
               '        if (manager == null) return null;\n'
               '        if (!manager->GlamourPlatesLoaded) return null;\n')
FATE_PROBE = '        shown = agent->IsAddonShown();\n'
DIAGNOSTIC = ('                if (notReady.Length > 0) RecordDiagnostic($"Not ready, not uploaded (Site keeps prior data): {string.Join("; ", withheld.Distinct(StringComparer.Ordinal))}.");\n'
              '                // PP 12-24: what the login load watch saw, for the owner\'s two-character check (no content id, no data).\n'
              '                if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.Saddlebags.Holding) RecordDiagnostic(NativeLoginLoads.Describe());\n')

CHARACTER = ('        var player = PlayerState.Instance();\n'
             '        var character = player != null && player->IsLoaded ? player->ContentId : 0;\n')
BAG_GUARD = ('            if (InventoryObservationPolicy.CarriedLocations.Contains(location, StringComparer.Ordinal)\n'
             '                && !NativeLoginLoads.Saddlebags.Accept(character, location, CarriedCharacterGuard.Key(rows), rows.Length == 0)) { reads.Add(new(location, false, [])); continue; }\n'
             '            reads.Add(new(location, true, rows));\n')


def check(files):
    """Returns the names of the failed checks."""
    plugin, collector, registry = (files[name] for name in NAMES)
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    frame = between(plugin, 'private void OnFrameworkUpdate(IFramework frameworkInstance) {', '        } finally {\n')
    watch = between(frame, FRAME, '            });\n')
    need(SESSION + FRAME in frame and plugin.count('NativeLoginLoads.Plates.Observe(') == 1 and plugin.count('NativeLoginLoads.SharedFates.Observe(') == 1
         and 'NativeLoginLoads.Plates.Observe(contentId, platesShown, plates, Environment.TickCount64);' in watch
         and 'NativeLoginLoads.SharedFates.Observe(contentId, shown, fates, Environment.TickCount64);' in watch,
         'F1 every frame, after the session context, both watches see the character, the signal and the key')
    need(PLATES_GATED in watch and FATES_GATED in watch and plugin.count('GlamourPlateCollector.Probe(') == 1
         and plugin.count('SharedFateCollector.Probe(') == 1,
         'G1 each probe only behind its family runtime check')
    need(PLATES in collector and collector.count('yield return new GameSnapshot("glamour_plates"') == 1,
         'R1 a plates read the watch cannot vouch for is withheld, never sent')
    need(FATES in collector and collector.count('yield return new GameSnapshot("shared_fates"') == 1,
         'R2 complete Shared FATE tabs the watch cannot vouch for are withheld, never sent')
    plate_probe = between(between(collector, 'internal static class GlamourPlateCollector {', '\n}\n'), 'internal static unsafe ulong? Probe(out bool shown) {', '\n    }\n')
    need(PLATE_PROBE in plate_probe and 'any |= itemId != 0;' in plate_probe and 'return any ? hash : null;' in plate_probe
         and 'plate.Stain0Ids[slotIndex]' in plate_probe and 'plate.Stain1Ids[slotIndex]' in plate_probe,
         'P1 the plates probe: plate window shown, loaded plates only, all-empty is no data, the key covers items and dyes')
    fate_probe = between(between(collector, 'internal static class SharedFateCollector {', '\n}\n'), 'internal static unsafe ulong? Probe(out bool shown) {', '\n    }\n')
    need(FATE_PROBE in fate_probe and 'any |= zone.TerritoryTypeId != 0;' in fate_probe and 'return any ? hash : null;' in fate_probe
         and 'zone.CurrentRank' in fate_probe and 'zone.FateProgress' in fate_probe,
         'P2 the Shared FATE probe: window shown, filled zones only, the key covers rank and progress')
    read_all = between(collector, 'public static unsafe InventoryRead? ReadAllContainers(', '\n    }\n')
    need(CHARACTER in read_all and BAG_GUARD in read_all and read_all.find(CHARACTER) < read_all.find(BAG_GUARD)
         and read_all.count('reads.Add(new(location, true, rows));') == 1 and collector.count('NativeLoginLoads.Saddlebags.Accept(') == 1,
         'S1 a held saddlebag read is read as not loaded: neither remembered nor sent')
    need(plugin.count(DIAGNOSTIC) == 1,
         'D1 a watch withhold writes the watch state to the diagnostic log')
    listed = between(registry, 'internal static readonly ComponentSpec[] All = [', '];')
    need(listed.count('Core("login load watch"),') == 1 and registry.count('"login load watch"') == 1,
         'C1 the watch is a core component, never paused')
    return failed


def main():
    files = {name: (ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
    failed = check(files)
    if failed:
        raise SystemExit('Login load wiring FAILED: ' + '; '.join(failed))
    # label: (file, old, new, the check that must fail)
    mutants = {
        'watch before the session context': ('Plugin.cs', SESSION + FRAME, FRAME + SESSION, 'F1'),
        'watch sees no character': ('Plugin.cs', 'var contentId = plugin.frameworkTickContentId ?? 0;', 'var contentId = 1UL;', 'F1'),
        'plates signal never on': ('Plugin.cs', 'Plates.Observe(contentId, platesShown, plates,', 'Plates.Observe(contentId, true, plates,', 'F1'),
        'plates ungated': ('Plugin.cs', '                if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)) {\n', '                {\n', 'G1'),
        'FATEs ungated': ('Plugin.cs', '                if (NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n', '                {\n', 'G1'),
        'FATEs gated on the wrong family': ('Plugin.cs', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Dashboard, game)) {', 'G1'),
        'plates gated on no game': ('Plugin.cs', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)) {', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, "2026.09.15.0000.0000")) {', 'G1'),
        'probe read outside the gate': ('Plugin.cs', '                var game = plugin.GameBuildVersion;\n', '                var game = plugin.GameBuildVersion;\n                _ = SharedFateCollector.Probe(out _);\n', 'G1'),
        'FATE signal never on': ('Plugin.cs', 'SharedFates.Observe(contentId, shown, fates,', 'SharedFates.Observe(contentId, false, fates,', 'F1'),
        'plates sent unvouched': ('DirectGameSnapshotCollector.cs', '            else if (plates != null) yield return', '            if (plates != null) yield return', 'R1'),
        'plates watch asks the wrong key': ('DirectGameSnapshotCollector.cs', '!NativeLoginLoads.Plates.Fresh(GlamourPlateCollector.Probe(out _))', '!NativeLoginLoads.Plates.Fresh(null)', 'R1'),
        'plates ask the FATE watch': ('DirectGameSnapshotCollector.cs', '!NativeLoginLoads.Plates.Fresh(GlamourPlateCollector', '!NativeLoginLoads.SharedFates.Fresh(GlamourPlateCollector', 'R1'),
        'FATEs sent unvouched': ('DirectGameSnapshotCollector.cs', '            if (sharedFates != null && !NativeLoginLoads.SharedFates.Fresh(SharedFateCollector.Probe(out _))) withheld?.Add(NativeLoginLoads.Withheld("shared_fates"));\n            else if',
                                 '            if', 'R2'),
        'FATEs withheld as ordinary': ('DirectGameSnapshotCollector.cs', 'withheld?.Add(NativeLoginLoads.Withheld("shared_fates"));', 'withheld?.Add("shared_fates:" + NativeAvailability.NotLoaded);', 'R2'),
        'plates unloaded still keyed': ('DirectGameSnapshotCollector.cs', '        if (!manager->GlamourPlatesLoaded) return null;\n', '', 'P1'),
        'plates signal is the request flag': ('DirectGameSnapshotCollector.cs', 'shown = agent != null && agent->IsAddonShown();\n        var manager = MirageManager.Instance();\n        if (manager == null) return null;\n', 'var manager = MirageManager.Instance();\n        if (manager == null) return null;\n        shown = manager->GlamourPlatesRequested;\n', 'P1'),
        'plates signal never on (probe)': ('DirectGameSnapshotCollector.cs', 'shown = agent != null && agent->IsAddonShown();', 'shown = false;', 'P1'),
        'empty plates keyed': ('DirectGameSnapshotCollector.cs', 'any |= itemId != 0;', 'any = true;', 'P1'),
        'dyes not keyed': ('DirectGameSnapshotCollector.cs', ', plate.Stain0Ids[slotIndex]), plate.Stain1Ids[slotIndex]);', ', 0), 0);', 'P1'),
        'FATE signal always off': ('DirectGameSnapshotCollector.cs', 'shown = agent->IsAddonShown();', 'shown = false;', 'P2'),
        'empty tabs keyed': ('DirectGameSnapshotCollector.cs', 'any |= zone.TerritoryTypeId != 0;', 'any = true;', 'P2'),
        'progress not keyed': ('DirectGameSnapshotCollector.cs', '(ulong)zone.FateProgress << 16 | zone.NeededFates', '0UL', 'P2'),
        'no diagnostic': ('Plugin.cs', '                if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.Saddlebags.Holding) RecordDiagnostic(NativeLoginLoads.Describe());\n', '', 'D1'),
        'diagnostic on every not-ready': ('Plugin.cs', 'if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.Saddlebags.Holding) RecordDiagnostic(', 'if (true) RecordDiagnostic(', 'D1'),
        'held saddlebag not logged': ('Plugin.cs', 'if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.Saddlebags.Holding) RecordDiagnostic(', 'if (withheld.Any(NativeLoginLoads.IsLoginLoad)) RecordDiagnostic(', 'D1'),
        'held saddlebag still sent': ('DirectGameSnapshotCollector.cs', '{ reads.Add(new(location, false, [])); continue; }\n            reads.Add(new(location, true, rows));', '{ }\n            reads.Add(new(location, true, rows));', 'S1'),
        'held saddlebag still remembered': ('DirectGameSnapshotCollector.cs', '{ reads.Add(new(location, false, [])); continue; }\n            reads.Add(new(location, true, rows));', '{ reads.Add(new(location, true, rows)); continue; }\n            reads.Add(new(location, true, rows));', 'S1'),
        'every container guarded': ('DirectGameSnapshotCollector.cs', '            if (InventoryObservationPolicy.CarriedLocations.Contains(location, StringComparer.Ordinal)\n                && !NativeLoginLoads', '            if (!NativeLoginLoads', 'S1'),
        'guard sees no character': ('DirectGameSnapshotCollector.cs', 'var character = player != null && player->IsLoaded ? player->ContentId : 0;', 'var character = 1UL;', 'S1'),
        'unloaded player counted': ('DirectGameSnapshotCollector.cs', 'var character = player != null && player->IsLoaded ? player->ContentId : 0;', 'var character = player != null ? player->ContentId : 0;', 'S1'),
        'watch can be paused': ('FeatureIsolation.cs', 'Core("login load watch"),', 'Feature("login load watch", "Login load watch"),', 'C1'),
        'watch deferred': ('FeatureIsolation.cs', '["Hunt observation"] = 2, ["Hunt bills"] = 2,', '["login load watch"] = 2, ["Hunt observation"] = 2, ["Hunt bills"] = 2,', 'C1'),
        'watch not registered': ('FeatureIsolation.cs', '        Core("login load watch"),\n', '', 'C1'),
        'empty bags held': ('DirectGameSnapshotCollector.cs', 'CarriedCharacterGuard.Key(rows), rows.Length == 0))', 'CarriedCharacterGuard.Key(rows), false))', 'S1'),
        'bag key ignores contents': ('DirectGameSnapshotCollector.cs', 'Accept(character, location, CarriedCharacterGuard.Key(rows),', 'Accept(character, location, 0UL,', 'S1'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'Login load wiring: mutant "{label}" does not apply (its text is not in {name} exactly once)')
        hit = check(dict(files, **{name: files[name].replace(old, new)}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Login load wiring: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Login load wiring PASS: 9 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
