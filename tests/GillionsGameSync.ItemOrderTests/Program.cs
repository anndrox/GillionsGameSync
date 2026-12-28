using System.Text.Json;
using System.Text.Json.Nodes;
using GillionsGameSync;

// Testing 0.0.129.5 (Forgejo #1321 item 1): the item order policy. Synthetic entries, not the game's lists: a
// check in the game proves the reading. Each check is named; a failure prints its name.
var passed = 0;
var failed = new List<string>();
void Check(bool condition, string name) { if (condition) passed++; else failed.Add(name); }

List<(int, int)> Identity(ItemOrderSection section) =>
    [.. Enumerable.Range(0, section.Containers).SelectMany(page => Enumerable.Range(0, section.ContainerSize).Select(slot => (page, slot)))];

// Sections and container names.
Check(ItemOrderPolicy.Locate("Inventory1") is { Page: 0 } a1 && a1.Section == ItemOrderPolicy.Inventory && ItemOrderPolicy.Locate("Inventory4")?.Page == 3, "locate: bags 1-4");
Check(ItemOrderPolicy.Locate("SaddleBag2") is { Page: 1 } s2 && s2.Section == ItemOrderPolicy.SaddleBag, "locate: saddlebag 2");
Check(ItemOrderPolicy.Locate("PremiumSaddleBag1") is { Page: 0 } p1 && p1.Section == ItemOrderPolicy.PremiumSaddleBag, "locate: premium is not the plain saddlebag");
Check(ItemOrderPolicy.Locate("RetainerPage7") is { Page: 6 } r7 && r7.Section == ItemOrderPolicy.Retainer, "locate: retainer page 7");
foreach (var other in new[] { "Inventory5", "Inventory0", "Inventory01", "SaddleBag3", "RetainerPage8", "Crystals", "RetainerCrystals", "ArmoryMainHand", "EquippedItems", "Currency", "", null })
    Check(ItemOrderPolicy.Locate(other) is null, "locate: no display section for " + (other ?? "null"));

// Identity order: each raw slot is shown where it lies.
var identity = ItemOrderPolicy.Map(ItemOrderPolicy.Inventory, Identity(ItemOrderPolicy.Inventory), 35, out var reason)!;
Check(reason == "ok" && identity.Grid == new ItemOrderGrid(4, 35), "identity: bags are 4 tabs of 35");
Check(identity.Display(1, 12) == (1, 12) && identity.Display(3, 34) == (3, 34) && identity.Display(0, 0) == (0, 0), "identity: raw is shown");
Check(identity.Display(4, 0) is null && identity.Display(0, 35) is null, "identity: out of range has no position");

// A sorted order: the reversed list shows the last raw slot first.
var reversed = Identity(ItemOrderPolicy.Inventory); reversed.Reverse();
var sorted = ItemOrderPolicy.Map(ItemOrderPolicy.Inventory, reversed, 35, out _)!;
Check(sorted.Display(3, 34) == (0, 0) && sorted.Display(0, 0) == (3, 34) && sorted.Display(2, 0) == (1, 34), "sorted: shown place follows the list, not the raw slot");

// A single manual swap moves only those two stacks.
var swap = Identity(ItemOrderPolicy.Inventory); (swap[0], swap[47]) = (swap[47], swap[0]);
var swapped = ItemOrderPolicy.Map(ItemOrderPolicy.Inventory, swap, 35, out _)!;
Check(swapped.Display(1, 12) == (0, 0) && swapped.Display(0, 0) == (1, 12) && swapped.Display(0, 1) == (0, 1), "swap: only the two stacks move");

// Retainer: 7 raw pages of 25, shown as 5 tabs of 35.
var retainer = ItemOrderPolicy.Map(ItemOrderPolicy.Retainer, Identity(ItemOrderPolicy.Retainer), 35, out _)!;
Check(retainer.Grid == new ItemOrderGrid(5, 35), "retainer: 5 tabs of 35");
Check(retainer.Display(1, 10) == (1, 0) && retainer.Display(6, 24) == (4, 34) && retainer.Display(1, 9) == (0, 34), "retainer: raw page 2 slot 11 is tab 2 slot 1");
Check(ItemOrderPolicy.Map(ItemOrderPolicy.SaddleBag, Identity(ItemOrderPolicy.SaddleBag), 35, out _)!.Grid == new ItemOrderGrid(2, 35), "saddlebag: 2 tabs of 35");

// Fail-closed: every malformed list gives no map and a reason word.
string Reason(ItemOrderSection section, List<(int, int)>? entries, int perTab) { ItemOrderPolicy.Map(section, entries, perTab, out var why); return why; }
Check(ItemOrderPolicy.Map(ItemOrderPolicy.Inventory, null, 35, out var none) is null && none == "none", "malformed: no list");
Check(Reason(ItemOrderPolicy.Inventory, Identity(ItemOrderPolicy.Inventory)[..139], 35) == "count", "malformed: one entry short");
Check(Reason(ItemOrderPolicy.Inventory, [.. Identity(ItemOrderPolicy.Inventory), (0, 0)], 35) == "count", "malformed: one entry too many");
Check(Reason(ItemOrderPolicy.Inventory, Identity(ItemOrderPolicy.Inventory), 0) == "perpage" && Reason(ItemOrderPolicy.Inventory, Identity(ItemOrderPolicy.Inventory), -35) == "perpage"
    && Reason(ItemOrderPolicy.Inventory, Identity(ItemOrderPolicy.Inventory), 33) == "perpage", "malformed: tab size 0, negative or not dividing the count");
var dup = Identity(ItemOrderPolicy.Inventory); dup[5] = dup[6];
Check(Reason(ItemOrderPolicy.Inventory, dup, 35) == "duplicate", "malformed: a raw slot twice");
foreach (var bad in new[] { (4, 0), (-1, 0), (0, 35), (0, -1) }) {
    var range = Identity(ItemOrderPolicy.Inventory); range[10] = bad;
    Check(Reason(ItemOrderPolicy.Inventory, range, 35) == "range", $"malformed: entry {bad} out of range");
}
var absolute = Identity(ItemOrderPolicy.SaddleBag).Select(e => (e.Item1 + 4000, e.Item2)).ToList();
Check(Reason(ItemOrderPolicy.SaddleBag, absolute, 35) == "range", "malformed: absolute container numbers are out of range, never guessed");
Check(ItemOrderPolicy.Reasons.Contains("ok") && new[] { "none", "count", "perpage", "duplicate", "range" }.All(ItemOrderPolicy.Reasons.Contains), "reasons: every word is listed");

// The payload: display fields as a pair, slot on player rows, raw retainer fields untouched, grids for mapped sections only.
var maps = new Dictionary<string, ItemOrderMap> { ["inventory"] = swapped, ["retainer"] = retainer };
var payload = new {
    character = new { name = "x" },
    items = new object[] {
        new InventoryRow(5333, 3, 0, 0, "Inventory1", "native_client_state"),
        new InventoryRow(5334, 1, 0, 0, "Inventory2", "native_client_state"),
        new InventoryRow(2, 900, 0, 0, "Crystals", "native_client_state"),
        new InventoryRow(4000, 1, 0, 0, "ArmoryRings", "native_client_state"),
        new InventoryRow(12345, 7, 0, 0, "SaddleBag1", "native_client_state_last_observed"),
        new InventoryRow(12346, 7, 0, 0, "SaddleBag1", "native_client_state"),
    },
    retainerBags = new object[] {
        new { retainerId = "100", itemId = 5061u, quantity = 2, hqQuantity = 0, location = "RetainerPage2", slot = 10, source = "native_loaded_retainer_state" },
        new { retainerId = "100", itemId = 5062u, quantity = 2, hqQuantity = 0, location = "RetainerCrystals", slot = 1, source = "native_loaded_retainer_state" },
        new { retainerId = "999", itemId = 5063u, quantity = 2, hqQuantity = 0, location = "RetainerPage1", slot = 0, source = "native_loaded_retainer_state" },
    },
    carriedLocations = new[] { "SaddleBag1" },
};
var before = JsonSerializer.SerializeToNode(payload)!.AsObject();
var after = ItemOrderPolicy.With(payload, [0, 12, 3, 0, null, 4], maps, "100");
JsonObject Row(string key, int index) => after[key]![index]!.AsObject();
Check(Row("items", 0).ToJsonString() == "{\"itemId\":5333,\"quantity\":3,\"hqQuantity\":0,\"equippedQuantity\":0,\"location\":\"Inventory1\",\"source\":\"native_client_state\",\"slot\":0,\"displayTab\":1,\"displaySlot\":12}",
    "player row: existing fields unchanged and in order, then slot, displayTab, displaySlot (" + Row("items", 0).ToJsonString() + ")");
Check(Row("items", 1)["slot"]?.GetValue<int>() == 12 && Row("items", 1)["displayTab"]?.GetValue<int>() == 0 && Row("items", 1)["displaySlot"]?.GetValue<int>() == 0, "player row: the swapped stack");
Check(Row("items", 2).ToJsonString() == before["items"]![2]!.ToJsonString() && Row("items", 3).ToJsonString() == before["items"]![3]!.ToJsonString(), "crystals and armoury: no display fields");
Check(Row("items", 4).ToJsonString() == before["items"]![4]!.ToJsonString(), "a carried saddlebag row (no raw slot): no display fields");
Check(Row("items", 5).ToJsonString() == before["items"]![5]!.ToJsonString(), "a saddlebag with no map: no display fields, no slot");
Check(Row("retainerBags", 0).ToJsonString() == "{\"retainerId\":\"100\",\"itemId\":5061,\"quantity\":2,\"hqQuantity\":0,\"location\":\"RetainerPage2\",\"slot\":10,\"source\":\"native_loaded_retainer_state\",\"displayTab\":1,\"displaySlot\":0}",
    "retainer row: raw location and slot byte-identical, then the pair (" + Row("retainerBags", 0).ToJsonString() + ")");
Check(Row("retainerBags", 1).ToJsonString() == before["retainerBags"]![1]!.ToJsonString(), "retainer crystals: no display fields");
Check(Row("retainerBags", 2).ToJsonString() == before["retainerBags"]![2]!.ToJsonString(), "another retainer's row: never given this retainer's positions");
Check(after["displayGrids"]!.ToJsonString() == "{\"inventory\":{\"tabs\":4,\"perTab\":35},\"retainer\":{\"tabs\":5,\"perTab\":35}}", "grids: mapped sections only (" + after["displayGrids"]!.ToJsonString() + ")");
Check(ItemOrderPolicy.With(payload, [0, 12, 3, 0, null, 4], maps, null)["displayGrids"]!.ToJsonString() == "{\"inventory\":{\"tabs\":4,\"perTab\":35}}"
    && ItemOrderPolicy.With(payload, [0, 12, 3, 0, null, 4], maps, null)["retainerBags"]![0]!["displayTab"] is null, "no retainer: no retainer grid or positions");
var empty = ItemOrderPolicy.With(payload, [0, 12, 3, 0, null, 4], new Dictionary<string, ItemOrderMap>(), "100");
Check(empty["displayGrids"]!.ToJsonString() == "{}" && empty["items"]!.ToJsonString() == before["items"]!.ToJsonString() && empty["retainerBags"]!.ToJsonString() == before["retainerBags"]!.ToJsonString(),
    "no maps (another runtime): rows unchanged, empty grids");
var pairs = after["items"]!.AsArray().Concat(after["retainerBags"]!.AsArray()).Select(n => n!.AsObject());
Check(pairs.All(row => (row["displayTab"] is null) == (row["displaySlot"] is null)), "pair or none on every row");
Check(ItemOrderPolicy.With(payload, [0], maps, "100")["items"]![1]!["displayTab"] is null, "rows past the slot list are left alone");
foreach (var key in before.Select(p => p.Key)) Check(after.ContainsKey(key), "every existing key kept: " + key);

// The words the chat check shows: tab, row and column counted from 1, 5 columns a row.
Check(ItemOrderPolicy.Words((1, 12)) == "tab 2, row 3, column 3" && ItemOrderPolicy.Words((0, 0)) == "tab 1, row 1, column 1" && ItemOrderPolicy.Words((4, 34)) == "tab 5, row 7, column 5", "words: tab, row, column from 1");

Console.WriteLine($"Item order policy: {passed} passed, {failed.Count} failed.");
foreach (var name in failed) Console.WriteLine($"FAILED: {name}");
return failed.Count == 0 ? 0 : 1;
