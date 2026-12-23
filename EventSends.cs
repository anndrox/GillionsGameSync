using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// PP 12-22 (the owner's Master Carpenter: Demimateria stayed "Need" on the tome guide for minutes): a section the game says
// changed goes out within seconds instead of on its turn in the 30 s rotation (about every 4.5 minutes on Stable).
// Which game event queues which section:
//   collectibles               Dalamud's Unlock event (a master book, a folklore tome, a portrait kit, a mount, a card, a title);
//   quest_journal, reputation  an Unlock of a Quest row (a completed quest; allied society ranks have no event of their own);
//   character                  the client's LevelChanged and ClassJobChanged events (job levels);
//   currencies                 an inventory event in a currency container (gil may raise none; the rotation stays the safety net).
// Achievements, shared FATEs and glamour plates have no event and keep the rotation only.
// Each section has its own UnlockUploadSchedule: a 2 s settle, at most one send per 10 s. A login, a character change or a new
// pairing holds sends until 15 s after the first frame that character is in the world (a slow loading screen does not shorten
// it): the events Dalamud raises while it first fills its state are noted, not sent, and become one send per section when the
// quiet time ends. The Collections read still waits for each list to load, and the never-shrink guard still applies to every
// send. The rotation keeps every section's turn.
internal sealed class EventSendSchedule {
    internal static readonly TimeSpan LoginQuiet = TimeSpan.FromSeconds(15);
    internal static readonly string[] Resources = ["collectibles", "character", "reputation", "quest_journal", "currencies"];
    private readonly Dictionary<string, UnlockUploadSchedule> schedules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> seen = new(StringComparer.Ordinal);
    private readonly HashSet<string> duringQuiet = new(StringComparer.Ordinal);
    private DateTime quietUntil = DateTime.MinValue;
    private bool quietPending;

    // Public: the configuration fixtures build Plugin without its constructor and create this field with Activator.
    public EventSendSchedule() {
        foreach (var resource in Resources) schedules[resource] = new();
    }

    // Quiet from a restart until LoginQuiet after the first Observe or Due. A wall clock moved backwards ends it.
    internal bool Quiet(DateTime now) => quietPending || (now < quietUntil && quietUntil - now <= LoginQuiet);

    // A login, a character change, a new pairing or a recovery: drop what is pending; quiet until the character is in the world.
    internal void Restart() {
        foreach (var schedule in schedules.Values) schedule.Reset();
        duringQuiet.Clear();
        quietPending = true;
    }

    // The first frame with the character in the world after a restart starts the quiet time's 15 s.
    private void Arm(DateTime now) {
        if (!quietPending) return;
        quietPending = false;
        quietUntil = now + LoginQuiet;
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
            if (schedules[resource].TryDispatch(now)) return resource;
        return null;
    }

    // A queued send that could not go out (withheld whole, not started, failed): tried again after delay.
    internal void Requeue(string resource, DateTime now, TimeSpan delay) {
        if (schedules.TryGetValue(resource, out var schedule)) schedule.Requeue(now, delay);
    }
}

// PP 12-22: which game sheets raised Dalamud's Unlock event, so a Testing check can show that a book, a kit and a mount each do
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
