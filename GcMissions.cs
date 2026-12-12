#if GILLIONS_TEST_BUILD || GILLIONS_GC_MISSIONS_TESTS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GillionsGameSync;

// Testing 0.0.128.0 (PP 12-09): today's Grand Company supply and provisioning missions, for Crafting Lists'
// Grand Company list. Source: the ClientStructs agent AgentGrandCompanySupply.SupplyProvisioningData, which holds
// 8 supply rows and 3 provisioning rows. Item row ids and requested quantities only: never names, seals,
// experience or anything about other players. No game types here, so the policy runs in plain tests.
// 0.0.129.0: ClassJobId is the row's job, known only from the Timers popup (its icon); null from the supply agent.
internal readonly record struct GcMissionSlot(uint ItemId, int Quantity, int? ClassJobId = null);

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
internal sealed record GcMissionsCapture(DateTime CapturedAtUtc, bool Complete, GcMissionSlot[] Supply, GcMissionSlot[] Provisioning);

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

    // 0.0.129.0 (PP 12-10): a payload the Site refused for its shape is never sent again; resending the same bytes can
    // only be refused again. Any other refusal or failure keeps the ordinary retry rules.
    internal static bool ShapeRefused(int status, string code) => status == 400 && code == RefusalCode;

    // Null when the read holds nothing usable: no agent, no block, the wrong slot counts, or no valid row.
    internal static GcMissionsCapture? Build(GcMissionsRead read, DateTime capturedAtUtc) {
        if (!(read.Agent || read.Popup) || !read.Block || read.Supply.Length != SupplySlots || read.Provisioning.Length != ProvisioningSlots) return null;
        var supply = read.Supply.Where(Valid).ToArray();
        var provisioning = read.Provisioning.Where(Valid).ToArray();
        if (supply.Length + provisioning.Length == 0) return null;
        return new(capturedAtUtc.ToUniversalTime(), supply.Length == SupplySlots && provisioning.Length == ProvisioningSlots, supply, provisioning);
    }

    // The missions change at 20:00 UTC. A missions day is named by the UTC date four hours later.
    internal static DateOnly MissionsDay(DateTime utc) => DateOnly.FromDateTime(utc.ToUniversalTime().AddHours(4));

    // "On change": a new capture replaces the kept one only when its rows or missions day differ (completeness follows
    // from the rows),
    // so an unchanged re-read keeps capturedAt and the payload hash, and nothing is sent again.
    // 0.0.129.0: a row without a job (the agent's) is the same as that row with its job (the popup's), so an agent read
    // never replaces the popup's jobs with nulls; a popup read does add them.
    internal static bool Changed(GcMissionsCapture? kept, GcMissionsCapture next) =>
        kept is null || MissionsDay(kept.CapturedAtUtc) != MissionsDay(next.CapturedAtUtc)
        || !SameRows(kept.Supply, next.Supply) || !SameRows(kept.Provisioning, next.Provisioning);

    private static bool SameRows(GcMissionSlot[] kept, GcMissionSlot[] next) =>
        kept.Length == next.Length && kept.Zip(next).All(pair => pair.First.ItemId == pair.Second.ItemId && pair.First.Quantity == pair.Second.Quantity
            && (pair.Second.ClassJobId is null || pair.First.ClassJobId == pair.Second.ClassJobId));

    // The agreed payload. 0.0.129.0: classJobId comes from the Timers popup (null from the agent); hqBonus and turnedIn
    // stay null until the owner's popup screenshot maps the popup's two flag columns (PP 12-12).
    internal static object Payload(GcMissionsCapture capture, object character) => new {
        character,
        schemaVersion = SchemaVersion,
        capturedAt = capture.CapturedAtUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        complete = capture.Complete,
        supply = capture.Supply.Select(Row).ToArray(),
        provisioning = capture.Provisioning.Select(Row).ToArray(),
    };

    private static object Row(GcMissionSlot slot) => new {
        itemId = slot.ItemId, quantity = slot.Quantity, classJobId = slot.ClassJobId, hqBonus = (bool?)null, turnedIn = (bool?)null,
    };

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
            string.Create(CultureInfo.InvariantCulture, $"{i}={s.ItemId}x{s.Quantity}{(s.ClassJobId is { } job ? $"j{job}" : "")}")));
        return $"Gillions GC missions: {WindowText(window)} window {MomentText(moment)}{(read.Popup ? " popup" : "")}: supply {read.Supply.Count(Valid)}/{SupplySlots} [{Slots(read.Supply)}], provisioning {read.Provisioning.Count(Valid)}/{ProvisioningSlots} [{Slots(read.Provisioning)}].";
    }
}

// 0.0.128.1 (owner log 12-10: the Timers detail re-read about 4 times a second, 26 identical lines in 6 s): a read is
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

// 0.0.128.1 (owner 12-10: the Timers Supply & Provisioning popup, ContentsInfoDetail, lists all 11 rows while the supply
// agent is inactive; PP 12-10): one AtkValue of that popup as the dump sees it. Type is the game's AtkValueType number;
// Number holds an int, uint or bool; Text holds a string value's plain text.
internal readonly record struct GcAtkValue(int Type, long Number, string? Text);

// The popup's values as fixed tokens for the local sync log: a number stays a number; a text becomes "i<item row id>"
// when it is exactly an item's name, else its type letter and length (the text itself never leaves); any other type is
// "t<type>". Diagnostics only: it answers whether the rows (and which item ids) can be read from the popup itself.
// 0.0.128.2 (owner log 12-10: the popup holds 313 values, and the 160 cap cut it before the rows; PP 12-10): the cap is 400;
// a text token names its type, s (string), w (wide string) or c (const string); and a 64-bit value outside the 32-bit
// range is its type only, since it could be a content id (Reviewer 1's 0.0.128.1 note).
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

// 0.0.129.0 (PP 12-12): today's rows read from the Timers Supply & Provisioning popup (ContentsInfoDetail) itself, so no
// officer visit is needed. The layout is the one in every full dump of the owner's 0.0.128.2 sync logs (12-10 and 12-12,
// two characters): 313 values; [0] is 2 (sections); [56] and [57] are the supply and provisioning row counts; supply is
// 8 columns of 8 slots from 225, provisioning 8 columns of 3 slots from 289, each column in slot order: item name (text),
// item row id, job icon (62000 + ClassJob), requested count, a text, an empty text, then two flag columns.
// Only the id, icon and count columns are used; the flags (HQ, bonus or turned in) are not mapped yet. Anything that
// doesn't match exactly (the count, a row count, a column's type or range, a used slot past the row count, a job twice)
// refuses the whole read rather than guess.
internal static class GcTimersPopup {
    internal const int Values = 313, Sections = 2, SupplyCount = 56, ProvisioningCount = 57, SupplyStart = 225, ProvisioningStart = 289;
    internal const int IconBase = 62000, SupplyJobs = 8, ProvisioningJobs = 16; // CRP..CUL 8-15, MIN BTN FSH 16-18

    internal static GcMissionsRead Read(int count, IReadOnlyList<GcAtkValue> values) {
        if (count != Values || values.Count != Values || Number(values[0]) != Sections) return GcMissionsRead.PopupNotRecognised;
        var supply = Section(values, Number(values[SupplyCount]), SupplyStart, GcMissionsPolicy.SupplySlots, SupplyJobs);
        var provisioning = Section(values, Number(values[ProvisioningCount]), ProvisioningStart, GcMissionsPolicy.ProvisioningSlots, ProvisioningJobs);
        return supply is null || provisioning is null ? GcMissionsRead.PopupNotRecognised : new(false, true, supply, provisioning, Popup: true);
    }

    // The slots of one section, an empty slot past the row count; null when the section doesn't match the layout.
    private static GcMissionSlot[]? Section(IReadOnlyList<GcAtkValue> values, long? rows, int start, int slots, int firstJob) {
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
            result[i] = new((uint)item, (int)quantity, (int)(iconId - IconBase));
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

// 0.0.129.0 (PP 12-10): the gc_missions upload's own stop. A payload revision (its hash) the Site refused with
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
}
#endif
