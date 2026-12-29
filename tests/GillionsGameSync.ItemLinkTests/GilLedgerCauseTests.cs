using GillionsGameSync;

internal static class GilLedgerCauseTests {
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception("Gil causes: " + message); }
    private static GilLedgerLogEvidence Log(uint id, params int[] values) => new(DateTime.UnixEpoch, id, values);
    private static string Split(long[] changes, params GilLedgerLogEvidence[] logs) => GilLedgerCause.Split(changes, logs) is { } pairs
        ? string.Join(' ', pairs.Select(pair => $"{pair.Cause.Kind}:{pair.Cause.ItemId}x{pair.Cause.ItemQuantity}/{pair.Log.LogMessageId}")) : "one row";

    internal static void Run() {
        var potion = Log(1687, 4551, 3, 120); var ether = Log(1687, 4555, 1, 80); var sold = Log(1688, 5057, 2, 36);
        Check(Split([-120, -80], potion, ether) == "vendor_purchase:4551x3/1687 vendor_purchase:4555x1/1687", "two purchases keep an item each");
        Check(Split([-120, 36], potion, sold) == "vendor_purchase:4551x3/1687 vendor_sale:5057x2/1688", "a purchase and a sale");
        Check(Split([-120, 36, -80], potion, sold, ether) == "vendor_purchase:4551x3/1687 vendor_sale:5057x2/1688 vendor_purchase:4555x1/1687", "three in a row");
        Check(Split([-500, 300], Log(533, 0, 0, 0), Log(1605, 300)) == "teleport:x/533 quest_or_leve_reward:x/1605", "a teleport and a reward");
        Check(Split([-120, -80], potion, Log(3231, 1), ether) == "vendor_purchase:4551x3/1687 vendor_purchase:4555x1/1687", "a message without a proof is passed over");
        Check(Split([-500, -90], Log(533, 0, 0, 0), Log(1385, 0)) == "teleport:x/533 repair:x/1385", "a teleport and a repair");
        // Any doubt keeps the burst as one row.
        Check(Split([-500, -90], Log(533, 0, 0, 0), Log(533, 0, 0, 0), Log(1385, 0)) == "one row", "a message left over that would confirm another cause");
        Check(Split([-120, -580], potion, ether, Log(533, 0, 0, 0)) == "one row", "a purchase read together with a teleport");
        Check(Split([-120, -80], potion, ether, Log(1605, 300)) == "one row", "a reward message that fits no change");
        Check(Split([-80, -500], Log(533, 0, 0, 0), Log(533, 0, 0, 0)) == "one row", "an unknown change beside a teleport with two messages");
        Check(Split([-120, -500], potion, Log(533, 0, 0, 0, 0)) == "vendor_purchase:4551x3/1687 teleport:x/533", "a purchase, then a teleport");
        Check(Split([-120], potion, ether) == "one row", "a single change");
        Check(Split([-120, -80], potion) == "one row", "one message for two changes");
        Check(Split([-120, -81], potion, ether) == "one row", "an amount that does not match");
        Check(Split([-80, -120], potion, ether) == "one row", "messages in another order");
        Check(Split([-120, 500], potion, Log(1603, 1)) == "one row", "a cause that is only inferred");
        Check(Split([-500, -90, -70], Log(533, 0, 0, 0), Log(1385, 0), Log(533, 0, 0, 0), Log(1385, 0)) == "one row", "two ways to pair them");
        Check(Split(Enumerable.Repeat(-120L, 9).ToArray(), Enumerable.Repeat(potion, 9).ToArray()) == "one row", "too many changes");
        Check(Split([-120, -120], Enumerable.Repeat(potion, 13).ToArray()) == "one row", "too many messages");
        Check(Split(Enumerable.Repeat(-120L, 8).ToArray(), Enumerable.Repeat(potion, 12).ToArray()) == string.Join(' ', Enumerable.Repeat("vendor_purchase:4551x3/1687", 8)),
            "the largest burst: a merchant's message has the amount, so each change is one purchase of 3");
        // A market purchase's message has no amount.
        var board = Log(734, 4551, 99); var other = Log(734, 4555, 5);
        Check(Split([-300, -100], board, board) == "market_purchase:4551x99/734 market_purchase:4551x99/734", "two market purchases");
        Check(Split([-300, -100], board, board, board) == "market_purchase:4551x/734 market_purchase:4551x/734", "three equal market purchases in two changes: no number of pieces");
        Check(Split([-300, -100], board, Log(734, 1_004_551, 99), board) == "market_purchase:4551x/734 market_purchase:4551x/734", "nor when one of them was high quality");
        Check(Split([-300, -100], board, board, other) == "one row", "three market purchases of two kinds in two changes");
        Check(Split([-300, 36, -50], board, board, sold, other) == "market_purchase:4551x/734 vendor_sale:5057x2/1688 market_purchase:4555x5/734", "a purchase that stands alone keeps its number");

        var repair0 = Log(1385, 0);
        // One change, one row: the number of pieces only when one market purchase was seen since the last row.
        string Single(long change, GilLedgerLogEvidence log, params GilLedgerLogEvidence[] since) => GilLedgerCause.Single(change, log, null, since) is var cause ? $"{cause.Kind}:{cause.ItemId}x{cause.ItemQuantity}" : "";
        Check(Single(-300, board, board) == "market_purchase:4551x99", "one market purchase in one change");
        Check(Single(-600, board, board, board) == "market_purchase:4551x", "two equal messages for one change: no number of pieces");
        Check(Single(-600, board, Log(734, 1_004_551, 99), board) == "market_purchase:4551x", "nor when one of them was high quality");
        Check(Single(-600, other, board, other) == "market_purchase:x" && Single(-900, board, board, other, board) == "market_purchase:x", "different items for one change: no item either");
        Check(Single(-300, board) == "market_purchase:4551x", "nor from a message that belongs to the row before");
        Check(Single(-120, potion) == "vendor_purchase:4551x3" && Single(-120, potion, board, other) == "vendor_purchase:4551x3", "a merchant's message proves its own number");
        // The market board's other message, for a single piece: only the item.
        var one = Log(735, 4551);
        Check(Single(-94490, one, one) == "market_purchase:4551x1" && GilLedgerCause.Single(-94490, one, null, [one]).Confidence == "confirmed", "a single piece from the market board");
        Check(Single(-300, Log(735, 1_004_551), Log(735, 1_004_551)) == "market_purchase:4551x1", "a single piece of high quality");
        Check(Single(-300, Log(735, 4551, 1), Log(735, 4551, 1)) == "market_purchase:4551x1" && Single(-300, Log(735, 4551, 3), Log(735, 4551, 3)) == "market_purchase:4551x", "a second value that isn't one piece: no number");
        Check(Single(300, one, one) == "unclassified:x" && Single(-300, Log(735, 0), Log(735, 0)) == "unclassified:x", "Gil received, or no item");
        Check(Single(-600, one, one, one) == "market_purchase:4551x" && Single(-600, one, board, one) == "market_purchase:4551x" && Single(-600, one, other, one) == "market_purchase:x", "with a second purchase in the same change");
        Check(Single(-700, one, one, repair0) == "unclassified:x" && Single(-700, repair0, one, repair0) == "unclassified:x", "with a repair in the same change");
        Check(Split([-300, -100], one, other) == "market_purchase:4551x1/735 market_purchase:4555x5/734" && Split([-300, -100], one, one) == "market_purchase:4551x1/735 market_purchase:4551x1/735", "two purchases in a row");
        // Several causes in one change: the newest message doesn't name it alone.
        var port = Log(533, 0, 0, 0, 0); var repair = Log(1385, 0); var quest = Log(952, 1); var paid = Log(1605, 500);
        Check(Single(-700, port, repair, port) == "unclassified:x" && Single(-700, repair, port, repair) == "unclassified:x", "a repair and a teleport in one change");
        Check(Single(-300, repair, board, other) == "unclassified:x" && Single(-300, board, repair, board) == "unclassified:x", "a market purchase and a repair in one change");
        Check(Single(400, quest, port, quest) == "unclassified:x" && Single(400, Log(1603, 1), port, Log(1603, 1)) == "unclassified:x", "a teleport and a quest's reward in one change");
        Check(GilLedgerCause.Single(-700, port, null, [repair, port]).Confidence == "inferred", "and nothing about it is confirmed");
        Check(Single(-90, port, Log(533, 0, 0, 0), port) == "teleport:x" && Single(-90, repair, repair) == "repair:x" && Single(-90, repair) == "repair:x", "several messages of one cause");
        Check(Single(500, paid, port, paid) == "quest_or_leve_reward:x" && Single(501, paid, paid) == "unclassified:x", "a message that names the whole amount proves it");
        Check(Single(-300, repair, Log(1603, 1), Log(736, 1), repair) == "repair:x", "messages that confirm no cause don't count");
        Check(GilLedgerCause.Single(36, port, new(DateTime.UtcNow, 5057, 1, 36, "r1", "r1"), [port, repair]).Kind == "retainer_sale", "a sale of the same amount in the chat proves it");

        // A teleport's message holds three or four zeros. Entering or leaving a sanctuary is not a payment and not a second cause.
        Check(Single(-310, port, port) == "teleport:x" && GilLedgerCause.Single(-310, port, null, [port]).Confidence == "confirmed", "a teleport with four zeros");
        Check(Single(-310, Log(533, 0, 0, 0), Log(533, 0, 0, 0)) == "teleport:x", "a teleport with three zeros");
        foreach (var other533 in new[] { Log(533), Log(533, 0, 0), Log(533, 0, 0, 0, 0, 0), Log(533, 0, 5, 0), Log(533, 0, 0, 0, 5) })
            Check(Single(-310, other533, other533) == "unclassified:x", "another action's message: " + string.Join(',', other533.IntegerParameters));
        Check(Single(310, port, port) == "unclassified:x", "a teleport never brings Gil");
        foreach (var sanctuary in new[] { Log(732, 0, 0, 0), Log(733, 0, 0, 0) }) {
            Check(Single(-300, sanctuary, sanctuary) == "unclassified:x", "a payment beside the edge of a sanctuary is not a teleport");
            Check(Single(-90, repair, sanctuary, repair) == "repair:x" && Single(-300, board, sanctuary, board) == "market_purchase:4551x99"
                && Single(-300, one, sanctuary, one) == "market_purchase:4551x1" && Single(-310, port, sanctuary, port) == "teleport:x", "nor a second cause");
        }
        // The balances of one burst.
        var t0 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc); DateTime At(double seconds) => t0.AddSeconds(seconds);
        var burst = new GilBurst(); var logs = new List<GilLedgerLogEvidence>(); var chat = new List<GilLedgerChatEvidence>();
        string Rows(long before) => burst.Separate(before, logs, chat) is { } parts
            ? string.Join(' ', parts.Select(part => $"{part.Change}@{Math.Round((part.AtUtc - t0).TotalSeconds, 3)}:{part.Cause.Kind}/{part.Log.LogMessageId}")) : "one row";
        burst.Note(null, 1000, At(0)); burst.Note(1000, 1000, At(0)); burst.Note(1000, null, At(0));
        logs.Add(potion with { ObservedAtUtc = At(0.1) }); burst.Note(1000, 880, At(0.1)); burst.Note(1000, 880, At(0.2));
        Check(Rows(1000) == "one row", "one change is one row");
        logs.Add(ether with { ObservedAtUtc = At(0.3) }); burst.Note(1000, 800, At(0.3));
        Check(Rows(1000) == "-120@0.1:vendor_purchase/1687 -80@0.3:vendor_purchase/1687", "each change keeps its amount, time and message");
        GilLedgerChatEvidence Sale(double at, long amount, string? retainer) => new(At(at), 5057, 1, amount, retainer, retainer);
        chat.Add(Sale(0.2, 36, "r1")); chat.Add(Sale(0.2, 5000, "r1"));
        Check(Rows(1000) == "-120@0.1:vendor_purchase/1687 -80@0.3:vendor_purchase/1687", "a retainer's sale of another amount");
        logs.Add(sold with { ObservedAtUtc = At(0.4) }); burst.Note(1000, 836, At(0.4));
        Check(Rows(1000) == "one row", "a change that may be a retainer's sale");
        chat.Clear(); chat.Add(Sale(0.4, 36, null)); Check(Rows(1000).Split(' ').Length == 3, "a sale of the player's own");
        logs.Add(potion with { ObservedAtUtc = At(0.5) }); burst.Note(1000, 716, At(0.5));
        Check(Rows(1000).Split(' ').Length == 4, "a purchase and a sale of one burst");
        logs.Add(Log(737, 5) with { ObservedAtUtc = At(0.6) }); Check(Rows(1000) == "one row", "Gil given to a retainer goes its own way");
        burst.Clear(At(1)); burst.Note(716, 596, At(1.1)); burst.Note(716, 516, At(1.2));
        Check(Rows(716) == "one row", "messages of an earlier burst are not used again");
        logs.Add(potion with { ObservedAtUtc = At(1.1) }); logs.Add(ether with { ObservedAtUtc = At(1.2) });
        Check(Rows(716) == "-120@1.1:vendor_purchase/1687 -80@1.2:vendor_purchase/1687", "the next burst starts afresh");
        burst.Clear(At(1.5)); logs.Clear(); logs.Add(board with { ObservedAtUtc = At(1.4) }); logs.Add(board with { ObservedAtUtc = At(1.6) }); logs.Add(potion with { ObservedAtUtc = At(1.7) });
        Check(burst.SinceLastRow(logs).Length == 2, "only messages since the last row count");
        logs.Add(board with { ObservedAtUtc = At(1.8) }); Check(burst.SinceLastRow(logs).Length == 3, "and all of them");
        // For the sync log: how many changes, teleport messages and market purchase messages since the last row.
        Check(burst.MessageCounts(logs) is null, "messages without a change of the balance: no line");
        burst.Note(716, 596, At(1.8)); Check(burst.MessageCounts(logs) == (1, 0, 2), "one change with two market purchase messages, the vendor's not counted: " + burst.MessageCounts(logs));
        burst.Note(716, 500, At(1.9)); foreach (var id in new uint[] { 533, 732, 733, 1385, 736 }) logs.Add(Log(id, 0, 0, 0) with { ObservedAtUtc = At(1.9) });
        Check(burst.MessageCounts(logs) == (2, 1, 2), "a teleport's message, not the ones about a sanctuary: " + burst.MessageCounts(logs));
        burst.Clear(At(1.95)); burst.Note(500, 400, At(1.96)); Check(burst.MessageCounts(logs) is null, "a change without such a message: no line");
        logs.Add(Log(533, 0, 0, 0, 0) with { ObservedAtUtc = At(1.97) }); Check(burst.MessageCounts(logs) == (1, 1, 0), "one teleport with one message");
        logs.Add(Log(735, 4551) with { ObservedAtUtc = At(1.98) }); Check(burst.MessageCounts(logs) == (1, 1, 1), "a single piece counts as a market purchase: " + burst.MessageCounts(logs));
        burst.Clear(At(2)); logs.Clear();
        for (var i = 1; i <= 12; i++) { burst.Note(10000, 10000 - 120 * i, At(2 + i / 10.0)); logs.Add(potion with { ObservedAtUtc = At(2 + i / 10.0) }); }
        Check(Rows(10000) == "one row", "more changes than can be separated");
        Console.WriteLine($"Gil causes PASS: {checks}");
    }
}
