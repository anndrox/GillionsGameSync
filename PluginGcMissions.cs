#if GILLIONS_TEST_BUILD
using System;
using System.Linq;

namespace GillionsGameSync;

public sealed partial class Plugin {
    // Testing 0.0.128.0 (PP 12-09): each GC missions read goes to the diagnostics, the Dalamud log and the sync log
    // (Support > Export sync log), so the owner's in-game check shows which window makes the agent active and fills
    // it. Nothing is uploaded: gc_missions is not in SyncScopes until the Site registers it.
    private void ReportGcMissions(GcMissionsWindow window, GcMissionsMoment moment, GcMissionsRead read, bool kept) {
        var line = GcMissionsPolicy.Line(window, moment, read) + (kept ? " Kept as today's missions." : "");
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        var slots = read.Supply.Concat(read.Provisioning).ToArray();
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) {
            GcMissions = new(GcMissionsPolicy.WindowText(window), GcMissionsPolicy.MomentText(moment), read.Agent, read.Block, kept,
                [.. slots.Select(slot => slot.ItemId)], [.. slots.Select(slot => slot.Quantity)], read.Error, read.Active),
        });
    }

    // 0.0.128.1 (PP 12-10): local diagnostics only. A GrandCompany* window set up or closing, by addon name.
    private void ReportGcAddon(string addon, string when) {
        var line = $"Gillions GC missions: window {addon} {when}.";
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcAddon) { Route = new JournalGcAddon(addon, when) });
    }

    // The Timers Supply & Provisioning popup's values as fixed tokens (numbers, item ids, text lengths, types).
    private void ReportGcValues(int count, string[] tokens) {
        var line = $"Gillions GC missions: Timers popup values ({count}): {string.Join(" ", tokens)}";
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcValues) { Route = new JournalGcValues("ContentsInfoDetail", count, tokens) });
    }
}
#endif
