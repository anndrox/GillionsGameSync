#if GILLIONS_TEST_BUILD
using System.Collections.Generic;
using System;
using System.Linq;

namespace GillionsGameSync;

// Testing 0.0.129.5 (Forgejo #1321 item 2, the owner check): /gillionssynctest where <item name> prints where the game
// shows each stack of that item (bags, saddlebags, the active retainer's bag) and writes the same to the sync log, as item
// ids, section words and numbers (never the name typed). Read-only; on the framework thread (commands run there).
public sealed partial class Plugin {
    private void ItemOrderWhere(string name) {
        if (name.Length == 0 || name.Length > 80) { chatGui.Print("Type /gillionssynctest where and an item name.", "Gillions"); return; }
        try {
            var read = ItemOrderLocal.Read(dataManager, ItemOrderLocal.LastRetainerId);
            var (ids, stacks) = ItemOrderLocal.Where(dataManager, name, ItemOrderLocal.Maps(read));
            if (ids.Length == 0) chatGui.Print($"{name}: no item has that name.", "Gillions");
            else if (stacks.Count == 0) chatGui.Print($"{name}: not in your bags, saddlebags or the open retainer's bag (a saddlebag or retainer bag must be open).", "Gillions");
            foreach (var stack in stacks)
                chatGui.Print($"{name}: {SectionWords(stack.Section)} " + (stack.Shown is { } shown
                    ? ItemOrderPolicy.Words(shown)
                    : $"(no position: {(read.TryGetValue(stack.Section, out var why) ? why.Reason : "none")})") + $" (raw {stack.Container} slot {stack.Slot + 1}).", "Gillions");
            JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Inventory, JournalEvent.ItemOrderWhere) {
                Route = new JournalItemOrderWhere(ids, [.. read.Select(pair => (pair.Key, pair.Value.Reason))],
                    [.. stacks.Select(stack => (stack.Section, stack.Container, stack.Slot,
                        stack.Shown is { } at ? at.Tab + 1 : (int?)null, stack.Shown is { } r ? r.Slot / ItemOrderPolicy.Columns + 1 : (int?)null,
                        stack.Shown is { } c ? c.Slot % ItemOrderPolicy.Columns + 1 : (int?)null))]),
            });
        } catch (Exception error) when (error is not OutOfMemoryException) {
            chatGui.Print($"Item positions could not be read ({error.GetType().Name}).", "Gillions");
        }
    }

    private static string SectionWords(string section) => section switch {
        "inventory" => "Bags", "saddlebag" => "Saddlebag", "premiumSaddlebag" => "Premium saddlebag", "retainer" => "Retainer bag", _ => "Bag",
    };
}
#endif
