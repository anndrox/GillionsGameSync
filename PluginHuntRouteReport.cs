#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GillionsGameSync;

// 0.0.123 (design v3; REQUEST-SHAPE-v2 section 2; Site agreement df90d714; conditions C1 and C2): the plan report and the
// hand-back. One latest-wins slot: a plan change replaces a report not yet sent. Framework thread, except the send itself.
internal sealed record HuntRouteReportReply(HuntRouteReportBody Body, int Status, long? Acked, Exception? Error);

public sealed partial class Plugin {
    private readonly HuntRouteHandBack huntRouteHandBack = new();
    private long huntRouteRevision;                    // the newest plan made, sent or not (named by presence)
    private HuntRouteReportBody? huntRouteReportSlot;  // waiting to be sent
    private string huntRouteReportSignature = "";
    private (SyncRequestPermit Permit, Task<HuntRouteReportReply> Task)? huntRouteReportRequest;
    private long huntRouteReportNotBefore;
    private int huntRouteReportFailures;
    private bool huntRoutePlanned;
    private bool huntRouteReportShapeLogged;
    private bool huntRouteReportWithheld;
    internal const int HuntRouteLocationSeconds = 60; // C1: the location cadence while reports flow (otherwise 15 s)

    // A report carries the bill targets, so it needs the same consent as the Hunt bill upload (personalHunts given
    // explicitly, hunt_bills on). null: the permission lease is not fresh (it lapses 30 s after contact is lost), so a
    // report waits for the presence that reads it again. false drops reports and ends a hand-back: the website's flow as today.
    private bool? HuntRouteSharing => !SitePermissionOrigin ? false : !permissionAuthority.Fresh(Environment.TickCount64) ? null
        : ExplicitPermission("personalHunts") && PersonalEnabled("hunt_bills");

    // REQUEST-SHAPE-v2 1.1: the plan the plugin holds now; left out when it holds none, is not routing or may not report.
    private long? HuntRoutePresenceRevision => HuntRouteReporting && HuntRouteSharing == true && huntRoutePlanned && huntRouteRevision > 0
        ? huntRouteRevision : null;

    // C1: reports are flowing when routing is on, contact holds, the hand-back is done, and the Site acknowledged the
    // newest plan (presence keeps it fresh every 15 s). Otherwise the website's own picker needs a recent location.
    private bool HuntRouteReportsFlowing => HuntRouteReporting && HuntRouteSharing != false && !contact.Lost && !huntRouteHandBack.AwaitingAck
        && huntRouteHandBack.Acked is { } acked && acked == huntRouteRevision;

    private string HuntRouteGameVersion() =>
        dataManager.GameData.Repositories.TryGetValue("ffxiv", out var game) ? game.Version : "";

    // Every frame (TickHuntRoute): follow contact into the hand-back.
    private void TickHuntRouteContact(bool active) {
        if (!active) {
            if (huntRouteHandBack.On) LeaveHuntRouteFlow();
            return;
        }
        if (!huntRouteHandBack.On) {
            huntRouteHandBack.Start();
            QueueHuntRouteReport(HuntRouteReason.Start, force: true); // back in the flow (a presence said "game" again): the Site gets the held plan
        }
        if (contact.Lost) huntRouteHandBack.Lost();
        else if (huntRouteHandBack.Back()) QueueHuntRouteReport(HuntRouteReason.Contact, force: true); // sent first (C2)
    }

    // Off: the Site's switch, 403 HUNT_ROUTE_DISABLED, a route error or isolation. The website's flow as today.
    private void LeaveHuntRouteFlow() {
        huntRouteHandBack.Leave();
        ForgetSyncCategory(SyncCategory.HuntRoute); // nothing more is sent, so nothing may stay "behind" or red (Reviewer D1)
        huntRouteReportSlot = null;
        huntRouteReportSignature = "";
        huntRouteReportFailures = 0;
        huntRouteReportNotBefore = 0;
    }

    private void QueueHuntRouteReport(HuntRouteReason reason, bool force = false) {
        if (!HuntRouteReporting || !huntRoutePlanned) {
            if (reason == HuntRouteReason.Contact) huntRouteHandBack.NoPlan();
            return;
        }
        if (huntRouteHandBack.AwaitingAck) reason = HuntRouteReason.Contact; // every report of the hand-back is "contact"
        var plan = huntRoutePlan;
        var first = plan.Legs.FirstOrDefault();
        long revision = HuntRouteReport.NextRevision(huntRouteRevision, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var body = HuntRouteReport.Build(revision, reason, HuntRouteGameVersion(), plan,
            first is not null && huntRouteFollower.Pinned == first.Stop.Key, huntRouteFollower.Skipped, first is null ? null : HuntRouteLegPoint(first));
        if (body is null) {
            if (reason == HuntRouteReason.Contact) huntRouteHandBack.NoPlan();
            if (!huntRouteReportShapeLogged) {
                huntRouteReportShapeLogged = true;
                RecordDiagnostic("Hunt route: this plan is outside the report limits (110 targets, 8 KB) or the game build is unknown; not sent. The website uses its own picker until the next plan fits.");
            }
            return;
        }
        if (!force && body.Signature == huntRouteReportSignature) return;
        huntRouteRevision = revision;
        huntRouteReportSignature = body.Signature;
        huntRouteReportSlot = body;
    }

    // Every frame (TickHuntRoute): apply a finished send, then send the slot when contact allows.
    private void TickHuntRouteReport() {
        if (huntRouteReportRequest is { } request) {
            if (!request.Task.IsCompleted) return;
            huntRouteReportRequest = null;
            var reply = request.Task.IsCompletedSuccessfully ? request.Task.Result : null;
            if (reply is not null && PermitIsCurrent(request.Permit)) ApplyHuntRouteReportReply(reply);
            else if (reply is not null && huntRouteReportSlot is null && HuntRouteReporting) huntRouteReportSlot = reply.Body; // session changed mid-send: resend
        }
        if (!HuntRouteReporting) { huntRouteReportSlot = null; return; }
        var sharing = HuntRouteSharing;
        if (sharing == false) {
            // Not shared: nothing is sent, and a hand-back waiting on "contact" ends so the website's flags are not held.
            if (huntRouteReportSlot is { Reason: HuntRouteReason.Contact }) huntRouteHandBack.NoPlan();
            huntRouteReportSlot = null;
            if (!huntRouteReportWithheld) ForgetSyncCategory(SyncCategory.HuntRoute); // switched off: not behind, not red (D1)
            huntRouteReportWithheld = true;
            return;
        }
        if (sharing == true && huntRouteReportWithheld) {
            huntRouteReportWithheld = false;
            QueueHuntRouteReport(HuntRouteReason.Start, force: true); // shared again: the Site gets the plan held now
        }
        if (huntRouteReportSlot is not { } body) return;
        // While contact is lost the slot waits: only the newest plan goes out once contact returns (latest wins).
        if (sharing is null || contact.Lost || Environment.TickCount64 < huntRouteReportNotBefore || !clientState.IsLoggedIn
            || !HasPairedSession || activeOwnedState is null || !NativeProduct.TransportOrigin(configuration.ActiveSession?.Origin)) return;
        SyncRequestPermit permit;
        try { permit = CapturePermit(SyncRequestMode.Personal); }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) { return; }
        huntRouteReportSlot = null;
        huntRouteHandBack.Sent(body.PlanRevision, body.Reason == HuntRouteReason.Contact);
        JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.HuntRoute, JournalEvent.Sent) {
            Route = new JournalRouteReport(body.PlanRevision, RouteWord(body.Reason)),
        });
        huntRouteReportRequest = (permit, SendHuntRouteReportAsync(body, permit));
    }

    private static RouteChangeWord RouteWord(HuntRouteReason reason) => reason switch {
        HuntRouteReason.Finished => RouteChangeWord.Finished, HuntRouteReason.Zone => RouteChangeWord.Zone,
        HuntRouteReason.Bill => RouteChangeWord.Bill, HuntRouteReason.Pin => RouteChangeWord.Pin,
        HuntRouteReason.Skip => RouteChangeWord.Skip, HuntRouteReason.Defer => RouteChangeWord.Defer,
        HuntRouteReason.Quote => RouteChangeWord.Quote, HuntRouteReason.Cleared => RouteChangeWord.Cleared,
        HuntRouteReason.Contact => RouteChangeWord.Contact, _ => RouteChangeWord.Start,
    };

    // Starts on the framework thread right after capturing the permit; the framework applies the reply.
    private async Task<HuntRouteReportReply> SendHuntRouteReportAsync(HuntRouteReportBody body, SyncRequestPermit permit) {
        try {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Post, permit.Origin + HuntRouteReport.Path) {
                Content = new ByteArrayContent(body.Json),
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", permit.Token);
            request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
            Task<HttpResponseMessage>? pending = null;
            await framework.RunOnFrameworkThread(() => {
                RequireDispatch(request, permit);
                pending = personalHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            });
            using var response = await pending!;
            if (response.RequestMessage?.RequestUri != request.RequestUri) throw new HttpRequestException("Unexpected redirect.");
            if (await ReadPersonalUploadFailureAsync(response, deadline.Token) is { } failure)
                return new(body, (int)response.StatusCode, null, failure);
            var json = await SyncResponsePolicy.ReadBoundedAsync(response.Content, 4096, deadline.Token);
            using var document = JsonDocument.Parse(json);
            return HuntRouteReport.Acknowledged(document.RootElement) is { } acked
                ? new(body, (int)response.StatusCode, acked, null)
                : new(body, (int)response.StatusCode, null, new InvalidDataException("Not a hunt route acknowledgement."));
        } catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException
            or InvalidOperationException or JsonException or InvalidDataException) {
            return new(body, 0, null, error);
        }
    }

    // A known Site answer that is not a failure: it proves contact and is journalled, but is never a refusal in sync health.
    // With a wait it is a server wait (as a 503 is): the category is "behind" until the resend is acked.
    private void HuntRouteReportOutcome(HuntRouteReportReply reply, JournalEvent journalEvent, TimeSpan? wait = null) {
        var now = Environment.TickCount64;
        ContactProven(now);
        if (wait is not null) behind.Pending(SyncCategory.HuntRoute, now, TransportRetryPolicy.Reason(reply.Error));
        var http = reply.Error as GillionsHttpException;
        JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.HuntRoute, journalEvent) {
            Reason = TransportRetryPolicy.Reason(reply.Error), Code = http?.ServerCode, Status = reply.Status > 0 ? reply.Status : null,
            Wait = wait?.TotalSeconds, Next = wait is { } after ? DateTime.UtcNow + after : null,
        });
    }

    private void ApplyHuntRouteReportReply(HuntRouteReportReply reply) {
        var body = reply.Body;
        if (reply.Acked is { } acked) {
            huntRouteReportFailures = 0;
            SyncSucceeded(SyncCategory.HuntRoute);
            huntRouteHandBack.Acknowledged(acked);
            JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.HuntRoute, JournalEvent.Acked) {
                Route = new JournalRouteReport(acked, RouteWord(body.Reason)), Status = reply.Status,
            });
            return;
        }
        var http = reply.Error as GillionsHttpException;
        var code = http?.ServerCode;
        if (http?.Status == 403 && code == "HUNT_ROUTE_DISABLED") {
            // The Site's switch (or this build is not admitted): leave the flow until a presence says "game" again. A switch,
            // not a failure: journalled, never a refusal in sync health (Reviewer D1).
            HuntRouteReportOutcome(reply, JournalEvent.Dropped);
            huntRouteSiteWebsite = true; // 0.0.127.1: the report stops; the game's following carries on as it is
            LeaveHuntRouteFlow();
            return;
        }
        if (http?.Status == 409 && code == "HUNT_ROUTE_STALE") {
            // The Site holds a fresher revision: resend this plan with a higher one (latest wins over it if newer). An
            // expected outcome, not a failure: health stays as it is until the resend's ack (Reviewer D1).
            HuntRouteReportOutcome(reply, JournalEvent.Retry);
            if (huntRouteReportSlot is null) QueueHuntRouteReport(body.Reason, force: true);
            return;
        }
        if (http is { Status: 400 }) {
            // A shape the Site refuses is not resent; the next plan change is sent as usual. A refused "contact" ends the
            // hand-back, so the website's flags are not held back by a Site that cannot read it.
            SyncFailed(SyncCategory.HuntRoute, reply.Error, TimeSpan.Zero);
            if (body.Reason == HuntRouteReason.Contact) huntRouteHandBack.NoPlan();
            return;
        }
        // 429, 5xx, a timeout or a transport failure: keep flagging locally if contact is lost, and resend the newest plan.
        var wait = http?.RetryAfter is { } after && after > TimeSpan.Zero ? after
            : TimeSpan.FromSeconds(TransportRetryPolicy.ShortSeconds[Math.Min(huntRouteReportFailures, TransportRetryPolicy.ShortSeconds.Length - 1)]);
        huntRouteReportFailures++;
        // Any other 403 (the Site's owner-unavailable answer: no ack, its old plan put back) is a wait, not a refusal (D1).
        if (http?.Status == 403) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);
        else SyncFailed(SyncCategory.HuntRoute, reply.Error, wait);
        huntRouteReportNotBefore = Environment.TickCount64 + (long)wait.TotalMilliseconds;
        huntRouteReportSlot ??= body;
    }
}
#endif
