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

// Diagnostic lines.
Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, GcMissionsRead.NoAgent) == "Gillions GC missions: timers window open: no supply agent.", "line: no agent");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Supply, GcMissionsMoment.AfterClose, GcMissionsRead.NoBlock) == "Gillions GC missions: supply window after_close: agent has no missions block.", "line: no block after close");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, GcMissionsRead.Inactive) == "Gillions GC missions: timers window open: supply agent not active, not read.", "line: inactive agent");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Supply, GcMissionsMoment.Open, GcMissionsRead.Failed(new InvalidOperationException("secret"))) == "Gillions GC missions: supply window open: read failed (InvalidOperationException).", "line: a failed read names the type, never the message");
Check(GcMissionsPolicy.Line(GcMissionsWindow.Timers, GcMissionsMoment.Open, new(true, true, gapSupply, FullProvisioning()))
    == "Gillions GC missions: timers window open: supply 7/8 [0=5061x2 1=5062x3 2=0x0 3=5064x1 4=5065x4 5=5066x1 6=5067x2 7=5068x1], provisioning 3/3 [0=5111x10 1=5112x20 2=5113x5].", "line: slots in order with counts");

foreach (var name in failed) Console.WriteLine("FAIL " + name);
Console.WriteLine($"GC missions policy: {passed} passed, {failed.Count} failed.");
return failed.Count == 0 ? 0 : 1;
