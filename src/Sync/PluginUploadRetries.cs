using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace GillionsGameSync;

public sealed partial class Plugin {
    private readonly Dictionary<string, ResourceRetry> ordinaryRetries = new(StringComparer.Ordinal);

    // parks, when given, records a section that waits out an earlier refusal or that Gillions refuses now.
    private Task<bool> OrdinaryReadyAsync(SyncRequestPermit permit, string resource, string revision, Dictionary<string, SyncSectionPark>? parks = null) =>
        framework.RunOnFrameworkThread(() => {
            RequirePermit(permit);
            if (!ordinaryRetries.TryGetValue(resource, out var retry)) return true;
            var wait = retry.Remaining(Environment.TickCount64, revision);
            if (wait == TimeSpan.Zero) return true;
            ScheduleOrdinaryRetry(resource, wait);
            if (parks is not null) parks[resource] = new(null, "", Waiting: true);
            return false;
        });

    private async Task<bool> OrdinaryResponseAcceptedAsync(HttpResponseMessage response, SyncRequestPermit permit, string resource, string revision,
        Dictionary<string, SyncSectionPark>? parks = null) {
        if (response.IsSuccessStatusCode) {
            await framework.RunOnFrameworkThread(() => {
                RequirePermit(permit);
                ordinaryRetries.Remove(resource);
            });
            return true;
        }
        var error = await SyncResponsePolicy.ReadFailureAsync(response, permit.Cancellation);
        // 0.0.121 item 2: the same one line as the personal uploads.
        if (refusalLines.Allow(error, Environment.TickCount64) is { } line) log.Information("{Line}", line);
        if (IsAccountAccessBlocked(error.Code) || CharacterRefusalBackoff.Counts(error.Code)) throw error;
        await framework.RunOnFrameworkThread(() => {
            RequirePermit(permit);
            if (!ordinaryRetries.TryGetValue(resource, out var retry)) ordinaryRetries.Add(resource, retry = new());
            var clock = Environment.TickCount64;
            retry.Failed(clock, revision, error);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            // 0.0.129.0: a GC missions shape refusal holds this payload for the session and schedules no retry.
            if (resource == GcMissionsPolicy.Resource && GcMissionsPolicy.ShapeRefused(error.Status, error.Code)) gcMissionsUploads.Refuse(revision);
            else
#endif
            ScheduleOrdinaryRetry(resource, retry.Remaining(clock, revision));
            RecordDiagnostic($"Gillions paused {resource}. HTTP {error.Status} ({error.Code}).");
            if (parks is not null) parks[resource] = new(error.Status, error.Code, Waiting: false);
        });
        return false;
    }

    // Contact back or Sync now: transport waits end; refusals and Retry-After stay.
    private bool ClearOrdinaryTransportWaits() {
        var cleared = false;
        foreach (var (resource, retry) in ordinaryRetries)
            if (retry.ClearTransportWait()) { ScheduleOrdinaryRetry(resource, TimeSpan.Zero); cleared = true; }
        return cleared;
    }

    private void ScheduleOrdinaryRetry(string resource, TimeSpan wait) {
        var now = SiteClock.UtcNow;
        if (resource == "inventory") inventoryUploads.Requeue(now, wait);
        // A Collections send after an unlock retries on the same schedule, not on the rotation's next turn.
        // So does any other section an event queued (a level, a quest, a currency).
        else if (resource == CollectibleSnapshotPolicy.Resource || eventSends.Waiting(resource)) eventSends.Requeue(resource, now, wait);
        else if (resource == RetainerClientPolicy.ResourceType) nextRetainerUploadUtc = now.Add(wait);
        else if (resource == "gil_ledger") nextGilLedgerUploadUtc = now.Add(wait);
        else if (resource == EarnedAchievementsPolicy.Resource) earnedAchievements.At(now.Add(wait));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        else if (resource == GcMissionsPolicy.Resource) nextGcMissionsUploadUtc = now.Add(wait);
#endif
    }
}
