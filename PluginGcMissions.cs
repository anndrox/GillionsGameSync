#if GILLIONS_TEST_BUILD
using System;
using System.Linq;

namespace GillionsGameSync;

public sealed partial class Plugin {
    // Testing 0.0.128.0 (PP 12-09): each GC missions read goes to the diagnostics, the Dalamud log and the sync log
    // (Support > Export sync log), so the owner's in-game check shows which window fills the agent and whether the
    // rows survive after it closes. Nothing is uploaded: gc_missions is not in SyncScopes until the Site registers it.
    private void ReportGcMissions(GcMissionsWindow window, GcMissionsMoment moment, GcMissionsRead read, bool kept) {
        var line = GcMissionsPolicy.Line(window, moment, read) + (kept ? " Kept as today's missions." : "");
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        var slots = read.Supply.Concat(read.Provisioning).ToArray();
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) {
            GcMissions = new(GcMissionsPolicy.WindowText(window), GcMissionsPolicy.MomentText(moment), read.Agent, read.Block, kept,
                [.. slots.Select(slot => slot.ItemId)], [.. slots.Select(slot => slot.Quantity)], read.Error),
        });
    }
}
#endif
