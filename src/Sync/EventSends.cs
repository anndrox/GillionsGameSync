using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// A section the game says has
// changed goes out within seconds instead of on its turn in the 30 s rotation (about every 4.5 minutes on Stable).
// Which game event queues which section:
//   collectibles               Dalamud's Unlock event (a master book, a folklore tome, a portrait kit, a mount, a card, a title);
//   quest_journal, reputation  an Unlock of a Quest row (a completed quest; allied society ranks have no event of their own);
//   character                  the client's LevelChanged and ClassJobChanged events (job levels);
//   currencies                 an inventory event in a currency container (gil may raise none; the rotation stays the safety net);
//   achievements               the Achievements window has loaded the list, or an Unlock of an Achievement row after that.
// Shared FATEs and glamour plates have no event and keep the rotation only.
// Each section has its own UnlockUploadSchedule: a 2 s settle, at most one send per 10 s. A login, a character change or a new
// pairing holds sends until 15 s after the first frame that character is in the world (a slow loading screen does not shorten
// it): the events Dalamud raises while it first fills its state are noted, not sent, and become one send per section when the
// quiet time ends. The Collections read still waits for each list to load, and the never-shrink guard still applies to every
// send. The rotation keeps every section's turn.
internal sealed class EventSendSchedule {
    internal static readonly TimeSpan LoginQuiet = TimeSpan.FromSeconds(15);
    internal static readonly string[] Resources = ["collectibles", "character", "reputation", "quest_journal", "currencies", "achievements"];
    // Dalamud's Unlock also reports kinds that Collections doesn't hold. These no longer start a
    // Collections read; any other kind, or an unknown one, still does. A quest still queues the quest journal and allied societies.
    internal static readonly string[] NotCollections = ["Quest", "Action", "Trait", "Recipe", "CraftAction", "GeneralAction",
        "InstanceContent", "ContentFinderCondition", "PublicContent", "HowTo", "NotebookDivision", "Achievement"];
    internal static bool CountsForCollections(string? sheet) => sheet is null || Array.IndexOf(NotCollections, sheet) < 0;
    private readonly Dictionary<string, UnlockUploadSchedule> schedules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> seen = new(StringComparer.Ordinal);
    private readonly HashSet<string> duringQuiet = new(StringComparer.Ordinal);
    // The event sends Due handed out that have not gone out yet, and how often each was tried again.
    private readonly HashSet<string> dispatched = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> retries = new(StringComparer.Ordinal);
    private DateTime quietUntil = DateTime.MinValue;
    private bool quietPending;
    private string? leftOut; // the section a Sync now sent incomplete during the quiet time, until it has gone out whole

    // Public: the configuration fixtures build Plugin without its constructor and create this field with Activator.
    public EventSendSchedule() {
        foreach (var resource in Resources) schedules[resource] = new();
    }

    // Quiet from a restart until LoginQuiet after the first Observe, Due or InWorld. A wall clock moved backwards ends it.
    internal bool Quiet(DateTime now) => quietPending || (now < quietUntil && quietUntil - now <= LoginQuiet);

    // A login, a character change, a new pairing or a recovery: drop what is pending; quiet until the character is in the world.
    internal void Restart() {
        foreach (var schedule in schedules.Values) schedule.Reset();
        duringQuiet.Clear();
        dispatched.Clear();
        retries.Clear();
        leftOut = null;
        quietPending = true;
    }

    // The first frame with the character in the world after a restart starts the quiet time's 15 s.
    private void Arm(DateTime now) {
        if (!quietPending) return;
        quietPending = false;
        quietUntil = now + LoginQuiet;
    }

    // Every frame, with automatic sync off as well: Sync now still asks whether the login is over. after: a section to send once
    // when the quiet time ends, whether or not an event raised it (a section that can't be read whole before).
    internal void InWorld(DateTime now, string? after = null) {
        Arm(now);
        if (after is not null && Quiet(now) && schedules.ContainsKey(after)) duringQuiet.Add(after);
    }

    // Every frame, for each section: its event counter. The first value seen is the baseline; a change queues a send, or is
    // noted while quiet. A section not in Resources is ignored.
    internal void Observe(DateTime now, string resource, long revision) {
        Arm(now);
        if (!schedules.TryGetValue(resource, out var schedule)) return;
        var known = seen.TryGetValue(resource, out var last);
        if (known && last == revision) return;
        seen[resource] = revision;
        if (!known) return;
        retries[resource] = 0; // a new event: its send gets the full number of tries again
        if (Quiet(now)) duringQuiet.Add(resource);
        else schedule.Changed(now, UnlockUploadSchedule.Settle);
    }

    // When no sync is in flight: the first section due, in Resources order, or null. The quiet time's notes are queued here.
    internal string? Due(DateTime now) {
        Arm(now);
        if (Quiet(now)) return null;
        if (duringQuiet.Count > 0) {
            foreach (var resource in duringQuiet) schedules[resource].Changed(now, UnlockUploadSchedule.Settle);
            duringQuiet.Clear();
        }
        foreach (var resource in Resources)
            if (schedules[resource].TryDispatch(now)) { dispatched.Add(resource); return resource; }
        return null;
    }

    // A Sync now read this section during the quiet time, when a part of it can't be read yet.
    internal void LeftOut(string resource) {
        if (!schedules.ContainsKey(resource)) return;
        leftOut = resource;
        duringQuiet.Add(resource);
    }

    // Every frame with automatic sync off, when no sync is in flight: that section, once the quiet time has ended, or null.
    // Nothing else is sent: the player pressed Sync now for this one.
    internal string? DueLeftOut(DateTime now) {
        if (leftOut is not { } resource || Quiet(now)) return null;
        if (duringQuiet.Remove(resource)) schedules[resource].Changed(now, UnlockUploadSchedule.Settle);
        if (!schedules[resource].TryDispatch(now)) return null;
        dispatched.Add(resource);
        return resource;
    }

    // A queued send that could not go out (withheld whole, not started, failed): tried again after delay.
    internal void Requeue(string resource, DateTime now, TimeSpan delay) {
        if (schedules.TryGetValue(resource, out var schedule)) schedule.Requeue(now, delay);
    }

    // The section went out, or was found unchanged, so an event send waiting for it is done.
    internal void Sent(string resource) {
        // Only a send handed out after the quiet time completes the section, not the Sync now that left a part of it out.
        if (dispatched.Remove(resource) && leftOut == resource) leftOut = null;
        retries.Remove(resource);
    }

    // A section sync sent nothing (a loading screen, the data changed during the read, not loaded,
    // a failed connection). If an event send handed out by Due is waiting for it, it is tried again after delay, at most
    // UnlockUploadSchedule.Retries times for one event; after that the rotation sends it. A rotation turn that sent nothing
    // queues nothing. True when it was queued again.
    internal bool NotSent(string resource, DateTime now, TimeSpan delay) {
        if (!dispatched.Contains(resource) || !schedules.TryGetValue(resource, out var schedule)) return false;
        var tried = retries.TryGetValue(resource, out var count) ? count : 0;
        if (tried >= UnlockUploadSchedule.Retries) { dispatched.Remove(resource); return false; }
        retries[resource] = tried + 1;
        dispatched.Remove(resource);
        schedule.Requeue(now, delay);
        return true;
    }

    // Diagnostics and tests: whether an event send for this section has been handed out and not yet gone out.
    internal bool Waiting(string resource) => dispatched.Contains(resource);
}

// One place decides whether Sync now can be pressed, when a queued press starts and which
// line the window shows, so the window and the frame loop can't disagree.
//   - Sync now can be pressed while a sync runs (it is then queued); it is off only once a press is already queued.
//   - A queued press starts when no sync is in flight and no loading screen is up; the mark stays until it really starts.
//   - The line: queued behind a sync, queued behind a loading screen, then "started" once the queued sync is running.
internal sealed class SyncNowQueue {
    internal const string WaitingForSync = SyncSectionReport.Queued;
    internal const string WaitingForLoadingScreen = "Sync now is queued: sending when the loading screen ends.";
    internal const string StartedLine = "Sync now has started: sending now.";

    internal bool Queued { get; private set; }

    // Sync now pressed while another sync is in flight.
    internal void Press() => Queued = true;

    // Every frame: whether the queued press may start now.
    internal bool Ready(bool syncInFlight, bool betweenAreas) => Queued && !syncInFlight && !betweenAreas;

    // The queued sync has really started (it holds the sync), or can never start (logged out, unpaired, shutting down).
    internal void Clear() => Queued = false;

    // A queued press that can never start (logout, session reset) is dropped together with its
    // window line; any other line stays. Returns the line to keep.
    internal string Drop(string? message) {
        var keep = Queued && message is WaitingForSync or WaitingForLoadingScreen ? "" : message ?? "";
        Queued = false;
        return keep;
    }

    // The window's line while a press is queued.
    internal static string Line(bool betweenAreas) => betweenAreas ? WaitingForLoadingScreen : WaitingForSync;

    // The Sync now button: on while a sync runs; off only before pairing, while logged out, or once a press is queued.
    internal static bool CanPress(bool paired, bool loggedIn, bool queued) => paired && loggedIn && !queued;
}

// Which game sheets raised Dalamud's Unlock event, so a Testing check can show that a book, a kit and a mount each do
// (category sections, event "unlock", the sheet names only: never a row id). During the login quiet time the events are
// counted into one line when it ends; after that, at most PerMinute lines a minute, the rest counted into the next line ("rep").
internal sealed class UnlockJournal {
    internal const int PerMinute = 30;
    private readonly HashSet<string> quietSheets = new(StringComparer.Ordinal);
    private int quietCount;
    private DateTime minute = DateTime.MinValue;
    private int minuteLines;
    private int folded;

    internal IReadOnlyList<JournalEntry> Drain(DateTime now, bool quiet, IReadOnlyList<string> sheets) {
        if (quiet) {
            quietCount += sheets.Count;
            foreach (var sheet in sheets) if (quietSheets.Count < Journal.SectionListsMax) quietSheets.Add(sheet);
            return [];
        }
        if (quietCount == 0 && sheets.Count == 0) return []; // every frame: nothing to write, nothing allocated
        var lines = new List<JournalEntry>();
        if (quietCount > 0) {
            lines.Add(Line(now, [.. quietSheets.Order(StringComparer.Ordinal)], quietCount - 1, login: true));
            quietSheets.Clear(); quietCount = 0;
        }
        if (now < minute || now - minute >= TimeSpan.FromMinutes(1)) { minute = now; minuteLines = 0; }
        foreach (var sheet in sheets) {
            if (minuteLines >= PerMinute) { folded++; continue; }
            minuteLines++;
            lines.Add(Line(now, [sheet], folded, login: false));
            folded = 0;
        }
        return lines;
    }

    private static JournalEntry Line(DateTime now, string[] sheets, int repeats, bool login) =>
        new(now, SyncCategory.Sections, JournalEvent.Unlock) {
            Route = new JournalSection("unlocks", login ? "login" : "", [], sheets, false) { Repeats = repeats },
        };
}
