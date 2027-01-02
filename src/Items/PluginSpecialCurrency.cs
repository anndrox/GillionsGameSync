#if GILLIONS_TEST_BUILD
using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// Forgejo #1847, the check in the game: /gillionssynctest currencies says in chat which of the currencies outside the
// Currency container were read, which are at 0 and which the game has no entry for. Read-only, nothing is sent; on the
// framework thread (commands run there).
public sealed partial class Plugin {
    private void SpecialCurrencyCheck() {
        try {
            var currencies = CurrencyCollector.Read();
            if (currencies is null) { chatGui.Print("Your currencies aren't loaded yet. Try again in a moment.", "Gillions"); return; }
            var read = SpecialCurrencyLocal.Read(dataManager, currencies, !eventSends.Quiet(SiteClock.UtcNow));
            if (read.State != SpecialCurrencyPolicy.Read) {
                chatGui.Print($"Scrips and other currencies: not read ({read.Reason}).", "Gillions");
                if (read.LimitId != 0) SpecialCurrencyLine($"Amount above its limit, item {read.LimitId}", [read.LimitId]);
                return;
            }
            var zero = read.ZeroIds.ToHashSet();
            var sent = read.SentIds.ToHashSet();
            chatGui.Print($"Scrips and other currencies: {read.SentIds.Length - zero.Count} with an amount, {zero.Count} at 0, {read.LeftOut} other entries.", "Gillions");
            SpecialCurrencyLine("At 0", zero);
            SpecialCurrencyLine("No entry in the game", SpecialCurrencyLocal.Known(dataManager).Where(id => !sent.Contains(id)));
            chatGui.Print($"Area currencies (not sent): {read.Area} entries, {read.AreaHeldIds.Length} with an amount.", "Gillions");
            SpecialCurrencyLine("Area currencies with an amount", read.AreaHeldIds.Take(12));
        } catch (Exception error) when (error is not OutOfMemoryException) {
            chatGui.Print($"Currencies could not be read ({error.GetType().Name}).", "Gillions");
        }
    }

    private void SpecialCurrencyLine(string label, IEnumerable<uint> ids) {
        var names = SpecialCurrencyLocal.Names(dataManager, ids);
        if (names.Length > 0) chatGui.Print($"{label}: {string.Join(", ", names)}.", "Gillions");
    }
}
#endif
