#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

public sealed partial class Plugin {
    private readonly DesynthesisQueue desynthesisQueue = new();
    private readonly DesynthesisResultSource desynthesisSource;
    private readonly ResourceRetry desynthesisRetry = new();
    private CancellationTokenSource? desynthesisLifetime;
    private CancellationToken? desynthesisFlight;
    private bool desynthesisSupported;
    private long nextDesynthesisSend;

    // The Site decision the waiting results were read under; null when none are kept.
    private string? desynthesisDecision;

    private bool DesynthesisOwner => !disposed && clientState.IsLoggedIn && activeOwnedState is not null
        && playerState.IsLoaded && playerState.ContentId != 0 && playerState.ContentId == activeRetainerCharacterContentId
        && SitePermissionOrigin && HasPairedSession;
    private bool DesynthesisAllowed => DesynthesisOwner
        && permissionAuthority.Allows(DesynthesisResults.Permission, false, Environment.TickCount64);
    // Forgejo #1615: while Gillions can't be reached, or answers with an error of its own, results are still read and wait in
    // memory under the last decision, On. Nothing is sent until Gillions confirms that same decision. Any other answer, another
    // decision (Off, or Off and On again), a new pairing, another character and a logout drop them.
    private bool DesynthesisKept => desynthesisDecision is { } decision && DesynthesisOwner
        && permissionAuthority.KeptIdentity(DesynthesisResults.Permission) == decision;

    private void DesynthesisPermissionChanged() {
        if (DesynthesisKept) StopDesynthesisSend();
        else ResetDesynthesis();
    }

    private void ResetDesynthesis() {
        desynthesisDecision = null;
        desynthesisQueue.SetEnabled(false);
        StopDesynthesisSend();
        desynthesisRetry.Clear();
    }

    // A send that was under way keeps its batch: Gillions knows a repeated result by its event ID. A wait that Gillions asked
    // for, or that follows its refusal, stays with the batch; only a wait after a lost connection ends here.
    private void StopDesynthesisSend() {
        var lifetime = desynthesisLifetime;
        desynthesisLifetime = null;
        try { lifetime?.Cancel(); } finally { lifetime?.Dispose(); }
        desynthesisRetry.ClearTransportWait();
    }

    private bool AuthorizeDesynthesisCapture() {
        if (!DesynthesisAllowed) {
            if (DesynthesisKept) return true;
            ResetDesynthesis();
            return false;
        }
        if (!DesynthesisKept) {
            ResetDesynthesis();
            desynthesisDecision = permissionAuthority.KeptIdentity(DesynthesisResults.Permission);
        }
        desynthesisQueue.SetEnabled(true);
        return true;
    }

    private void TickDesynthesis() {
        if (!AuthorizeDesynthesisCapture() || !SiteClock.Shared.Settled || !DesynthesisAllowed || !desynthesisSupported || desynthesisFlight is { IsCancellationRequested: false }) return;
        var clock = Environment.TickCount64;
        desynthesisQueue.Offer(clock);
        if (clock < nextDesynthesisSend || desynthesisQueue.Prepare() is not { } batch || !desynthesisRetry.Ready(clock, batch.Nonce)) return;
        var permit = CapturePermit(SyncRequestMode.Personal);
        if (!DesynthesisAllowed || !desynthesisSupported || !ReferenceEquals(batch, desynthesisQueue.Prepare())) return;
        desynthesisLifetime ??= new();
        var feature = desynthesisLifetime.Token;
        desynthesisFlight = feature;
        nextDesynthesisSend = clock + 5000;
        _ = Task.Run(() => SendDesynthesisAsync(permit, batch, feature));
    }

    private async Task SendDesynthesisAsync(SyncRequestPermit permit, DesynthesisBatch batch, CancellationToken feature) {
        try {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation, feature);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            var token = deadline.Token;
            using var request = SnapshotRequest("/api/game-sync/sync", permit, DesynthesisResults.Resource, batch.Nonce, batch.Payload);
            request.Headers.Add("X-Gillions-Personal-Contract", PersonalSyncPolicy.Contract);
            request.Headers.Add("X-Gillions-Personal-Resource", DesynthesisResults.Resource);
            request.Headers.Add("X-Gillions-Personal-Capability", DesynthesisResults.Capability);
            Task<HttpResponseMessage>? pending = null;
            await framework.RunOnFrameworkThread(() => {
                RequireDispatch(request, permit);
                token.ThrowIfCancellationRequested();
                if (!DesynthesisAllowed || !desynthesisSupported || !ReferenceEquals(batch, desynthesisQueue.Prepare()))
                    throw new OperationCanceledException();
                pending = personalHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            });
            using var response = await pending!;
            if (await ReadPersonalUploadFailureAsync(response, token) is { } refusal) throw refusal;
            var receipt = "";
            if (!await PersonalSyncPolicy.ReadReceiptAsync((int)response.StatusCode, async () => receipt = await SyncResponsePolicy.ReadAsync(response.Content, token)))
                throw new InvalidOperationException("Invalid desynthesis receipt.");
            var leftOut = DesynthesisResults.LeftOut(receipt);
            await framework.RunOnFrameworkThread(() => {
                if (feature.IsCancellationRequested || !PermitIsCurrent(permit) || !DesynthesisAllowed) return;
                desynthesisQueue.KeepLeftOut(batch, leftOut, Environment.TickCount64);
                desynthesisQueue.Acknowledge(batch);
                desynthesisRetry.Clear();
            });
        } catch (Exception error) {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (feature.IsCancellationRequested || !PermitIsCurrent(permit) || !DesynthesisAllowed) return;
                if (error is GillionsHttpException { Status: 400, SiteAnswer: true, ServerCode: DesynthesisResults.Unusable }) {
                    desynthesisQueue.Refused(batch, Environment.TickCount64);
                    desynthesisRetry.Clear();
                } else desynthesisRetry.Failed(Environment.TickCount64, batch.Nonce, error);
            });
        } finally {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (desynthesisFlight == feature) desynthesisFlight = null;
            });
        }
    }
}
#endif
