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

// 0.0.129.0 (PP 12-12): the rows read from the Timers popup's own values. The two layouts are the owner's 0.0.128.2 sync
// logs' full dumps, value for value: 12-12 00:54Z (8 supply + 3 provisioning) and 12-10 22:24Z (another character, 8 + 2).
// Every other value in those dumps is undefined (t0). Names are texts (s, then i once the item sheet loads).
{
    GcAtkValue N(long n) => new(3, n, null);
    GcAtkValue T(string text) => new(8, 0, text);
    GcAtkValue C() => new(10, 0, "");
    GcAtkValue U() => new(0, 0, null);
    GcAtkValue[] Popup(uint[] supply, int[] supplyQty, int[] supplyFlagA, uint[] provisioning, int[] provisioningQty, int[] provisioningFlagA, int?[] provisioningFlagB) {
        var v = Enumerable.Range(0, GcTimersPopup.Values).Select(_ => U()).ToArray();
        v[0] = N(2); v[56] = N(supply.Length); v[57] = N(provisioning.Length);
        void Section(int start, int slots, int firstJob, uint[] ids, int[] qty, int[] flagA, int?[] flagB) {
            for (var i = 0; i < ids.Length; i++) {
                v[start + i] = T("item " + ids[i]);
                v[start + slots + i] = N(ids[i]);
                v[start + 2 * slots + i] = N(62000 + firstJob + i);
                v[start + 3 * slots + i] = N(qty[i]);
                v[start + 4 * slots + i] = T("text");
                v[start + 5 * slots + i] = C();
                v[start + 6 * slots + i] = N(flagA[i]);
                v[start + 7 * slots + i] = flagB[i] is { } b ? N(b) : U();
            }
        }
        Section(225, 8, 8, supply, supplyQty, supplyFlagA, [1, 1, 1, 1, 1, 1, 1, 1]);
        Section(289, 3, 16, provisioning, provisioningQty, provisioningFlagA, provisioningFlagB);
        return v;
    }
    GcMissionsRead Read(int count, GcAtkValue[] values) {
        try { return GcTimersPopup.Read(count, values); } catch (Exception error) { return GcMissionsRead.Failed(error) with { Popup = true }; }
    }
    uint[] todaySupply = [43277, 42467, 42480, 42466, 42482, 42502, 44159, 44103];
    GcAtkValue[] Today() => Popup(todaySupply, [1, 1, 1, 1, 1, 1, 3, 3], [1, 0, 0, 0, 0, 0, 0, 0], [44005, 43983, 43845], [20, 20, 5], [1, 0, 0], [2, 2, null]);
    var today = Read(313, Today());
    Check(today is { Popup: true, Block: true, Agent: false, Error: null } && today.Supply.Length == 8 && today.Provisioning.Length == 3,
        "popup: the owner's 12-12 popup reads as 8 supply and 3 provisioning slots");
    Check(today.Supply.Select(s => s.ItemId).SequenceEqual(todaySupply) && today.Supply.Select(s => s.Quantity).SequenceEqual([1, 1, 1, 1, 1, 1, 3, 3])
        && today.Supply.Select(s => s.ClassJobId).SequenceEqual(Enumerable.Range(8, 8).Select(j => (int?)j)),
        "popup: supply ids, requested counts and jobs CRP..CUL (8-15) from the id, count and icon columns");
    Check(today.Provisioning.SequenceEqual([new GcMissionSlot(44005, 20, 16), new GcMissionSlot(43983, 20, 17), new GcMissionSlot(43845, 5, 18)]),
        "popup: provisioning 44005x20 MIN, 43983x20 BTN, 43845x5 FSH; no star until proven (PP 12-12)");
    var kept = GcMissionsPolicy.Build(today, at);
    Check(kept is { Complete: true } && kept.Supply.Length == 8 && kept.Provisioning.Length == 3, "popup: all 11 rows make a complete capture");
    var sentRows = kept is null ? [] : JsonDocument.Parse(JsonSerializer.Serialize(GcMissionsPolicy.Payload(kept, new { name = "A B", world = "W" }))).RootElement
        is var sent ? sent.GetProperty("supply").EnumerateArray().Concat(sent.GetProperty("provisioning").EnumerateArray()).ToArray() : [];
    Check(sentRows.Select(r => r.GetProperty("classJobId") is { ValueKind: JsonValueKind.Number } job ? job.GetInt32() : -1).SequenceEqual(Enumerable.Range(8, 11))
        && sentRows.Select(r => r.GetProperty("hqBonus").ValueKind).SequenceEqual([JsonValueKind.True, .. Enumerable.Repeat(JsonValueKind.False, 7), .. Enumerable.Repeat(JsonValueKind.Null, 3)])
        && sentRows.All(r => r.GetProperty("turnedIn").ValueKind == JsonValueKind.Null),
        "popup payload: classJobId 8-15 and 16-18 (the Site's bounds), hqBonus the star (0.0.129.1), turnedIn null outside the day rows");
    // 0.0.129.1: the first flag column is the star; the second is not read: changing it changes nothing.
    var flagB = Today();
    for (var i = 0; i < 8; i++) flagB[225 + 7 * 8 + i] = N(0);
    for (var i = 0; i < 3; i++) flagB[289 + 7 * 3 + i] = T("x");
    Check(Read(313, flagB) is { } f && f.Supply.SequenceEqual(today.Supply) && f.Provisioning.SequenceEqual(today.Provisioning),
        "popup: the second flag column is not read");
    var flagA = Popup(todaySupply, [1, 1, 1, 1, 1, 1, 3, 3], [0, 1, 1, 1, 1, 1, 1, 1], [44005, 43983, 43845], [20, 20, 5], [0, 1, 1], [2, 2, null]);
    Check(Read(313, flagA) is { } g && g.Supply.Select(s => s.Bonus).SequenceEqual([false, true, true, true, true, true, true, true])
        && g.Supply.Select(s => s.ItemId).SequenceEqual(todaySupply),
        "popup: the first flag column is each supply row's star");
    Check(Read(313, flagA) is { } pr && pr.Provisioning.All(s => s.Bonus is null) && Read(313, Today()).Provisioning.All(s => s.Bonus is null)
        && pr.Provisioning.Select(s => s.ItemId).SequenceEqual<uint>([44005, 43983, 43845]),
        "popup: a provisioning row's star is not read until a screenshot proves it (PP 12-12): hqBonus null, the row still read");
    var oddStar = Today();
    oddStar[225 + 6 * 8 + 1] = N(2); oddStar[225 + 6 * 8 + 2] = T("1"); oddStar[289 + 6 * 3] = U(); oddStar[225 + 6 * 8 + 3] = N(-1);
    Check(Read(313, oddStar) is { Block: true } h && h.Supply.Select(s => s.Bonus).SequenceEqual([true, null, null, null, false, false, false, false])
        && h.Provisioning[0].Bonus is null && h.Supply.Select(s => s.ItemId).SequenceEqual(todaySupply),
        "popup: a star that isn't 0 or 1 is not known (null), and the row is still read");
    var lowLevel = Read(313, Popup([1937, 2440, 3883, 4272, 3423, 3698, 4567, 4646], [1, 1, 1, 1, 1, 1, 3, 3], [0, 0, 0, 0, 0, 0, 0, 0],
        [12552, 5055], [10, 10], [1, 1], [2, 2]));
    Check(lowLevel is { Block: true } && lowLevel.Provisioning[..2].SequenceEqual([new GcMissionSlot(12552, 10, 16), new GcMissionSlot(5055, 10, 17)])
        && lowLevel.Provisioning.Length == 3 && lowLevel.Provisioning[2] == default, "popup: the owner's 12-10 popup (2 provisioning rows) reads, the third slot empty");
    Check(GcMissionsPolicy.Build(lowLevel, at) is { Complete: false } o && o.Provisioning.Length == 2 && o.Supply.Length == 8,
        "popup: 8 + 2 rows are kept, not complete");
    Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, today)
        == "Gillions GC missions: timers window open popup: supply 8/8 [0=43277x1j8* 1=42467x1j9 2=42480x1j10 3=42466x1j11 4=42482x1j12 5=42502x1j13 6=44159x3j14 7=44103x3j15], provisioning 3/3 [0=44005x20j16 1=43983x20j17 2=43845x5j18].",
        "popup line: ids, counts, jobs and supply stars (*): " + GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, today));

    // Anything else refuses the whole read rather than guess.
    (string Name, int Count, Action<GcAtkValue[]> Change)[] refusals = [
        ("the count is not 313", 314, _ => { }),
        ("the count is 312", 312, _ => { }),
        ("[0] is not 2 sections", 313, v => v[0] = N(3)),
        ("[0] is a text", 313, v => v[0] = T("2")),
        ("9 supply rows", 313, v => v[56] = N(9)),
        ("4 provisioning rows", 313, v => v[57] = N(4)),
        ("a negative row count", 313, v => v[57] = N(-1)),
        ("the supply count is undefined", 313, v => v[56] = U()),
        ("7 supply rows but an eighth id", 313, v => v[56] = N(7)),
        ("2 provisioning rows but a third id", 313, v => v[57] = N(2)),
        ("7 supply rows but an eighth icon (Reviewer 1 nit)", 313, v => { v[56] = N(7); v[240] = U(); v[256] = U(); }),
        ("7 supply rows but an eighth count (Reviewer 1 nit)", 313, v => { v[56] = N(7); v[240] = U(); v[248] = U(); }),
        ("an id is a text", 313, v => v[233] = T("43277")),
        ("an id is 0", 313, v => v[233] = N(0)),
        ("an id past the Site's bound", 313, v => v[234] = new(5, (long)int.MaxValue + 1, null)),
        ("an id is 64-bit", 313, v => v[235] = new(4, 43277, null)),
        ("a supply job below CRP (icon 62007)", 313, v => v[241] = N(62007)),
        ("a supply job is a gatherer (icon 62016)", 313, v => v[248] = N(62016)),
        ("a provisioning job is a crafter (icon 62015)", 313, v => v[295] = N(62015)),
        ("a provisioning job past FSH (icon 62019)", 313, v => v[297] = N(62019)),
        ("a job twice", 313, v => v[242] = N(62008)),
        ("a requested count of 0", 313, v => v[249] = N(0)),
        ("a requested count of 1000", 313, v => v[298] = N(1000)),
        ("a used row's name is not a text", 313, v => v[225] = N(1)),
        ("the provisioning section shifted by one", 313, v => { for (var i = 312; i > 289; i--) v[i] = v[i - 1]; v[289] = U(); }),
    ];
    foreach (var (name, count, change) in refusals) {
        var values = Today();
        change(values);
        var read = Read(count, values);
        Check(read == GcMissionsRead.PopupNotRecognised || read is { Popup: true, Block: false, Supply.Length: 0, Provisioning.Length: 0 },
            "popup refuses: " + name);
        Check(GcMissionsPolicy.Build(read, at) is null, "popup refuses, nothing is kept: " + name);
    }
    Check(Read(313, Today()[..312]) is { Block: false }, "popup refuses: fewer values than the count");
    // The inclusive maxima (Reviewer 1 nit): the Site's largest id and a count of 999 are read.
    var edge = Today();
    edge[233] = new(5, int.MaxValue, null); edge[298] = N(999);
    Check(Read(313, edge) is { Block: true } e && e.Supply[0].ItemId == int.MaxValue && e.Provisioning[0].Quantity == 999,
        "popup reads: item id 2147483647 and a count of 999 (the inclusive maxima)");
    Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, GcMissionsRead.PopupNotRecognised)
        == "Gillions GC missions: timers window open: popup layout not recognised, not read.", "popup line: a refused layout says so");

    // On change: the agent's rows (no job) never replace the popup's (with jobs); the popup's add the jobs.
    var agentRows = new GcMissionsRead(true, true, [.. today.Supply.Select(s => s with { ClassJobId = null, Bonus = null })],
        [.. today.Provisioning.Select(s => s with { ClassJobId = null, Bonus = null })]);
    var fromAgent = GcMissionsPolicy.Build(agentRows, at)!;
    Check(kept is not null && !GcMissionsPolicy.Changed(kept, fromAgent), "on change: the same rows from the agent (no jobs) keep the popup's capture");
    Check(kept is not null && GcMissionsPolicy.Changed(fromAgent, kept), "on change: the popup's jobs replace the agent's capture of the same rows");
    var moved = GcMissionsPolicy.Build(Read(313, Popup(todaySupply, [1, 1, 1, 1, 1, 1, 3, 2], [1, 0, 0, 0, 0, 0, 0, 0], [44005, 43983, 43845], [20, 20, 5], [1, 0, 0], [2, 2, null])), at);
    var again = GcMissionsPolicy.Build(today, at.AddMinutes(5));
    Check(kept is not null && moved is not null && again is not null && GcMissionsPolicy.Changed(kept, moved) && !GcMissionsPolicy.Changed(kept, again),
        "on change: a different count is a change; the same popup again is not");
    var gate = new GcMissionsLogGate();
    Check(gate.Logs(GcMissionsWindow.Timers, GcMissionsMoment.Open, today, false) && !gate.Logs(GcMissionsWindow.Timers, GcMissionsMoment.Open, Read(313, Today()), false)
        && gate.Logs(GcMissionsWindow.Timers, GcMissionsMoment.Open, GcMissionsRead.PopupNotRecognised, false),
        "popup log gate: the same rows again don't log; a refusal does");

    // 0.0.129.1 (PP 12-12): turned-in rows, from the owner's logs for one character (089c51e9), 12-12:
    // 02:04Z (0.0.128.2) listed 8 supply rows and MIN 12631x10, BTN 5414x10; 07:20Z (0.0.128.3, a new login) the same 8
    // supply rows and no provisioning ("No more deliveries are being accepted today"); 07:53Z, after delivering Cobalt
    // Barbut (2859, ARM, starred), 7 supply rows, the others closing up. The officer's window at 07:53:29Z, after that
    // delivery, still listed all 8 supply rows and both delivered provisioning rows.
    uint[] supply0720 = [1867, 2440, 2859, 4266, 3423, 3473, 4608, 4747];
    int[] supplyQty = [1, 1, 1, 1, 1, 1, 3, 3];
    int[] stars0720 = [0, 0, 1, 1, 0, 0, 0, 0];
    var at0204 = new DateTime(2026, 12, 12, 2, 4, 7, DateTimeKind.Utc);
    var at0720 = new DateTime(2026, 12, 12, 7, 20, 6, DateTimeKind.Utc);
    var at0753 = new DateTime(2026, 12, 12, 7, 53, 37, DateTimeKind.Utc);
    var rollover = new DateTime(2026, 12, 12, 20, 0, 0, DateTimeKind.Utc);
    var read0204 = Read(313, Popup(supply0720, supplyQty, stars0720, [12631, 5414], [10, 10], [0, 0], [2, 2]));
    var read0720 = Read(313, Popup(supply0720, supplyQty, stars0720, [], [], [], []));
    var values0753 = Popup([1867, 2440, 4266, 3423, 3473, 4608, 4747], [1, 1, 1, 1, 1, 3, 3], [0, 0, 1, 0, 0, 0, 0], [], [], [], []);
    for (var i = 2; i < 7; i++) values0753[225 + 2 * 8 + i] = N(62000 + 9 + i); // jobs 8, 9, then 11-15: ARM's row is gone
    var read0753 = Read(313, values0753);
    Check(read0720 is { Block: true } && read0720.Provisioning.All(slot => slot == default)
        && read0720.Supply.Select(slot => slot.Bonus).SequenceEqual(stars0720.Select(star => (bool?)(star == 1))),
        "owner 07:20Z popup: 8 supply rows starred on rows 3 and 4 (Cobalt Barbut, Spinel Earrings), no provisioning rows");
    Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, read0720)
        == "Gillions GC missions: timers window open popup: supply 8/8 [0=1867x1j8 1=2440x1j9 2=2859x1j10* 3=4266x1j11* 4=3423x1j12 5=3473x1j13 6=4608x3j14 7=4747x3j15], provisioning 0/3 [0=0x0 1=0x0 2=0x0].",
        "owner 07:20Z popup line: the two stars");
    Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, read0753)
        == "Gillions GC missions: timers window open popup: supply 7/8 [0=1867x1j8 1=2440x1j9 2=4266x1j11* 3=3423x1j12 4=3473x1j13 5=4608x3j14 6=4747x3j15 7=0x0], provisioning 0/3 [0=0x0 1=0x0 2=0x0].",
        "owner 07:53Z popup line: 7 supply rows, the star moved with Spinel Earrings");
    GcMissionSlot[] turnedIn0204 = [new(12631, 10, 16, null, true), new(5414, 10, 17, null, true)];
    GcMissionSlot[] listed0720 = [.. read0720.Supply.Select(slot => slot with { TurnedIn = false })];
    string RowJson(uint id, int quantity, int job, string star) =>
        "{\"itemId\":" + id + ",\"quantity\":" + quantity + ",\"classJobId\":" + job + ",\"bonus\":" + star + "}";
    var supplyJson = string.Join(",", Enumerable.Range(0, 8).Select(i => RowJson(supply0720[i], supplyQty[i], 8 + i, stars0720[i] == 1 ? "true" : "false")));
    var provisioningJson = RowJson(12631, 10, 16, "null") + "," + RowJson(5414, 10, 17, "null");
    string Good(string key, string day, string supplyRows, string provisioningRows) => "{\"version\":1,\"entries\":[{\"key\":\"" + key + "\",\"day\":\"" + day
        + "\",\"supply\":[" + supplyRows + "],\"provisioning\":[" + provisioningRows + "]}]}";
    var folder = Path.Combine(Path.GetTempPath(), "gillions-gc-day-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(folder);
    try {
        var file = Path.Combine(folder, GcMissionsDay.FileName);
        string Text() => File.Exists(file) ? File.ReadAllText(file) : "";
        const ulong owner = 0x0040000012345678, otherChar = 0x0040000087654321;
        var ownerKey = GcMissionsDay.CharacterKey(owner);
        var first = new GcMissionsDay(file).Take(owner, read0204, at0204);
        Check(first is { Popup: true, Complete: false } && first.Provisioning.SequenceEqual([new GcMissionSlot(12631, 10, 16, null, false), new GcMissionSlot(5414, 10, 17, null, false)])
            && first.Supply.SequenceEqual(listed0720), "day: the 02:04Z rows are listed, turnedIn false, supply with its stars");
        var written = Text();
        Check(written == Good(ownerKey, "2026-12-12", supplyJson, provisioningJson),
            "day file: the hashed key, the missions day, and item id, quantity, job and star per row, nothing else; got " + written);
        Check(System.Text.RegularExpressions.Regex.IsMatch(ownerKey, "^[0-9a-f]{64}$") && !written.Contains(owner.ToString(System.Globalization.CultureInfo.InvariantCulture))
            && !written.Contains(owner.ToString("x", System.Globalization.CultureInfo.InvariantCulture)) && ownerKey != GcMissionsDay.CharacterKey(otherChar),
            "day file: the content id never appears; each character has its own key");
        Check(Directory.GetFiles(folder).SequenceEqual([file]), "day file: written by rename, no temporary file left");
        var second = new GcMissionsDay(file).Take(owner, read0720, at0720); // a new login: a new instance, the file only
        Check(second is { Popup: true, Complete: false } && second.Provisioning.SequenceEqual(turnedIn0204) && second.Supply.SequenceEqual(listed0720),
            "day: the 02:04Z -> 07:20Z pair gives the 2 provisioning rows with turnedIn true, across logins");
        var third = new GcMissionsDay(file).Take(owner, read0753, at0753);
        Check(third is { Popup: true, Complete: false } && third.Supply.Length == 8 && third.Supply[2] == new GcMissionSlot(2859, 1, 10, true, true)
            && third.Supply.Where((_, i) => i != 2).SequenceEqual(listed0720.Where((_, i) => i != 2)) && third.Provisioning.SequenceEqual(turnedIn0204),
            "day: the 07:20Z -> 07:53Z pair gives Cobalt Barbut (2859, ARM) turnedIn true, in job order; the 7 listed rows false");
        Check(third is not null && third.Supply[2].Bonus == true && third.Supply.Count(slot => slot.Bonus == true) == 2,
            "day: 2859, starred at 07:20Z, keeps its star when carried as turned in at 07:53Z (PP 12-12)");
        var sentDay = third is null ? "" : JsonSerializer.Serialize(GcMissionsPolicy.Payload(third, new { name = "A B", world = "W" }));
        Check(sentDay.Contains("\"provisioning\":[{\"itemId\":12631,\"quantity\":10,\"classJobId\":16,\"hqBonus\":null,\"turnedIn\":true},"
            + "{\"itemId\":5414,\"quantity\":10,\"classJobId\":17,\"hqBonus\":null,\"turnedIn\":true}]}")
            && sentDay.Contains("{\"itemId\":2859,\"quantity\":1,\"classJobId\":10,\"hqBonus\":true,\"turnedIn\":true}")
            && sentDay.Contains("{\"itemId\":4266,\"quantity\":1,\"classJobId\":11,\"hqBonus\":true,\"turnedIn\":false}")
            && sentDay.Contains("{\"itemId\":1867,\"quantity\":1,\"classJobId\":8,\"hqBonus\":false,\"turnedIn\":false}"),
            "day payload: turned-in rows with turnedIn true, listed rows false, the supply star as hqBonus; got " + sentDay);
        Check(third is not null && GcMissionsPolicy.UploadCounts(JsonSerializer.SerializeToUtf8Bytes(GcMissionsPolicy.Payload(third, new { name = "A B", world = "W" }))) == (8, 2, 3)
            && GcMissionsPolicy.UploadCounts(JsonSerializer.SerializeToUtf8Bytes(GcMissionsPolicy.Payload(first!, new { name = "A B", world = "W" }))) == (8, 2, 0)
            && GcMissionsPolicy.UploadCounts("garbage"u8.ToArray()) == (0, 0, 0) && GcMissionsPolicy.UploadCounts("{\"supply\":[]}"u8.ToArray()) == (0, 0, 0),
            "send line counts: rows per section and turned in, from the payload sent; anything else counts nothing");
        Check(new GcMissionsDay(file).Take(owner, read0753, at0753.AddMinutes(30)) is { } later && later.Supply.SequenceEqual(third!.Supply) && later.Provisioning.SequenceEqual(turnedIn0204)
            && GcMissionsDay.Entries(file, GcMissionsPolicy.MissionsDay(at0720)).Today is [{ Rows.Supply.Length: 8, Rows.Provisioning.Length: 2 }],
            "day: the turned-in rows stay for the rest of the day; the file keeps them");
        Check(new GcMissionsDay(file).Take(otherChar, read0753, at0753) is { } stranger && stranger.Provisioning.Length == 0 && stranger.Supply.Length == 7
            && stranger.Supply.All(slot => slot.TurnedIn == false), "day: a different character never inherits rows");
        var session = new GcMissionsDay(file);
        Check(session.Take(otherChar, read0753, at0753)?.Supply.Length == 7 && session.Take(owner, read0753, at0753)?.Supply.Length == 8
            && session.Take(otherChar, read0753, at0753)?.Supply.Length == 7, "day: switching characters in one session keeps each character's own rows");
        Check(session.Take(owner, read0753, rollover) is { } nextDay && nextDay.Provisioning.Length == 0 && nextDay.Supply.Length == 7 && nextDay.Supply.All(slot => slot.TurnedIn == false)
            && GcMissionsDay.Entries(file, GcMissionsPolicy.MissionsDay(rollover)) is { Clean: true, Today: [{ Rows.Supply.Length: 7, Rows.Provisioning.Length: 0 }] },
            "day: the 20:00 UTC rollover drops the carried rows, and the old day's entries are deleted");
        var rolled = new GcMissionsDay(file);
        rolled.Take(owner, read0204, at0204);
        Check(rolled.Take(owner, read0720, rollover.AddSeconds(-1))?.Provisioning.SequenceEqual(turnedIn0204) == true
            && rolled.Take(owner, read0720, rollover)?.Provisioning.Length == 0, "day: one session across the rollover starts clean on the new day");
        File.Delete(file);

        // Part of a day: one of three delivered, by job; a job whose item changes is not a turn-in.
        var all3 = Popup(supply0720, supplyQty, stars0720, [44005, 43983, 43845], [20, 20, 5], [1, 0, 0], [2, 2, null]);
        var two = Popup(supply0720, supplyQty, stars0720, [44005, 43845], [20, 5], [1, 0], [2, null]);
        two[289 + 2 * 3 + 1] = N(62018);
        var part = new GcMissionsDay(file);
        part.Take(owner, Read(313, all3), at0204);
        Check(part.Take(owner, Read(313, two), at0720) is { Complete: true } p3
            && p3.Provisioning.SequenceEqual([new GcMissionSlot(44005, 20, 16, null, false), new GcMissionSlot(43983, 20, 17, null, true), new GcMissionSlot(43845, 5, 18, null, false)]),
            "day: one of three delivered is turnedIn true in job order; 8 + 3 accounted for is complete");
        var swapped = Popup(supply0720, supplyQty, stars0720, [99999, 43983, 43845], [20, 20, 5], [0, 0, 0], [2, 2, null]);
        Check(part.Take(owner, Read(313, swapped), at0720) is { } sw && sw.Provisioning.All(slot => slot.TurnedIn == false)
            && sw.Provisioning.Select(slot => slot.ItemId).SequenceEqual<uint>([99999, 43983, 43845]),
            "day: a job's row with another item replaces it; nothing is a turn-in");
        var sevenThree = Popup([1867, 2440, 4266, 3423, 3473, 4608, 4747], [1, 1, 1, 1, 1, 3, 3], [0, 0, 1, 0, 0, 0, 0], [99999, 43983, 43845], [20, 20, 5], [0, 0, 0], [2, 2, null]);
        for (var i = 2; i < 7; i++) sevenThree[225 + 2 * 8 + i] = N(62000 + 9 + i);
        Check(part.Take(owner, Read(313, sevenThree), at0753) is { Complete: true } s7 && s7.Supply.Length == 8 && s7.Supply[2] == new GcMissionSlot(2859, 1, 10, true, true)
            && s7.Provisioning.All(slot => slot.TurnedIn == false), "day: 7 supply rows listed and 1 turned in, with 3 provisioning, is complete");
        Check(part.Take(owner, GcMissionsRead.PopupNotRecognised, at0720) is null && part.Take(owner, agentRows, at0720) is { Popup: false } ag
            && ag.Provisioning.All(slot => slot.TurnedIn is null && slot.Bonus is null) && ag.Supply.All(slot => slot.TurnedIn is null),
            "day: a refused popup keeps nothing; an agent read is built as before");
        var empty = Read(313, Popup([], [], [], [], [], [], []));
        Check(GcMissionsDay.Apply(read0720, at0720, GcMissionsDayRows.Empty) is { Capture: { Provisioning.Length: 0, Supply.Length: 8 }, Seen: { Supply.Length: 8, Provisioning.Length: 0 } }
            && GcMissionsDay.Apply(empty, at0720, GcMissionsDayRows.Empty) is { Capture: null, Seen.None: true }
            && GcMissionsDay.Apply(empty, at0720, new([new(2859, 1, 10, true)], [])) is { Capture.Supply: [{ TurnedIn: true, Bonus: true }] },
            "day: an empty popup keeps nothing unless the day has turned-in rows");
        File.Delete(file);

        // An agent read never replaces the popup's capture of the same day (it has no jobs, stars or turned-in rows).
        Check(second is not null && !GcMissionsPolicy.Changed(second, GcMissionsPolicy.Build(new(true, true, [.. read0720.Supply.Select(slot => slot with { ClassJobId = null, Bonus = null })], new GcMissionSlot[3]), at0720)!)
            && GcMissionsPolicy.Changed(second, GcMissionsPolicy.Build(new(true, true, [.. read0720.Supply.Select(slot => slot with { ClassJobId = null, Bonus = null })], new GcMissionSlot[3]), rollover)!),
            "on change: an agent read keeps the popup's capture that day; the next missions day replaces it");
        // 0.0.129.1 behaviour change (PP 12-12): through the store, the popup first and then the officer's window the same
        // day keeps the popup's capture. The officer's read at 07:53:29Z, after delivering Cobalt Barbut, still listed all 8
        // supply rows and both delivered provisioning rows, without jobs or stars. The next missions day's read replaces it.
        GcMissionsStore.Clear();
        var officer = new GcMissionsRead(true, true, [.. supply0720.Select((id, i) => new GcMissionSlot(id, supplyQty[i]))],
            [new(12631, 10), new(5414, 10), default]);
        Check(third is not null && GcMissionsStore.Offer(owner, third) && !GcMissionsStore.Offer(owner, GcMissionsPolicy.Build(officer, at0753.AddSeconds(-8))!)
            && GcMissionsStore.For(owner) == third && GcMissionsStore.For(owner)!.Supply[2].TurnedIn == true
            && GcMissionsStore.Offer(owner, GcMissionsPolicy.Build(officer, rollover)!) && GcMissionsStore.For(owner) is { Popup: false, Supply.Length: 8 } o2 && o2.Supply.All(slot => slot.TurnedIn is null),
            "store: the 07:53Z popup, then the officer window the same day (it still lists the delivered rows), keeps the popup's capture; the next day's officer read replaces it");
        GcMissionsStore.Clear();
        var starless = GcMissionsPolicy.Build(read0720, at0720)!;
        var starred = starless with { Supply = [.. starless.Supply.Select(slot => slot with { Bonus = !slot.Bonus })] };
        Check(GcMissionsPolicy.Changed(starless, starred) && GcMissionsPolicy.Changed(second!, starless), "on change: a star or turned-in row changing is a change");
        Check(first is not null && second is not null && GcMissionsPolicy.Changed(first, second) && !GcMissionsPolicy.Changed(second, second with { CapturedAtUtc = at0720.AddMinutes(1) }),
            "on change: the same rows becoming turned in is a change; the same turned-in rows again are not");

        // The file: anything not exactly the shape is ignored as a whole and cleaned up; another day's entry is dropped.
        void Plant(string text) => File.WriteAllText(file, text);
        var good = Good(ownerKey, "2026-12-12", supplyJson, provisioningJson);
        Plant(good);
        Check(new GcMissionsDay(file).Take(owner, read0720, at0720)?.Provisioning.SequenceEqual(turnedIn0204) == true, "day file: a planted good file is read (the control)");
        (string Name, string Text)[] badFiles = [
            ("not JSON", "garbage"), ("cut off mid-write", good[..60]), ("version 2", good.Replace("\"version\":1", "\"version\":2")),
            ("an extra key", good.Replace("{\"version\":1,", "{\"version\":1,\"x\":0,")), ("a name", good.Replace("\"day\":", "\"name\":\"A B\",\"day\":")),
            ("an upper-case key", Good(ownerKey.ToUpperInvariant(), "2026-12-12", supplyJson, provisioningJson)), ("a short key", Good(ownerKey[..63], "2026-12-12", supplyJson, provisioningJson)),
            ("a bad day", Good(ownerKey, "2026-13-40", supplyJson, provisioningJson)), ("a numeric day", good.Replace("\"2026-12-12\"", "20261212")),
            ("an entry with no rows, beside another character's good one", Good(GcMissionsDay.CharacterKey(otherChar), "2026-12-12", "", provisioningJson)
                .Replace("]}]}", "]},{\"key\":\"" + ownerKey + "\",\"day\":\"2026-12-12\",\"supply\":[],\"provisioning\":[]}]}")), ("no supply list", good.Replace("\"supply\":[" + supplyJson + "],", "")),
            ("9 supply rows", Good(ownerKey, "2026-12-12", supplyJson + "," + RowJson(5, 1, 9, "false"), provisioningJson)),
            ("4 provisioning rows", Good(ownerKey, "2026-12-12", supplyJson, provisioningJson + "," + RowJson(1, 1, 18, "null") + "," + RowJson(2, 1, 18, "null"))),
            ("a gatherer job in supply", Good(ownerKey, "2026-12-12", supplyJson.Replace("\"classJobId\":8,", "\"classJobId\":16,"), provisioningJson)),
            ("a crafter job in provisioning", Good(ownerKey, "2026-12-12", supplyJson, provisioningJson.Replace("\"classJobId\":16,", "\"classJobId\":15,"))),
            ("a job past FSH", Good(ownerKey, "2026-12-12", supplyJson, provisioningJson.Replace("\"classJobId\":17,", "\"classJobId\":19,"))),
            ("a job twice", Good(ownerKey, "2026-12-12", supplyJson, provisioningJson.Replace("\"classJobId\":17,", "\"classJobId\":16,"))),
            ("a quantity of 0", Good(ownerKey, "2026-12-12", supplyJson, provisioningJson.Replace("\"quantity\":10,\"classJobId\":16", "\"quantity\":0,\"classJobId\":16"))),
            ("an item id as text", good.Replace("12631", "\"12631\"")), ("a row key missing", good.Replace(",\"classJobId\":17,\"bonus\":null", "")),
            ("a provisioning star", Good(ownerKey, "2026-12-12", supplyJson, provisioningJson.Replace("\"classJobId\":16,\"bonus\":null", "\"classJobId\":16,\"bonus\":true"))),
            ("a star as text", good.Replace("\"classJobId\":10,\"bonus\":true", "\"classJobId\":10,\"bonus\":\"1\"")),
            ("a key twice", good.Replace("]}]}", "]},{\"key\":\"" + ownerKey + "\",\"day\":\"2026-12-12\",\"supply\":[],\"provisioning\":[" + provisioningJson + "]}]}")),
            ("17 entries", "{\"version\":1,\"entries\":[" + string.Join(",", Enumerable.Range(0, 17).Select(i => Good(GcMissionsDay.CharacterKey((ulong)i), "2026-12-12", "", provisioningJson)[27..^2])) + "]}"),
            ("too large", good + new string(' ', GcMissionsDay.MaximumBytes)),
        ];
        foreach (var (name, text) in badFiles) {
            Plant(text);
            var ignored = new GcMissionsDay(file).Take(owner, read0720, at0720);
            Check(ignored is { } i && i.Provisioning.Length == 0 && i.Supply.SequenceEqual(listed0720) && Text() == Good(ownerKey, "2026-12-12", supplyJson, ""),
                "day file ignored and replaced by this read's rows: " + name);
        }
        Plant(Good(GcMissionsDay.CharacterKey(otherChar), "2026-12-11", "", provisioningJson).Replace("]}]}", "]},{\"key\":\"" + ownerKey + "\",\"day\":\"2026-12-12\",\"supply\":[" + supplyJson + "],\"provisioning\":[" + provisioningJson + "]}]}"));
        Check(new GcMissionsDay(file).Take(owner, read0720, at0720)?.Provisioning.SequenceEqual(turnedIn0204) == true && Text() == good,
            "day file: another day's entry is deleted on load; today's stays");
        File.Delete(file);
        for (var i = 0; i < 17; i++) GcMissionsDay.Save(file, GcMissionsDay.CharacterKey((ulong)i + 1), new DateOnly(2026, 12, 12), new([], [new(12631, 10, 16)]));
        var capped = GcMissionsDay.Entries(file, new DateOnly(2026, 12, 12));
        Check(capped.Clean && capped.Today.Count == GcMissionsDay.MaximumCharacters && capped.Today[0].Key == GcMissionsDay.CharacterKey(2)
            && capped.Today[^1].Key == GcMissionsDay.CharacterKey(17), "day file: at most 16 characters; the longest unchanged goes first");
        GcMissionsDay.Save(file, GcMissionsDay.CharacterKey(2), new DateOnly(2026, 12, 12), GcMissionsDayRows.Empty);
        Check(GcMissionsDay.Entries(file, new DateOnly(2026, 12, 12)).Today.Count == 15, "day file: a character with no rows has no entry");
        File.Delete(file);
        Plant(good);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var locked = new GcMissionsDay(file);
        Check(locked.Take(owner, read0753, at0753) is { } lk && lk.Provisioning.SequenceEqual(turnedIn0204) && lk.Supply[2].TurnedIn == true,
            "day file: a read-only file is still read");
        File.SetAttributes(file, FileAttributes.Normal);
        File.Delete(file);
        var nowhere = new GcMissionsDay(Path.Combine(folder, "missing", GcMissionsDay.FileName));
        Check(nowhere.Take(owner, read0204, at0204) is not null && nowhere.Take(owner, read0720, at0720)?.Provisioning.SequenceEqual(turnedIn0204) == true,
            "day file: one that can't be written keeps the rows for the session");
        var noFolder = new GcMissionsDay(null);
        Check(noFolder.Take(owner, read0204, at0204) is not null && noFolder.Take(owner, read0720, at0720)?.Provisioning.SequenceEqual(turnedIn0204) == true
            && Directory.GetFiles(folder).Length == 0, "day file: no config folder keeps the rows for the session and writes nothing");
    } finally {
        Directory.Delete(folder, true);
    }
}

foreach (var name in failed) Console.WriteLine("FAIL " + name);
Console.WriteLine($"GC missions policy: {passed} passed, {failed.Count} failed.");
return failed.Count == 0 ? 0 : 1;
