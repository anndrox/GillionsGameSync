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
internal sealed record HuntRouteReportReply(HuntRouteReportBody Body, int Status, long? Acked, Exception? Error, HuntRoutePointReplaced[]? Replaced = null);

public sealed partial class Plugin {
    private readonly HuntRouteHandBack huntRouteHandBack = new();
    private long huntRouteRevision;                    // the newest plan made, sent or not (named by presence)
    private HuntRouteReportBody? huntRouteReportSlot;  // waiting to be sent
    private string huntRouteReportSignature = "";
    private (SyncRequestPermit Permit, Task<HuntRouteReportReply> Task)? huntRouteReportRequest;
    private long huntRouteReportNotBefore;
    private int huntRouteReportFailures;
    private bool huntRouteReportRenumber;              // the Site holds a higher number: the next report gets a new one when it goes
    private bool huntRoutePlanned;
    private bool huntRouteReportShapeLogged;
    private bool huntRouteReportWithheld;
    private bool huntRouteLocatedSent;                 // the last report sent was made with location sharing on
    private bool huntRoutePointsRefused;               // #1382: the Site refused a report with points; without them until contact returns
    private bool huntRoutePlanSkipFate;                // #1479: the "Skip FATE targets" setting the plan held was made with
    private bool huntRouteSkipFateNamed;               // the last presence named the field, so this Site takes it
    private bool huntRouteSkipFateRefused;             // refused all the same: without it until presence stops naming it or contact returns
    private string huntRoutePointsReplaced = "";       // the replaced points last logged, so the same ones are not logged again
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

    // #1479: the setting as the website may have it, null for one that does not take the field: it would refuse the whole report.
    private bool? HuntRouteSentSkipFate => huntRouteSkipFateNamed && !huntRouteSkipFateRefused ? huntRoutePlanSkipFate : null;

    // From a successful presence. The first one that names the field gets the setting at once, with the plan held now.
    private void NoteHuntRouteFields(bool skipFate) {
        bool first = skipFate && !huntRouteSkipFateNamed;
        huntRouteSkipFateNamed = skipFate;
        if (!skipFate) huntRouteSkipFateRefused = false;
        if (first) QueueHuntRouteReport(HuntRouteReason.Start);
    }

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
        else if (huntRouteHandBack.Back()) {
            huntRoutePointsRefused = huntRouteSkipFateRefused = false; // the Site may be another version now
            QueueHuntRouteReport(HuntRouteReason.Contact, force: true); // sent first (C2)
        }
    }

    // Off: the Site's switch, 403 HUNT_ROUTE_DISABLED, a route error or isolation. The website's flow as today.
    private void LeaveHuntRouteFlow() {
        huntRouteHandBack.Leave();
        ForgetSyncCategory(SyncCategory.HuntRoute); // nothing more is sent, so nothing may stay "behind" or red
        huntRouteReportSlot = null;
        huntRouteReportSignature = "";
        huntRouteReportFailures = 0;
        huntRouteReportNotBefore = 0;
        huntRouteReportRenumber = false;
    }

    private void QueueHuntRouteReport(HuntRouteReason reason, bool force = false) {
        if (!HuntRouteReporting || !huntRoutePlanned) {
            if (reason == HuntRouteReason.Contact) huntRouteHandBack.NoPlan();
            return;
        }
        if (huntRouteHandBack.AwaitingAck) reason = HuntRouteReason.Contact; // every report of the hand-back is "contact"
        var plan = huntRoutePlan;
        var first = plan.Legs.FirstOrDefault();
        long revision = HuntRouteReport.NextRevision(huntRouteRevision, SiteClock.OffsetNow.ToUnixTimeMilliseconds());
        var body = HuntRouteReport.Build(revision, reason, HuntRouteGameVersion(), plan,
            first is not null && huntRouteFollower.ReportedPinned(first.Stop.Key, TravelEnabled), huntRouteFollower.Skipped,
            [.. plan.Legs.Select((leg, index) => HuntRouteSentPoint(leg, index == 0))], !huntRoutePointsRefused, TravelEnabled,
            HuntRouteSentSkipFate);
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

    // The point a report names. For the current target, with location sharing on, the one the game flags, which may be the area
    // nearest the player. For every other target, and for all of them with it off, the area the website itself would pick: that
    // one has nothing to do with where the player stands. A target without known points is flagged at an aetheryte, and which one
    // can follow from the fare where the player stands: with location sharing off it has no point.
    private RouteShownPoint? HuntRouteSentPoint(RouteLeg leg, bool current) => !TravelEnabled && leg.Stop.Points.Length == 0 ? null
        : !current || !TravelEnabled ? HuntRouteReportPoint(leg, located: false)
        : huntRouteShown.For(leg.Stop.Key) ?? HuntRouteReportPoint(leg);

    // A logout or another character: neither the plan nor a report of it, waiting or under way, belongs to the next one.
    private void ForgetHuntRouteReport() {
        huntRoutePlanned = false;
        huntRouteReportSlot = null;
        huntRouteReportSignature = "";
        huntRouteLocatedSent = false; // the next character's first plan goes out in any case
        huntRouteHandBack.NoPlan(); // a hand-back has no plan to wait for until the next one is made
    }

    // Every frame (TickHuntRoute): apply a finished send, then send the slot when contact allows.
    private void TickHuntRouteReport() {
        if (huntRouteReportRequest is { } request) {
            if (!request.Task.IsCompleted) return;
            huntRouteReportRequest = null;
            var reply = request.Task.IsCompletedSuccessfully ? request.Task.Result : null;
            if (reply is not null && PermitIsCurrent(request.Permit)) ApplyHuntRouteReportReply(reply);
            else if (reply is not null && huntRouteReportSlot is null && HuntRouteReporting && huntRoutePlanned
                && request.Permit.ContentId == activeRetainerCharacterContentId) huntRouteReportSlot = reply.Body; // session changed mid-send, same character: resend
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
        if (sharing == true && !TravelEnabled && huntRouteLocatedSent) {
            // Location sharing went off: the website still holds an area or an estimate that follows from where the player stood. The
            // same plan goes out without them, as the next report; a waiting one is made again below. If this plan can't be sent,
            // the next one that can goes out even when it is the plan sent before.
            huntRouteLocatedSent = false;
            huntRouteReportSignature = "";
            if (huntRouteReportSlot is null) QueueHuntRouteReport(HuntRouteReason.Bill, force: true);
        }
        if (huntRouteReportSlot is not { } body) return;
        // While contact is lost the slot waits: only the newest plan goes out once contact returns (latest wins).
        if (sharing is null || contact.Lost || Environment.TickCount64 < huntRouteReportNotBefore || !clientState.IsLoggedIn
            || !HasPairedSession || activeOwnedState is null || !NativeProduct.TransportOrigin(configuration.ActiveSession?.Origin)) return;
        if (huntRouteReportRenumber || body.Located != TravelEnabled || body.SkipFate != HuntRouteSentSkipFate) {
            // Its number was refused as too low, location sharing was switched since it was made, its permission had run out while
            // contact was lost, or the website takes other fields now: the same plan again, by what holds now.
            huntRouteReportRenumber = false;
            huntRouteReportSlot = null;
            QueueHuntRouteReport(body.Reason, force: true);
            if (huntRouteReportSlot is not { } current) return;
            body = current;
        }
        SyncRequestPermit permit;
        try { permit = CapturePermit(SyncRequestMode.Personal); }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) { return; }
        huntRouteReportSlot = null;
        huntRouteLocatedSent = body.Located;
        huntRouteHandBack.Sent(body.PlanRevision, body.Reason == HuntRouteReason.Contact);
        JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.HuntRoute, JournalEvent.Sent) {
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
                ? new(body, (int)response.StatusCode, acked, null, body.Points ? HuntRouteReport.Replaced(document.RootElement, body.Order.Length) : null)
                : new(body, (int)response.StatusCode, null, new InvalidDataException("Not a hunt route acknowledgement."));
        } catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException
            or InvalidOperationException or JsonException or InvalidDataException) {
            return new(body, 0, null, error);
        }
    }

    // A known Site answer that is not a failure: it proves contact and is journalled, but is never a refusal in sync health.
    // With a wait it is a server wait (as a 503 is): the category is "behind" until the resend is acked, unless the wait is expected.
    private void HuntRouteReportOutcome(HuntRouteReportReply reply, JournalEvent journalEvent, TimeSpan? wait = null, bool expected = false) {
        var now = Environment.TickCount64;
        ContactProven(now);
        if (wait is not null && !expected) behind.Pending(SyncCategory.HuntRoute, now, TransportRetryPolicy.Reason(reply.Error));
        var http = reply.Error as GillionsHttpException;
        JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.HuntRoute, journalEvent) {
            Reason = TransportRetryPolicy.Reason(reply.Error), Code = http?.ServerCode, Status = reply.Status > 0 ? reply.Status : null,
            Wait = wait?.TotalSeconds, Next = wait is { } after ? SiteClock.UtcNow + after : null,
        });
    }

    private void ApplyHuntRouteReportReply(HuntRouteReportReply reply) {
        var body = reply.Body;
        if (reply.Acked is { } acked) {
            huntRouteReportFailures = 0;
            SyncSucceeded(SyncCategory.HuntRoute);
            huntRouteHandBack.Acknowledged(acked);
            if (body is { Located: true, Pinned: false }) huntRouteFollower.LeftPinReported();
            JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.HuntRoute, JournalEvent.Acked) {
                Route = new JournalRouteReport(acked, RouteWord(body.Reason)), Status = reply.Status,
            });
            if (reply.Replaced is { } replaced) LogReplacedPoints(body, replaced);
            return;
        }
        var http = reply.Error as GillionsHttpException;
        var code = http?.ServerCode;
        if (http?.Status == 403 && code == "HUNT_ROUTE_DISABLED") {
            // The Site's switch (or this build is not admitted): leave the flow until a presence says "game" again. A switch,
            // not a failure: journalled, never a refusal in sync health.
            HuntRouteReportOutcome(reply, JournalEvent.Dropped);
            huntRouteSiteWebsite = true; // 0.0.127.1: the report stops; the game's following carries on as it is
            LeaveHuntRouteFlow();
            return;
        }
        if (http?.Status == 409 && code == "HUNT_ROUTE_STALE") {
            // The Site holds a plan with a higher number, for instance one numbered before this PC's clock was corrected (#1967), and
            // keeps it until 2 minutes after it was last named. The newest plan waits like any other and gets its number when it goes.
            // An expected outcome, not a failure: health stays as it is, and nothing counts as behind.
            HuntRouteReportOutcome(reply, JournalEvent.Retry, WaitForHuntRouteReport(http), expected: true);
            huntRouteReportSlot ??= body;
            huntRouteReportRenumber = true;
            return;
        }
        if (http is { Status: 400, SiteAnswer: true } && body.SkipFate is not null && !huntRouteSkipFateRefused) {
            // A Site that names the field and refuses it, or was replaced since: the same plan again, once, without the setting.
            huntRouteSkipFateRefused = true;
            HuntRouteReportOutcome(reply, JournalEvent.Retry);
            QueueHuntRouteReport(body.Reason, force: true);
            return;
        }
        if (http is { Status: 400, SiteAnswer: true } && body.Points && !huntRoutePointsRefused) {
            // A Site that does not take points: the same plan again, once, without them.
            huntRoutePointsRefused = true;
            HuntRouteReportOutcome(reply, JournalEvent.Retry);
            QueueHuntRouteReport(body.Reason, force: true);
            return;
        }
        if (http is { Status: 400, SiteAnswer: true }) {
            // A shape the Site refuses is not resent; the next plan change is sent as usual. A refused "contact" ends the
            // hand-back, so the website's flags are not held back by a Site that cannot read it.
            SyncFailed(SyncCategory.HuntRoute, reply.Error, TimeSpan.Zero);
            if (body.Reason == HuntRouteReason.Contact) huntRouteHandBack.NoPlan();
            return;
        }
        // 429, 5xx, a timeout, a transport failure or a 400 that is not from Gillions: keep flagging locally if contact is lost, and resend the newest plan.
        var wait = WaitForHuntRouteReport(http);
        // Any other 403 (the Site's owner-unavailable answer: no ack, its old plan put back) is a wait, not a refusal (D1).
        if (http is { Status: 403, SiteAnswer: true }) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);
        else SyncFailed(SyncCategory.HuntRoute, reply.Error, wait);
        huntRouteReportSlot ??= body;
    }

    // Until the next report may go: what the Site asks for, or 5, 15, 30, then 60 s. Starts the wait.
    private TimeSpan WaitForHuntRouteReport(GillionsHttpException? http) {
        var wait = http is { SiteAnswer: true, RetryAfter: { } after } && after > TimeSpan.Zero ? after
            : TimeSpan.FromSeconds(TransportRetryPolicy.ShortSeconds[Math.Min(huntRouteReportFailures, TransportRetryPolicy.ShortSeconds.Length - 1)]);
        huntRouteReportFailures++;
        huntRouteReportNotBefore = Environment.TickCount64 + (long)wait.TotalMilliseconds;
        return wait;
    }

    // #1382: the points the website did not use, one line each in the log and the sync log: target key, place in the order and
    // why, never a position. The same ones as last time are not written again.
    private void LogReplacedPoints(HuntRouteReportBody body, HuntRoutePointReplaced[] replaced) {
        var now = string.Join(',', replaced.Select(point => $"{body.Order[point.Index]}={point.Why}"));
        if (now == huntRoutePointsReplaced) return;
        huntRoutePointsReplaced = now;
        foreach (var point in replaced) {
            log.Information("Hunt route: the website uses its own point for {Key} (place {Index}): {Why}.", body.Order[point.Index], point.Index, point.Why);
            JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.HuntRoute, JournalEvent.Acked) {
                Route = new JournalRoutePoint(body.PlanRevision, body.Order[point.Index], point.Index, point.Why == "map"),
            });
        }
    }
}
#endif
