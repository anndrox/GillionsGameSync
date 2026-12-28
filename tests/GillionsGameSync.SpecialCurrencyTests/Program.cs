using System.Text.Json;
using GillionsGameSync;

// Forgejo #1847: the rules for the currencies the game keeps outside the Currency container.
var failed = 0; var passed = 0;
void Check(bool ok, string name) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL " + name); } }
SpecialCurrencyEntry E(uint id, long count, long max = 4000, bool unlimited = false) => new(id, count, max, unlimited);
CurrencyRow[] wallet = [new(1, 1234, "native_client_state"), new(28, 900, "native_client_state")];
uint[] category = [25199, 25200, 33913, 26807, 28063, 21072, 21073];
bool Known(uint id) => category.Contains(id);
SpecialCurrencyRead Build(SpecialCurrencyEntry[] scrips, SpecialCurrencyEntry[] others, SpecialCurrencyEntry[]? area = null, CurrencyRow[]? first = null) =>
    SpecialCurrencyPolicy.Build(first ?? wallet, [scrips, others], area ?? [], Known);
string Row(SpecialCurrencyRead read, uint id) => string.Join("+", read.Rows.Where(row => row.ItemId == id).Select(row => row.Quantity + ":" + row.Source));

var both = Build([E(25199, 120), E(25200, 0)], [E(26807, 700, 1500), E(21072, 0, 65000, true)], [E(31135, 50), E(37549, 0), E(28063, 3)]);
Check(both.State == "read" && both.Reason == "ok", "both lists read");
Check(both.Rows.Take(2).SequenceEqual(wallet), "today's rows come first and stay as they are");
Check(Row(both, 25199) == "120:native_currency_manager" && Row(both, 26807) == "700:native_currency_manager", "the new amounts with their own source");
Check(Row(both, 25200) == "0:native_currency_manager" && both.ZeroIds.SequenceEqual([25200u, 21072u]), "a real 0 in a list that has amounts is sent as 0");
Check(Row(both, 33913) == "" && Row(both, 28063) == "", "an id without an entry is left out, never 0");
Check(both.Rows.All(row => row.ItemId is not (31135 or 37549 or 28063)) && both.Area == 3 && both.AreaHeldIds.SequenceEqual([31135u, 28063u]), "area currencies are counted and never sent");
Check(both.SentIds.SequenceEqual([25199u, 25200u, 26807u, 21072u]), "the ids sent");

var half = Build([E(25199, 0), E(25200, 0)], [E(26807, 700, 1500)]);
Check(half.State == "read" && Row(half, 25199) == "0:native_currency_manager" && Row(half, 26807) == "700:native_currency_manager", "both lists there: no scrips at all is a real 0");
SpecialCurrencyEntry[] scrip = [E(25199, 10)], other = [E(26807, 5, 1500)];
uint[] limitIds = [25199, 26807, 21073, 33913];
var limits = new List<uint>();
foreach (var (scrips, others, reason, name) in new (SpecialCurrencyEntry[], SpecialCurrencyEntry[], string, string)[] {
    ([], [], "missing", "no entries"), ([], other, "missing", "no scrip list"), (scrip, [], "missing", "no second list"),
    ([E(9999999, 5)], other, "missing", "only unknown ids in a list"), ([E(25199, 0)], [E(26807, 0)], "empty", "only zeros"),
    ([E(25199, 4001), E(25200, 5)], other, "limit", "a scrip above its limit"), (scrip, [E(28063, 5), E(26807, 1501, 1500)], "limit", "a currency above its limit"),
    (scrip, [E(21073, -1)], "limit", "a negative amount"), (scrip, [E(33913, (long)int.MaxValue + 1, 0)], "limit", "an amount too large to be one") }) {
    var none = Build(scrips, others);
    Check(none.State == "not_read" && none.Reason == reason && none.Rows.SequenceEqual(wallet) && none.SentIds.Length == 0, "not read, and today's rows alone: " + name);
    if (none.LimitId != 0) limits.Add(none.LimitId);
}

Check(limits.SequenceEqual(limitIds) && both.LimitId == 0, "a limit names the item, nothing else does");

var edge = Build([E(25200, 4000)], [E(28063, 70000, 65000, true), E(21072, 9, 0), E(0, 3), E(21173, 80000, 10)]);
Check(edge.State == "read" && Row(edge, 25200) == "4000:native_currency_manager", "an amount at its limit is sent");
Check(Row(edge, 28063) == "70000:native_currency_manager" && Row(edge, 21072) == "9:native_currency_manager", "no limit: the amount is sent");
Check(Row(edge, 0) == "" && Row(edge, 21173) == "" && edge.LeftOut == 2, "id 0 and an id outside the category are only counted");

var twice = Build([E(25199, 10)], [E(25199, 20), E(26807, 5, 1500)], null, [.. wallet, new(26807, 300, "native_client_state")]);
Check(Row(twice, 25199) == "10:native_currency_manager" && Row(twice, 26807) == "300:native_client_state", "one row per id: the Currency container first, never added up");
Check(twice.Rows.Select(row => row.ItemId).Distinct().Count() == twice.Rows.Length, "no id twice");

var unread = SpecialCurrencyPolicy.Unread(wallet, "runtime");
Check(unread.State == "not_read" && unread.Reason == "runtime" && ReferenceEquals(unread.Rows, wallet) && unread.SentIds.Length == 0, "not read: today's rows unchanged");
Check(JsonSerializer.Serialize(new { items = both.Rows, specialCurrencies = both.State }) ==
    "{\"items\":[{\"itemId\":1,\"quantity\":1234,\"source\":\"native_client_state\"},{\"itemId\":28,\"quantity\":900,\"source\":\"native_client_state\"},"
    + "{\"itemId\":25199,\"quantity\":120,\"source\":\"native_currency_manager\"},{\"itemId\":25200,\"quantity\":0,\"source\":\"native_currency_manager\"},"
    + "{\"itemId\":26807,\"quantity\":700,\"source\":\"native_currency_manager\"},{\"itemId\":21072,\"quantity\":0,\"source\":\"native_currency_manager\"}],\"specialCurrencies\":\"read\"}", "the agreed JSON");
// #1884: the read after every login must give the same contents for the same amounts, or it would be sent again each time.
string Contents(int scrips) { var read = Build([E(25199, scrips), E(25200, 0)], [E(26807, 700, 1500), E(21072, 0, 65000, true)]); return JsonSerializer.Serialize(new { items = read.Rows, specialCurrencies = read.State }); }
Check(Contents(120) == Contents(120) && Contents(120) != Contents(121), "the same amounts give the same contents, another amount does not");
Check(SpecialCurrencyPolicy.MaxEntries == 256, "the size limit of a list");

Console.WriteLine($"Special currency fixtures: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
