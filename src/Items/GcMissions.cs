#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_GC_MISSIONS_TESTS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GillionsGameSync;

// Testing 0.0.128.0: today's Grand Company supply and provisioning missions, for Crafting Lists'
// Grand Company list. Source: the ClientStructs agent AgentGrandCompanySupply.SupplyProvisioningData, which holds
// 8 supply rows and 3 provisioning rows. Item row ids and requested quantities only: never names, seals,
// experience or anything about other players. No game types here, so the policy runs in plain tests.
// 0.0.129.0: ClassJobId is the row's job, known only from the Timers popup (its icon); null from the supply agent.
// 0.0.129.1: Bonus is the popup's star (its first flag column), null from the agent.
// The star marks the day's bonus turn-in (the item turn-in gives extra
// experience), not HQ. Usually 2 a day, not enforced.
// TurnedIn is known only for the rows of a popup read (GcMissionsDay): false for a row the popup lists, true
// for a row an earlier popup read listed the same missions day and the popup no longer does; otherwise null.
internal readonly record struct GcMissionSlot(uint ItemId, int Quantity, int? ClassJobId = null, bool? Bonus = null, bool? TurnedIn = null);

// Which window was open when the block was read, and whether it was read while open or again after it closed.
internal enum GcMissionsWindow : byte { Supply, Timers }
internal enum GcMissionsMoment : byte { Open, AfterClose }

// One read of the agent: whether the agent and its missions block were there, and the raw slots in slot order.
// Active is false when the agent was there but not active: its block was then not read at all (it may be stale).
// 0.0.129.0: Popup is a read of the Timers Supply & Provisioning popup's own values (GcTimersPopup), not the agent; its
// Block is whether the popup's layout was recognised.
internal sealed record GcMissionsRead(bool Agent, bool Block, GcMissionSlot[] Supply, GcMissionSlot[] Provisioning, string? Error = null, bool Active = true,
    bool Popup = false) {
    internal static GcMissionsRead NoAgent => new(false, false, [], []);
    internal static GcMissionsRead PopupNotRecognised => new(false, false, [], [], Popup: true);
    internal static GcMissionsRead Inactive => new(true, false, [], [], null, false);
    internal static GcMissionsRead NoBlock => new(true, false, [], []);
    // A read that threw: the exception type name only, never its message.
    internal static GcMissionsRead Failed(Exception error) => new(false, false, [], [], error.GetType().Name);
}

// The rows kept for one character: the valid rows in slot order, and whether all 8 + 3 were valid in one read.
// 0.0.129.1: Popup is whether the rows came from the Timers popup (with jobs, stars and turned-in rows).
internal sealed record GcMissionsCapture(DateTime CapturedAtUtc, bool Complete, GcMissionSlot[] Supply, GcMissionSlot[] Provisioning, bool Popup = false);

internal static class GcMissionsPolicy {
    // The Game Sync category agreed with Crafting Lists (GC-MISSIONS-SYNC-PLAN-20261209.md). In the Testing SyncScopes
    // from 0.0.129.0: the Site registered it (FFXIV-Gillions #1268, validator gc-missions-intake.mjs).
    internal const string Resource = "gc_missions";
    internal const int SupplySlots = 8, ProvisioningSlots = 3, MaxQuantity = 999;
    // The Site's bound for itemId (MAX_ITEM_ID): a row past it would make the Site refuse the whole upload, so it is
    // dropped here like any other invalid slot (the capture is then not complete).
    internal const uint MaxItemId = int.MaxValue;
    internal const int SchemaVersion = 1;
    // The Site refuses any other shape with HTTP 400 and this code, and stores nothing.
    internal const string RefusalCode = "INVALID_GC_MISSIONS";

    internal static bool Valid(GcMissionSlot slot) => slot.ItemId is not 0 and <= MaxItemId && slot.Quantity is >= 1 and <= MaxQuantity;

    // 0.0.129.0: a payload the Site refused for its shape is never sent again; resending the same bytes can
    // only be refused again. Any other refusal or failure keeps the ordinary retry rules.
    internal static bool ShapeRefused(int status, string code) => status == 400 && code == RefusalCode;

    // Null when the read holds nothing usable: no agent, no block, the wrong slot counts, or no valid row.
    internal static GcMissionsCapture? Build(GcMissionsRead read, DateTime capturedAtUtc) {
        if (!(read.Agent || read.Popup) || !read.Block || read.Supply.Length != SupplySlots || read.Provisioning.Length != ProvisioningSlots) return null;
        var supply = read.Supply.Where(Valid).ToArray();
        var provisioning = read.Provisioning.Where(Valid).ToArray();
        if (supply.Length + provisioning.Length == 0) return null;
        return new(capturedAtUtc.ToUniversalTime(), supply.Length == SupplySlots && provisioning.Length == ProvisioningSlots, supply, provisioning, read.Popup);
    }

    // The missions change at 20:00 UTC. A missions day is named by the UTC date four hours later.
    internal static DateOnly MissionsDay(DateTime utc) => DateOnly.FromDateTime(utc.ToUniversalTime().AddHours(4));

    // "On change": a new capture replaces the kept one only when its rows or missions day differ (completeness follows
    // from the rows),
    // so an unchanged re-read keeps capturedAt and the payload hash, and nothing is sent again.
    // 0.0.129.0: a row without a job (the agent's) is the same as that row with its job (the popup's), so an agent read
    // never replaces the popup's jobs with nulls; a popup read does add them.
    // 0.0.129.1: the same for the star and turned in. And an agent read never replaces a popup capture of the
    // same missions day at all: the agent has no jobs, stars or turned-in rows, so its rows (fewer after a delivery)
    // would drop what the popup proved. The next popup read updates the capture.
    internal static bool Changed(GcMissionsCapture? kept, GcMissionsCapture next) =>
        kept is null || MissionsDay(kept.CapturedAtUtc) != MissionsDay(next.CapturedAtUtc)
        || (!(kept.Popup && !next.Popup) && (!SameRows(kept.Supply, next.Supply) || !SameRows(kept.Provisioning, next.Provisioning)));

    private static bool SameRows(GcMissionSlot[] kept, GcMissionSlot[] next) =>
        kept.Length == next.Length && kept.Zip(next).All(pair => pair.First.ItemId == pair.Second.ItemId && pair.First.Quantity == pair.Second.Quantity
            && (pair.Second.ClassJobId is null || pair.First.ClassJobId == pair.Second.ClassJobId)
            && (pair.Second.Bonus is null || pair.First.Bonus == pair.Second.Bonus)
            && (pair.Second.TurnedIn is null || pair.First.TurnedIn == pair.Second.TurnedIn));

    // The agreed payload. 0.0.129.0: classJobId comes from the Timers popup (null from the agent).
    // 0.0.129.1: the wire field hqBonus carries the star bonus (Bonus). The name is the Site contract's
    // (FFXIV-Gillions #1268) and is kept so nothing changes on the wire; it is the bonus-experience turn-in, not HQ.
    // turnedIn as GcMissionsDay proves it; otherwise both stay null.
    internal static object Payload(GcMissionsCapture capture, object character) => new {
        character,
        schemaVersion = SchemaVersion,
        capturedAt = capture.CapturedAtUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        complete = capture.Complete,
        supply = capture.Supply.Select(Row).ToArray(),
        provisioning = capture.Provisioning.Select(Row).ToArray(),
    };

    private static object Row(GcMissionSlot slot) => new {
        itemId = slot.ItemId, quantity = slot.Quantity, classJobId = slot.ClassJobId, hqBonus = slot.Bonus, turnedIn = slot.TurnedIn,
    };

    // 0.0.129.1: the rows a sent payload holds per section and how many were turned in, for the sync log.
    // The payload is this plugin's own (Payload above); anything else counts as nothing.
    internal static (int Supply, int Provisioning, int TurnedIn) UploadCounts(byte[] payload) {
        try {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("supply", out var supply) || supply.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("provisioning", out var provisioning) || provisioning.ValueKind != JsonValueKind.Array) return (0, 0, 0);
            var turnedIn = supply.EnumerateArray().Concat(provisioning.EnumerateArray())
                .Count(row => row.ValueKind == JsonValueKind.Object && row.TryGetProperty("turnedIn", out var done) && done.ValueKind == JsonValueKind.True);
            return (supply.GetArrayLength(), provisioning.GetArrayLength(), turnedIn);
        } catch (JsonException) {
            return (0, 0, 0);
        }
    }

    internal static string WindowText(GcMissionsWindow window) => window == GcMissionsWindow.Timers ? "timers" : "supply";
    internal static string MomentText(GcMissionsMoment moment) => moment == GcMissionsMoment.AfterClose ? "after_close" : "open";

    // The plain diagnostic line for the Dalamud log and the plugin's diagnostics list.
    internal static string Line(GcMissionsWindow window, GcMissionsMoment moment, GcMissionsRead read) {
        if (read.Error is { } error) return $"Gillions GC missions: {WindowText(window)} window {MomentText(moment)}: read failed ({error}).";
        if (read.Popup && !read.Block) return $"Gillions GC missions: {WindowText(window)} window {MomentText(moment)}: popup layout not recognised, not read.";
        if (!read.Agent && !read.Popup) return $"Gillions GC missions: {WindowText(window)} window {MomentText(moment)}: no supply agent.";
        if (!read.Active) return $"Gillions GC missions: {WindowText(window)} window {MomentText(moment)}: supply agent not active, not read.";
        if (!read.Block) return $"Gillions GC missions: {WindowText(window)} window {MomentText(moment)}: agent has no missions block.";
        static string Slots(GcMissionSlot[] slots) => string.Join(" ", slots.Select((s, i) =>
            string.Create(CultureInfo.InvariantCulture, $"{i}={s.ItemId}x{s.Quantity}{(s.ClassJobId is { } job ? $"j{job}" : "")}{(s.Bonus == true ? "*" : "")}")));
        return $"Gillions GC missions: {WindowText(window)} window {MomentText(moment)}{(read.Popup ? " popup" : "")}: supply {read.Supply.Count(Valid)}/{SupplySlots} [{Slots(read.Supply)}], provisioning {read.Provisioning.Count(Valid)}/{ProvisioningSlots} [{Slots(read.Provisioning)}].";
    }
}

// 0.0.128.1 (the Timers detail re-read about 4 times a second, 26 identical lines in 6 s): a read is
// logged (diagnostics, Dalamud log, sync log) only when it differs from the last one logged: window, moment, agent,
// active, block, exception type or any slot. A kept capture always logs. A window opening (PostSetup) resets it, so each
// visit logs its first read. Reading and keeping are unchanged; only the logging is gated. Framework thread only.
internal sealed class GcMissionsLogGate {
    private string? last;

    internal bool Logs(GcMissionsWindow window, GcMissionsMoment moment, GcMissionsRead read, bool kept) {
        var key = string.Create(CultureInfo.InvariantCulture,
            $"{(int)window}|{(int)moment}|{read.Agent}|{read.Active}|{read.Block}|{read.Error}|{string.Join(' ', read.Supply)}|{string.Join(' ', read.Provisioning)}");
        if (!kept && key == last) return false;
        last = key;
        return true;
    }

    internal void Reset() => last = null;
}

// 0.0.128.1 (the Timers Supply & Provisioning popup, ContentsInfoDetail, lists all 11 rows while the supply
// agent is inactive): one AtkValue of that popup as the dump sees it. Type is the game's AtkValueType number;
// Number holds an int, uint or bool; Text holds a string value's plain text.
internal readonly record struct GcAtkValue(int Type, long Number, string? Text);

// The popup's values as fixed tokens for the local sync log: a number stays a number; a text becomes "i<item row id>"
// when it is exactly an item's name, else its type letter and length (the text itself never leaves); any other type is
// "t<type>". Diagnostics only: it answers whether the rows (and which item ids) can be read from the popup itself.
// 0.0.128.2 (the popup holds 313 values, and the 160 cap cut it before the rows): the cap is 400;
// a text token names its type, s (string), w (wide string) or c (const string); and a 64-bit value outside the 32-bit
// range is its type only, since it could be a content id.
internal static class GcTimersDump {
    internal const int MaxValues = 400;

    internal static string[] Tokens(IReadOnlyList<GcAtkValue> values, Func<string, uint?> item) {
        var tokens = new string[Math.Min(values.Count, MaxValues)];
        for (var i = 0; i < tokens.Length; i++) tokens[i] = Token(values[i], item);
        return tokens;
    }

    private static string Token(GcAtkValue value, Func<string, uint?> item) {
        var type = value.Type & 0xF;
        if (value.Text is { } text)
            return item(text) is { } id ? string.Create(CultureInfo.InvariantCulture, $"i{id}")
                : string.Create(CultureInfo.InvariantCulture, $"{(type == 9 ? 'w' : type == 10 ? 'c' : 's')}{text.Length}");
        if ((type == 4 && value.Number is < int.MinValue or > uint.MaxValue) || (type == 6 && unchecked((ulong)value.Number) > uint.MaxValue))
            return string.Create(CultureInfo.InvariantCulture, $"t{type}");
        return type is 2 or 3 or 4 or 5 or 6
            ? value.Number.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"t{type}");
    }
}

// 0.0.129.0: today's rows read from the Timers Supply & Provisioning popup (ContentsInfoDetail) itself, so no
// officer visit is needed. The layout is the one in every full dump of two 0.0.128.2 sync logs (two days,
// two characters): 313 values; [0] is 2 (sections); [56] and [57] are the supply and provisioning row counts; supply is
// 8 columns of 8 slots from 225, provisioning 8 columns of 3 slots from 289, each column in slot order: item name (text),
// item row id, job icon (62000 + ClassJob), requested count, a text, an empty text, then two flag columns.
// Only the id, icon and count columns are used. Anything that doesn't match exactly (the count, a row count, a column's
// type or range, a used slot past the row count, a job twice) refuses the whole read rather than guess.
// 0.0.129.1: the first flag column is the star left of a row (1 on exactly the
// two starred rows, Cobalt Barbut and Spinel Earrings), read as Bonus for supply rows: 1 true, 0 false, anything else
// null (the row is still read). Provisioning rows keep Bonus null until a screenshot shows a starred provisioning row
// (refuse rather than guess). The second flag column is the same for every row of a section (1 supply, 2 provisioning, or undefined):
// a column-type marker, not read. Turned-in rows leave the popup ("No more deliveries are being accepted
// today"); GcMissionsDay carries them.
internal static class GcTimersPopup {
    internal const int Values = 313, Sections = 2, SupplyCount = 56, ProvisioningCount = 57, SupplyStart = 225, ProvisioningStart = 289;
    internal const int IconBase = 62000, SupplyJobs = 8, ProvisioningJobs = 16; // CRP..CUL 8-15, MIN BTN FSH 16-18

    internal static GcMissionsRead Read(int count, IReadOnlyList<GcAtkValue> values) {
        if (count != Values || values.Count != Values || Number(values[0]) != Sections) return GcMissionsRead.PopupNotRecognised;
        var supply = Section(values, Number(values[SupplyCount]), SupplyStart, GcMissionsPolicy.SupplySlots, SupplyJobs, stars: true);
        var provisioning = Section(values, Number(values[ProvisioningCount]), ProvisioningStart, GcMissionsPolicy.ProvisioningSlots, ProvisioningJobs, stars: false);
        return supply is null || provisioning is null ? GcMissionsRead.PopupNotRecognised : new(false, true, supply, provisioning, Popup: true);
    }

    // The slots of one section, an empty slot past the row count; null when the section doesn't match the layout.
    private static GcMissionSlot[]? Section(IReadOnlyList<GcAtkValue> values, long? rows, int start, int slots, int firstJob, bool stars) {
        if (rows is not { } used || used < 0 || used > slots) return null;
        var result = new GcMissionSlot[slots];
        var jobs = new HashSet<int>();
        for (var i = 0; i < slots; i++) {
            var name = values[start + i];
            var id = Number(values[start + slots + i]);
            var icon = Number(values[start + 2 * slots + i]);
            var requested = Number(values[start + 3 * slots + i]);
            if (i >= used) {
                if (id is not null || icon is not null || requested is not null) return null; // a row past the count
                continue;
            }
            if (name.Text is null || id is not ({ } item and >= 1 and <= GcMissionsPolicy.MaxItemId)
                || requested is not ({ } quantity and >= 1 and <= GcMissionsPolicy.MaxQuantity)
                || icon is not { } iconId || iconId - IconBase < firstJob || iconId - IconBase >= firstJob + slots || !jobs.Add((int)(iconId - IconBase)))
                return null;
            var star = stars ? Number(values[start + 6 * slots + i]) : null;
            result[i] = new((uint)item, (int)quantity, (int)(iconId - IconBase), star switch { 1 => true, 0 => false, _ => null });
        }
        return result;
    }

    // An int or uint value; null for any other type (text, bool, 64-bit, undefined).
    private static long? Number(GcAtkValue value) => (value.Type & 0xF) is 3 or 5 && value.Text is null ? value.Number : null;
}

// Logs a diagnostic only when its key changed since the last one logged; Reset starts again. Framework thread only.
internal sealed class GcChangeGate {
    private string? last;

    internal bool Changed(string key) {
        if (key == last) return false;
        last = key;
        return true;
    }

    internal void Reset() => last = null;
}

// 0.0.129.0: the gc_missions upload's own stop. A payload revision (its hash) the Site refused with
// 400 INVALID_GC_MISSIONS is held for the rest of the session: the sync skips it without a request. A new capture is a
// new revision (capturedAt is in the payload) and goes as usual. Framework thread only.
// A session holds few captures (one per change of rows or missions day), so every refused revision is kept.
internal sealed class GcMissionsUploadGate {
    private readonly HashSet<string> refused = new(StringComparer.Ordinal);

    internal bool Allows(string revision) => !refused.Contains(revision);

    internal void Refuse(string revision) => refused.Add(revision);
}

// The kept capture for the logged-in character. Framework thread only; cleared on logout.
internal static class GcMissionsStore {
    private static ulong keptFor;
    private static GcMissionsCapture? kept;

    // Returns true when the capture replaced the kept one (a new character, day or rows).
    internal static bool Offer(ulong contentId, GcMissionsCapture capture) {
        if (contentId == 0) return false;
        var current = keptFor == contentId ? kept : null;
        if (!GcMissionsPolicy.Changed(current, capture)) return false;
        keptFor = contentId; kept = capture;
        return true;
    }

    internal static GcMissionsCapture? For(ulong contentId) => contentId != 0 && keptFor == contentId ? kept : null;

    internal static void Clear() { keptFor = 0; kept = null; }

    // #1967: an answer moved the clock. The read moves with it; on another missions day than it was read for, it goes: its turned-in
    // rows are that day's. The next look at the window reads again.
    internal static void Repair(ClockChange change, DateTime now) {
        if (kept is null) return;
        var at = ClockRepair.Time(kept.CapturedAtUtc, change, now);
        if (GcMissionsPolicy.MissionsDay(at) != GcMissionsPolicy.MissionsDay(kept.CapturedAtUtc)) Clear();
        else if (at != kept.CapturedAtUtc) kept = kept with { CapturedAtUtc = at };
    }
}

// 0.0.129.1: turned-in rows. A delivered row leaves the Timers popup (seen: provisioning listed 2 rows
// at 02:04Z and none at 07:20Z, "No more deliveries are being accepted today"; supply listed 8 rows at 07:20Z and 7 at
// 07:53Z, Cobalt Barbut gone after its delivery). The officer's window keeps listing delivered rows (07:53:29Z), so only
// the popup can tell. The day's rows are kept per character and missions day: a row an earlier popup read listed and
// this one doesn't is sent with TurnedIn true and the star it had when last seen; a row this read lists, with TurnedIn
// false. Rows are matched by job (one row per job and section). A new missions day starts clean, and another character
// never sees them. The reads may be in different logins, so the rows are kept on disk: one small file in the plugin's
// config folder, one entry per character key (a hash of the content id) for the current missions day only, holding each
// row's item id, quantity, job and star and nothing else. It is written to a temporary file and renamed, so a crash
// mid-write leaves the old file or one that fails the shape check and is ignored; an entry of another day is dropped on
// load. Never sent. Framework thread only.
internal sealed record GcMissionsDayRow(uint ItemId, int Quantity, int ClassJobId, bool? Bonus = null);

// The day's rows for one character, by section.
internal sealed record GcMissionsDayRows(GcMissionsDayRow[] Supply, GcMissionsDayRow[] Provisioning) {
    internal static GcMissionsDayRows Empty { get; } = new([], []);
    internal bool None => Supply.Length + Provisioning.Length == 0;
    internal bool Same(GcMissionsDayRows other) => Supply.SequenceEqual(other.Supply) && Provisioning.SequenceEqual(other.Provisioning);
}

internal sealed class GcMissionsDay(string? path) { // no path (no config folder): this session only
    internal const string FileName = "gc-missions-today.json";
    internal const int MaximumCharacters = 16, MaximumBytes = 16 * 1024, FileVersion = 1;
    private string? key;
    private DateOnly day;
    private GcMissionsDayRows seen = GcMissionsDayRows.Empty;

    internal static string CharacterKey(ulong contentId) => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(FormattableString.Invariant($"gillions-gc-missions-local-v1:{contentId}"))));

    // The capture for one read. An agent read, a refused popup or no character is built as before; a recognised popup
    // read carries the day's turned-in rows. A file that can't be read or written never stops the read: the rows are
    // then kept for this session only.
    internal GcMissionsCapture? Take(ulong contentId, GcMissionsRead read, DateTime nowUtc) {
        if (!read.Popup || !read.Block || contentId == 0) return GcMissionsPolicy.Build(read, nowUtc);
        var readKey = CharacterKey(contentId);
        var readDay = GcMissionsPolicy.MissionsDay(nowUtc);
        if (readKey != key || readDay != day) {
            key = readKey; day = readDay; seen = GcMissionsDayRows.Empty;
            if (path is not null) try {
                var (entries, clean) = Entries(path, readDay);
                seen = entries.FirstOrDefault(entry => entry.Key == readKey)?.Rows ?? GcMissionsDayRows.Empty;
                if (!clean) Write(path, readDay, entries);
            } catch (Exception error) when (error is not OutOfMemoryException) {
                // No file: this session only.
            }
        }
        var (capture, next) = Apply(read, nowUtc, seen);
        if (!next.Same(seen)) {
            seen = next;
            if (path is not null) try {
                Save(path, readKey, readDay, next);
            } catch (Exception error) when (error is not OutOfMemoryException) {
                // Not saved: this session only.
            }
        }
        return capture;
    }

    // A recognised popup read with the day's rows: in each section, the rows listed now (TurnedIn false) and the ones an
    // earlier read listed that are gone (TurnedIn true, their last star), in job order. Returns the day's rows after it.
    internal static (GcMissionsCapture? Capture, GcMissionsDayRows Seen) Apply(GcMissionsRead read, DateTime nowUtc, GcMissionsDayRows seen) {
        var (supply, supplySeen) = Carry(read.Supply, seen.Supply);
        var (provisioning, provisioningSeen) = Carry(read.Provisioning, seen.Provisioning);
        var rows = new GcMissionsDayRows(supplySeen, provisioningSeen);
        if (supply.Length + provisioning.Length == 0) return (null, rows);
        return (new(nowUtc.ToUniversalTime(), supply.Length == GcMissionsPolicy.SupplySlots && provisioning.Length == GcMissionsPolicy.ProvisioningSlots,
            supply, provisioning, true), rows);
    }

    private static (GcMissionSlot[] Slots, GcMissionsDayRow[] Seen) Carry(GcMissionSlot[] read, GcMissionsDayRow[] seen) {
        var listed = read.Where(slot => GcMissionsPolicy.Valid(slot) && slot.ClassJobId is not null).ToArray();
        var rows = seen.Where(row => !listed.Any(slot => slot.ClassJobId == row.ClassJobId))
            .Concat(listed.Select(slot => new GcMissionsDayRow(slot.ItemId, slot.Quantity, slot.ClassJobId!.Value, slot.Bonus)))
            .OrderBy(row => row.ClassJobId).ToArray();
        var slots = rows.Select(row => listed.Any(slot => slot.ClassJobId == row.ClassJobId)
            ? listed.First(slot => slot.ClassJobId == row.ClassJobId) with { TurnedIn = false }
            : new GcMissionSlot(row.ItemId, row.Quantity, row.ClassJobId, row.Bonus, true)).ToArray();
        return (slots, rows);
    }

    internal sealed record Entry(string Key, GcMissionsDayRows Rows);

    // Replaces one character's entry for the day (none when it has no rows); other days' entries are dropped.
    internal static void Save(string path, string characterKey, DateOnly missionsDay, GcMissionsDayRows rows) {
        var entries = Entries(path, missionsDay).Today.Where(entry => entry.Key != characterKey).ToList();
        if (!rows.None) entries.Add(new(characterKey, rows));
        while (entries.Count > MaximumCharacters) entries.RemoveAt(0);
        Write(path, missionsDay, entries);
    }

    // The day's entries, and whether the file held only those (false for another day's entry or a file that isn't the
    // exact shape, which is then ignored as a whole).
    internal static (List<Entry> Today, bool Clean) Entries(string path, DateOnly missionsDay) {
        var info = new FileInfo(path);
        if (!info.Exists) return ([], true);
        if (info.Length > MaximumBytes) return ([], false);
        List<Entry> today = [];
        var clean = true;
        try {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = document.RootElement;
            if (!Keys(root, "version", "entries") || root.GetProperty("version") is not { ValueKind: JsonValueKind.Number } version
                || !version.TryGetInt32(out var number) || number != FileVersion
                || root.GetProperty("entries") is not { ValueKind: JsonValueKind.Array } list || list.GetArrayLength() > MaximumCharacters) return ([], false);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in list.EnumerateArray()) {
                if (!Keys(item, "key", "day", "supply", "provisioning") || item.GetProperty("key").GetString() is not { } entryKey
                    || !Regex.IsMatch(entryKey, "^[0-9a-f]{64}$") || !keys.Add(entryKey)
                    || !DateOnly.TryParseExact(item.GetProperty("day").GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDay)
                    || Rows(item.GetProperty("supply"), GcTimersPopup.SupplyJobs, GcMissionsPolicy.SupplySlots, stars: true) is not { } supply
                    || Rows(item.GetProperty("provisioning"), GcTimersPopup.ProvisioningJobs, GcMissionsPolicy.ProvisioningSlots, stars: false) is not { } provisioning
                    || supply.Length + provisioning.Length == 0) return ([], false);
                if (entryDay == missionsDay) today.Add(new(entryKey, new(supply, provisioning)));
                else clean = false;
            }
        } catch (Exception error) when (error is JsonException or InvalidOperationException) {
            return ([], false); // not JSON, or a value of the wrong kind
        }
        return (today, clean);
    }

    // One section's rows: at most its slots, each exactly item id, quantity, job (in the section, once) and star (true,
    // false or null for supply; null for provisioning, whose star is not read). Null when anything else.
    private static GcMissionsDayRow[]? Rows(JsonElement list, int firstJob, int slots, bool stars) {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > slots) return null;
        var parsed = new List<GcMissionsDayRow>();
        foreach (var row in list.EnumerateArray()) {
            if (!Keys(row, "itemId", "quantity", "classJobId", "bonus") || !row.GetProperty("itemId").TryGetUInt32(out var itemId)
                || !row.GetProperty("quantity").TryGetInt32(out var quantity) || !row.GetProperty("classJobId").TryGetInt32(out var job)
                || !GcMissionsPolicy.Valid(new(itemId, quantity)) || job < firstJob || job >= firstJob + slots
                || parsed.Any(other => other.ClassJobId == job)) return null;
            bool? star = row.GetProperty("bonus").ValueKind switch {
                JsonValueKind.True when stars => true, JsonValueKind.False when stars => false, JsonValueKind.Null => null, _ => throw new InvalidOperationException(),
            };
            parsed.Add(new(itemId, quantity, job, star));
        }
        return [.. parsed];
    }

    private static bool Keys(JsonElement element, params string[] names) =>
        element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            .SequenceEqual(names.Order(StringComparer.Ordinal));

    // Written to a temporary file, then renamed over the old one; no entries, no file.
    private static void Write(string path, DateOnly missionsDay, List<Entry> entries) {
        if (entries.Count == 0) {
            File.Delete(path);
            return;
        }
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WriteNumber("version", FileVersion);
            writer.WriteStartArray("entries");
            foreach (var entry in entries) {
                writer.WriteStartObject();
                writer.WriteString("key", entry.Key);
                writer.WriteString("day", missionsDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                WriteRows(writer, "supply", entry.Rows.Supply);
                WriteRows(writer, "provisioning", entry.Rows.Provisioning);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, buffer.ToArray());
        File.Move(temporary, path, overwrite: true);
    }

    private static void WriteRows(Utf8JsonWriter writer, string name, GcMissionsDayRow[] rows) {
        writer.WriteStartArray(name);
        foreach (var row in rows) {
            writer.WriteStartObject();
            writer.WriteNumber("itemId", row.ItemId);
            writer.WriteNumber("quantity", row.Quantity);
            writer.WriteNumber("classJobId", row.ClassJobId);
            if (row.Bonus is { } star) writer.WriteBoolean("bonus", star); else writer.WriteNull("bonus");
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
#endif
