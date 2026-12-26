#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

public sealed partial class Plugin {
    private readonly HuntSplitUpload huntSplitUpload = new();
    private readonly ResourceRetry huntSplitRetry = new();
    private readonly HuntClockNotice huntClock = new();
    private bool huntSplitInFlight;
    private long huntPermissionEpoch;

    private HuntUploadRevision HuntRevision => new(huntLocal.SemanticRevision, huntLocal.CoverageRevision,
        huntLocal.CoverageEpoch, huntPermissionEpoch);
    private ulong huntKeyContentId;
    private string huntKey = "";

    private string ActiveHuntKey() {
        if (huntKeyContentId != activeRetainerCharacterContentId) {
            huntKeyContentId = activeRetainerCharacterContentId;
            huntKey = HuntBillRetentionPolicy.CharacterKey(huntKeyContentId);
        }
        return huntKey;
    }

    private bool HuntSplitEnabled => huntCoverageAccepted && PersonalEnabled("hunt_bills") && !inDuty;

    private void ResetHuntSplit() {
        huntPermissionEpoch++;
        huntSplitUpload.Clear();
        huntSplitRetry.Clear();
        huntClock.Clear();
    }

    // 0.0.129.6 (owner 12-16): the Hunt clock notice for the Hunts page, Status and the health dot, or null.
    private (string Short, string Full)? HuntClockText() => huntClock.Showing && siteClock.AheadSeconds is { } ahead
        ? HuntClockNotice.Text(ahead, huntClock.Stalled(Environment.TickCount64), huntClock.LastSentUtc?.ToLocalTime(), HuntClockRefused) : null;
    // R1 F1(a): past the 5 s clamp Site refuses every Hunt upload until the clock is corrected.
    private bool HuntClockRefused => siteClock.TooFarAheadSeconds is not null;

    // Once a second, from TickReliability: journal the notice starting, uploads held 15 s, and the notice ending.
    private void TickHuntClock(DateTime now, long clock) {
        var shown = huntClock.ShownMilliseconds(clock);
        var ahead = siteClock.AheadSeconds;
        switch (huntClock.Update(ahead, HuntSplitEnabled, clock, HuntClockRefused)) {
            case HuntClockChange.Started:
                JournalAdd(new JournalEntry(now, SyncCategory.Hunt, JournalEvent.ClockWait) { Wait = ahead });
                break;
            case HuntClockChange.Stalled:
                JournalAdd(new JournalEntry(now, SyncCategory.Hunt, JournalEvent.ClockHeld) { Wait = ahead });
                break;
            case HuntClockChange.Ended:
                JournalAdd(new JournalEntry(now, SyncCategory.Hunt, JournalEvent.ClockOk) { Milliseconds = (int)Math.Min(shown, int.MaxValue) });
                break;
        }
    }

    // R1 F1(b): only a clock hold keeps the notice's 15 s count going; every other return releases it.
    private void TickHuntSplit(DateTime now) {
        if (!TickHuntSplitHeld(now)) huntClock.Released();
    }

    // True only when the prepared sample waits for the clock.
    private bool TickHuntSplitHeld(DateTime now) {
        // Release B: a Hunt lane paused by repeated "this build can't" refusals sends nothing more this session.
        if (!HuntSplitEnabled || huntSplitInFlight || !ContactReady(SyncCategory.Hunt) || PrivateLanePaused("hunt_bills")) return false;
        var revision = HuntRevision;
        var clock = Environment.TickCount64;
        if (!huntSplitUpload.Due(revision, clock) || !huntSplitRetry.Ready(clock, revision)) return false;
        var key = ActiveHuntKey();
        var floor = HuntFloor();
        var sample = huntLocal.CurrentCoverage(key, now);
        if (sample is null || sample.ObservedAtUtc < floor) return false;
        // P6 clock skew: dispatch waits until Site's clock has passed the PREPARED sample (HuntSplitUpload.PrepareHeld).
        var preparation = huntSplitUpload.PrepareHeld(revision, sample, now, clock, () => huntLocal.PrivateBills(key, floor),
            observed => siteClock.Hold(observed, now), out var held);
        if (held) { huntClock.Held(clock); return true; }
        if (preparation is null) return false;
        if (!personalPacer.CanSend(clock, hunt: true)) return false;
        NoteSkippedHuntBills(key, floor);
        personalPacer.Record(clock);
        var permit = CapturePermit(SyncRequestMode.Personal);
        if (!personalCancellation.TryGetValue("hunt_bills", out var feature)) {
            feature = new CancellationTokenSource();
            personalCancellation.Add("hunt_bills", feature);
        }
        var token = feature.Token;
        var durable = preparation.IncludesBills ? FlushConfigurationSave(force: true) : Task.CompletedTask;
        huntSplitInFlight = true;
        _ = Task.Run(() => SendHuntSplitAsync(permit, preparation, key, token, durable));
        return false;
    }

    private bool HuntSplitCurrent(HuntSplitPreparation preparation, string key, DateTime now) =>
        HuntSplitEnabled && huntSplitUpload.IsCurrent(preparation, HuntRevision, huntLocal.CurrentCoverage(key, now), now);

    private async Task SendHuntSplitAsync(SyncRequestPermit permit, HuntSplitPreparation preparation, string key, CancellationToken feature,
        Task durable) {
        try {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation, feature);
            linked.CancelAfter(TimeSpan.FromSeconds(12)); // Site refuses a sample older than ~13 s anyway.
            var uploadId = "u" + preparation.Nonce[..6];
            await durable.ConfigureAwait(false);
            using var request = SnapshotRequest("/api/game-sync/sync", permit, "hunt_bills", preparation.Nonce,
                Encoding.UTF8.GetBytes(preparation.Body));
            request.Headers.Add("X-Gillions-Personal-Contract", PersonalSyncPolicy.Contract);
            request.Headers.Add("X-Gillions-Personal-Resource", "hunt_bills");
            request.Headers.Add("X-Gillions-Personal-Capability", PersonalSyncPolicy.HuntCoverageCapability);
            request.Options.Set(GillionsHttp.Resendable, true); // Same nonce: Site replays the original receipt.
            Task<HttpResponseMessage>? pending = null;
            long dispatched = 0;
            await framework.RunOnFrameworkThread(() => {
                RequireDispatch(request, permit);
                linked.Token.ThrowIfCancellationRequested();
                if (!HuntSplitCurrent(preparation, key, DateTime.UtcNow)) throw new SyncNotStartedException("Hunt data changed.");
                if (!HuntBillItemCoverage.UploadFresh(preparation.Key.ObservedAtUtc, DateTime.UtcNow))
                    throw new SyncNotStartedException("Hunt observation is too close to expiry.");
                dispatched = Environment.TickCount64;
                huntClock.Sent(DateTime.UtcNow);
                HuntSent(uploadId, preparation.Body);
                pending = personalHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            });
            using var response = await pending!;
            if (await ReadPersonalUploadFailureAsync(response, linked.Token) is { } refusal) throw refusal;
            var receiptJson = (int)response.StatusCode is 200 or 201 ? await SyncResponsePolicy.ReadAsync(response.Content, linked.Token) : null;
            if (receiptJson is null || !PersonalSyncPolicy.Receipt(receiptJson))
                throw new InvalidOperationException("Invalid Hunt receipt.");
            await framework.RunOnFrameworkThread(() => {
                if (!PermitIsCurrent(permit) || feature.IsCancellationRequested || !HuntSplitCurrent(preparation, key, DateTime.UtcNow)) return;
                huntSplitUpload.Acknowledge(preparation, dispatched);
                huntSplitRetry.Clear(); huntNotCurrentTries = 0;
                HuntAcknowledged(uploadId, preparation.Body, receiptJson, (int)response.StatusCode, dispatched);
                personalStatus = "Hunt update received by Gillions.";
            });
        } catch (Exception error) when (error is not SyncNotStartedException) {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (!PermitIsCurrent(permit) || feature.IsCancellationRequested || !HuntSplitEnabled) return;
                if (error is NullReferenceException) backgroundObservation.Report("Hunt bills", error);
                if (error is GillionsHttpException { HuntCoverageNotCurrent: true }) huntSplitUpload.DiscardStale(preparation);
                var clock = Environment.TickCount64;
                // P6: "not current" re-samples after 1 s, up to 3 times, then the short steps capped at 60 s.
                if (error is GillionsHttpException { HuntCoverageNotCurrent: true }) { huntNotCurrentTries++; huntSplitRetry.NotCurrent(clock); }
                else huntSplitRetry.Failed(clock, preparation.Key.Revision, error);
                var wait = huntSplitRetry.Remaining(clock, preparation.Key.Revision);
                SyncFailed(SyncCategory.Hunt, error, wait);
                if (error is not GillionsHttpException { HuntCoverageNotCurrent: true } || huntNotCurrentTries > 3) LogHuntRetry(error, wait);
                personalStatus = error is GillionsHttpException refused
                    ? $"Gillions paused Hunt uploads. HTTP {refused.Status} ({refused.Code})."
                    : "Hunt upload will retry.";
            });
        } catch (SyncNotStartedException) {
            // The next framework tick prepares the changed observation.
        } finally {
            if (!disposed) await framework.RunOnFrameworkThread(() => huntSplitInFlight = false);
        }
    }
}
#endif
