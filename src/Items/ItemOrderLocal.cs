#if GILLIONS_TEST_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

// Testing 0.0.129.5 (Forgejo #1321 item 1): reads the game's display order of the bags, saddlebags and the active
// retainer's bag (ItemOrderModule). Read-only: field and list reads on the framework thread; it never saves, writes,
// sorts or moves anything. Runs only on the exact runtimes the GC missions read admits (ClientStructs 7.58.1 layout of
// ItemOrderModule, ItemOrderModuleSorter and its entries), like the housing read; on any other runtime no position is
// read or sent and nothing else changes. Outside the native fingerprint sets, like GcMissionsLocal.cs: the positions go
// up through ordinary sync, which TEST admits by exact client version.
internal static class ItemOrderLocal {
    // The stable active retainer of the last inventory capture (framework thread only), for /gillionssynctest where.
    internal static string? LastRetainerId { get; set; }
    // Framework thread only. Every section's map, or its reason word. retainerId: the stable active retainer the bag
    // read already uses; no other retainer's order is read.
    internal static unsafe Dictionary<string, (ItemOrderMap? Map, string Reason)> Read(IDataManager data, string? retainerId) {
        var result = new Dictionary<string, (ItemOrderMap?, string)>(StringComparer.Ordinal);
        if (!data.GameData.Repositories.TryGetValue("ffxiv", out var game) || !ItemOrderCompatibility.SupportsRuntime(game.Version)) {
            foreach (var section in ItemOrderPolicy.Sections) result[section.Name] = (null, "runtime");
            return result;
        }
        var module = ItemOrderModule.Instance();
        foreach (var section in ItemOrderPolicy.Sections) {
            try {
                ItemOrderModuleSorter* sorter = module == null ? null : section.Name switch {
                    "inventory" => module->InventorySorter,
                    "saddlebag" => module->SaddleBagSorter,
                    "premiumSaddlebag" => module->PremiumSaddleBagSorter,
                    _ => RetainerSorter(module, retainerId),
                };
                result[section.Name] = ReadSorter(section, sorter);
            } catch (Exception error) when (error is not OutOfMemoryException) {
                result[section.Name] = (null, "error");
            }
        }
        return result;
    }

    // Only the maps that could be read.
    internal static Dictionary<string, ItemOrderMap> Maps(Dictionary<string, (ItemOrderMap? Map, string Reason)> read) =>
        read.Where(pair => pair.Value.Map is not null).ToDictionary(pair => pair.Key, pair => pair.Value.Map!, StringComparer.Ordinal);

    private static unsafe ItemOrderModuleSorter* RetainerSorter(ItemOrderModule* module, string? retainerId) {
        if (!ulong.TryParse(retainerId, out var id) || id == 0) return null;
        return module->RetainerSorter.TryGetValuePointer(id, out var entry) && entry != null ? entry->Value : null;
    }

    private static unsafe (ItemOrderMap?, string) ReadSorter(ItemOrderSection section, ItemOrderModuleSorter* sorter) {
        if (sorter == null) return (null, "none");
        if (!Enum.TryParse<InventoryType>(section.ContainerPrefix + "1", out var first) || sorter->InventoryType != first) return (null, "type");
        // The count is checked before any entry is read, so a shifted layout never walks a wrong-sized list.
        var count = sorter->Items.LongCount;
        if (count != section.Slots) return (null, "count");
        var entries = new List<(int, int)>((int)count);
        for (long index = 0; index < count; index++) {
            var entry = sorter->Items[index].Value;
            if (entry == null) return (null, "null");
            entries.Add((entry->Page, entry->Slot));
        }
        var map = ItemOrderPolicy.Map(section, entries, sorter->ItemsPerPage, out var reason);
        return (map, reason);
    }

    // /gillionssynctest where <item name>: every stack of that item in the bags, saddlebags and the active retainer's bag,
    // with where the game shows it. Item ids of the name (exact, case ignored), at most 8 stacks listed.
    internal static unsafe (uint[] ItemIds, List<(string Section, string Container, int Slot, (int Tab, int Slot)? Shown)> Stacks)
        Where(IDataManager data, string name, IReadOnlyDictionary<string, ItemOrderMap> maps) {
        var ids = data.GetExcelSheet<Item>().Where(row => row.RowId > 0 && string.Equals(row.Name.ExtractText(), name, StringComparison.OrdinalIgnoreCase))
            .Select(row => row.RowId).Take(4).ToArray();
        var stacks = new List<(string, string, int, (int, int)?)>();
        var manager = InventoryManager.Instance();
        if (manager == null || ids.Length == 0) return (ids, stacks);
        foreach (var section in ItemOrderPolicy.Sections)
            for (var page = 0; page < section.Containers; page++) {
                var containerName = section.ContainerPrefix + (page + 1);
                if (!Enum.TryParse<InventoryType>(containerName, out var type)) continue;
                var container = manager->GetInventoryContainer(type);
                if (container == null || !container->IsLoaded || container->Items == null) continue;
                for (var slot = 0; slot < container->Size && stacks.Count < 8; slot++) {
                    var item = container->Items[slot];
                    if (item.Quantity <= 0 || !ids.Contains(item.ItemId)) continue;
                    stacks.Add((section.Name, containerName, slot, maps.TryGetValue(section.Name, out var map) ? map.Display(page, slot) : null));
                }
            }
        return (ids, stacks);
    }
}

// The exact runtimes of the GC missions read (see GcMissionsCompatibility): the item order layout above was checked
// against ClientStructs 7.58.1.9524, 7.58.1.9564 and 7.58.1.9653. Not a NativeFamily: NativeCompatibility.cs is a core file of every
// fingerprint set the Site admits.
internal static class ItemOrderCompatibility {
    internal static bool SupportsRuntime(string? game) => GcMissionsCompatibility.SupportsRuntime(game);
}
#endif
