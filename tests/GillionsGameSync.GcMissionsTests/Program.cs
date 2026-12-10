using System.Text.Json;
using GillionsGameSync;

// Testing 0.0.128.0 (PP 12-09): the GC missions capture policy. Each check is named; a failure prints its name.
var passed = 0;
var failed = new List<string>();
void Check(bool condition, string name) { if (condition) passed++; else failed.Add(name); }

GcMissionSlot S(uint item, int quantity) => new(item, quantity);
GcMissionSlot[] FullSupply() => [S(5061, 2), S(5062, 3), S(5063, 1), S(5064, 1), S(5065, 4), S(5066, 1), S(5067, 2), S(5068, 1)];
GcMissionSlot[] FullProvisioning() => [S(5111, 10), S(5112, 20), S(5113, 5)];
GcMissionsRead Full() => new(true, true, FullSupply(), FullProvisioning());
var at = new DateTime(2026, 12, 9, 18, 30, 0, DateTimeKind.Utc);

// Slots and validity.
Check(GcMissionsPolicy.Valid(S(1, 1)) && GcMissionsPolicy.Valid(S(1, 999)), "valid: quantity 1 and 999");
Check(!GcMissionsPolicy.Valid(S(0, 5)), "invalid: item 0");
Check(!GcMissionsPolicy.Valid(S(5, 0)) && !GcMissionsPolicy.Valid(S(5, 1000)) && !GcMissionsPolicy.Valid(S(5, -1)), "invalid: quantity 0, 1000, -1");
// 0.0.129.0: the Site's itemId bound (MAX_ITEM_ID 2147483647); a row past it would get the whole upload refused.
Check(GcMissionsPolicy.Valid(S(int.MaxValue, 1)) && !GcMissionsPolicy.Valid(S((uint)int.MaxValue + 1, 1)) && !GcMissionsPolicy.Valid(S(uint.MaxValue, 1)),
    "valid: itemId up to 2147483647, not past it");

// Build.
Check(GcMissionsPolicy.Build(GcMissionsRead.NoAgent, at) is null, "build: no agent is nothing");
Check(GcMissionsPolicy.Build(GcMissionsRead.NoBlock, at) is null, "build: no block is nothing");
Check(GcMissionsPolicy.Build(GcMissionsRead.Inactive, at) is null, "build: an inactive agent is nothing");
Check(GcMissionsRead.Inactive is { Agent: true, Block: false, Active: false, Error: null } && GcMissionsRead.NoBlock.Active && GcMissionsRead.NoAgent.Active,
    "read: only Inactive is not active");
Check(GcMissionsPolicy.Build(new(false, true, FullSupply(), FullProvisioning()), at) is null, "build: full slots without the agent are nothing");
Check(GcMissionsPolicy.Build(new(true, false, FullSupply(), FullProvisioning()), at) is null, "build: full slots without the block are nothing");
Check(GcMissionsPolicy.Build(GcMissionsRead.Failed(new InvalidOperationException("x")), at) is null, "build: a failed read is nothing");
Check(GcMissionsPolicy.Build(new(true, true, FullSupply()[..7], FullProvisioning()), at) is null, "build: 7 supply slots is nothing");
Check(GcMissionsPolicy.Build(new(true, true, FullSupply(), FullProvisioning()[..2]), at) is null, "build: 2 provisioning slots is nothing");
Check(GcMissionsPolicy.Build(new(true, true, new GcMissionSlot[8], new GcMissionSlot[3]), at) is null, "build: all-empty block is nothing");
var full = GcMissionsPolicy.Build(Full(), at);
Check(full is { Complete: true } && full.Supply.SequenceEqual(FullSupply()) && full.Provisioning.SequenceEqual(FullProvisioning()), "build: full block is complete, slot order kept");
Check(full?.CapturedAtUtc == at && full.CapturedAtUtc.Kind == DateTimeKind.Utc, "build: capturedAt is the read time in UTC");
var gapSupply = FullSupply(); gapSupply[2] = S(0, 0);
var gap = GcMissionsPolicy.Build(new(true, true, gapSupply, FullProvisioning()), at);
Check(gap is { Complete: false } && gap.Supply.Length == 7 && !gap.Supply.Contains(S(0, 0)) && gap.Provisioning.Length == 3, "build: an empty supply slot is left out, not complete");
var badProvisioning = FullProvisioning(); badProvisioning[1] = S(5112, 1000);
var bad = GcMissionsPolicy.Build(new(true, true, FullSupply(), badProvisioning), at);
Check(bad is { Complete: false } && bad.Provisioning.Length == 2 && bad.Supply.Length == 8, "build: an out-of-range quantity is left out, not complete");
var onlyProvisioning = GcMissionsPolicy.Build(new(true, true, new GcMissionSlot[8], FullProvisioning()), at);
Check(onlyProvisioning is { Complete: false } && onlyProvisioning.Supply.Length == 0 && onlyProvisioning.Provisioning.Length == 3, "build: provisioning alone is kept, not complete");

// Missions day: the reset is 20:00 UTC.
Check(GcMissionsPolicy.MissionsDay(new DateTime(2026, 12, 9, 19, 59, 59, DateTimeKind.Utc)) == new DateOnly(2026, 12, 9), "day: 19:59:59 UTC is the day that started at 20:00 the day before");
Check(GcMissionsPolicy.MissionsDay(new DateTime(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc)) == new DateOnly(2026, 12, 10), "day: 20:00 UTC starts the next missions day");
Check(GcMissionsPolicy.MissionsDay(new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc)) == new DateOnly(2026, 12, 9), "day: midnight UTC is the same missions day as 19:59");

// Change rule.
var same = GcMissionsPolicy.Build(Full(), at.AddMinutes(30))!;
Check(GcMissionsPolicy.Changed(null, full!), "change: nothing kept is a change");
Check(!GcMissionsPolicy.Changed(full, same), "change: same rows, same missions day is no change");
Check(GcMissionsPolicy.Changed(full, GcMissionsPolicy.Build(Full(), new DateTime(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc))!), "change: same rows after the 20:00 reset is a change");
var other = FullSupply(); other[7] = S(5069, 1);
Check(GcMissionsPolicy.Changed(full, GcMissionsPolicy.Build(new(true, true, other, FullProvisioning()), at)!), "change: a different supply item is a change");
var more = FullProvisioning(); more[0] = S(5111, 11);
Check(GcMissionsPolicy.Changed(full, GcMissionsPolicy.Build(new(true, true, FullSupply(), more), at)!), "change: a different provisioning quantity is a change");
Check(GcMissionsPolicy.Changed(gap, GcMissionsPolicy.Build(Full(), at)!), "change: becoming complete is a change");

// Store: per character, on change only.
GcMissionsStore.Clear();
Check(!GcMissionsStore.Offer(0, full!) && GcMissionsStore.For(0) is null, "store: no character keeps nothing");
Check(GcMissionsStore.Offer(11, full!) && GcMissionsStore.For(11) == full, "store: first capture is kept");
Check(!GcMissionsStore.Offer(11, same) && GcMissionsStore.For(11) == full, "store: an unchanged re-read keeps the first capture and its time");
Check(GcMissionsStore.For(22) is null, "store: another character sees nothing");
Check(GcMissionsStore.Offer(22, same) && GcMissionsStore.For(22) == same && GcMissionsStore.For(11) is null, "store: another character's capture replaces it");
GcMissionsStore.Clear();
Check(GcMissionsStore.For(22) is null, "store: logout clears it");

// The agreed payload, exactly.
var payload = JsonSerializer.Serialize(GcMissionsPolicy.Payload(GcMissionsPolicy.Build(new(true, true,
    [S(5061, 2), S(0, 0), S(0, 0), S(0, 0), S(0, 0), S(0, 0), S(0, 0), S(0, 0)], [S(5111, 10), S(0, 0), S(0, 0)]), at)!,
    new { name = "A B", world = "W" }));
Check(payload == "{\"character\":{\"name\":\"A B\",\"world\":\"W\"},\"schemaVersion\":1,\"capturedAt\":\"2026-12-09T18:30:00Z\",\"complete\":false,"
    + "\"supply\":[{\"itemId\":5061,\"quantity\":2,\"classJobId\":null,\"hqBonus\":null,\"turnedIn\":null}],"
    + "\"provisioning\":[{\"itemId\":5111,\"quantity\":10,\"classJobId\":null,\"hqBonus\":null,\"turnedIn\":null}]}", "payload: the agreed shape, exactly");
var fullPayload = JsonDocument.Parse(JsonSerializer.Serialize(GcMissionsPolicy.Payload(full!, new { name = "A", world = "W" }))).RootElement;
Check(fullPayload.GetProperty("complete").GetBoolean() && fullPayload.GetProperty("supply").GetArrayLength() == 8
    && fullPayload.GetProperty("provisioning").GetArrayLength() == 3, "payload: a full capture is 8 + 3 rows, complete");
Check(!payload.Contains("seal", StringComparison.OrdinalIgnoreCase) && !payload.Contains("exp", StringComparison.OrdinalIgnoreCase)
    && !payload.Contains("reward", StringComparison.OrdinalIgnoreCase), "payload: no seals, experience or rewards");
Check(GcMissionsPolicy.Resource == "gc_missions" && GcMissionsPolicy.SchemaVersion == 1, "payload: category gc_missions, schema 1");

// 0.0.129.0 (PP 12-10): every payload the plugin can build passes the Site's intake rules (FFXIV-Gillions #1268,
// apps/web/src/features/game-sync/gc-missions-intake.mjs), mirrored here without the clock check.
{
    string[] topKeys = ["character", "schemaVersion", "capturedAt", "complete", "supply", "provisioning"];
    string[] rowKeys = ["itemId", "quantity", "classJobId", "hqBonus", "turnedIn"];
    bool NullOrBool(JsonElement v) => v.ValueKind is JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False;
    bool RowOk(JsonElement row, int jobMin, int jobMax) =>
        row.ValueKind == JsonValueKind.Object && row.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(rowKeys.Order())
        && row.GetProperty("itemId").TryGetInt64(out var item) && item is >= 1 and <= int.MaxValue
        && row.GetProperty("quantity").TryGetInt64(out var quantity) && quantity is >= 1 and <= 999
        && (row.GetProperty("classJobId").ValueKind == JsonValueKind.Null || row.GetProperty("classJobId").TryGetInt32(out var job) && job >= jobMin && job <= jobMax)
        && NullOrBool(row.GetProperty("hqBonus")) && NullOrBool(row.GetProperty("turnedIn"));
    bool SiteAccepts(JsonElement p) =>
        p.ValueKind == JsonValueKind.Object && p.EnumerateObject().Select(x => x.Name).Order().SequenceEqual(topKeys.Order())
        && p.GetProperty("schemaVersion").ValueKind == JsonValueKind.Number && p.GetProperty("schemaVersion").GetInt32() == 1
        && System.Text.RegularExpressions.Regex.IsMatch(p.GetProperty("capturedAt").GetString() ?? "", @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{3})?Z$")
        && p.GetProperty("complete").ValueKind is JsonValueKind.True or JsonValueKind.False
        && p.GetProperty("supply") is { ValueKind: JsonValueKind.Array } supply && supply.GetArrayLength() <= 8 && supply.EnumerateArray().All(r => RowOk(r, 8, 15))
        && p.GetProperty("provisioning") is { ValueKind: JsonValueKind.Array } prov && prov.GetArrayLength() <= 3 && prov.EnumerateArray().All(r => RowOk(r, 16, 18));
    JsonElement Sent(GcMissionsRead read) => JsonDocument.Parse(JsonSerializer.Serialize(
        GcMissionsPolicy.Payload(GcMissionsPolicy.Build(read, at)!, new { name = "A B", world = "W" }))).RootElement;
    var edge = FullSupply(); edge[0] = S(int.MaxValue, 999); edge[1] = S((uint)int.MaxValue + 1, 1); edge[2] = S(5, 1000); edge[3] = S(uint.MaxValue, 0);
    var reads = new (string Name, GcMissionsRead Read)[] {
        ("full", Full()), ("one gap", new(true, true, gapSupply, FullProvisioning())), ("provisioning only", new(true, true, new GcMissionSlot[8], FullProvisioning())),
        ("supply only", new(true, true, FullSupply(), new GcMissionSlot[3])), ("edge values", new(true, true, edge, FullProvisioning())),
    };
    foreach (var (name, read) in reads) Check(SiteAccepts(Sent(read)), "site intake: accepts the " + name + " payload");
    var edgeSent = Sent(new(true, true, edge, FullProvisioning()));
    Check(edgeSent.GetProperty("supply").GetArrayLength() == 5 && !edgeSent.GetProperty("complete").GetBoolean(),
        "site intake: rows past the Site's bounds are left out and the capture is not complete");
    // The mirror itself refuses what the Site refuses, so the checks above can fail.
    Check(!SiteAccepts(JsonDocument.Parse("{\"schemaVersion\":1,\"capturedAt\":\"2026-12-09T18:30:00Z\",\"complete\":true,\"supply\":[],\"provisioning\":[],\"extra\":1}").RootElement)
        && !SiteAccepts(JsonDocument.Parse("{\"character\":{},\"schemaVersion\":1,\"capturedAt\":\"2026-12-09T18:30:00Z\",\"complete\":true,\"supply\":[{\"itemId\":1,\"quantity\":1,\"classJobId\":null,\"hqBonus\":null}],\"provisioning\":[]}").RootElement)
        && !SiteAccepts(JsonDocument.Parse("{\"character\":{},\"schemaVersion\":1,\"capturedAt\":\"2026-12-09 18:30:00\",\"complete\":true,\"supply\":[],\"provisioning\":[]}").RootElement),
        "site intake mirror: refuses an extra key, a missing row key and a non-UTC time");
}

// 0.0.129.0 (PP 12-10): a 400 INVALID_GC_MISSIONS refusal is not retried; other answers keep the ordinary rules.
Check(GcMissionsPolicy.ShapeRefused(400, "INVALID_GC_MISSIONS") && GcMissionsPolicy.RefusalCode == "INVALID_GC_MISSIONS", "refusal: 400 INVALID_GC_MISSIONS is the shape refusal");
Check(!GcMissionsPolicy.ShapeRefused(400, "INVALID_PAYLOAD") && !GcMissionsPolicy.ShapeRefused(400, "") && !GcMissionsPolicy.ShapeRefused(400, "invalid_gc_missions"),
    "refusal: another 400 code is not");
Check(!GcMissionsPolicy.ShapeRefused(401, "INVALID_GC_MISSIONS") && !GcMissionsPolicy.ShapeRefused(409, "INVALID_GC_MISSIONS")
    && !GcMissionsPolicy.ShapeRefused(429, "INVALID_GC_MISSIONS") && !GcMissionsPolicy.ShapeRefused(503, "INVALID_GC_MISSIONS"), "refusal: another status is not");
{
    var uploads = new GcMissionsUploadGate();
    Check(uploads.Allows("A") && uploads.Allows(""), "upload gate: nothing refused allows every revision");
    uploads.Refuse("A");
    Check(!uploads.Allows("A") && !uploads.Allows("A") && uploads.Allows("B"), "upload gate: a refused revision stays held; another goes");
    uploads.Refuse("B");
    Check(!uploads.Allows("A") && !uploads.Allows("B") && uploads.Allows("C"), "upload gate: every refused revision stays held");
    Check(uploads.Allows("a"), "upload gate: revisions compare exactly");
}

// Diagnostic lines.
Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, GcMissionsRead.NoAgent) == "Gillions GC missions: timers window open: no supply agent.", "line: no agent");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Supply, GcMissionsMoment.AfterClose, GcMissionsRead.NoBlock) == "Gillions GC missions: supply window after_close: agent has no missions block.", "line: no block after close");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, GcMissionsRead.Inactive) == "Gillions GC missions: timers window open: supply agent not active, not read.", "line: inactive agent");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Supply, GcMissionsMoment.Open, GcMissionsRead.Failed(new InvalidOperationException("secret"))) == "Gillions GC missions: supply window open: read failed (InvalidOperationException).", "line: a failed read names the type, never the message");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, new(true, true, gapSupply, FullProvisioning()))
    == "Gillions GC missions: timers window open: supply 7/8 [0=5061x2 1=5062x3 2=0x0 3=5064x1 4=5065x4 5=5066x1 6=5067x2 7=5068x1], provisioning 3/3 [0=5111x10 1=5112x20 2=5113x5].", "line: slots in order with counts");

// 0.0.128.1 (owner log 12-10: the Timers detail re-read about 4 times a second, 26 identical lines in 6 s): a read is logged
// only when it differs from the last one logged. A kept capture always logs; a window opening starts again.
{
    var gate = new GcMissionsLogGate();
    var timers = GcMissionsWindow.Timers;
    var open = GcMissionsMoment.Open;
    Check(gate.Logs(timers, open, GcMissionsRead.Inactive, false), "log gate: the first read logs");
    Check(!gate.Logs(timers, open, GcMissionsRead.Inactive, false) && !gate.Logs(timers, open, GcMissionsRead.Inactive, false),
        "log gate: the same read again does not");
    Check(gate.Logs(timers, open, GcMissionsRead.NoBlock, false), "log gate: the agent becoming active logs");
    Check(gate.Logs(GcMissionsWindow.Supply, open, GcMissionsRead.NoBlock, false), "log gate: another window logs");
    Check(gate.Logs(GcMissionsWindow.Supply, GcMissionsMoment.AfterClose, GcMissionsRead.NoBlock, false), "log gate: another moment logs");
    Check(gate.Logs(GcMissionsWindow.Supply, open, Full(), false) && !gate.Logs(GcMissionsWindow.Supply, open, Full(), false),
        "log gate: the rows appearing log once");
    var changed = FullSupply(); changed[3] = S(5064, 2);
    Check(gate.Logs(GcMissionsWindow.Supply, open, new(true, true, changed, FullProvisioning()), false), "log gate: one quantity changing logs");
    var item = FullProvisioning(); item[2] = S(5114, 5);
    Check(gate.Logs(GcMissionsWindow.Supply, open, new(true, true, changed, item), false), "log gate: one provisioning item changing logs");
    Check(gate.Logs(GcMissionsWindow.Supply, open, new(true, true, changed, item), true), "log gate: a kept capture always logs");
    var failure = GcMissionsRead.Failed(new InvalidOperationException("x"));
    Check(gate.Logs(GcMissionsWindow.Supply, open, failure, false) && !gate.Logs(GcMissionsWindow.Supply, open, GcMissionsRead.Failed(new InvalidOperationException("y")), false),
        "log gate: a failed read logs once per exception type");
    Check(gate.Logs(GcMissionsWindow.Supply, open, GcMissionsRead.Failed(new NullReferenceException()), false), "log gate: another exception type logs");
    gate.Reset();
    Check(gate.Logs(GcMissionsWindow.Supply, open, GcMissionsRead.Failed(new NullReferenceException()), false), "log gate: after a window opens (reset) the first read logs again");
    Check(gate.Logs(timers, open, GcMissionsRead.NoAgent, false) && gate.Logs(timers, open, GcMissionsRead.Inactive, false),
        "log gate: no agent and an inactive agent are different reads");
    Check(gate.Logs(timers, open, GcMissionsRead.NoAgent, false) && gate.Logs(timers, open, GcMissionsRead.NoBlock, false),
        "log gate: no agent and an active agent without a block are different reads");
}

// 0.0.128.1 (owner 12-10: the Timers Supply & Provisioning popup lists all 11 rows while the supply agent is inactive;
// PP 12-10): a local dump of that popup's AtkValues as fixed tokens, to learn whether the rows can be read from it.
// Numbers stay numbers; a text is an item row id when it is exactly an item's name ("i<id>"), else only its length.
{
    uint? Item(string name) => name switch { "Bell Pepper" => 4787, "Claro Walnut Sandals of Crafting" => 36157, _ => null };
    GcAtkValue[] values = [
        new(3, 5, null), new(3, -1, null), new(5, 42, null), new(2, 1, null), new(2, 0, null), new(4, -7, null), new(6, 9, null),
        new(8, 0, "Bell Pepper"), new(40, 0, "Supply Missions"), new(10, 0, "Claro Walnut Sandals of Crafting"), new(9, 0, ""),
        new(7, 3, null), new(11, 0, null), new(0, 0, null), new(1, 0, null), new(8, 0, "bell pepper"), new(35, 12, null),
    ];
    // 0.0.128.2 (PP 12-10; Reviewer 1 note): a 64-bit value outside the 32-bit range (it could be a content id) is its type only;
    // a text token names its type: s (string), w (wide string), c (const string); an item name is i<id> whatever its type.
    GcAtkValue[] wide = [
        new(4, 0x0040000012345678, null), new(6, 4294967296, null), new(6, 4294967295, null), new(4, -2147483648, null),
        new(4, -2147483649, null), new(36, 0x0040000012345678, null), new(4, 3000000000, null),
        // Reviewer 1 (0.0.128.2 note): a UInt64 with the top bit set is still past the 32-bit range (an unsigned compare).
        new(6, unchecked((long)0x8000000000000001), null),
        new(10, 0, "Requested"), new(9, 0, "Bell Pepper"), new(41, 0, "abc"), new(42, 0, "Qty."),
    ];
    var wideTokens = GcTimersDump.Tokens(wide, Item);
    Check(wideTokens.SequenceEqual(["t4", "t6", "4294967295", "-2147483648", "t4", "t4", "3000000000", "t6", "c9", "i4787", "w3", "c4"]),
        "dump: 64-bit values outside the 32-bit range are masked; text tokens carry their type; got " + string.Join(",", wideTokens));
    var tokens = GcTimersDump.Tokens(values, Item);
    Check(tokens.SequenceEqual(["5", "-1", "42", "1", "0", "-7", "9", "i4787", "s15", "i36157", "w0", "t7", "t11", "t0", "t1", "s11", "12"]),
        "dump: numbers, bools, item names as ids, other text as its length, other types by type, the managed flag ignored; got " + string.Join(",", tokens));
    var many = Enumerable.Range(0, GcTimersDump.MaxValues + 40).Select(i => new GcAtkValue(3, i, null)).ToArray();
    Check(GcTimersDump.Tokens(many, Item).Length == GcTimersDump.MaxValues, "dump: capped at MaxValues");
    Check(GcTimersDump.MaxValues == 400, "dump: the cap is 400 (the popup has 313 values; owner log 12-10)");
    Check(GcTimersDump.Tokens([], Item).Length == 0, "dump: no values, no tokens");
    Check(!GcTimersDump.Tokens([new(8, 0, "player@example.com")], Item).Any(t => t.Contains('@')), "dump: text never leaves as text");
    var gate = new GcChangeGate();
    Check(gate.Changed("a") && !gate.Changed("a") && gate.Changed("b") && gate.Changed("a"), "change gate: logs only a change");
    gate.Reset();
    Check(gate.Changed("a"), "change gate: after a reset the same dump logs again");
}

foreach (var name in failed) Console.WriteLine("FAIL " + name);
Console.WriteLine($"GC missions policy: {passed} passed, {failed.Count} failed.");
return failed.Count == 0 ? 0 : 1;
