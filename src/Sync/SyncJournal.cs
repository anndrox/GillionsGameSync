using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

// Hunt sync hotfix: a light local sync journal for support.
// Safe by construction: entries hold only enums, numbers, times, local ids, a salted
// 8-hex character hash and Site refusal codes that match ^[A-Z][A-Z0-9_]{0,63}$.
// There is no free-text field, so no token, cookie, header, URL, host, name, world,
// email, IP or exception message can be written. The frame thread only enqueues.

internal enum JournalEvent { Queued, Sent, Acked, Retry, Dropped, Lost, Back, SyncNow, Login, Behind, CaughtUp, Result, Started, SelfCheck, Paused, Slow, UnderBudget, Fare, Target, GcMissions, GcAddon, GcValues, GcUpload, Housing, HousingContainer, HousingWindow, InventoryLocations, ItemOrderWhere,
    // #1967: an answer settled or moved the clock ("wait" = seconds the Windows clock is ahead of Gillions, negative when behind).
    ClockSet,
    // A section a sync covered that was read and matched what Gillions has ("unchanged"), was not read because nothing
    // changed and its audit is not due ("notdue"), or was left out with a reason ("skipped"). "sent" is the existing Sent.
    Unchanged, Skipped, NotDue,
    // Dalamud's Unlock event, as the sheet names only (UnlockJournal).
    Unlock,
    // Testing 0.0.129.8: the loaded flags at a character's first frame (JournalLoginFlags).
    LoginFlags,
    // Testing 0.0.129.14: how many of the game's messages came with a Gil change (JournalGilNotes).
    GilNotes }
// Hunt routing phase 1: how a Teleport-list price was discounted, as the list itself reported it.
internal enum JournalDiscount : byte { None, Free, Favoured }
// Typed facts: game sheet row ids, gil, quantities and fixed words only. One reference field (Route) holds any of them,
// so the queued entry stays small (T20).
internal abstract record JournalFact;
// Hunt routing facts.
internal abstract record JournalRouteFact : JournalFact;
// Phase 1: one Teleport-list price against the formula.
internal sealed record JournalFare(int From, int To, int Aetheryte, int Quote, int? Estimate, int? Adjusted, JournalDiscount Discount) : JournalRouteFact;
// Phase 2: the followed target changed ("In game" routing). Target is the MobHuntTarget row; Territory and Map are the target's.
internal sealed record JournalRouteTarget(int Target, int Territory, int Map, RouteChangeWord Reason, int Stops) : JournalRouteFact;
// 0.0.123: one plan report sent or acknowledged (category huntroute): its planRevision and reason; Contact is the hand-back.
internal sealed record JournalRouteReport(long Revision, RouteChangeWord Reason) : JournalRouteFact;
// #1382: one point of an acknowledged report the website did not use: the target key, its place in the order, and why (another
// map, else out of range). Never a position.
internal sealed record JournalRoutePoint(long Revision, string Key, int Index, bool OtherMap) : JournalRouteFact;
// Testing 0.0.128.0: one read of the GC supply agent's missions block. Fixed words, item row ids and
// requested quantities only (slot order; 8 supply then 3 provisioning); an exception type name, never its message.
// 0.0.129.0: Popup marks a read of the Timers popup's values (not the agent); Jobs are its rows' ClassJob ids.
internal sealed record JournalGcMissions(string Window, string Moment, bool Agent, bool Block, bool Kept, uint[] Items, int[] Quantities, string? Error, bool Active = true,
    bool Popup = false, int[]? Jobs = null, int[]? Bonus = null, uint[]? Done = null) : JournalFact;
// Testing 0.0.128.1: a GrandCompany* window set up or closing (its addon name only), and the Timers Supply &
// Provisioning popup's values as fixed tokens (GcTimersDump): numbers, "i<item id>", "s/w/c<length>" (0.0.128.2: by text type), "t<type>".
internal sealed record JournalGcAddon(string Addon, string When) : JournalFact;
// 0.0.129.1: a gc_missions send Gillions answered: accepted, or refused (the entry's Status and Code). Counts only:
// the rows sent per section and how many of them were turned in.
internal sealed record JournalGcUpload(bool Accepted, int Supply, int Provisioning, int TurnedIn) : JournalFact;
internal sealed record JournalGcValues(string Addon, int Count, string[] Tokens) : JournalFact;
// Testing 0.0.129.3 (Forgejo #1350, in a Testing build first): housing storage diagnostics, local only. The house as
// fixed words and an 8-hex session token (never a world, ward, plot or room number); one container's counts and a sample
// of its item ids; a Housing* window set up or closing (its addon name only).
internal sealed record JournalHousing(string Where, string Own, bool Permission, bool Apartment, bool Room, string? House, int Containers, string? Error) : JournalFact;
internal sealed record JournalHousingContainer(string Container, bool Loaded, int Size, int Used, int Known, uint[] Items, string? House) : JournalFact {
    // 0.0.129.5: the client holds no such container here (written only when true).
    internal bool Absent { get; init; }
}
internal sealed record JournalHousingWindow(string Addon, string When) : JournalFact;
// Testing 0.0.129.4 (saddlebags #1349): one inventory upload Gillions accepted, as the container names it marked
// read now (observed), carried from an earlier read (carried) and not read (unobserved). Names only, never counts or items.
// 0.0.129.5 (relic tracker #1349): with each carried container's last read time, as the payload sent it.
internal sealed record JournalInventoryLocations(string[] Observed, string[] Carried, string[] Unobserved) : JournalFact {
    internal System.Collections.Generic.IReadOnlyList<(string Name, DateTime At)> CarriedAt { get; init; } = [];
}
// Testing 0.0.129.5 (Forgejo #1321 item 1): one /gillionssynctest where lookup: the item ids of the name typed (never the
// name), each section's reason word, and each stack found: section, raw container and slot, and its shown tab, row and
// column (from 1), or none.
internal sealed record JournalItemOrderWhere(uint[] ItemIds, (string Section, string Reason)[] Sections,
    (string Section, string Container, int Slot, int? Tab, int? Row, int? Column)[] Stacks) : JournalFact;
// One section of one sync. Resource is a section name, Reason a fixed reason code, Lists the
// Collections list keys left out and Sources the game sheet or native state each waited for (or, for "unlock", the sheets). Fixed names only: never an id,
// an item, a count, a name or a payload. Manual marks Sync now.
internal sealed record JournalSection(string Resource, string Reason, string[] Lists, string[] Sources, bool Manual) : JournalFact {
    // How many lines like this one were folded since the last one kept (SectionJournalThinning, UnlockJournal); written as "rep".
    internal int Repeats { get; init; }
}
// Testing 0.0.129.8: which loaded flags of game memory with no owner are on at a character's first frame,
// and what the login load measure sees (plates, each Shared FATE tab, each saddlebag page). Fixed flag names only (LoginFlagNames), never an id, item or name.
internal sealed record JournalLoginFlags(string[] On, string[] Off) : JournalFact;
// Testing 0.0.129.14 (Forgejo #1615): the game's messages about teleports and market purchases that came with a change of the
// player's Gil, as counts only: never an amount, an item, a place or a name.
internal sealed record JournalGilNotes(int Changes, int Teleports, int Purchases) : JournalFact;
internal enum RouteChangeWord : byte { Start, Finished, Zone, Bill, Pin, Skip, Quote, Cleared, Defer, Contact }
internal static class RouteChangeWords {
    internal static string Text(RouteChangeWord word) => word switch {
        RouteChangeWord.Finished => "finished", RouteChangeWord.Zone => "zone", RouteChangeWord.Bill => "bill",
        RouteChangeWord.Pin => "pin", RouteChangeWord.Skip => "skip", RouteChangeWord.Quote => "quote",
        RouteChangeWord.Cleared => "cleared", RouteChangeWord.Defer => "defer", RouteChangeWord.Contact => "contact", _ => "start",
    };
}
internal enum JournalReason { None, Timeout, Connection, Dns, ServerError, ServerWait, RateLimited, Refused, NotCurrent, InvalidResponse, Canceled, Local, Permission, Capacity, Shown, Unsupported, NoCommand, NotGillions, Stale }

internal readonly record struct JournalEntry(DateTime At, SyncCategory? Category, JournalEvent Event) {
    internal string? Id { get; init; }
    internal int? Queue { get; init; }
    internal int? Bill { get; init; }
    internal long? Order { get; init; }
    internal int? Target { get; init; }
    internal int? Kills { get; init; }
    internal int? Of { get; init; }
    internal string[]? Carries { get; init; }
    internal int? Try { get; init; }
    internal int? Milliseconds { get; init; }
    internal int? Status { get; init; }
    internal DateTime? Received { get; init; }
    internal bool? Unchanged { get; init; }
    internal string? Receipt { get; init; }
    internal JournalReason Reason { get; init; }
    internal string? Code { get; init; }
    internal double? Wait { get; init; }
    internal DateTime? Next { get; init; }
    internal int? After { get; init; }
    internal int? DownSeconds { get; init; }
    internal SyncCategory[]? Skipped { get; init; }
    internal string? Character { get; init; }
    internal int? Seconds { get; init; }
    internal SelfCheckFacts? Check { get; init; }
    // Release B (points 6 and 9): a registered component name, a private-uploads lane, an exception type name, a p95 range.
    internal string? Feature { get; init; }
    internal PausedLane Lane { get; init; }
    internal string? ErrorType { get; init; }
    internal int? LowMicroseconds { get; init; }
    internal int? HighMicroseconds { get; init; }
    // Hunt routing: a Teleport-list price against the formula, or a change of the followed target.
    // The one typed-fact slot: a route fact, or (0.0.128.0) a GC missions read.
    internal JournalFact? Route { get; init; }
    // Testing 0.0.128.0: a GC missions read (event gcmissions), kept in the same slot so the entry doesn't grow.
    internal JournalGcMissions? GcMissions { get => Route as JournalGcMissions; init => Route = value; }
}

internal static class Journal {
    private static readonly Regex CodePattern = new("^[A-Z][A-Z0-9_]{0,63}$", RegexOptions.CultureInvariant);
    private static readonly Regex IdPattern = new("^[a-z][0-9a-f]{1,15}$", RegexOptions.CultureInvariant);

    internal static string? SafeCode(string? code) => code is not null && CodePattern.IsMatch(code) ? code : null;
    // Forgejo #1884: one accepted FATE or location upload: its kind, how many rows Gillions took and the time. Never which FATE,
    // where, or the character.
    internal static JournalEntry Upload(DateTime now, SyncCategory category, int count) => new(now, category, JournalEvent.Acked) { Queue = Math.Max(0, count) };
    internal static string? SafeId(string? id) => id is not null && IdPattern.IsMatch(id) ? id : null;
    // 0.0.128.1: a GrandCompany* addon name or the Timers detail popup; anything else is "other".
    private static readonly Regex AddonPattern = new("^(GrandCompany[A-Za-z0-9]{0,40}|ContentsInfoDetail)$", RegexOptions.CultureInvariant);
    private static readonly Regex NumberToken = new("^-?[0-9]{1,19}$", RegexOptions.CultureInvariant);
    private static readonly Regex FixedToken = new("^[iscwt][0-9]{1,10}$", RegexOptions.CultureInvariant);
    private const int GcValuesMax = 400; // 0.0.128.2: the popup holds 313 values
    internal static string SafeAddon(string? name) => name is not null && AddonPattern.IsMatch(name) ? name : "other";
    // 0.0.129.3: a Housing* inventory container or addon name (letters and digits after the prefix); anything else is "other".
    private static readonly Regex HousingNamePattern = new("^Housing[A-Za-z0-9]{1,40}$", RegexOptions.CultureInvariant);
    internal static string SafeHousingName(string? name) => name is not null && HousingNamePattern.IsMatch(name) ? name : "other";
    // 0.0.129.4: an inventory container name (a game InventoryType name: letters and digits); anything else is "other".
    private static readonly Regex LocationNamePattern = new("^[A-Z][A-Za-z0-9]{1,40}$", RegexOptions.CultureInvariant);
    internal const int LocationsMax = 64;
    // Testing 0.0.129.8: the only names a login flags entry writes; any other is dropped.
    internal static readonly System.Collections.Generic.HashSet<string> LoginFlagNames = new(StringComparer.Ordinal) {
        "saddlebag1", "saddlebag2", "premiumsaddlebag1", "premiumsaddlebag2", "retainerpage1", "retainers_ready", "retainer_selected",
        "dresser_requested", "dresser_loaded", "plates_requested", "plates_loaded", "armoire_loaded", "achievements_loaded", "titles_loaded",
        "fate_tabs_filled",
        // The login load measure's facts, the same list as its Names() (the item-link tests check that they are equal).
        "login_first", "login_switch", "login_relog", "login_plugin_load", "change_before_opening", "change_after_first_opening", "change_after_later_opening",
        "fate_set_start_sendable", "fate_set_now_sendable", "login_measure_off_runtime",
        "plates_start_empty", "plates_now_empty", "plates_start_equal", "plates_now_equal", "plates_start_different", "plates_now_different", "plates_start_unknown", "plates_now_unknown", "plates_previous_data", "plates_previous_none", "plates_change_1", "plates_change_2", "plates_change_3",
        "fate_tab1_start_empty", "fate_tab1_now_empty", "fate_tab1_start_equal", "fate_tab1_now_equal", "fate_tab1_start_different", "fate_tab1_now_different", "fate_tab1_start_unknown", "fate_tab1_now_unknown", "fate_tab1_previous_data", "fate_tab1_previous_none", "fate_tab1_change_1", "fate_tab1_change_2", "fate_tab1_change_3",
        "fate_tab2_start_empty", "fate_tab2_now_empty", "fate_tab2_start_equal", "fate_tab2_now_equal", "fate_tab2_start_different", "fate_tab2_now_different", "fate_tab2_start_unknown", "fate_tab2_now_unknown", "fate_tab2_previous_data", "fate_tab2_previous_none", "fate_tab2_change_1", "fate_tab2_change_2", "fate_tab2_change_3",
        "fate_tab3_start_empty", "fate_tab3_now_empty", "fate_tab3_start_equal", "fate_tab3_now_equal", "fate_tab3_start_different", "fate_tab3_now_different", "fate_tab3_start_unknown", "fate_tab3_now_unknown", "fate_tab3_previous_data", "fate_tab3_previous_none", "fate_tab3_change_1", "fate_tab3_change_2", "fate_tab3_change_3",
        "saddlebag1_start_not_loaded", "saddlebag1_now_not_loaded", "saddlebag1_start_loaded_empty", "saddlebag1_now_loaded_empty", "saddlebag1_start_equal", "saddlebag1_now_equal", "saddlebag1_start_different", "saddlebag1_now_different", "saddlebag1_start_unknown", "saddlebag1_now_unknown", "saddlebag1_previous_data", "saddlebag1_previous_none", "saddlebag1_change_1", "saddlebag1_change_2", "saddlebag1_change_3",
        "saddlebag2_start_not_loaded", "saddlebag2_now_not_loaded", "saddlebag2_start_loaded_empty", "saddlebag2_now_loaded_empty", "saddlebag2_start_equal", "saddlebag2_now_equal", "saddlebag2_start_different", "saddlebag2_now_different", "saddlebag2_start_unknown", "saddlebag2_now_unknown", "saddlebag2_previous_data", "saddlebag2_previous_none", "saddlebag2_change_1", "saddlebag2_change_2", "saddlebag2_change_3",
        "premiumsaddlebag1_start_not_loaded", "premiumsaddlebag1_now_not_loaded", "premiumsaddlebag1_start_loaded_empty", "premiumsaddlebag1_now_loaded_empty", "premiumsaddlebag1_start_equal", "premiumsaddlebag1_now_equal", "premiumsaddlebag1_start_different", "premiumsaddlebag1_now_different", "premiumsaddlebag1_start_unknown", "premiumsaddlebag1_now_unknown", "premiumsaddlebag1_previous_data", "premiumsaddlebag1_previous_none", "premiumsaddlebag1_change_1", "premiumsaddlebag1_change_2", "premiumsaddlebag1_change_3",
        "premiumsaddlebag2_start_not_loaded", "premiumsaddlebag2_now_not_loaded", "premiumsaddlebag2_start_loaded_empty", "premiumsaddlebag2_now_loaded_empty", "premiumsaddlebag2_start_equal", "premiumsaddlebag2_now_equal", "premiumsaddlebag2_start_different", "premiumsaddlebag2_now_different", "premiumsaddlebag2_start_unknown", "premiumsaddlebag2_now_unknown", "premiumsaddlebag2_previous_data", "premiumsaddlebag2_previous_none", "premiumsaddlebag2_change_1", "premiumsaddlebag2_change_2", "premiumsaddlebag2_change_3",
    };
    internal static string SafeLocationName(string? name) => name is not null && LocationNamePattern.IsMatch(name) ? name : "other";
    // The three location lists of an inventory payload (top-level observedLocations, carriedLocations, unobservedLocations);
    // null when the payload is not JSON or has none of them. Only string entries are kept.
    internal static JournalInventoryLocations? InventoryLocations(byte[] payload) {
        try {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 64 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            string[]? Names(string key) {
                if (!document.RootElement.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array) return null;
                var names = new System.Collections.Generic.List<string>();
                foreach (var value in list.EnumerateArray()) if (value.ValueKind == JsonValueKind.String) names.Add(value.GetString()!);
                return [.. names];
            }
            var (observed, carried, unobserved) = (Names("observedLocations"), Names("carriedLocations"), Names("unobservedLocations"));
            if (observed is null && carried is null && unobserved is null) return null;
            // 0.0.129.5: carriedObservedAt, an object of container name to a UTC time string; anything else is skipped.
            var carriedAt = new System.Collections.Generic.List<(string, DateTime)>();
            if (document.RootElement.TryGetProperty("carriedObservedAt", out var times) && times.ValueKind == JsonValueKind.Object)
                foreach (var time in times.EnumerateObject())
                    if (time.Value.ValueKind == JsonValueKind.String && time.Value.TryGetDateTime(out var at)) carriedAt.Add((time.Name, at.ToUniversalTime()));
            return new(observed ?? [], carried ?? [], unobserved ?? []) { CarriedAt = carriedAt };
        } catch (JsonException) { return null; }
    }
    internal static string? SafeToken(string? token) => token is not null && Regex.IsMatch(token, "^[0-9a-f]{8}$") ? token : null;
    // A section name or reason code (lower case and underscores), a Collections list key (camelCase
    // letters), a game sheet or native state name (letters and digits). Anything else is dropped; "res" becomes "other".
    internal const int SectionListsMax = 32;
    private static readonly Regex SectionNamePattern = new("^[a-z][a-z_]{1,39}$", RegexOptions.CultureInvariant);
    private static readonly Regex ListKeyPattern = new("^[a-z][A-Za-z]{1,39}$", RegexOptions.CultureInvariant);
    private static readonly Regex SourceNamePattern = new("^[A-Z][A-Za-z0-9]{1,47}$", RegexOptions.CultureInvariant);
    internal static string? SafeSectionName(string? name) => name is not null && SectionNamePattern.IsMatch(name) ? name : null;
    internal static string? SafeListKey(string? key) => key is not null && ListKeyPattern.IsMatch(key) ? key : null;
    internal static string? SafeSourceName(string? name) => name is not null && SourceNamePattern.IsMatch(name) ? name : null;
    // Release B: a .NET exception type name only (never a message), and a component name from the registry only.
    private static readonly Regex ErrorTypePattern = new("^[A-Z][A-Za-z0-9]{0,54}Exception$", RegexOptions.CultureInvariant);
    internal const string TotalFeature = "all features";
    internal static string? SafeErrorType(string? name) => name is not null && ErrorTypePattern.IsMatch(name) ? name : null;
    internal static string? SafeFeature(string? name) => name is not null && (name == TotalFeature || FeatureRegistry.IsRegistered(name)) ? name : null;

    // First 8 hex of a server snapshot id (a GUID); anything else is dropped.
    internal static string? ReceiptId(string? snapshotId) =>
        Guid.TryParse(snapshotId, out var id) && id != Guid.Empty ? id.ToString("N")[..8] : null;

    // SHA-256 of a per-install random salt and the content id, first 8 hex. The salt
    // never leaves config, so the hash can't be reversed or matched to the content id.
    internal static string CharacterHash(string salt, ulong contentId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(salt + ":" + contentId)))[..8];

    internal static string NewSalt() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    internal static string CategoryText(SyncCategory category) => category switch {
        SyncCategory.HuntMap => "huntmap", SyncCategory.ItemLink => "itemlink", SyncCategory.HuntRoute => "huntroute",
        _ => category.ToString().ToLowerInvariant(),
    };

    internal static string EventText(JournalEvent e) => e switch {
        JournalEvent.SyncNow => "syncnow", JournalEvent.CaughtUp => "caughtup", JournalEvent.SelfCheck => "selfcheck",
        JournalEvent.UnderBudget => "underbudget", JournalEvent.HousingContainer => "container", JournalEvent.HousingWindow => "window",
        JournalEvent.InventoryLocations => "locations", JournalEvent.ItemOrderWhere => "where", JournalEvent.NotDue => "notdue",
        _ => e.ToString().ToLowerInvariant(),
    };

    internal static string ReasonText(JournalReason r) => r switch {
        JournalReason.ServerError => "server error", JournalReason.ServerWait => "server asked to wait",
        JournalReason.RateLimited => "rate limited", JournalReason.NotCurrent => "not current",
        JournalReason.InvalidResponse => "invalid response", JournalReason.NoCommand => "no command", JournalReason.NotGillions => "not Gillions",
        _ => r.ToString().ToLowerInvariant(),
    };

    internal static string ReasonKey(JournalReason r) => r switch {
        JournalReason.ServerError => "server_error", JournalReason.ServerWait => "server_wait",
        JournalReason.RateLimited => "rate_limited", JournalReason.NotCurrent => "not_current",
        JournalReason.InvalidResponse => "invalid_response", JournalReason.NoCommand => "no_command", JournalReason.NotGillions => "not_gillions",
        _ => r.ToString().ToLowerInvariant(),
    };

    internal static void Write(Utf8JsonWriter w, in JournalEntry e) {
        w.WriteStartObject();
        w.WriteString("t", e.At.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture));
        w.WriteString("c", e.Category is { } c ? CategoryText(c) : e.Event is JournalEvent.Lost or JournalEvent.Back ? "contact"
            : e.Event is JournalEvent.Paused or JournalEvent.Slow or JournalEvent.UnderBudget ? "feature"
            : e.Event is JournalEvent.Fare or JournalEvent.Target ? "route" : e.Event is JournalEvent.GcMissions or JournalEvent.GcAddon or JournalEvent.GcValues or JournalEvent.GcUpload ? "gc"
            : e.Event is JournalEvent.Housing or JournalEvent.HousingContainer or JournalEvent.HousingWindow ? "housing" : "sync");
        w.WriteString("e", EventText(e.Event));
        if (SafeId(e.Id) is { } id) w.WriteString("id", id);
        if (e.Queue is { } q) w.WriteNumber("q", q);
        if (e.Bill is { } bill) w.WriteNumber("bill", bill);
        if (e.Order is { } order) w.WriteNumber("order", order);
        if (e.Target is { } target) w.WriteNumber("tgt", target);
        if (e.Kills is { } kills) w.WriteNumber("kills", kills);
        if (e.Of is { } of) w.WriteNumber("of", of);
        if (e.Carries is { Length: > 0 } carries) {
            w.WriteStartArray("carries");
            foreach (var item in carries.Take(32)) if (SafeId(item) is { } safe) w.WriteStringValue(safe);
            w.WriteEndArray();
        }
        if (e.Try is { } attempt) w.WriteNumber("try", attempt);
        if (e.Milliseconds is { } ms) w.WriteNumber("ms", ms);
        if (e.Status is { } status) w.WriteNumber("status", status);
        if (e.Received is { } received) w.WriteString("recv", received.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture));
        if (e.Unchanged is { } unchanged) w.WriteString("result", unchanged ? "unchanged" : "accepted");
        if (e.Receipt is { } receipt && Regex.IsMatch(receipt, "^[0-9a-f]{8}$")) w.WriteString("rcpt", receipt);
        if (e.Reason != JournalReason.None) w.WriteString("reason", ReasonKey(e.Reason));
        if (SafeCode(e.Code) is { } code) w.WriteString("code", code);
        if (e.Wait is { } wait && double.IsFinite(wait)) w.WriteNumber("wait", Math.Round(wait, 1));
        if (e.Next is { } next) w.WriteString("next", next.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        if (e.After is { } after) w.WriteNumber("after", after);
        if (e.DownSeconds is { } down) w.WriteNumber("down_s", down);
        if (e.Skipped is { Length: > 0 } skipped) {
            w.WriteStartArray("skipped_waits");
            foreach (var category in skipped.Distinct()) w.WriteStringValue(CategoryText(category));
            w.WriteEndArray();
        }
        if (e.Character is { } character && Regex.IsMatch(character, "^[0-9a-f]{8}$")) w.WriteString("char", character);
        if (e.Seconds is { } seconds) w.WriteNumber("s", seconds);
        if (SafeFeature(e.Feature) is { } feature) w.WriteString("f", feature);
        if (e.Lane is PausedLane.Hunt or PausedLane.Submarine) w.WriteString("lane", e.Lane == PausedLane.Hunt ? "hunt" : "submarine");
        if (SafeErrorType(e.ErrorType) is { } errorType) w.WriteString("error", errorType);
        if (e.LowMicroseconds is { } low) w.WriteNumber("p95_lo_us", low);
        if (e.HighMicroseconds is { } high) w.WriteNumber("p95_hi_us", high);
        if (e.Route is JournalSection sectionLine) {
            w.WriteString("res", SafeSectionName(sectionLine.Resource) ?? "other");
            if (SafeSectionName(sectionLine.Reason) is { } why) w.WriteString("why", why);
            var lists = sectionLine.Lists.Take(SectionListsMax).Select(SafeListKey).OfType<string>().ToArray();
            if (lists.Length > 0) {
                w.WriteStartArray("lists");
                foreach (var key in lists) w.WriteStringValue(key);
                w.WriteEndArray();
            }
            var sources = sectionLine.Sources.Take(SectionListsMax).Select(SafeSourceName).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
            if (sources.Length > 0) {
                w.WriteStartArray("src");
                foreach (var source in sources) w.WriteStringValue(source);
                w.WriteEndArray();
            }
            if (sectionLine.Repeats > 0) w.WriteNumber("rep", sectionLine.Repeats);
            if (sectionLine.Manual) w.WriteBoolean("manual", true);
        }
        if (e.Route is JournalRouteTarget chosen) {
            w.WriteNumber("mob", chosen.Target);
            w.WriteNumber("terr", chosen.Territory);
            w.WriteNumber("map", chosen.Map);
            w.WriteString("why", RouteChangeWords.Text(chosen.Reason));
            w.WriteNumber("stops", chosen.Stops);
        }
        if (e.GcMissions is { } gc) {
            w.WriteString("win", gc.Window is "supply" or "timers" ? gc.Window : "other");
            w.WriteString("when", gc.Moment is "open" or "after_close" ? gc.Moment : "other");
            w.WriteBoolean("agent", gc.Agent);
            if (!gc.Active) w.WriteBoolean("active", false);
            w.WriteBoolean("block", gc.Block);
            w.WriteBoolean("kept", gc.Kept);
            if (SafeErrorType(gc.Error) is { } gcError) w.WriteString("error", gcError);
            w.WriteStartArray("items");
            foreach (var item in gc.Items.Take(11)) w.WriteNumberValue(item);
            w.WriteEndArray();
            w.WriteStartArray("qty");
            foreach (var quantity in gc.Quantities.Take(11)) w.WriteNumberValue(Math.Clamp(quantity, 0, 999));
            w.WriteEndArray();
            if (gc.Popup) {
                w.WriteString("src", "popup");
                w.WriteStartArray("jobs");
                foreach (var job in (gc.Jobs ?? []).Take(11)) w.WriteNumberValue(Math.Clamp(job, 0, 99));
                w.WriteEndArray();
                // 0.0.129.1: each slot's star bonus (the bonus-experience turn-in, not HQ), 1, 0 or -1 (not
                // known), and the turned-in item ids. Usually 2 starred rows a day; more is written as "bonus_rows" (and still
                // sent), never refused.
                w.WriteStartArray("bonus");
                foreach (var star in (gc.Bonus ?? []).Take(11)) w.WriteNumberValue(Math.Clamp(star, -1, 1));
                w.WriteEndArray();
                var starred = 0; // a loop, not a lambda: no new static constructor in any build (release-b-cctor-test)
                foreach (var star in (gc.Bonus ?? []).Take(11)) if (star == 1) starred++;
                if (starred > 2) w.WriteNumber("bonus_rows", starred);
                if (gc.Done is { Length: > 0 } done) {
                    w.WriteStartArray("done");
                    foreach (var item in done.Take(11)) w.WriteNumberValue(item);
                    w.WriteEndArray();
                }
            }
        }
        if (e.Route is JournalGcUpload upload) {
            w.WriteString("result", upload.Accepted ? "accepted" : "refused");
            w.WriteNumber("supply", Math.Clamp(upload.Supply, 0, 8));
            w.WriteNumber("provisioning", Math.Clamp(upload.Provisioning, 0, 3));
            w.WriteNumber("turnedin", Math.Clamp(upload.TurnedIn, 0, 11));
        }
        if (e.Route is JournalGcAddon opened) {
            w.WriteString("addon", SafeAddon(opened.Addon));
            w.WriteString("when", opened.When is "setup" or "close" ? opened.When : "other");
        }
        if (e.Route is JournalGcValues values) {
            w.WriteString("addon", SafeAddon(values.Addon));
            w.WriteNumber("n", Math.Max(0, values.Count));
            w.WriteStartArray("v");
            foreach (var token in values.Tokens.Take(GcValuesMax)) {
                if (NumberToken.IsMatch(token) && long.TryParse(token, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var number))
                    w.WriteNumberValue(number);
                else w.WriteStringValue(FixedToken.IsMatch(token) ? token : "x");
            }
            w.WriteEndArray();
        }
        if (e.Route is JournalHousing house) {
            w.WriteString("where", house.Where is "outside" or "inside" or "workshop" ? house.Where : "none");
            w.WriteString("own", house.Own is "chamber" or "apartment" or "personal" or "fc" or "shared" ? house.Own : "none");
            w.WriteBoolean("perm", house.Permission);
            if (house.Apartment) w.WriteBoolean("apt", true);
            if (house.Room) w.WriteBoolean("room", true);
            if (SafeToken(house.House) is { } token) w.WriteString("house", token);
            w.WriteNumber("containers", Math.Clamp(house.Containers, 0, 99));
            if (SafeErrorType(house.Error) is { } houseError) w.WriteString("error", houseError);
        }
        if (e.Route is JournalHousingContainer stored) {
            w.WriteString("cont", SafeHousingName(stored.Container));
            if (SafeToken(stored.House) is { } token) w.WriteString("house", token);
            w.WriteBoolean("loaded", stored.Loaded);
            if (stored.Absent) w.WriteBoolean("absent", true);
            if (stored.Loaded) {
                // Counts only when the client has the container: an unloaded one is never written as empty.
                w.WriteNumber("size", Math.Clamp(stored.Size, 0, 9999));
                w.WriteNumber("used", Math.Clamp(stored.Used, 0, 9999));
                w.WriteNumber("known", Math.Clamp(stored.Known, 0, 9999));
                w.WriteStartArray("items");
                foreach (var item in stored.Items.Take(5)) w.WriteNumberValue(item);
                w.WriteEndArray();
            }
        }
        if (e.Route is JournalLoginFlags flags) {
            w.WriteStartArray("on");
            foreach (var name in flags.On.Where(LoginFlagNames.Contains).Distinct().Take(LoginFlagNames.Count)) w.WriteStringValue(name);
            w.WriteEndArray();
            w.WriteStartArray("off");
            foreach (var name in flags.Off.Where(LoginFlagNames.Contains).Distinct().Take(LoginFlagNames.Count)) w.WriteStringValue(name);
            w.WriteEndArray();
        }
        if (e.Route is JournalGilNotes gilNotes) {
            w.WriteNumber("changes", gilNotes.Changes);
            w.WriteNumber("teleport", gilNotes.Teleports);
            w.WriteNumber("market", gilNotes.Purchases);
        }
        if (e.Route is JournalHousingWindow window) {
            w.WriteString("addon", SafeHousingName(window.Addon));
            w.WriteString("when", window.When is "setup" or "close" ? window.When : "other");
        }
        if (e.Route is JournalInventoryLocations locations) {
            void Names(string key, string[] names) {
                w.WriteStartArray(key);
                foreach (var name in names.Take(LocationsMax)) w.WriteStringValue(SafeLocationName(name));
                w.WriteEndArray();
            }
            Names("seen", locations.Observed);
            Names("carried", locations.Carried);
            Names("unseen", locations.Unobserved);
            // 0.0.129.5: each carried container's last read time, to the second. Only a safe container name is a key.
            var carriedAt = locations.CarriedAt.Where(pair => SafeLocationName(pair.Name) == pair.Name).DistinctBy(pair => pair.Name).Take(LocationsMax).ToArray();
            if (carriedAt.Length > 0) {
                w.WriteStartObject("carriedAt");
                foreach (var (name, at) in carriedAt)
                    w.WriteString(name, at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
                w.WriteEndObject();
            }
        }
        if (e.Route is JournalItemOrderWhere where) {
            static string Section(string name) => name is "inventory" or "saddlebag" or "premiumSaddlebag" or "retainer" ? name : "other";
            w.WriteStartArray("items");
            foreach (var whereItem in where.ItemIds.Take(4)) w.WriteNumberValue(whereItem);
            w.WriteEndArray();
            w.WriteStartObject("grids");
            foreach (var (section, reason) in where.Sections.DistinctBy(pair => Section(pair.Section)).Take(4))
                w.WriteString(Section(section), reason is "ok" or "none" or "type" or "count" or "perpage" or "null" or "range" or "duplicate" or "runtime" or "error" ? reason : "other");
            w.WriteEndObject();
            w.WriteStartArray("at");
            foreach (var stack in where.Stacks.Take(8)) {
                w.WriteStartObject();
                w.WriteString("sec", Section(stack.Section));
                w.WriteString("cont", SafeLocationName(stack.Container));
                w.WriteNumber("slot", Math.Clamp(stack.Slot, 0, 999));
                if (stack.Tab is { } tab && stack.Row is { } row && stack.Column is { } column) {
                    w.WriteNumber("tab", Math.Clamp(tab, 0, 99)); w.WriteNumber("row", Math.Clamp(row, 0, 99)); w.WriteNumber("col", Math.Clamp(column, 0, 99));
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        if (e.Route is JournalRouteReport report) {
            w.WriteNumber("rev", report.Revision);
            w.WriteString("why", RouteChangeWords.Text(report.Reason));
        }
        if (e.Route is JournalRoutePoint replaced) {
            w.WriteNumber("rev", replaced.Revision);
            w.WriteString("key", replaced.Key.Length <= 40 && replaced.Key.All(c => char.IsAsciiDigit(c) || c == ':') ? replaced.Key : "other");
            w.WriteNumber("at", Math.Clamp(replaced.Index, 0, 999));
            w.WriteString("point", replaced.OtherMap ? "map" : "range");
        }
        if (e.Route is JournalFare fare) {
            w.WriteNumber("from", fare.From);
            w.WriteNumber("to", fare.To);
            w.WriteNumber("aeth", fare.Aetheryte);
            w.WriteNumber("quote", fare.Quote);
            if (fare.Estimate is { } estimate) w.WriteNumber("est", estimate);
            if (fare.Adjusted is { } adjusted) w.WriteNumber("adj", adjusted);
            if (fare.Discount != JournalDiscount.None) w.WriteString("discount", fare.Discount == JournalDiscount.Free ? "free" : "favoured");
        }
        if (e.Check is { } check) {
            w.WriteStartObject("check");
            w.WriteString("plugin", SelfCheckFacts.SafeVersion(check.Plugin));
            w.WriteString("channel", check.SafeChannel);
            w.WriteString("game", SelfCheckFacts.SafeVersion(check.Game));
            w.WriteStartArray("supported");
            foreach (var family in check.SafeSupported) w.WriteStringValue(family);
            w.WriteEndArray();
            w.WriteString("dalamud", SelfCheckFacts.SafeVersion(check.Dalamud));
            w.WriteBoolean("paired", check.Paired);
            w.WriteString("contact", check.ContactKey);
            if (check.ContactOk == true && check.ContactMilliseconds is { } contactMs) w.WriteNumber("ms", Math.Clamp(contactMs, 0, 600_000));
            w.WriteStartObject("private");
            foreach (var (name, on) in check.SafePrivate) w.WriteBoolean(name, on);
            w.WriteEndObject();
            w.WriteBoolean("journal", check.JournalOk);
            if (check.ClockAheadSeconds is { } ahead) w.WriteNumber("clock_ahead_s", Math.Round(ahead, 1));
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }
}

internal sealed class SyncJournal : IDisposable {
    internal const long MaximumBytes = 1024 * 1024;
    internal const string FileName = "sync-journal.jsonl";
    internal const string PreviousFileName = "sync-journal.1.jsonl";
    internal const int MaximumQueued = 4096;
    private readonly ConcurrentQueue<JournalEntry> queue = new();
    private readonly string directory;
    private readonly object fileLock = new();
    private readonly ArrayBufferWriter buffer = new();
    private int flushing;
    private long lastFlush = long.MinValue / 2;
    private volatile bool disposed;
    private int dropped;
    internal long FlushIntervalMilliseconds { get; init; } = 2000;
    internal int LastWriterThread { get; private set; }
    internal Exception? LastError { get; private set; }

    internal SyncJournal(string directory) => this.directory = directory;
    internal string CurrentPath => Path.Combine(directory, FileName);
    internal string PreviousPath => Path.Combine(directory, PreviousFileName);

    // Frame thread: one enqueue. The write happens on the thread pool, at most every 2 s.
    internal void Add(in JournalEntry entry) {
        if (disposed) return;
        if (queue.Count >= MaximumQueued) { Interlocked.Increment(ref dropped); return; }
        queue.Enqueue(entry);
        MaybeFlush(Environment.TickCount64);
    }

    internal void MaybeFlush(long now) {
        if (disposed || queue.IsEmpty || now - Interlocked.Read(ref lastFlush) < FlushIntervalMilliseconds) return;
        if (Interlocked.CompareExchange(ref flushing, 1, 0) != 0) return;
        Interlocked.Exchange(ref lastFlush, now);
        _ = Task.Run(() => {
            try { WritePending(); }
            finally { Interlocked.Exchange(ref flushing, 0); }
        });
    }

    // Unload and export: write what is queued now, bounded in time.
    internal void Drain(TimeSpan limit) {
        var until = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        while (Volatile.Read(ref flushing) != 0 && Environment.TickCount64 < until) Thread.Sleep(5);
        WritePending();
    }

    private void WritePending() {
        lock (fileLock) {
            if (queue.IsEmpty) return;
            LastWriterThread = Environment.CurrentManagedThreadId;
            try {
                buffer.Clear();
                using (var writer = new Utf8JsonWriter(buffer)) {
                    var count = 0;
                    while (count++ < MaximumQueued && queue.TryDequeue(out var entry)) {
                        Journal.Write(writer, entry);
                        writer.Flush(); buffer.WriteNewLine(); writer.Reset(buffer);
                    }
                }
                var lost = Interlocked.Exchange(ref dropped, 0);
                if (lost > 0) {
                    using var writer = new Utf8JsonWriter(buffer);
                    Journal.Write(writer, new JournalEntry(SiteClock.UtcNow, null, JournalEvent.Dropped) { Reason = JournalReason.Capacity, Queue = lost });
                    writer.Flush(); buffer.WriteNewLine();
                }
                Directory.CreateDirectory(directory);
                var path = CurrentPath;
                var length = File.Exists(path) ? new FileInfo(path).Length : 0;
                if (length > 0 && length + buffer.Count > MaximumBytes) File.Move(path, PreviousPath, overwrite: true);
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(buffer.Span);
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
                LastError = error; // The journal is best effort; sync never depends on it.
            }
        }
    }

    // One zip with a header and both journal files. Returns the zip path.
    internal string Export(string folder, JournalHeader header) {
        Drain(TimeSpan.FromMilliseconds(200));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"GillionsGameSync-synclog-{header.ExportedUtc:yyyyMMdd'T'HHmmss'Z'}.zip");
        lock (fileLock) {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            var entry = zip.CreateEntry("header.json", CompressionLevel.Optimal);
            using (var stream = entry.Open()) JsonSerializer.Serialize(stream, header.Document());
            foreach (var (source, name) in new[] { (CurrentPath, FileName), (PreviousPath, PreviousFileName) }) {
                if (!File.Exists(source)) continue;
                var part = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var output = part.Open();
                input.CopyTo(output);
            }
        }
        return path;
    }

    public void Dispose() {
        if (disposed) return;
        Drain(TimeSpan.FromMilliseconds(200));
        disposed = true;
    }

    // A reused growable buffer: steady state allocates nothing per flush.
    private sealed class ArrayBufferWriter : System.Buffers.IBufferWriter<byte> {
        private byte[] data = new byte[16 * 1024];
        internal int Count { get; private set; }
        internal ReadOnlySpan<byte> Span => data.AsSpan(0, Count);
        internal void Clear() => Count = 0;
        internal void WriteNewLine() { GetSpan(1)[0] = (byte)'\n'; Advance(1); }
        public void Advance(int count) => Count += count;
        public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return data.AsMemory(Count); }
        public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return data.AsSpan(Count); }
        private void Ensure(int sizeHint) {
            if (data.Length - Count >= Math.Max(1, sizeHint)) return;
            Array.Resize(ref data, Math.Max(data.Length * 2, Count + Math.Max(1, sizeHint)));
        }
    }
}

// Export header: product facts only. Every value is checked against a narrow pattern.
internal sealed record JournalHeader(string PluginVersion, string Channel, DateTime ExportedUtc, string? GameVersion, string? DalamudVersion,
    SelfCheckFacts? SelfCheck = null) {
    private static readonly Regex VersionPattern = new("^[0-9A-Za-z.+_-]{1,40}$", RegexOptions.CultureInvariant);
    private static string Safe(string? value) => value is not null && VersionPattern.IsMatch(value) ? value : "unknown";
    internal object Document() => new {
        schema = "gillions-sync-journal-v1",
        plugin = Safe(PluginVersion),
        channel = Channel is "Stable" or "Testing" ? Channel : "unknown",
        exportedUtc = ExportedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
        game = Safe(GameVersion),
        dalamud = Safe(DalamudVersion),
        selfCheck = SelfCheck?.Line() ?? "not yet",
    };
}

// Release A point 7: one self-check line after the first presence of each session,
// again once contact succeeds if that first presence failed. Built only from version
// strings that match a narrow pattern, fixed feature names, booleans and numbers:
// no names, worlds, ids, hosts or tokens.
internal sealed record SelfCheckFacts(string Plugin, string Channel, string? Game, string[] Supported, string? Dalamud,
    bool Paired, bool? ContactOk, int? ContactMilliseconds, JournalReason ContactReason, (string Name, bool On)[] Private, bool JournalOk,
    double? ClockAheadSeconds = null) {
    private static readonly Regex VersionPattern = new("^[0-9A-Za-z.+_-]{1,40}$", RegexOptions.CultureInvariant);
    private static readonly Regex NamePattern = new("^[A-Z][A-Za-z]{1,19}$", RegexOptions.CultureInvariant);

    internal static string SafeVersion(string? value) => value is not null && VersionPattern.IsMatch(value) ? value : "unknown";
    internal string SafeChannel => Channel is "Stable" or "Testing" ? Channel : "unknown";
    internal string[] SafeSupported => [.. Supported.Where(name => NamePattern.IsMatch(name)).Distinct()];
    internal (string Name, bool On)[] SafePrivate => [.. Private.Where(p => NamePattern.IsMatch(p.Name))];
    internal string ContactKey => ContactOk switch { true => "ok", false => Journal.ReasonKey(ContactReason), null => "pending" };

    internal string Line() {
        var line = new StringBuilder("Game Sync self-check: ");
        line.Append(SafeVersion(Plugin)).Append(' ').Append(SafeChannel);
        var families = SafeSupported;
        line.Append("; game ").Append(SafeVersion(Game))
            .Append(families.Length > 0 ? " supported (" + string.Join(", ", families) + ")" : " not supported");
        line.Append("; Dalamud ").Append(SafeVersion(Dalamud));
        line.Append(Paired ? "; paired" : "; not paired");
        if (Paired) line.Append(ContactOk switch {
            true => "; contact OK" + (ContactMilliseconds is { } ms ? " " + Math.Clamp(ms, 0, 600_000) + " ms" : ""),
            false => "; contact: not yet (" + Journal.ReasonText(ContactReason) + "), retrying",
            null => "; contact: not yet",
        });
        var personal = SafePrivate;
        if (personal.Length > 0) line.Append("; private: ").Append(string.Join(", ", personal.Select(p => p.Name + (p.On ? " on" : " off"))));
        // #1967: named for Support only; Game Sync corrects it by itself.
        if (ClockAheadSeconds is { } ahead && Math.Abs(ahead) >= 2)
            line.Append("; PC clock ").Append(Math.Abs(ahead).ToString("0", System.Globalization.CultureInfo.InvariantCulture))
                .Append(ahead > 0 ? " s ahead (corrected)" : " s behind (corrected)");
        line.Append(JournalOk ? "; journal OK." : "; journal unavailable.");
        return line.ToString();
    }
}
