#if GILLIONS_TEST_BUILD || GILLIONS_ITEMORDER_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GillionsGameSync;

// Testing 0.0.129.5 (Forgejo #1321 item 1): where each stack is shown in the bag grids. The game keeps its own
// display order per bag set (ItemOrderModule, loaded from the character's item order file; Sort and manual moves change
// it): one entry per raw slot, in the order the slots are shown. So the stack at raw (page, slot) is shown at tab
// i / perTab, slot i % perTab, where i is its entry's place. This file has no game or Dalamud types, so the test project
// compiles it as it is (GILLIONS_ITEMORDER_TESTS); ItemOrderLocal.cs reads the game's lists.

// One bag set the game orders as a whole: its wire name, the container name before its number, how many containers it
// has and their size. Retainer pages are 7 of 25 slots, shown as 5 tabs of 35.
internal sealed record ItemOrderSection(string Name, string ContainerPrefix, int Containers, int ContainerSize) {
    internal int Slots => Containers * ContainerSize;
}

internal sealed record ItemOrderGrid(int Tabs, int PerTab);

// The checked display position of every raw slot of one section.
internal sealed class ItemOrderMap {
    private readonly Dictionary<(int Page, int Slot), (int Tab, int Slot)> display;
    internal ItemOrderMap(ItemOrderSection section, ItemOrderGrid grid, Dictionary<(int Page, int Slot), (int Tab, int Slot)> display) {
        Section = section; Grid = grid; this.display = display;
    }
    internal ItemOrderSection Section { get; }
    internal ItemOrderGrid Grid { get; }
    internal (int Tab, int Slot)? Display(int page, int slot) => display.TryGetValue((page, slot), out var at) ? at : null;
}

internal static class ItemOrderPolicy {
    // The game draws a 35-slot tab as 7 rows of 5. A check in the game confirms it for the bags and a retainer.
    internal const int Columns = 5;
    internal static readonly ItemOrderSection Inventory = new("inventory", "Inventory", 4, 35);
    internal static readonly ItemOrderSection SaddleBag = new("saddlebag", "SaddleBag", 2, 35);
    internal static readonly ItemOrderSection PremiumSaddleBag = new("premiumSaddlebag", "PremiumSaddleBag", 2, 35);
    internal static readonly ItemOrderSection Retainer = new("retainer", "RetainerPage", 7, 25);
    internal static readonly ItemOrderSection[] Sections = [Inventory, SaddleBag, PremiumSaddleBag, Retainer];
    // The reason words a section has no positions (written to the sync log by /gillionssynctest where).
    internal static readonly string[] Reasons = ["ok", "none", "type", "count", "perpage", "null", "range", "duplicate", "runtime", "error"];

    // A container name's section and page (0-based): "Inventory2" is (inventory, 1). Null for any other container
    // (crystals, armoury, equipped, currency: they get no display fields).
    internal static (ItemOrderSection Section, int Page)? Locate(string? location) {
        if (location is null) return null;
        foreach (var section in Sections) {
            if (!location.StartsWith(section.ContainerPrefix, StringComparison.Ordinal)) continue;
            var number = location[section.ContainerPrefix.Length..];
            if (number.Length is 1 or 2 && number.All(char.IsAsciiDigit) && number[0] != '0' && int.Parse(number) is var n && n >= 1 && n <= section.Containers)
                return (section, n - 1);
        }
        return null;
    }

    // The display map of one section from the game's entries (raw page and slot, in shown order) and its slots per tab.
    // Fail-closed: null with a reason word unless there is exactly one entry per raw slot, every entry is in range, the
    // tab size is positive and divides the count. A wrong layout gives no positions, never wrong ones.
    internal static ItemOrderMap? Map(ItemOrderSection section, IReadOnlyList<(int Page, int Slot)>? entries, int perTab, out string reason) {
        if (entries is null) { reason = "none"; return null; }
        if (entries.Count != section.Slots) { reason = "count"; return null; }
        if (perTab <= 0 || entries.Count % perTab != 0) { reason = "perpage"; return null; }
        var display = new Dictionary<(int, int), (int, int)>(entries.Count);
        for (var i = 0; i < entries.Count; i++) {
            var (page, slot) = entries[i];
            if (page < 0 || page >= section.Containers || slot < 0 || slot >= section.ContainerSize) { reason = "range"; return null; }
            if (!display.TryAdd((page, slot), (i / perTab, i % perTab))) { reason = "duplicate"; return null; }
        }
        reason = "ok";
        return new ItemOrderMap(section, new ItemOrderGrid(entries.Count / perTab, perTab), display);
    }

    // Adds the display fields to an inventory payload (Forgejo #1321, wire shape agreed with the website's Crafting Lists):
    // - each player row of a mapped section whose raw slot is known gets slot, displayTab and displaySlot;
    // - each retainer bag row of the mapped retainer gets displayTab and displaySlot after its own location and slot;
    // - displayGrids holds { tabs, perTab } for each mapped section only.
    // displayTab and displaySlot always come as a pair. Existing fields are never changed or reordered. rowSlots gives
    // the raw slot of the payload's items by index (null where unknown, as for carried saddlebag rows).
    internal static JsonObject With(object payload, IReadOnlyList<int?> rowSlots, IReadOnlyDictionary<string, ItemOrderMap> maps, string? retainerId) {
        var root = payload as JsonObject ?? JsonSerializer.SerializeToNode(payload)!.AsObject();
        if (root["items"] is JsonArray items)
            for (var i = 0; i < items.Count && i < rowSlots.Count; i++) {
                if (items[i] is not JsonObject row || rowSlots[i] is not { } slot) continue;
                if (Locate(Text(row, "location")) is not { } at || !maps.TryGetValue(at.Section.Name, out var map)) continue;
                if (map.Display(at.Page, slot) is not { } shown) continue;
                row["slot"] = slot;
                row["displayTab"] = shown.Tab;
                row["displaySlot"] = shown.Slot;
            }
        if (retainerId is not null && maps.TryGetValue(Retainer.Name, out var retainerMap) && root["retainerBags"] is JsonArray bags)
            foreach (var node in bags) {
                if (node is not JsonObject row || Text(row, "retainerId") != retainerId) continue;
                if (Locate(Text(row, "location")) is not { } at || at.Section != Retainer) continue;
                if (row["slot"] is not JsonValue slotValue || !slotValue.TryGetValue<int>(out var slot)) continue;
                if (retainerMap.Display(at.Page, slot) is not { } shown) continue;
                row["displayTab"] = shown.Tab;
                row["displaySlot"] = shown.Slot;
            }
        var grids = new JsonObject();
        foreach (var section in Sections)
            if (maps.TryGetValue(section.Name, out var map) && (section != Retainer || retainerId is not null))
                grids[section.Name] = new JsonObject { ["tabs"] = map.Grid.Tabs, ["perTab"] = map.Grid.PerTab };
        root["displayGrids"] = grids;
        return root;
    }

    private static string? Text(JsonObject row, string key) =>
        row[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    // "tab 2, row 3, column 4" (all counted from 1), as the game shows them.
    internal static string Words((int Tab, int Slot) shown) => $"tab {shown.Tab + 1}, row {shown.Slot / Columns + 1}, column {shown.Slot % Columns + 1}";
}
#endif
