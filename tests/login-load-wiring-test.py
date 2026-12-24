"""PP 12-24 (PC audit 3; the PC's review of f1faae27, findings 1-5): glamour plates, each Shared FATE tab and each saddlebag
container have no owner in game memory, so they count only when their LoginLoadWatch counts them for this character
(LoginLoadWatchTests runs the sequences). This pins where the plugin uses the watches. Source only: no network, game or build.
  F1 Every frame, after the session context, the plates watch sees the character, the signal and the data's key.
  F2 Each Shared FATE tab has its own watch and its own key, in tab order, with the window as the signal (PC finding 3).
  F3 Each saddlebag container has its own watch and key, with the saddlebag window as the signal; a container that comes to count
     asks for one inventory read, as an opened saddlebag does (PC finding 1).
  G1 Game memory is read only on a qualified runtime: the plate and FATE probes behind their family's SupportsRuntime (PP 12-24).
  K1 The watches know whether this PC's settings hold another character (any generation), worked out once per character.
  R1 A plates read that the watch can't count is withheld as the watch's entry, never sent.
  R2 Complete Shared FATE tabs are sent only when every tab with data counts (NativeLoginLoads.SharedFatesFresh).
  P1 The plates probe: the glamour plate window shown is the signal; no key unless the plates are loaded and not all empty.
  P2 The Shared FATE probe: the window shown is the signal; one key per tab, started afresh for each tab; no key for a tab with
     no zone filled.
  P3 The saddlebag key: none unless the container is loaded; slot, item, NQ and HQ quantity of every row the read takes; the
     four containers in NativeLoginLoads.SaddlebagLocations' order.
  S1 A saddlebag read neither its watch counts nor this character's stored copy equals is read as not loaded: neither
     remembered nor sent; no character, nothing taken.
  D1 A watch withhold, or a held saddlebag, writes the watches' state to the diagnostic log.
  Q1 PC finding 7: a queued Sync now dropped at a logout takes its window line with it.
  C1 The watch is a core component (FeatureRegistry): never paused, so it never misses a character switch.
Every check has a mutant below that must make it fail on that check.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'DirectGameSnapshotCollector.cs', 'FeatureIsolation.cs', 'LoginLoadWatch.cs')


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
FRAME = ('            Observe("login load watch", now, static (plugin, _) => {\n'
         '                var contentId = plugin.frameworkTickContentId ?? 0;\n'
         '                var game = plugin.GameBuildVersion;\n')
PLATES_GATED = ('                if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)) {\n'
                '                    var plates = GlamourPlateCollector.Probe(out var platesShown);\n'
                '                    NativeLoginLoads.Plates.Observe(contentId, platesShown, plates, Environment.TickCount64);\n'
                '                }\n')
FATES_GATED = ('                if (NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {\n'
               '                    // PC finding 3: one watch per tab, so one tab that loads never makes the other two count.\n'
               '                    SharedFateCollector.ProbeTabs(out var shown, plugin.loginFateTabKeys);\n'
               '                    var anyChanged = false;\n'
               '                    for (var tab = 0; tab < NativeLoginLoads.FateTabs; tab++) {\n'
               '                        plugin.loginFateTabChanged[tab] = NativeLoginLoads.FateTabWatches[tab].Observe(contentId, shown, plugin.loginFateTabKeys[tab], Environment.TickCount64);\n'
               '                        anyChanged |= plugin.loginFateTabChanged[tab];\n'
               '                    }\n')
BAGS = ('                var bagShown = plugin.SaddlebagWindowShown();\n'
        '                for (var bag = 0; bag < NativeLoginLoads.SaddlebagWatches.Length; bag++) {\n'
        '                    var watch = NativeLoginLoads.SaddlebagWatches[bag];\n'
        '                    var counted = watch.IsFresh;\n'
        '                    watch.Observe(contentId, bagShown, NativeInventoryCollector.CarriedKey(bag), Environment.TickCount64);\n'
        '                    if (!counted && watch.IsFresh) plugin.SaddlebagCountsNow();\n'
        '                }\n')
BAG_WINDOW = ('    private unsafe bool SaddlebagWindowShown() {\n'
              '        var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)saddlebagWindowGui.GetAddonByName(SaddlebagWindow, 1).Address;\n'
              '        return addon != null && addon->IsVisible;\n'
              '    }\n')
BAG_READ = ('    private void SaddlebagCountsNow() {\n'
            '        if (disposing || !configuration.AutomaticSync || string.IsNullOrWhiteSpace(configuration.DeviceToken)) return;\n'
            '        inventoryUploads.Changed(DateTime.UtcNow, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));\n'
            '    }\n')
KNOWN = ('    private bool OtherCharacterKnown(ulong contentId) {\n'
         '        if (contentId == otherKnownFor) return otherKnownValue;\n'
         '        var id = contentId.ToString(System.Globalization.CultureInfo.InvariantCulture);\n'
         '        otherKnownFor = contentId;\n'
         '        otherKnownValue = configuration.OwnedCharacters.Values.Any(state => state.CharacterContentId != id);\n'
         '        return otherKnownValue;\n'
         '    }\n')
KNOWN_SET = ('        configuration.OwnedCharacters ??= new(StringComparer.Ordinal);\n'
             '        saddlebagWindowGui = gameGui;\n'
             '        NativeLoginLoads.OtherKnownOnThisPc = OtherCharacterKnown;\n')
PLATES = ('            if (plates != null && !NativeLoginLoads.Plates.Fresh(GlamourPlateCollector.Probe(out _))) withheld?.Add(NativeLoginLoads.Withheld("glamour_plates"));\n'
          '            else if (plates != null) yield return new GameSnapshot("glamour_plates", new { character = identity, complete = true, plates });\n')
FATES = ('            var fateTabKeys = new ulong?[NativeLoginLoads.FateTabs];\n'
         '            SharedFateCollector.ProbeTabs(out _, fateTabKeys);\n'
         '            if (sharedFates != null && !NativeLoginLoads.SharedFatesFresh(fateTabKeys)) withheld?.Add(NativeLoginLoads.Withheld("shared_fates"));\n'
         '            else if (sharedFates == null) withheld?.Add("shared_fates:" + NativeAvailability.NotLoaded);\n'
         '            else yield return new GameSnapshot("shared_fates", new {\n')
FATES_FRESH = ('        for (var i = 0; i < FateTabs; i++) {\n'
               '            var key = i < tabs.Length ? tabs[i] : null;\n'
               '            if (key is null) continue;\n'
               '            any = true;\n'
               '            if (!FateTabWatches[i].Fresh(key)) return false;\n'
               '        }\n'
               '        return any;\n')
PLATE_PROBE = ('        var agent = AgentMiragePrismMiragePlate.Instance();\n'
               '        shown = agent != null && agent->IsAddonShown();\n'
               '        var manager = MirageManager.Instance();\n'
               '        if (manager == null) return null;\n'
               '        if (!manager->GlamourPlatesLoaded) return null;\n')
FATE_PROBE = ('        shown = agent->IsAddonShown();\n'
              '        var position = 0;\n'
              '        foreach (ref var tab in agent->Tabs) {\n'
              '            if (position >= keys.Length) break;\n'
              '            var hash = LoginLoadWatch.Seed;\n'
              '            var any = false;\n'
              '            foreach (ref var zone in tab.Zones) {\n'
              '                any |= zone.TerritoryTypeId != 0;\n')
FATE_KEY = '            keys[position++] = any ? hash : null;\n        }'
BAG_KEY = ('        if (!Loaded(container)) return null;\n'
           '        var hash = LoginLoadWatch.Seed;\n'
           '        for (var index = 0; index < container->Size; index++) {\n'
           '            var item = container->Items[index];\n'
           '            if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) continue;\n'
           '            var highQuality = (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0;\n'
           '            hash = LoginLoadWatch.Mix(LoginLoadWatch.Mix(LoginLoadWatch.Mix(LoginLoadWatch.Mix(hash, (ulong)index), item.ItemId),\n'
           '                highQuality ? 0 : (ulong)item.Quantity), highQuality ? (ulong)item.Quantity : 0);\n'
           '        }\n'
           '        return hash;')
BAG_ORDER = 'CarriedContainers = [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];'
LOCATION_ORDER = 'SaddlebagLocations = ["SaddleBag1", "SaddleBag2", "PremiumSaddleBag1", "PremiumSaddleBag2"];'
DIAGNOSTIC = ('                if (notReady.Length > 0) RecordDiagnostic($"Not ready, not uploaded (Site keeps prior data): {string.Join("; ", withheld.Distinct(StringComparer.Ordinal))}.");\n'
              '                // PP 12-24: what the login load watch saw, for the owner\'s two-character check (no content id, no data).\n'
              '                if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.SaddlebagsHeld) RecordDiagnostic(NativeLoginLoads.Describe());\n')
CHARACTER = ('        var player = PlayerState.Instance();\n'
             '        var character = player != null && player->IsLoaded ? player->ContentId : 0;\n')
BAG_GUARD = ('            if (InventoryObservationPolicy.CarriedLocations.Contains(location, StringComparer.Ordinal)\n'
             '                && (character == 0 || !NativeLoginLoads.AcceptSaddlebag(location, CarriedKey(container), rows, carried.TryGetValue(location, out var stored) ? stored : null))) {\n'
             '                reads.Add(new(location, false, []));\n'
             '                continue;\n'
             '            }\n'
             '            reads.Add(new(location, true, rows));\n')
ACCEPT = 'var accepted = SaddlebagWatch(location)?.Fresh(key) == true || SameAsStored(rows, stored);'
DROP = 'eventSends.Restart(); settingsMessage = syncNowQueue.Drop(settingsMessage); nextGilLedgerUploadUtc'


def check(files):
    """Returns the names of the failed checks."""
    plugin, collector, registry, watches = (files[name] for name in NAMES)
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    frame = between(plugin, 'private void OnFrameworkUpdate(IFramework frameworkInstance) {', '        } finally {\n')
    watch = between(frame, FRAME, '            });\n')
    need(SESSION in frame and FRAME in frame and frame.find(SESSION) < frame.find(FRAME) and plugin.count('NativeLoginLoads.Plates.Observe(') == 1
         and 'NativeLoginLoads.Plates.Observe(contentId, platesShown, plates, Environment.TickCount64);' in watch,
         'F1 every frame, after the session context, the plates watch sees the character, the signal and the key')
    need(FATES_GATED in watch and plugin.count('FateTabWatches[tab].Observe(') == 1 and plugin.count('SharedFateCollector.ProbeTabs(') == 1
         and 'internal static readonly LoginLoadWatch[] FateTabWatches = [new(), new(), new()];' in watches and 'internal const int FateTabs = 3;' in watches,
         'F2 one watch and one key per Shared FATE tab')
    need(BAGS in watch and plugin.count('SaddlebagWatches[bag]') == 1 and BAG_WINDOW in plugin and 'private const string SaddlebagWindow = "InventoryBuddy";' in plugin
         and BAG_READ in plugin and 'internal static readonly LoginLoadWatch[] SaddlebagWatches = [new(), new(), new(), new()];' in watches,
         'F3 one watch and one key per saddlebag container, the saddlebag window as the signal, one read once it counts')
    need(PLATES_GATED in watch and plugin.count('GlamourPlateCollector.Probe(') == 1 and watch.count('                if (NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {') == 1
         and watch.find(PLATES_GATED) < watch.find(FATES_GATED) and 'SharedFateCollector.Probe(' not in plugin,
         'G1 each probe only behind its family runtime check')
    need(KNOWN in plugin and KNOWN_SET in plugin and plugin.count('NativeLoginLoads.OtherKnownOnThisPc = ') == 1
         and 'otherKnown(contentId)' in watches,
         'K1 the watches know whether this PC holds another character')
    need(PLATES in collector and collector.count('yield return new GameSnapshot("glamour_plates"') == 1,
         'R1 a plates read the watch cannot count is withheld, never sent')
    need(FATES in collector and collector.count('yield return new GameSnapshot("shared_fates"') == 1 and FATES_FRESH in watches,
         'R2 complete Shared FATE tabs are sent only when every tab with data counts')
    plate_probe = between(between(collector, 'internal static class GlamourPlateCollector {', '\n}\n'), 'internal static unsafe ulong? Probe(out bool shown) {', '\n    }\n')
    need(PLATE_PROBE in plate_probe and 'any |= itemId != 0;' in plate_probe and 'return any ? hash : null;' in plate_probe
         and 'plate.Stain0Ids[slotIndex]' in plate_probe and 'plate.Stain1Ids[slotIndex]' in plate_probe,
         'P1 the plates probe: plate window shown, loaded plates only, all-empty is no data, the key covers items and dyes')
    fate_probe = between(between(collector, 'internal static class SharedFateCollector {', '\n}\n'), 'internal static unsafe void ProbeTabs(out bool shown, ulong?[] keys) {', '\n    }\n')
    need(FATE_PROBE in fate_probe and FATE_KEY in fate_probe and 'Array.Clear(keys);' in fate_probe
         and 'zone.CurrentRank' in fate_probe and 'zone.FateProgress' in fate_probe,
         'P2 the Shared FATE probe: window shown, one key per tab started afresh, filled zones only, rank and progress keyed')
    bag_key = between(collector, 'private static unsafe ulong? CarriedKey(InventoryContainer* container) {', '\n    }\n')
    need(BAG_KEY in bag_key and BAG_ORDER in collector and LOCATION_ORDER in watches,
         'P3 the saddlebag key: loaded only, slot, item, NQ and HQ, the containers in order')
    read_all = between(collector, 'public static unsafe InventoryRead? ReadAllContainers(', '\n    }\n')
    need(CHARACTER in read_all and BAG_GUARD in read_all and read_all.find(CHARACTER) < read_all.find(BAG_GUARD)
         and read_all.count('reads.Add(new(location, true, rows));') == 1 and collector.count('NativeLoginLoads.AcceptSaddlebag(') == 1
         and watches.count(ACCEPT) == 1,
         'S1 a saddlebag read not counted and not equal to the stored copy is read as not loaded')
    need(plugin.count(DIAGNOSTIC) == 1,
         'D1 a watch withhold writes the watch state to the diagnostic log')
    clear = between(plugin, '    private void ClearTransientState() {', '\n    }\n')
    need(clear.count(DROP) == 1 and 'syncNowQueue.Clear();' not in clear and plugin.count(DROP) == 1,
         'Q1 a queued press dropped at a logout takes its line')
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
        'watch before the session context': ('Plugin.cs', SESSION, '', 'F1'),
        'watch sees no character': ('Plugin.cs', 'var contentId = plugin.frameworkTickContentId ?? 0;', 'var contentId = 1UL;', 'F1'),
        'plates signal never on': ('Plugin.cs', 'Plates.Observe(contentId, platesShown, plates,', 'Plates.Observe(contentId, true, plates,', 'F1'),
        'one key for every tab': ('Plugin.cs', 'Observe(contentId, shown, plugin.loginFateTabKeys[tab], Environment', 'Observe(contentId, shown, plugin.loginFateTabKeys[0], Environment', 'F2'),
        'one watch for every tab': ('Plugin.cs', 'NativeLoginLoads.FateTabWatches[tab].Observe(', 'NativeLoginLoads.FateTabWatches[0].Observe(', 'F2'),
        'FATE signal never on': ('Plugin.cs', 'Observe(contentId, shown, plugin.loginFateTabKeys[tab]', 'Observe(contentId, false, plugin.loginFateTabKeys[tab]', 'F2'),
        'two tabs only': ('LoginLoadWatch.cs', 'internal const int FateTabs = 3;', 'internal const int FateTabs = 2;', 'F2'),
        'one key for every bag': ('Plugin.cs', 'NativeInventoryCollector.CarriedKey(bag)', 'NativeInventoryCollector.CarriedKey(0)', 'F3'),
        'bag signal always on': ('Plugin.cs', 'watch.Observe(contentId, bagShown,', 'watch.Observe(contentId, true,', 'F3'),
        'bag window is another window': ('Plugin.cs', 'private const string SaddlebagWindow = "InventoryBuddy";', 'private const string SaddlebagWindow = "Inventory";', 'F3'),
        'bag counted, never read': ('Plugin.cs', '                    if (!counted && watch.IsFresh) plugin.SaddlebagCountsNow();\n', '', 'F3'),
        'bag read without automatic sync': ('Plugin.cs', '        if (disposing || !configuration.AutomaticSync || string.IsNullOrWhiteSpace(configuration.DeviceToken)) return;\n        inventoryUploads.Changed(DateTime.UtcNow, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));',
                                            '        inventoryUploads.Changed(DateTime.UtcNow, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));', 'F3'),
        'bag window hidden counts': ('Plugin.cs', 'return addon != null && addon->IsVisible;', 'return addon != null;', 'F3'),
        'plates ungated': ('Plugin.cs', '                if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)) {\n                    var plates', '                {\n                    var plates', 'G1'),
        'FATEs gated on the wrong family': ('Plugin.cs', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Dashboard, game)) {', 'G1'),
        'plates gated on no game': ('Plugin.cs', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game)) {\n                    var plates', 'if (NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, "2026.09.15.0000.0000")) {\n                    var plates', 'G1'),
        'old probe read outside the gate': ('Plugin.cs', '                var game = plugin.GameBuildVersion;\n', '                var game = plugin.GameBuildVersion;\n                _ = SharedFateCollector.Probe(out _);\n', 'G1'),
        'nobody else ever known': ('Plugin.cs', '        NativeLoginLoads.OtherKnownOnThisPc = OtherCharacterKnown;\n', '', 'K1'),
        'everyone counts as another': ('Plugin.cs', 'state => state.CharacterContentId != id);', 'state => true);', 'K1'),
        'known answer never refreshed': ('Plugin.cs', '        otherKnownFor = contentId;\n', '', 'K1'),
        'watch ignores the PC': ('LoginLoadWatch.cs', 'return otherKnown(contentId);', 'return false;', 'K1'),
        'plates sent unvouched': ('DirectGameSnapshotCollector.cs', '            else if (plates != null) yield return', '            if (plates != null) yield return', 'R1'),
        'plates watch asks the wrong key': ('DirectGameSnapshotCollector.cs', '!NativeLoginLoads.Plates.Fresh(GlamourPlateCollector.Probe(out _))', '!NativeLoginLoads.Plates.Fresh(null)', 'R1'),
        'FATEs sent unvouched': ('DirectGameSnapshotCollector.cs', '            if (sharedFates != null && !NativeLoginLoads.SharedFatesFresh(fateTabKeys)) withheld?.Add(NativeLoginLoads.Withheld("shared_fates"));\n            else if',
                                 '            if', 'R2'),
        'FATEs withheld as ordinary': ('DirectGameSnapshotCollector.cs', 'withheld?.Add(NativeLoginLoads.Withheld("shared_fates"));', 'withheld?.Add("shared_fates:" + NativeAvailability.NotLoaded);', 'R2'),
        'one fresh tab is the set': ('LoginLoadWatch.cs', '            if (!FateTabWatches[i].Fresh(key)) return false;\n        }\n        return any;', '            if (FateTabWatches[i].Fresh(key)) return true;\n        }\n        return any;', 'R2'),
        'no tab with data counts': ('LoginLoadWatch.cs', '            if (!FateTabWatches[i].Fresh(key)) return false;\n        }\n        return any;', '            if (!FateTabWatches[i].Fresh(key)) return false;\n        }\n        return true;', 'R2'),
        'plates unloaded still keyed': ('DirectGameSnapshotCollector.cs', '        if (!manager->GlamourPlatesLoaded) return null;\n', '', 'P1'),
        'plates signal never on (probe)': ('DirectGameSnapshotCollector.cs', 'shown = agent != null && agent->IsAddonShown();', 'shown = false;', 'P1'),
        'empty plates keyed': ('DirectGameSnapshotCollector.cs', 'any |= itemId != 0;', 'any = true;', 'P1'),
        'dyes not keyed': ('DirectGameSnapshotCollector.cs', ', plate.Stain0Ids[slotIndex]), plate.Stain1Ids[slotIndex]);', ', 0), 0);', 'P1'),
        'FATE signal always off': ('DirectGameSnapshotCollector.cs', '        shown = agent->IsAddonShown();\n        var position = 0;', '        shown = false;\n        var position = 0;', 'P2'),
        'tab keys run on': ('DirectGameSnapshotCollector.cs', '            if (position >= keys.Length) break;\n            var hash = LoginLoadWatch.Seed;\n', '            if (position >= keys.Length) break;\n', 'P2'),
        'empty tabs keyed': ('DirectGameSnapshotCollector.cs', '                any |= zone.TerritoryTypeId != 0;\n                hash = LoginLoadWatch.Mix(LoginLoadWatch.Mix(LoginLoadWatch.Mix(hash, zone.TerritoryTypeId)', '                any = true;\n                hash = LoginLoadWatch.Mix(LoginLoadWatch.Mix(LoginLoadWatch.Mix(hash, zone.TerritoryTypeId)', 'P2'),
        'progress not keyed': ('DirectGameSnapshotCollector.cs', '(ulong)zone.FateProgress << 16 | zone.NeededFates', '0UL', 'P2'),
        'old keys kept': ('DirectGameSnapshotCollector.cs', '        Array.Clear(keys);\n', '', 'P2'),
        'unloaded bag keyed': ('DirectGameSnapshotCollector.cs', '        if (!Loaded(container)) return null;\n        var hash = LoginLoadWatch.Seed;\n        for (var index = 0; index < container->Size; index++) {', '        var hash = LoginLoadWatch.Seed;\n        for (var index = 0; index < container->Size; index++) {', 'P3'),
        'bag slot not keyed': ('DirectGameSnapshotCollector.cs', 'LoginLoadWatch.Mix(hash, (ulong)index), item.ItemId)', 'LoginLoadWatch.Mix(hash, 0UL), item.ItemId)', 'P3'),
        'bag HQ not keyed': ('DirectGameSnapshotCollector.cs', 'highQuality ? 0 : (ulong)item.Quantity), highQuality ? (ulong)item.Quantity : 0);', '(ulong)item.Quantity), 0);', 'P3'),
        'bags out of order': ('DirectGameSnapshotCollector.cs', BAG_ORDER, BAG_ORDER.replace('SaddleBag1, InventoryType.SaddleBag2', 'SaddleBag2, InventoryType.SaddleBag1'), 'P3'),
        'held saddlebag still sent': ('DirectGameSnapshotCollector.cs', '                reads.Add(new(location, false, []));\n                continue;\n            }\n            reads.Add(new(location, true, rows));', '            }\n            reads.Add(new(location, true, rows));', 'S1'),
        'held saddlebag still remembered': ('DirectGameSnapshotCollector.cs', '                reads.Add(new(location, false, []));\n                continue;\n            }\n            reads.Add(new(location, true, rows));', '                reads.Add(new(location, true, rows));\n                continue;\n            }\n            reads.Add(new(location, true, rows));', 'S1'),
        'every container guarded': ('DirectGameSnapshotCollector.cs', '            if (InventoryObservationPolicy.CarriedLocations.Contains(location, StringComparer.Ordinal)\n                && (character == 0 ||', '            if ((character == 0 ||', 'S1'),
        'no character, still taken': ('DirectGameSnapshotCollector.cs', '&& (character == 0 || !NativeLoginLoads.AcceptSaddlebag(', '&& (!NativeLoginLoads.AcceptSaddlebag(', 'S1'),
        'unloaded player counted': ('DirectGameSnapshotCollector.cs', 'var character = player != null && player->IsLoaded ? player->ContentId : 0;', 'var character = player != null ? player->ContentId : 0;', 'S1'),
        'compared with no store': ('DirectGameSnapshotCollector.cs', 'carried.TryGetValue(location, out var stored) ? stored : null', 'null', 'S1'),
        'any store is own': ('LoginLoadWatch.cs', ACCEPT, 'var accepted = SaddlebagWatch(location)?.Fresh(key) == true || stored is not null;', 'S1'),
        'bag key ignored': ('DirectGameSnapshotCollector.cs', 'AcceptSaddlebag(location, CarriedKey(container), rows,', 'AcceptSaddlebag(location, null, rows,', 'S1'),
        'no diagnostic': ('Plugin.cs', '                if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.SaddlebagsHeld) RecordDiagnostic(NativeLoginLoads.Describe());\n', '', 'D1'),
        'diagnostic on every not-ready': ('Plugin.cs', 'if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.SaddlebagsHeld) RecordDiagnostic(', 'if (true) RecordDiagnostic(', 'D1'),
        'held saddlebag not logged': ('Plugin.cs', 'if (withheld.Any(NativeLoginLoads.IsLoginLoad) || NativeLoginLoads.SaddlebagsHeld) RecordDiagnostic(', 'if (withheld.Any(NativeLoginLoads.IsLoginLoad)) RecordDiagnostic(', 'D1'),
        'queued line kept': ('Plugin.cs', DROP, 'eventSends.Restart(); syncNowQueue.Clear(); nextGilLedgerUploadUtc', 'Q1'),
        'watch can be paused': ('FeatureIsolation.cs', 'Core("login load watch"),', 'Feature("login load watch", "Login load watch"),', 'C1'),
        'watch not registered': ('FeatureIsolation.cs', '        Core("login load watch"),\n', '', 'C1'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'Login load wiring: mutant "{label}" does not apply (its text is not in {name} exactly once)')
        hit = check(dict(files, **{name: files[name].replace(old, new)}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Login load wiring: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Login load wiring PASS: 15 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
