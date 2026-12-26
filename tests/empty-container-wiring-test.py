"""Forgejo #1781: every read that could take "loaded but not arrived" for "empty" goes through the rules in
EmptyContainerReads.cs. The rules themselves are run by EmptyContainerReadsTests; this pins that the reads use them.
Source only: no network, game or build.
  S1 The inventory read applies the saddlebag rule after the pages are read and before Assemble and the read times.
  S2 The saddlebag state sent with the retainer data follows the same rule.
  S3 The watch runs every frame, before any other observation of the frame that can start a read, for the character on screen,
     and is never paused; it reads game memory only on a checked game version, and nothing of a loading screen. A page
     that starts to count raises the revision, else its read is skipped as not due, and asks for an upload only with automatic
     sync on and a linked device.
  S4 Old empty copies are dropped once per character, before the read, and that is saved.
  R2 When the list of retainers closes, the next retainer starts over.
  R1 A retainer's bags, selling list, gear and gil are each compared with the game's own retainer list.
  P1 The player's items, currencies, gil and worn gear are read only once the worn gear has arrived.
Every check has a mutant below that must make it fail on that check.

  python -I tests/empty-container-wiring-test.py
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'DirectGameSnapshotCollector.cs', 'FeatureIsolation.cs')
APPLY = '        reads = SaddlebagEmpties.Apply(reads, PlayerContentId());\n'
COVERAGE = 'if (loaded && used == 0 && Array.IndexOf(CarriedContainers, type) >= 0 && !SaddlebagEmpties.EmptyCounts(PlayerContentId(), type.ToString())) loaded = false;\n'
WATCH = '            Observe("saddlebag pages", now, static (plugin, at) => {\n'
GATE = '                if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, plugin.GameBuildVersion)) return;\n'
OBSERVE = '                if (!NativeInventoryCollector.SaddlebagEmpties.Observe(plugin.frameworkTickContentId ?? 0, plugin.SaddlebagOnScreen(), pages, Environment.TickCount64)) return;\n'
LOADING = '                if (plugin.BetweenAreas()) pages.Clear(); // ContainerState.NotLoaded\n'
STATES = LOADING + '                else NativeInventoryCollector.ReadSaddlebagStates(pages);\n'
REVISION = '                plugin.inventoryRevision++;\n'
LINKED = ('                if (plugin.configuration.AutomaticSync && plugin.HasPairedSession)\n'
          '                    plugin.inventoryUploads.Changed(at, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));\n')
ASKED = '                // As after an item change: without a new revision the read is skipped as not due.\n' + REVISION + LINKED
LIST_CLOSED = ('        Observe("transient state", now, static (plugin, at) => {\n'
               '            var listShown = plugin.OnScreen("RetainerList");\n'
               '            if (plugin.retainerListShown && !listShown) NativeInventoryCollector.RetainerListClosed();\n'
               '            plugin.retainerListShown = listShown;\n'
               '            plugin.MaintainTransientState(at);\n')
DROP = ('        if (!state.KeptSaddlebagEmptiesProven) {\n'
        '            KeptSaddlebagPolicy.DropUnprovenEmpties(state.InventoryContainers, state.InventoryContainerReadTimes);\n'
        '            state.KeptSaddlebagEmptiesProven = true;\n'
        '            RequestConfigurationSave();\n'
        '        }\n')
RETAINER = {
    'bags': 'observed = observed && RetainerEmpties.Counts(retainerId, RetainerPart.Bags, result.Count == 0, BagsMayBeFilled(manager, active));\n',
    'listings': 'if (!RetainerEmpties.Counts(retainerId.ToString(), RetainerPart.Listings, result.Count == 0, activeRetainer->MarketItemCount > 0)) return new RetainerListingRead([], false, []);\n',
    'gear': 'if (!NativeInventoryCollector.RetainerGearCounts(active->RetainerId.ToString(), equipped.Count == 0, active->ClassJob != 0)) return null;\n',
    'gil': 'if (!RetainerEmpties.Counts(activeRetainer->RetainerId.ToString(), RetainerPart.Gil, gil == 0, activeRetainer->Gil > 0)) return null;\n',
    'coverage': '&& RetainerEmpties.Counts(retainerId, RetainerPart.Bags, empty, BagsMayBeFilled(manager, active));\n',
    'coverage use': ': !RetainerBagsCount(manager, retainerId, containers.All(entry => entry.UsedSlots == 0))))\n',
    'crystals': 'return RetainerEmptyReads.BagsMayBeFilled(active->ItemCount, active->ClassJob != 0, Loaded(gear) && HasItems(gear));\n',
    'list closed': 'internal static void RetainerListClosed() { lock (RetainerListingCacheLock) RetainerEmpties.Bind(null); }\n',
    'starts over': '            RetainerEmpties.Bind(stable);\n            return stable;\n',
    'cleared': 'ActiveRetainer.Clear(); RetainerEmpties.Bind(null); }\n',
}
PLAYER = {
    'items': '        if (manager == null || !PlayerItemsArrived(manager)) return null;\n        var reads = new List<ContainerRead>(PlayerContainers.Length);\n',
    'gil': 'CurrencyObservationPolicy.Gil(Loaded(manager->GetInventoryContainer(InventoryType.Currency)) && PlayerItemsArrived(manager), manager->GetGil());\n',
    'currencies': 'if (!Loaded(container) || !PlayerItemsArrived(manager)) return CurrencyObservationPolicy.Rows(false, []);\n',
    'worn': 'if (!Loaded(container) || !HasItems(container)) return null;\n        return Enumerable.Range(0, container->Size)',
    'coverage': 'source is not ("chocobo_saddlebag" or "premium_saddlebag") && !PlayerItemsArrived(manager)\n',
    'arrived': '        var worn = manager->GetInventoryContainer(InventoryType.EquippedItems);\n        return Loaded(worn) && HasItems(worn);\n',
}


def ordered(text, *parts):
    """Each part exactly once, in this order."""
    at = [text.find(part) for part in parts]
    return all(text.count(part) == 1 for part in parts) and at == sorted(at)


def check(files):
    plugin, collector, registry = (files[name] for name in NAMES)
    failed = []

    def need(ok, what):
        if not ok:
            failed.append(what)

    need(ordered(collector, '            reads.Add(new(location, true, rows));\n', APPLY, 'InventoryObservationPolicy.Assemble(reads, carried, now);', 'CarriedReadTimePolicy.Record(reads, carried, readTimes, now);'), 'S1')
    need(collector.count(COVERAGE) == 1 and ordered(collector, COVERAGE, 'return new RetainerInventoryContainerRead(type.ToString(), loaded, used, loaded ? container->Size : 0);'), 'S2')
    need(ordered(plugin, 'plugin.RefreshSessionContext();\n            })) return;\n', WATCH + GATE, STATES + OBSERVE + ASKED, 'Observe("login load measure"', 'Observe("framework update"')
         and registry.count('        Core("saddlebag pages"),\n') == 1 and registry.count('"saddlebag pages"') == 1, 'S3')
    need(ordered(plugin, DROP, 'var stamp = CarriedStamp(state.InventoryContainers);', 'DirectGameSnapshotCollector.Collect(pluginInterface'), 'S4')
    need(ordered(plugin, LIST_CLOSED, 'Observe("Retainer listings"'), 'R2')
    need(all(collector.count(text) == 1 for text in RETAINER.values()), 'R1')
    need(all(collector.count(text) == 1 for text in PLAYER.values()), 'P1')
    return failed


files = {name: next((ROOT / 'src').rglob(name)).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
failures = check(files)
assert not failures, 'empty container wiring: ' + ', '.join(failures)

C, P, F = 'DirectGameSnapshotCollector.cs', 'Plugin.cs', 'FeatureIsolation.cs'
MUTANTS = {
    'rule not applied': (C, APPLY, '', 'S1'),
    'rule applied after Assemble': (C, (APPLY, '        CarriedReadTimePolicy.Record('), ('', APPLY + '        CarriedReadTimePolicy.Record('), 'S1'),
    'retainer data without the rule': (C, COVERAGE, '\n', 'S2'),
    'watch missing': (P, WATCH, '            Observe("another", now, static (plugin, at) => {\n', 'S3'),
    'watch on an unchecked game version': (P, WATCH + GATE, WATCH, 'S3'),
    'watch can be paused': (F, 'Core("saddlebag pages"),', 'Feature("saddlebag pages", "Saddlebag pages"),', 'S3'),
    'pages not read': (P, STATES, '', 'S3'),
    'loading screen read': (P, STATES, STATES.replace(LOADING, '').replace('else ', ''), 'S3'),
    'upload without a new revision': (P, ASKED, ASKED.replace(REVISION, ''), 'S3'),
    'retainer list not watched': (P, 'if (plugin.retainerListShown && !listShown) NativeInventoryCollector.RetainerListClosed();', '', 'R2'),
    'starts over while the list is shown': (P, 'if (plugin.retainerListShown && !listShown)', 'if (listShown)', 'R2'),
    'closing not remembered': (P, '            plugin.retainerListShown = listShown;\n', '', 'R2'),
    'another window watched': (P, 'plugin.OnScreen("RetainerList")', 'plugin.OnScreen(SaddlebagWindow)', 'R2'),
    'window always open': (P, 'plugin.SaddlebagOnScreen(), pages', 'true, pages', 'S3'),
    'upload without a linked device': (P, LINKED, LINKED.replace(' && plugin.HasPairedSession', ''), 'S3'),
    'old empties stay': (P, DROP, '', 'S4'),
    'old empties dropped every time': (P, '            state.KeptSaddlebagEmptiesProven = true;\n', '', 'S4'),
    **{'retainer ' + name: (C, text, '\n', 'R1') for name, text in RETAINER.items()},
    **{'player ' + name: (C, text, '\n', 'P1') for name, text in PLAYER.items()},
}
for name, (file, old, new, expected) in MUTANTS.items():
    text = files[file]
    for before, after in zip(*((old, new) if isinstance(old, tuple) else ((old,), (new,)))):
        assert text.count(before) == 1, f'mutant {name}: its text occurs {text.count(before)} times'
        text = text.replace(before, after)
    caught = check({**files, file: text})
    assert expected in caught, f'mutant {name} not caught by {expected}: {caught}'
print(f'Empty container wiring: PASS (7 checks, {len(MUTANTS)} mutants caught)')
