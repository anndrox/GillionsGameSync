using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// PP 12-22 (the owner's sync log of 12-22 had no line saying when the learned books last went out): one sync journal line per
// section of every sync (category "sections"), built from the same status the Sync now message, the /xllog line and the Site's
// section report come from. Fixed names only (SyncJournal's JournalSection): never an id, an item, a count or a payload.
internal static class SectionJournal {
    // sent: Gillions accepted it. unchanged: read, and the same as what Gillions has. notdue: a background turn did not read it
    // (nothing changed since its last read and its audit is not due). skipped: left out, with the reason (not loaded, changed
    // during the read, refused, waiting to retry), the HTTP status and the Site's code when Gillions refused it.
    internal static JournalEntry Entry(SyncSectionStatus status, bool notDue, int? readMilliseconds, bool manual, DateTime now) {
        var step = status.Outcome switch {
            SyncSectionOutcome.Sent => JournalEvent.Sent,
            SyncSectionOutcome.Skipped => JournalEvent.Skipped,
            _ => notDue ? JournalEvent.NotDue : JournalEvent.Unchanged,
        };
        return new JournalEntry(now, SyncCategory.Sections, step) {
            Milliseconds = step == JournalEvent.NotDue ? null : readMilliseconds,
            Status = status.HttpStatus,
            Code = status.Code.Length > 0 ? status.Code : null,
            Route = new JournalSection(status.Resource, status.Reason, [.. status.Lists.Select(list => list.Key)],
                [.. status.Lists.Select(list => list.Source).Where(source => source.Length > 0)], manual),
        };
    }

}

// PP 12-22: the journal keeps its 1 MB cap, and the section lines must not push out a day's history. Sync now keeps every line.
// In the background, a line that repeats one already kept for its section (the same step and reason; a section's turns
// alternate "notdue" and "unchanged", so each is thinned on its own) is folded into a count: inside SendRepeat after a send
// (inventory and currencies can send every 3 s while gathering or vendoring), inside SkipRepeat after a skip (the lines with
// reasons), inside Repeat after "unchanged" or "notdue". The next line kept for that section, step and reason carries the count
// as "rep". A wall clock moved backwards keeps the line. A worst-case day stays under DayBudget, under a third of the file.
internal sealed class SectionJournalThinning {
    internal static readonly TimeSpan SendRepeat = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan SkipRepeat = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan Repeat = TimeSpan.FromMinutes(30);
    internal const int DayBudget = 320 * 1024;
    private readonly Dictionary<(string Resource, JournalEvent Event, string Reason), (DateTime At, int Folded)> kept = new();

    internal void Clear() => kept.Clear();

    internal JournalEntry? Next(in JournalEntry entry, bool manual, DateTime now) {
        if (entry.Route is not JournalSection line) return entry;
        var key = (line.Resource, entry.Event, line.Reason);
        var had = kept.TryGetValue(key, out var last);
        var window = entry.Event switch { JournalEvent.Sent => SendRepeat, JournalEvent.Skipped => SkipRepeat, _ => Repeat };
        if (!manual && had && now >= last.At && now - last.At < window) {
            kept[key] = last with { Folded = last.Folded + 1 };
            return null;
        }
        if (kept.Count >= 256 && !had) kept.Clear(); // bounded: 30 sections times a few steps and reasons
        kept[key] = (now, 0);
        return had && last.Folded > 0 ? entry with { Route = line with { Repeats = last.Folded } } : entry;
    }
}
