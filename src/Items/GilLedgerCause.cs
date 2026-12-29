using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

internal sealed record GilLedgerLogEvidence(DateTime ObservedAtUtc, uint LogMessageId, int[] IntegerParameters);
internal sealed record GilLedgerClassification(string Kind, string Confidence, int? ItemId, int? ItemQuantity, string? RetainerId = null, string? RetainerName = null);
internal sealed class GilLedgerChatEvidence {
    public GilLedgerChatEvidence(DateTime observedAtUtc, int? itemId, int itemQuantity, long amount, string? retainerId, string? retainerName) { EvidenceId = Guid.NewGuid().ToString("N"); ObservedAtUtc = observedAtUtc; ItemId = itemId; ItemQuantity = itemQuantity; Amount = amount; RetainerId = retainerId; RetainerName = retainerName; }
    public string EvidenceId { get; }
    public DateTime ObservedAtUtc { get; }
    public int? ItemId { get; }
    public int ItemQuantity { get; }
    public long Amount { get; }
    public string? RetainerId { get; }
    public string? RetainerName { get; }
    public bool IsRetainerSale => !string.IsNullOrWhiteSpace(RetainerId);
}

// What a change of the player's Gil came from, by the game's own log messages.
internal static class GilLedgerCause {
    internal static GilLedgerClassification Classify(long gilDelta, GilLedgerLogEvidence? evidence, GilLedgerChatEvidence? chatSale) {
        // These contracts were verified through the beta build with a merchant
        // purchase and sale. Keep the amount comparison so an unrelated log
        // sharing the same ID cannot be promoted solely by its timing.
        if (evidence?.IntegerParameters is { Length: >= 1 } values) {
            if (evidence.LogMessageId == 1605 && gilDelta > 0 && gilDelta == values[0])
                return new GilLedgerClassification("quest_or_leve_reward", "confirmed", null, null);
            if (evidence.LogMessageId == 952 && gilDelta > 0)
                return new GilLedgerClassification("quest_or_leve_reward", "confirmed", null, null);
            if ((evidence.LogMessageId == 1603 || evidence.LogMessageId == 1606 || evidence.LogMessageId == 1607) && gilDelta > 0)
                return new GilLedgerClassification("quest_or_leve_reward", "inferred", null, null);
            // Allied society reputation progress and allied-society quest-unlock
            // messages occur with the resulting quest reward. They prove the broad
            // activity but do not include the exact Gil amount, so retain inferred
            // confidence rather than claiming the amount came from the message.
            if ((evidence.LogMessageId == 3231 || evidence.LogMessageId == 10452) && gilDelta > 0)
                return new GilLedgerClassification("quest_or_leve_reward", "inferred", null, null);
            // 533 is the message of an action the player used; a teleport's holds only zeros, three or four of them. The messages about
            // entering and leaving a sanctuary (732, 733) say nothing about a payment and are not kept.
            if (evidence.LogMessageId == 533 && gilDelta < 0 && values.Length is 3 or 4 && values.All(value => value == 0))
                return new GilLedgerClassification("teleport", "confirmed", null, null);
            if (evidence.LogMessageId == 1385 && gilDelta < 0)
                return new GilLedgerClassification("repair", "confirmed", null, null);
            // The market board has two messages: 734 names the item and the number of pieces, 735 only the item, for a single piece.
            if (evidence.LogMessageId == 735 && gilDelta < 0 && NormalizeLedgerItemId(values[0]) is > 0 and var single)
                return new GilLedgerClassification("market_purchase", "confirmed", single, values.Length < 2 || values[1] is 0 or 1 ? 1 : null);
            if (values.Length < 2) return new GilLedgerClassification("unclassified", "inferred", null, null);
            var normalizedItemId = NormalizeLedgerItemId(values[0]);
            var itemId = normalizedItemId > 0 ? normalizedItemId : (int?)null;
            var quantity = values[1] is > 0 and <= 9999 ? values[1] : (int?)null;
            if (evidence.LogMessageId == 734 && itemId is not null && quantity is not null && gilDelta < 0)
                return new GilLedgerClassification("market_purchase", "confirmed", itemId, quantity);
            if (values.Length >= 3) {
                var amount = values[2];
                if (evidence.LogMessageId == 1687 && amount > 0 && itemId is not null && quantity is not null && gilDelta == -amount)
                    return new GilLedgerClassification("vendor_purchase", "confirmed", itemId, quantity);
                if (evidence.LogMessageId == 1688 && amount > 0 && itemId is not null && quantity is not null && gilDelta == amount)
                    return new GilLedgerClassification("vendor_sale", "confirmed", itemId, quantity);
            }
        }
        if (evidence?.LogMessageId == 736 && gilDelta > 0)
            return new GilLedgerClassification("retainer_gil_receipt", "inferred", null, null);
        if (chatSale is not null && gilDelta == chatSale.Amount)
            return new GilLedgerClassification(chatSale.IsRetainerSale ? "retainer_sale" : "vendor_sale", "confirmed", chatSale.ItemId, chatSale.ItemQuantity, chatSale.RetainerId, chatSale.RetainerName);
        return new GilLedgerClassification("unclassified", "inferred", null, null);
    }

    // Log-message item parameters encode high-quality items by adding one
    // million. Ledger links must use the base catalog ID; quality is not a
    // separate item page.
    private static int NormalizeLedgerItemId(int itemId) => itemId is >= 1_000_000 and < 2_000_000 ? itemId - 1_000_000 : itemId;

    // One row for one change, with all the messages since the last row. When they name more than one cause and none of them
    // proves the whole amount, the change stands for several things, and the newest message must not name it alone.
    // The message of a market purchase has no amount, so with more than one nobody knows what the change stands for: no number
    // of pieces, and no item when they name different ones. It isn't known whether the game writes one or two of them for a
    // single purchase.
    internal static GilLedgerClassification Single(long gilDelta, GilLedgerLogEvidence? evidence, GilLedgerChatEvidence? chatSale, GilLedgerLogEvidence[] logs) {
        var cause = Classify(gilDelta, evidence, chatSale);
        bool amountProven = cause is { Confidence: "confirmed", Kind: "vendor_purchase" or "vendor_sale" or "retainer_sale" }
            || evidence?.LogMessageId == 1605 && cause.Confidence == "confirmed";
        if (!amountProven && logs.Any(log => NamedKind(log.LogMessageId) is { } kind && kind != cause.Kind)) return new("unclassified", "inferred", null, null);
        var marketPurchases = logs.Where(log => NamedKind(log.LogMessageId) == "market_purchase").ToArray();
        if (cause.Kind != "market_purchase" || marketPurchases.Length == 1) return cause;
        return cause with { ItemId = marketPurchases.All(log => Classify(-1, log, null).ItemId == cause.ItemId) ? cause.ItemId : null, ItemQuantity = null };
    }

    internal const int MaximumSteps = 8, MaximumLogs = 12;
    // Several changes in one short burst, such as two purchases in a row: one cause for each, in order, when each change
    // has a log message of its own that confirms it. Null when that leaves a doubt; the burst then stays one row. A doubt is
    // also a message that names a cause but fits none of the changes: two changes were then read as one.
    internal static (GilLedgerLogEvidence Log, GilLedgerClassification Cause)[]? Split(IReadOnlyList<long> changes, IReadOnlyList<GilLedgerLogEvidence> logs) {
        if (changes.Count is < 2 or > MaximumSteps || logs.Count < changes.Count || logs.Count > MaximumLogs) return null;
        if (logs.Any(log => NamesCause(log.LogMessageId) && !changes.Any(change => Classify(change, log, null).Confidence == "confirmed"))) return null;
        (GilLedgerLogEvidence Log, GilLedgerClassification Cause)[]? found = null;
        var picked = new (GilLedgerLogEvidence Log, GilLedgerClassification Cause)[changes.Count];
        // False: a second way to pair them gives other causes.
        bool Pair(int change, int firstLog) {
            if (change == changes.Count) {
                if (found is null) { found = picked.ToArray(); return true; }
                return found.Select(pair => pair.Cause).SequenceEqual(picked.Select(pair => pair.Cause));
            }
            for (var log = firstLog; log < logs.Count; log++) {
                var cause = Classify(changes[change], logs[log], null);
                if (cause.Confidence != "confirmed") continue;
                picked[change] = (logs[log], cause);
                if (!Pair(change + 1, log + 1)) return false;
            }
            return true;
        }
        // A second teleport can't follow within a burst.
        if (!Pair(0, 0) || found is null || found.Count(pair => pair.Cause.Kind == "teleport") > 1) return null;
        // A market purchase's message has no amount. More equal ones than changes: one change stands for several purchases, and
        // which one can't be known. These rows keep their item, but no number of pieces.
        foreach (var cause in found.Select(pair => pair.Cause).Where(cause => cause.Kind == "market_purchase").Distinct().ToArray())
            if (logs.Count(log => Classify(-1, log, null) == cause) > found.Count(pair => pair.Cause == cause))
                for (var index = 0; index < found.Length; index++)
                    if (found[index].Cause == cause) found[index].Cause = cause with { ItemQuantity = null };
        return found;
    }
    // The messages by which Classify can confirm a cause, and which one.
    private static bool NamesCause(uint logMessageId) => NamedKind(logMessageId) is not null;
    internal static string? NamedKind(uint logMessageId) => logMessageId switch {
        1605 or 952 => "quest_or_leve_reward", 533 => "teleport", 1385 => "repair", 734 or 735 => "market_purchase",
        1687 => "vendor_purchase", 1688 => "vendor_sale", _ => null,
    };
}

// The balances seen since the last ledger row, and the log messages that belong to them.
internal sealed class GilBurst {
    private readonly List<(long Gil, DateTime AtUtc)> steps = [];
    private DateTime sinceUtc = DateTime.MinValue;
    // before: the balance of the last ledger row; null until the first balance is known.
    internal void Note(long? before, long? gil, DateTime now) {
        if (gil is null || before is null || gil == (steps.Count > 0 ? steps[^1].Gil : before)) return;
        // One more than can be separated is enough to know that there were too many.
        if (steps.Count <= GilLedgerCause.MaximumSteps) steps.Add((gil.Value, now));
    }
    internal void Clear(DateTime now) { steps.Clear(); sinceUtc = now; }
    internal GilLedgerLogEvidence[] SinceLastRow(IEnumerable<GilLedgerLogEvidence> recent) => recent.Where(entry => entry.ObservedAtUtc > sinceUtc).ToArray();
    // For the sync log only: how many changes the balance made since the last row, and how many teleport and market purchase messages
    // came with them. Null without a change or without such a message.
    internal (int Changes, int Teleports, int Purchases)? MessageCounts(IEnumerable<GilLedgerLogEvidence> recent) {
        var kinds = SinceLastRow(recent).Select(log => GilLedgerCause.NamedKind(log.LogMessageId)).ToArray();
        var (teleports, purchases) = (kinds.Count(kind => kind == "teleport"), kinds.Count(kind => kind == "market_purchase"));
        return steps.Count == 0 || teleports + purchases == 0 ? null : (steps.Count, teleports, purchases);
    }
    // Gil moved to or from a retainer (736, 737) is matched with the retainer's balance instead.
    // A retainer's sale of the same amount as one of the changes may be that change: the one row then accounts for the sale.
    internal (long Change, DateTime AtUtc, GilLedgerLogEvidence Log, GilLedgerClassification Cause)[]? Separate(long before,
        IEnumerable<GilLedgerLogEvidence> recent, IEnumerable<GilLedgerChatEvidence> recentChat) {
        if (steps.Count < 2) return null;
        var logs = SinceLastRow(recent);
        if (logs.Any(entry => entry.LogMessageId is 736 or 737)) return null;
        var changes = steps.Select((step, index) => step.Gil - (index == 0 ? before : steps[index - 1].Gil)).ToArray();
        if (recentChat.Any(sale => sale.IsRetainerSale && sale.ObservedAtUtc > sinceUtc && changes.Contains(sale.Amount))) return null;
        return GilLedgerCause.Split(changes, logs)?.Select((pair, index) => (changes[index], steps[index].AtUtc, pair.Log, pair.Cause)).ToArray();
    }
}
