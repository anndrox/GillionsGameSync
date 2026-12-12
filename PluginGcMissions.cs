#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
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

    // 0.0.129.1 (PP 12-12): one sync-log line per gc_missions send Gillions answered, accepted (status null) or refused with
    // its HTTP status and code, with the counts the payload held. A payload held after a shape refusal sends nothing and
    // writes nothing.
    private void JournalGcUpload(byte[] payload, int? status, string? code) {
        var (supply, provisioning, turnedIn) = GcMissionsPolicy.UploadCounts(payload);
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcUpload) {
            Status = status, Code = code, Route = new JournalGcUpload(status is null, supply, provisioning, turnedIn),
        });
    }

    // Testing 0.0.128.0 (PP 12-09): each GC missions read goes to the diagnostics, the Dalamud log and the sync log
    // (Support > Export sync log). 0.0.129.0: a read kept as today's missions is queued for upload.
    // 0.0.129.1 (PP 12-12): a popup read also logs its star bonus per slot (bonus), and a kept capture its turned-in rows (done, item ids,
    // supply then provisioning).
    private void ReportGcMissions(GcMissionsWindow window, GcMissionsMoment moment, GcMissionsRead read, bool kept) {
        var capture = kept ? GcMissionsStore.For(GcMissionsLocal.ContentId()) : null;
        GcMissionSlot[] supplyDone = [.. (capture?.Supply ?? []).Where(slot => slot.TurnedIn == true)];
        GcMissionSlot[] provisioningDone = [.. (capture?.Provisioning ?? []).Where(slot => slot.TurnedIn == true)];
        uint[] done = [.. supplyDone.Concat(provisioningDone).Select(slot => slot.ItemId)];
        var line = GcMissionsPolicy.Line(window, moment, read) + (kept ? " Kept as today's missions." : "")
            + (done.Length > 0 ? $" Turned in today: supply {supplyDone.Length}, provisioning {provisioningDone.Length}." : "")
            + (read.Popup && read.Supply.Concat(read.Provisioning).Count(slot => slot.Bonus == true) is var starred and > 2
                ? $" Star bonus on {starred} rows (usually 2); sent as read." : "");
        RecordDiagnostic(line);
#if GILLIONS_TEST_BUILD
        log.Information("{Line}", line);
#else
        // Stable 1.0.31.22 (R1): the read line is a diagnostic; Information only while recording is on. The journal entry and upload stay.
        if (IsDiagnosticRecording) log.Information("{Line}", line); else log.Debug("{Line}", line);
#endif
        var slots = read.Supply.Concat(read.Provisioning).ToArray();
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcMissions) {
            GcMissions = new(GcMissionsPolicy.WindowText(window), GcMissionsPolicy.MomentText(moment), read.Agent, read.Block, kept,
                [.. slots.Select(slot => slot.ItemId)], [.. slots.Select(slot => slot.Quantity)], read.Error, read.Active,
                read.Popup, read.Popup ? [.. slots.Select(slot => slot.ClassJobId ?? 0)] : null,
                read.Popup ? [.. slots.Select(slot => slot.Bonus switch { true => 1, false => 0, null => -1 })] : null, done),
        });
        if (kept) QueueGcMissionsUpload();
    }

    // 0.0.128.1 (PP 12-10): local diagnostics only. A GrandCompany* window set up or closing, by addon name.
    private void ReportGcAddon(string addon, string when) {
#if !GILLIONS_TEST_BUILD
        // Stable 1.0.31.22 (R1): a diagnostic, so Stable logs and journals it only while recording is on (Support).
        if (!IsDiagnosticRecording) return;
#endif
        var line = $"Gillions GC missions: window {addon} {when}.";
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcAddon) { Route = new JournalGcAddon(addon, when) });
    }

    // The Timers Supply & Provisioning popup's values as fixed tokens (numbers, item ids, text lengths, types).
    private void ReportGcValues(int count, string[] tokens) {
#if !GILLIONS_TEST_BUILD
        // Stable 1.0.31.22 (R1): a diagnostic, so Stable logs and journals it only while recording is on (Support).
        if (!IsDiagnosticRecording) return;
#endif
        var line = $"Gillions GC missions: Timers popup values ({count}): {string.Join(" ", tokens)}";
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.GcValues) { Route = new JournalGcValues("ContentsInfoDetail", count, tokens) });
    }
}
#endif
