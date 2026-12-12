#if GILLIONS_TEST_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace GillionsGameSync;

public sealed partial class Plugin {
    // 0.0.129.0 (PP 12-10): the gc_missions upload. A newly kept capture is queued here and sent by the ordinary sync
    // (POST /api/game-sync/sync, the agreed payload, on change by payload hash). A shape refusal (400 INVALID_GC_MISSIONS)
    // holds that payload for the session. Framework thread only.
    private DateTime nextGcMissionsUploadUtc = DateTime.MaxValue;
    private readonly GcMissionsUploadGate gcMissionsUploads = new();

    private void QueueGcMissionsUpload() {
        if (configuration.AutomaticSync && !string.IsNullOrWhiteSpace(configuration.DeviceToken))
            nextGcMissionsUploadUtc = DateTime.UtcNow.AddMilliseconds(250);
    }

    // False for a payload the Site already refused for its shape: the section is reported as refused, with no request.
    private Task<bool> GcMissionsUploadAllowedAsync(SyncRequestPermit permit, string revision, Dictionary<string, SyncSectionPark> parks) =>
        framework.RunOnFrameworkThread(() => {
            RequirePermit(permit);
            if (gcMissionsUploads.Allows(revision)) return true;
            parks[GcMissionsPolicy.Resource] = new(400, GcMissionsPolicy.RefusalCode, Waiting: false);
            return false;
        });

    // Testing 0.0.128.0 (PP 12-09): each GC missions read goes to the diagnostics, the Dalamud log and the sync log
    // (Support > Export sync log). 0.0.129.0: a read kept as today's missions is queued for upload.
    private void ReportGcMissions(GcMissionsWindow window, GcMissionsMoment moment, GcMissionsRead read, bool kept) {
        var line = GcMissionsPolicy.Line(window, moment, read) + (kept ? " Kept as today's missions." : "");
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        var slots = read.Supply.Concat(read.Provisioning).ToArray();
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) {
            GcMissions = new(GcMissionsPolicy.WindowText(window), GcMissionsPolicy.MomentText(moment), read.Agent, read.Block, kept,
                [.. slots.Select(slot => slot.ItemId)], [.. slots.Select(slot => slot.Quantity)], read.Error, read.Active,
                read.Popup, read.Popup ? [.. slots.Select(slot => slot.ClassJobId ?? 0)] : null),
        });
        if (kept) QueueGcMissionsUpload();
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
