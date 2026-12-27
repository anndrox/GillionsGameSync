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
        Check(Split([-500, -90], Log(533, 0, 0, 0), Log(732, 0, 0, 0), Log(1385, 0)) == "one row", "a message left over that would confirm another cause");
        Check(Split([-120], potion, ether) == "one row", "a single change");
        Check(Split([-120, -80], potion) == "one row", "one message for two changes");
        Check(Split([-120, -81], potion, ether) == "one row", "an amount that does not match");
        Check(Split([-80, -120], potion, ether) == "one row", "messages in another order");
        Check(Split([-120, 500], potion, Log(1603, 1)) == "one row", "a cause that is only inferred");
        Check(Split([-500, -90, -70], Log(533, 0, 0, 0), Log(1385, 0), Log(533, 0, 0, 0), Log(1385, 0)) == "one row", "two ways to pair them");
        Check(Split(Enumerable.Repeat(-120L, 9).ToArray(), Enumerable.Repeat(potion, 9).ToArray()) == "one row", "too many changes");
        Check(Split([-120, -120], Enumerable.Repeat(potion, 13).ToArray()) == "one row", "too many messages");
        Check(Split(Enumerable.Repeat(-120L, 8).ToArray(), Enumerable.Repeat(potion, 12).ToArray()).Split(' ').Length == 8, "the largest burst");

        // The balances of one burst.
        var t0 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc); DateTime At(double seconds) => t0.AddSeconds(seconds);
        var burst = new GilBurst(); var logs = new List<GilLedgerLogEvidence>();
        string Rows(long before) => burst.Separate(before, logs) is { } parts
            ? string.Join(' ', parts.Select(part => $"{part.Change}@{Math.Round((part.AtUtc - t0).TotalSeconds, 3)}:{part.Cause.Kind}/{part.Log.LogMessageId}")) : "one row";
        burst.Note(null, 1000, At(0)); burst.Note(1000, 1000, At(0)); burst.Note(1000, null, At(0));
        logs.Add(potion with { ObservedAtUtc = At(0.1) }); burst.Note(1000, 880, At(0.1)); burst.Note(1000, 880, At(0.2));
        Check(Rows(1000) == "one row", "one change is one row");
        logs.Add(ether with { ObservedAtUtc = At(0.3) }); burst.Note(1000, 800, At(0.3));
        Check(Rows(1000) == "-120@0.1:vendor_purchase/1687 -80@0.3:vendor_purchase/1687", "each change keeps its amount, time and message");
        logs.Add(sold with { ObservedAtUtc = At(0.4) }); burst.Note(1000, 836, At(0.4));
        logs.Add(potion with { ObservedAtUtc = At(0.5) }); burst.Note(1000, 716, At(0.5));
        Check(Rows(1000).Split(' ').Length == 4, "a purchase and a sale of one burst");
        logs.Add(Log(737, 5) with { ObservedAtUtc = At(0.6) }); Check(Rows(1000) == "one row", "Gil given to a retainer goes its own way");
        burst.Clear(At(1)); burst.Note(716, 596, At(1.1)); burst.Note(716, 516, At(1.2));
        Check(Rows(716) == "one row", "messages of an earlier burst are not used again");
        logs.Add(potion with { ObservedAtUtc = At(1.1) }); logs.Add(ether with { ObservedAtUtc = At(1.2) });
        Check(Rows(716) == "-120@1.1:vendor_purchase/1687 -80@1.2:vendor_purchase/1687", "the next burst starts afresh");
        burst.Clear(At(2)); logs.Clear();
        for (var i = 1; i <= 12; i++) { burst.Note(10000, 10000 - 120 * i, At(2 + i / 10.0)); logs.Add(potion with { ObservedAtUtc = At(2 + i / 10.0) }); }
        Check(Rows(10000) == "one row", "more changes than can be separated");
        Console.WriteLine($"Gil causes PASS: {checks}");
    }
}
