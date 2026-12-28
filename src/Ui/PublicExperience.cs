using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GillionsGameSync;

// Pure presentation state. No gameplay reads, transport, credentials or history.
internal sealed record PublicHealth(string Connection, string Character, string Hunts, string PartyFinder,
    string Fates, string Market, DateTime? LastSync, string Channel, string Version, string GameVersion, IReadOnlyList<string>? Sections = null) {
    private static string SafeVersion(string v) => Regex.IsMatch(v,@"^\d{1,8}(?:\.\d{1,8}){2,4}$") ? v : "unavailable";
    private static string SafeStatus(string s) => s is "Connected" or "Not connected" or "Connecting" or "Authorization expired or revoked"
        or "Account unavailable" or "Ready" or "Off on Gillions" or "Waiting for supported context" or "Temporarily unavailable" or "Gillions unavailable" or "Update required"
        or "Off" or "Not available on Gillions" or "Game version not supported yet" or CharacterNotLinked or OtherCharacter or ReconnectRequired or Refused
        or PausedLoggedOut or StoppedUntilReload || IsNotInTouch(s) ? s : "Temporarily unavailable";
    internal const string PausedLoggedOut = "Paused: not logged in";
    private static readonly Regex NotInTouchShape = new(@"\ANot in touch with Gillions(?: since [0-9]{2}:[0-9]{2})?, retrying\z", RegexOptions.CultureInvariant);
    internal static bool IsNotInTouch(string s) => NotInTouchShape.IsMatch(s);
    // "Connected" only while the last accepted presence is within two heartbeats; otherwise when contact was last made,
    // in local time. Logged out pauses presence, so it says so instead of claiming a connection.
    internal static string Contact(bool loggedIn, DateTime? lastPresenceUtc, DateTime nowUtc, TimeSpan heartbeat, bool failed) =>
        !loggedIn ? PausedLoggedOut
        : lastPresenceUtc is { } last && nowUtc - last <= heartbeat + heartbeat ? "Connected"
        : lastPresenceUtc is { } since ? $"Not in touch with Gillions since {since.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}, retrying"
        : failed ? "Not in touch with Gillions, retrying" : "Connecting";
    internal const string CharacterNotLinked = "Character not linked on Gillions";
    internal const string OtherCharacter = "Paired to a different character";
    internal const string ReconnectRequired = "Reconnect required";
    internal const string Refused = "Refused by Gillions";
    internal string SupportSummary() => $"Gillions Game Sync {SafeVersion(Version)}\nChannel: {(Channel is "Testing" or "Public" ? Channel : "unavailable")}\nConnection: {SafeStatus(Connection)}\nGame: {SafeVersion(GameVersion)}\nHunts: {SafeStatus(Hunts)}\nParty Finder: {SafeStatus(PartyFinder)}\nFATEs: {SafeStatus(Fates)}\nMarket: {SafeStatus(Market)}\nLast successful sync: {LastSync?.ToString("O") ?? "Not yet"}\n{(Sections is { Count: > 0 } ? "Sections:\n" + string.Join("\n", Sections.Select(line => "- " + line)) : "Sections: no sync this session")}";
    internal static string ConnectionState(bool paired, bool pairing, string code) => pairing ? "Connecting"
        : code is "DEVICE_INVALID" or "DEVICE_REVOKED" or "TOKEN_INVALID" ? "Authorization expired or revoked"
        : code is "UNSUPPORTED_CLIENT" or "VERSION_UNSUPPORTED" or "CLIENT_VERSION_UNSUPPORTED" ? "Update required"
        : code is "ACCOUNT_DISABLED" or "TRIAL_EXPIRED" ? "Account unavailable"
        : !paired ? "Not connected"
        : code == SiteRefusalPolicy.CharacterNotLinked ? CharacterNotLinked
        : code == SiteRefusalPolicy.CharacterMismatch ? OtherCharacter
        : code == SiteRefusalPolicy.ProductMismatch ? ReconnectRequired
        : code == SiteRefusalPolicy.Rejected ? Refused : "Connected";
    // An unqualified local game/SDK is not a client update; a Site that has not
    // admitted this source is not a local version mismatch.
    internal const string UnsupportedGame = "Game version not supported yet";
    internal static string FateState(bool compatible, bool bound, string? reason, bool? granted, bool? policyEnabled, bool authorized, bool contextReady) =>
        !compatible ? UnsupportedGame
        : !bound ? "Waiting for supported context"
        : reason == "FATE_SCHEMA_UNSUPPORTED" ? "Update required"
        : reason is "FATE_SOURCE_UNSUPPORTED" or "TESTING_PRODUCT_REQUIRED" ? "Not available on Gillions"
        : reason == "ACCOUNT_UNAVAILABLE" ? "Account unavailable"
        : reason is "DEVICE_INVALID" or "DEVICE_REVOKED" or "TOKEN_INVALID" ? "Authorization expired or revoked"
        : reason == "FATE_POLICY_REQUIRED" && policyEnabled == false ? "Off on Gillions"
        : granted == true && authorized ? (contextReady ? "Ready" : "Waiting for supported context") : "Temporarily unavailable";
    // Gillions answered that it has no such address. Only a reload of the plugin tries again.
    internal const string StoppedUntilReload = "Stopped: Gillions didn't know this address. Reload the plugin to try again.";
    // Market and Party Finder contribution. A decision to stay Off is never an error.
    // decision: the Site permission state ("explicit", "legacy" or "invalid").
    internal static string ContributionState(bool siteOrigin, bool loggedIn, bool leaseFresh, string decision, bool allowed,
        bool accepted, bool stopped, bool unknownAddress = false) =>
        !siteOrigin ? "Not available on Gillions"
        : !loggedIn ? "Waiting for supported context"
        : !leaseFresh ? "Temporarily unavailable"
        : decision == "invalid" ? "Not available on Gillions"
        : !allowed ? (decision == "explicit" ? "Off on Gillions" : "Off")
        : unknownAddress ? StoppedUntilReload
        : stopped || !accepted ? "Not available on Gillions" : "Ready";
    internal static string HuntState(bool qualified, bool reading, bool fresh) =>
        !qualified ? UnsupportedGame : !reading ? "Off" : fresh ? "Ready" : "Waiting for supported context";
}

internal static class PublicConnectionPresentation {
    internal const string Disconnected = "Disconnected. Saved history remains on this PC.";
    internal const string DisconnectedLocally = "Disconnected on this PC. Gillions could not confirm revocation. Disconnect this device in Gillions settings.";
    internal static string PairingOrigin(string value) => SyncOrigin.TryNormalize(value,out var origin) ? origin : "";
    internal static string PairingUrl(string value) => PairingOrigin(value) is { Length: > 0 } origin ? origin+"/gillions-sync#pairing" : "";
    // PC audit 12-24 finding 5: /gillionssync sync answers in chat with the line the window shows, or says it didn't finish.
    internal const string ChatFallback = "Sync now did not complete. Please try again.";
    internal static string ChatLine(string value) => ActionMessage(value) is { Length: > 0 } shown ? shown : ChatFallback;
    internal static string ActionMessage(string value, bool pairing = false) => value switch {
        "Connected. Gillions will load your selected character." or "Sync completed." or "Your supported data is already current."
            or Disconnected or DisconnectedLocally or PluginWindowModel.PairingInterrupted or "Your Gillions trial has ended." or "This Gillions account is disabled."
            or "The connection or sync settings changed. Try again when ready." => value,
        "Gillions could not complete the request. Pending records were kept; please try again." => pairing
            ? "Pairing did not complete. Check the destination and connection, then create a fresh one-time code there and try again."
            : value,
        _ when SyncSectionReport.IsMessage(value) => value,
        // PP 12-22: a Sync now pressed during another sync is queued, and its result says when it finished.
        // PC review 12-24 findings 2 and 8: the queued line names a loading screen it waits for, and changes when the sync starts;
        // a Sync now refused by a loading screen says so.
        SyncNowQueue.WaitingForSync or SyncNowQueue.WaitingForLoadingScreen or SyncNowQueue.StartedLine
            or "Wait for the loading screen to finish, then sync again." => value,
        // PC audit 12-24 finding 5: the other two refusals of a sync that never started are shown too.
        "A sync is already in progress. Please wait." or "Pair and log into a character before syncing." => value,
        _ when SyncSectionReport.TryUnstamp(value, out var message)
            && (message is "Sync completed." or "Your supported data is already current." || SyncSectionReport.IsMessage(message)) => value,
        _ => ""
    };
}

internal sealed record HuntProgressRow(string Key, string Name, int Current, int Required) {
    internal uint NpcNameId { get; init; }
    internal int Remaining => Math.Max(0, Required - Current);
    internal bool Complete => Current == Required;
    // 0.0.127 (design v9.1 section 2): the target behind the row, from the bill read, so a click finds its route leg and
    // its website point by (TargetId, MapId); 0 when the bill read does not name it. Bills: one tooltip line per bill
    // when several bills share this target (one kill counts toward each); empty for a single bill.
    internal uint TargetId { get; init; }
    internal uint MapId { get; init; }
    internal uint FateId { get; init; }
    internal string Bills { get; init; } = "";
}

// 0.0.127 (design v9.1 sections 2 and 7): one overlay row per target. Bill rows for the same (TargetId, MapId) become one
// row: it keeps the ordinal-first bill key (as the route keeps it), shows the bill with the most left, and is complete only
// when every one of its bills is. Rows whose target the bill read does not name stay as they are.
internal sealed record HuntProgressBill(string Key, uint TargetId, uint MapId, uint FateId, bool Weekly, byte Tier);
internal static class HuntProgressMerge {
    internal static HuntProgressRow[] Merge(HuntProgressRow[] rows, IReadOnlyList<HuntProgressBill> bills) {
        if (rows.Length == 0) return rows;
        var byKey = new Dictionary<string, HuntProgressBill>(StringComparer.Ordinal);
        foreach (var bill in bills) byKey.TryAdd(bill.Key, bill);
        var merged = new List<HuntProgressRow>(rows.Length);
        var groups = new Dictionary<(uint, uint), List<(HuntProgressRow Row, HuntProgressBill Bill)>>();
        var order = new List<object>(rows.Length);
        foreach (var row in rows) {
            if (!byKey.TryGetValue(row.Key, out var bill) || bill.TargetId == 0 || bill.MapId == 0) { order.Add(row); continue; }
            if (!groups.TryGetValue((bill.TargetId, bill.MapId), out var group)) {
                groups[(bill.TargetId, bill.MapId)] = group = [];
                order.Add((bill.TargetId, bill.MapId));
            }
            group.Add((row, bill));
        }
        foreach (var entry in order) {
            if (entry is HuntProgressRow plain) { merged.Add(plain); continue; }
            var group = groups[((uint, uint))entry];
            var first = group.OrderBy(part => part.Row.Key, StringComparer.Ordinal).First();
            var most = group.OrderByDescending(part => part.Row.Remaining).ThenBy(part => part.Row.Key, StringComparer.Ordinal).First();
            merged.Add(first.Row with {
                Current = most.Row.Current, Required = most.Row.Required,
                TargetId = first.Bill.TargetId, MapId = first.Bill.MapId, FateId = first.Bill.FateId,
                Bills = group.Count < 2 ? "" : string.Join("\n", group.OrderBy(part => part.Bill.Weekly).ThenBy(part => part.Row.Key, StringComparer.Ordinal)
                    .Select(part => $"{(part.Bill.Weekly ? "Weekly bill" : $"Daily bill, Tier {part.Bill.Tier}")}: {part.Row.Current}/{part.Row.Required}")),
            });
        }
        return [.. merged];
    }
}

// 0.0.127 (design v9.1 sections 2 and 7): the rows hold still under the mouse. While the pointer is on the list, and for
// 1 s after a click, the shown list keeps its order and members (an expired hold stays until then); each shown row still
// takes its live values by key, so counts, gold and ticks update in place. A list for another context (a new zone or
// view) is taken at once. A second click on the same id within 1 s of the last is ignored.
internal sealed class HuntRowHold<T> where T : class {
    internal const long ClickHoldMs = 1000;
    private readonly Func<T, string> key;
    private T[] shown = [];
    private string context = "";
    private long holdUntil = long.MinValue;
    private string? lastClick;
    private long lastClickAt = long.MinValue;
    internal HuntRowHold(Func<T, string> key) => this.key = key;
    internal bool Holding(bool pointer, long now) => pointer || now < holdUntil;
    internal T[] Rows(T[] live, string liveContext, bool pointer, long now) {
        if (liveContext != context || shown.Length == 0 || !Holding(pointer, now)) {
            context = liveContext;
            return shown = live;
        }
        var byKey = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var row in live) byKey.TryAdd(key(row), row);
        var next = new T[shown.Length];
        for (int i = 0; i < shown.Length; i++) next[i] = byKey.TryGetValue(key(shown[i]), out var row) ? row : shown[i];
        return shown = next;
    }
    // True when the click counts; it also holds the list for 1 s.
    internal bool Click(string id, long now) {
        if (id == lastClick && now - lastClickAt < ClickHoldMs) return false;
        lastClick = id;
        lastClickAt = now;
        holdUntil = now + ClickHoldMs;
        return true;
    }
}
internal sealed record HuntProgressSnapshot(uint Territory, string Area, string Availability,
    bool CoverageComplete, HuntProgressRow[] Rows, long ExpiresAt) {
    internal static readonly HuntProgressSnapshot Unavailable = new(0, "", "Hunt progress unavailable", false, [], 0);
}
internal sealed record HuntProgressDisplay(string Area, string Status, HuntProgressRow[] Rows);

// One session-local display state. Territory entry, not progress/reconnect, resets
// manual-close suppression. Completion holds are monotonic and never persisted.
internal sealed class HuntProgressState {
    private uint territory;
    private bool enabled, suppressed, visible, manuallyOpened;
    private Dictionary<string, (HuntProgressRow Row, long LastCountChange)> prior = new();
    private readonly Dictionary<string, (HuntProgressRow Row, long Until)> completed = new();
    private HuntProgressRow[] priorRows = [], orderedIncomplete = [];
    private long countRevision, allCompleteUntil;
    private uint priorTargetNpcNameId;
    private string? activeMarkKey, priorSiteMarkKey, priorFollowedKey;
    internal long InteractionRevision { get; private set; }
    internal bool Visible => visible;
    // #1668: closed by the player (its X or "Hide until next zone"); cleared by the next zone or a change of the setting.
    internal bool Suppressed => suppressed;
    internal HuntProgressDisplay Display { get; private set; } = new("", "Hunt progress unavailable", []);
    // 0.0.127: the followed row's key while it is the first row (Gillions follows); the overlay draws it gold.
    internal string? Followed => priorFollowedKey is { } key && key == activeMarkKey ? key : null;
    internal void Close() { InteractionRevision++; visible = false; suppressed = true; manuallyOpened = false; }
    internal void Open() { InteractionRevision++; suppressed = false; manuallyOpened = true; visible = true; }
    internal void Invalidate(bool endTerritorySession = false) {
        ClearRows();
        visible = false;
        Display = new("", "Hunt progress unavailable", []);
        if (endTerritorySession) { InteractionRevision++; territory = 0; suppressed = false; manuallyOpened = false; }
    }
    private void ClearRows() {
        prior.Clear(); completed.Clear();
        priorRows = []; orderedIncomplete = [];
        countRevision = 0; allCompleteUntil = 0;
        priorTargetNpcNameId = 0; activeMarkKey = priorSiteMarkKey = priorFollowedKey = null;
    }

    // followedKey (0.0.127, design v9.1 section 2): the row of the target Gillions follows, while it follows; it is the
    // first priority, above the player's in-game target. Null in every other mode.
    internal void Update(bool show, uint currentTerritory, HuntProgressSnapshot sample, long clock,
        uint targetNpcNameId = 0, string? siteMarkKey = null, string? followedKey = null) {
        if (territory != currentTerritory || enabled != show) {
            InteractionRevision++;
            territory = currentTerritory; enabled = show; suppressed = false; visible = false;
            manuallyOpened = false;
            ClearRows();
        }
        if (!show) { visible = false; return; }
        bool fresh = currentTerritory != 0 && sample.Territory == currentTerritory && clock < sample.ExpiresAt;
        if (!fresh || sample.Availability.Length != 0) {
            // Never leave stale numbers displayed as current during reconciliation.
            ClearRows();
            Display = new(sample.Territory == currentTerritory ? sample.Area : "", sample == HuntProgressSnapshot.Unavailable ? "Hunt progress unavailable"
                : fresh ? sample.Availability : "Hunt progress updating…", []);
            return;
        }
        var rows = sample.Rows;
        bool rowsChanged = !ReferenceEquals(rows, priorRows) && !rows.AsSpan().SequenceEqual(priorRows);
        bool hasIncomplete = rows.Any(row => !row.Complete);
        if (rowsChanged) {
            if (!hasIncomplete && sample.CoverageComplete && priorRows.Any(row => !row.Complete))
                allCompleteUntil = clock + 2500;
            TrackCountChanges(rows, clock);
        }
        priorRows = rows;

        bool reordered = false;
        if (rowsChanged || targetNpcNameId != priorTargetNpcNameId || siteMarkKey != priorSiteMarkKey || followedKey != priorFollowedKey) {
            priorTargetNpcNameId = targetNpcNameId;
            priorSiteMarkKey = siteMarkKey;
            priorFollowedKey = followedKey;
            var nextActive = SelectActiveMark(rows, targetNpcNameId, siteMarkKey, followedKey);
            if (rowsChanged || nextActive != activeMarkKey) {
                activeMarkKey = nextActive;
                // LINQ's stable ordering keeps the other unfinished marks in bill order.
                orderedIncomplete = rows.Where(row => !row.Complete).OrderBy(row => row.Key != activeMarkKey).ToArray();
                reordered = true;
            }
        }

        int heldBefore = completed.Count;
        if (heldBefore > 0) {
            foreach (var key in completed.Where(pair => clock >= pair.Value.Until
                || !prior.TryGetValue(pair.Key, out var mark) || !mark.Row.Complete).Select(pair => pair.Key).ToArray())
                completed.Remove(key);
        }

        if (hasIncomplete && !suppressed) visible = true;
        // Show only recent completion transitions until each hold expires.
        var displayRows = orderedIncomplete;
        if (completed.Count > 0) {
            displayRows = reordered || completed.Count != heldBefore
                ? orderedIncomplete.Concat(completed.Values.Select(hold => hold.Row)).ToArray()
                : Display.Rows;
        }
        bool allComplete = !hasIncomplete && sample.CoverageComplete && clock < allCompleteUntil;
        Display = new(sample.Area, allComplete ? "All Hunt targets in this zone are done."
            : rows.Length == 0 ? "None of your Hunt targets are in this zone."
            : !hasIncomplete && !sample.CoverageComplete ? "The Hunt targets you can see here are complete." : "", displayRows);
        if (!hasIncomplete && completed.Count == 0 && !allComplete && !manuallyOpened) visible = false;
    }

    private void TrackCountChanges(HuntProgressRow[] rows, long clock) {
        // All count changes in one snapshot share a revision: their exact order is unknown.
        countRevision++;
        var next = new Dictionary<string, (HuntProgressRow Row, long LastCountChange)>(rows.Length);
        foreach (var row in rows) {
            long lastCountChange = 0;
            if (prior.TryGetValue(row.Key, out var before)) {
                lastCountChange = before.Row.Current == row.Current ? before.LastCountChange : countRevision;
                if (row.Complete && !before.Row.Complete) completed[row.Key] = (row, clock + 2500);
            }
            next[row.Key] = (row, lastCountChange);
        }
        prior = next;
    }

    private string? SelectActiveMark(HuntProgressRow[] rows, uint targetNpcNameId, string? siteMarkKey, string? followedKey) {
        string? guided = null, recent = null;
        long latestChange = 0;
        if (followedKey is not null && rows.Any(row => !row.Complete && row.Key == followedKey)) return followedKey;
        foreach (var row in rows) {
            if (row.Complete) continue;
            if (targetNpcNameId != 0 && row.NpcNameId == targetNpcNameId) return row.Key;
            if (row.Key == siteMarkKey) guided = row.Key;
            long lastCountChange = prior[row.Key].LastCountChange;
            if (lastCountChange > latestChange) {
                latestChange = lastCountChange;
                recent = row.Key;
            }
        }
        return guided ?? recent;
    }
}

// WindowSystem reports OnClose one frame later for both programmatic and user
// closures. Observe its post-Draw IsOpen transition instead, and latch a user
// dismissal until the queued model interaction is applied (or manually reopened).
internal sealed class HuntProgressWindowGate {
    private long? dismissedRevision;
    internal bool Prepare(bool visible, long revision) => visible && dismissedRevision != revision;
    internal bool Observe(bool requestedOpen, bool actualOpen, long revision) {
        if (!requestedOpen || actualOpen) return false;
        dismissedRevision = revision;
        return true;
    }
}
