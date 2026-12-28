#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Utility;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

// Hunt routing (Testing only). Phases 1 and 2 shipped in 0.0.122; 0.0.123 is design v3 (no "Route planner" setting).
// Phase 1: a suggested route in the Hunts tab, "Flag next", and Teleport-list prices against the formula in the sync journal.
// 0.0.123: the game always follows its route with hysteresis (HuntRouteFollower) and reports each plan change to Gillions
// (hunt_route_report_v1, PluginHuntRouteReport.cs). While Gillions is reachable the website flags the reported route through
// the Hunt map poll, and the game adds only the arrival flag at the spawn point nearest you. While contact is lost the game
// flags its route itself, and hands back after the "contact" report is acknowledged (HuntRouteHandBack, C2).
// Automatic flags need the existing automatic Hunt maps permission allowed (HuntRouteFlagsAllowed). 0.0.124: while contact
// is lost or the hand-back waits, the last decision received counts after its 30 s lease (0.0.123 step 10 found no flag
// for a kill 45 s into a drop), and an explicit OFF closes them (0.0.123 read HuntReceivingEnabled, which an OFF keeps open
// for explicit "Show in FFXIV" clicks).
// No teleport, movement or targeting: a flag is the existing OpenMapWithMapLink call.
// Threading: the framework thread copies plain values (bill rows, territory, map, position, the session's Teleport-list
// prices, the followed target) and starts a worker. Game sheets are read on the worker (Lumina reads are thread-safe;
// LUMINA-THREAD-SAFETY-0121). The result is applied on the framework thread, as TickWatchedFates does.
internal sealed record HuntRouteGeography(TeleportFares Fares, RouteAetheryte[] Aetherytes, HuntSpawnFile? Spawns);
internal sealed record HuntRouteCapture(HuntTabBillRow[] Rows, uint Territory, uint Map, Vector3? Position, uint FreeAetheryte,
    uint[] Favoured, Dictionary<(uint From, uint Aetheryte), uint> Quotes, bool Local, string? Follow, string[] Skipped,
    bool SkipFate = false);
internal sealed record HuntRouteResult(HuntRoutePlan Fresh, HuntRoutePlan? Kept, RouteStop[] Skipped, bool SkipFate = false);

public sealed partial class Plugin {
    internal const int HuntRouteQuoteLimit = 4096;
    private Task<HuntRouteGeography>? huntRouteGeography;
    private (string Signature, RouteChange Trigger, Task<HuntRouteResult> Task)? huntRouteRequest;
    private string huntRouteSignature = "";
    private volatile HuntRoutePlan huntRoutePlan = HuntRoutePlan.Empty;
    private volatile RouteStop[] huntRouteSkipped = [];
    // Teleport-list prices seen this session, per character: (from territory, aetheryte) -> gil. RAM only.
    private readonly Dictionary<(uint From, uint Aetheryte), uint> huntRouteQuotes = [];
    private readonly HashSet<(uint From, uint Aetheryte, uint Gil)> huntRouteLogged = [];
    private int huntRouteQuoteVersion;
    private ulong huntRouteCharacter;
    private DateTime huntRouteQuotesAt;
    private long huntRouteNextCheck;
    // Phase 2, framework thread only.
    private readonly HuntRouteFollower huntRouteFollower = new();
    private string? huntRouteFlaggedKey; // the target the last automatic or pinned flag was for
    private string? huntRouteArrivalKey; // the target whose arrival flag was placed
    private readonly HuntRouteShownFlag huntRouteShown = new(); // #1382: the current target's point, as the report names it
    // 0.0.129.6 (owner 12-16, PP ruling 12-19; replaces the 0.0.128.1 owner latch): automatic flags only in the target's
    // zone (after something happened since load or login) or with a hunts page open (HuntFlagGate).
    private readonly HuntFlagGate huntFlagGate = new();
    private bool huntRouteSiteChoice;     // a Site pin, skip or defer after the first presence, until the plan applies it
    private string? huntRouteSiteChosen;  // the target that Site choice made current: flagged as from the site's page
    private long huntOverlayDrawnUntil;   // the Hunt overlay drawn in the last second
    // Since load or login the player pressed Show overlay, opened the Hunts page or clicked a target on the overlay (#1668).
    private bool huntOverlayPlayerOpened;

    // A hunts page open: the Game Sync Hunts page or the player-opened Hunt overlay, drawn in the last second, or the site's
    // /hunts page visible (its active_hunt_focus_v1 lease: renewed every 12 s only while the page is visible, released when
    // hidden, 30 s at most; read from presence, so it can lag by one presence). Framework thread.
    private bool HuntsPageOpen {
        get {
            long tick = Environment.TickCount64;
            return tick < Volatile.Read(ref huntTabRequestedUntil) || (huntOverlayPlayerOpened && tick < huntOverlayDrawnUntil)
                || HuntFocusActive(DateTime.UtcNow);
        }
    }

    // The Hunts page's overlay buttons (#1668): Show overlay opens it, Hide overlay or Turn off turns it off. The page itself
    // and a click on the overlay count as opening it. Framework thread (QueueUiAction, TickHuntRoute).
    private void NoteHuntOverlayChoice(bool opened) => huntOverlayPlayerOpened = opened;

    // 0.0.129.6: a website hunt_map the member did not click is shown only where the follower's own flag would be.
    private bool HuntWebsiteFlagAllowed(uint mapId) => huntFlagGate.Allows(clientState.MapId == mapId, HuntsPageOpen);
    private sealed record HeldWebsiteFlag(HuntMapRequest Request, WebsiteResponseClock Clock);
    private readonly HuntHeldWebsiteFlag<HeldWebsiteFlag> huntHeldWebsiteFlag = new();

    // A Hunts click flags what the player chose: it clears a held website flag, and counts as acting (HuntFlagGate).
    private void NoteHuntClick() { huntFlagGate.Act(); huntHeldWebsiteFlag.Clear(); }

    private RouteChange huntRoutePendingTrigger;
    // 0.0.127 (design v9.1 sections 2 and 7): what a row click leaves for the follower (HuntRouteClick.cs).
    private readonly HuntRouteClickLatch huntRouteClick = new();
    private (uint Territory, uint Map, string Rows, int Quotes) huntRouteLast;
    // 0.0.127 (design v9.1 section 3.1): the bills/zone part of the signature (pins and skips are not in it) of the plan
    // shown and of the latest capture. A plan for an older bills/zone signature is never shown; the page shows bill order.
    private volatile string huntRoutePlanBills = "", huntRouteWantBills = "";
    private bool HuntRoutePlanCurrent => huntRoutePlanBills == huntRouteWantBills;
    private static string HuntRouteBillsPart(string signature) => signature[(signature.IndexOf('|') + 1)..];

    // The game routes, follows and flags its route from its own data (0.0.127.1, owner 12-08: "It is not supposed to depend
    // on the site"). Only a route error this session (huntRouteBroken) or an isolation pause of "Hunt route" stops it.
    private bool HuntRouteActive => !huntRouteBroken && !Isolation.IsPaused("Hunt route");
    // The route report to the Site (and its hand-back) also stops while the Site's last successful presence said planner
    // "website" (its off switch, A3) or it refused a report as HUNT_ROUTE_DISABLED. That switch stops the report only.
    private bool HuntRouteReporting => HuntRouteActive && !huntRouteSiteWebsite;
    private bool huntRouteBroken;
    private bool huntRouteSiteWebsite;
    private bool HuntRouteBetweenAreas => marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
        || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];
    // The same readiness as Hunt awareness (HuntAwarenessReady) plus the automatic Hunt maps permission allowed. The consent
    // is held through any lost contact (HeldConsent), not only while route reports hand back (0.0.127.1).
    private bool HuntRouteFlagsAllowed => !inDuty && SitePermissionOrigin && HasPairedSession && activeOwnedState is not null
        && permissionAuthority.AutomaticHuntRouteFlags(configuration.AutomaticallyShowHuntMap,
            HuntRouteOwnFlags.HeldConsent(contact.Lost, huntRouteHandBack.LocalFlags), Environment.TickCount64);
    private bool HuntRouteAutoFlags => HuntRouteActive && HuntRouteFlagsAllowed && clientState.IsLoggedIn
        && objects.LocalPlayer is not null && !HuntRouteBetweenAreas
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.LoggingOut]
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.ReadyingVisitOtherWorld]
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.WaitingToVisitOtherWorld];

    private void TickHuntRoute(DateTime now) {
        long tick = Environment.TickCount64;
        huntFlagGate.Map(HuntRouteBetweenAreas || !clientState.IsLoggedIn ? 0 : clientState.MapId); // a zone change
        bool tabOpen = tick < Volatile.Read(ref huntTabRequestedUntil);
        if (tabOpen) NoteHuntOverlayChoice(true); // the overlay that opened by itself is the player's from here on
        if (HuntsPageOpen) huntFlagGate.Act(); // a hunts page opened
        TickHuntHeldWebsiteFlag();
        bool local = HuntRouteActive;
        if (!local) huntRouteClick.Reset(); // leaving the routing flow
        TickHuntRouteContact(HuntRouteReporting); // the report's hand-back; the game's own following does not wait on it
        if (huntRouteGeography is null) {
            // Built on first use, not at load: routing on, the Hunts tab drawn, Teleport-list prices held, or (0.0.127.1) Hunt
            // overlay rows shown, whose flags may use the shipped spawn points (HuntBillSpawnKnown).
            if (!local && !tabOpen && huntProgress.Display.Rows.Length == 0
                && travelLocal.Current(activeRetainerCharacterContentId, now) is not { Destinations.Length: > 0 }) return;
            huntRouteGeography = Task.Run(BuildHuntRouteGeography);
        }
        if (!huntRouteGeography.IsCompleted) return;
        if (!huntRouteGeography.IsCompletedSuccessfully) { StopHuntRoute(); return; }
        var geography = huntRouteGeography.Result;
        RecordHuntRouteQuotes(geography, now);
        if (huntRouteRequest is { } request) {
            if (!request.Task.IsCompleted) return;
            huntRouteRequest = null;
            if (!request.Task.IsCompletedSuccessfully) { StopHuntRoute(); return; }
            if (request.Signature == huntRouteSignature) {
                ApplyHuntRoute(request.Task.Result, request.Trigger, local);
                huntRoutePlanBills = HuntRouteBillsPart(request.Signature);
            }
        }
        if (local) FollowHuntRoute();
        TickHuntRouteReport();
        // Plans while the Hunts tab is drawn, or always while routing is on; the journal lines above do not depend on it.
        if (!(tabOpen || local) || tick < huntRouteNextCheck) return;
        huntRouteNextCheck = tick + 500; // a changed bill, zone or price shows within half a second
        var capture = CaptureHuntRoute(local);
        if (capture is null) return; // between areas or no fresh bill read: keep what is shown
        var signature = HuntRouteSignature(capture);
        huntRouteWantBills = HuntRouteBillsPart(signature);
        if (signature == huntRouteSignature) return;
        var trigger = HuntRouteTrigger(capture);
        huntRouteSignature = signature;
        var copied = capture with { Quotes = new(huntRouteQuotes) }; // the worker gets its own copy
        huntRouteRequest = (signature, trigger, Task.Run(() => PlanHuntRoute(geography, copied)));
    }

    // Framework thread: plain copies only. The route never re-plans on movement alone (design section 3), so
    // the position is not in the signature; it is the starting point of the next plan.
    private HuntRouteCapture? CaptureHuntRoute(bool local) {
        var bills = huntLocal.TabBills;
        if (!clientState.IsLoggedIn || !playerState.IsLoaded || Environment.TickCount64 >= bills.ExpiresAt || bills.Rows.Length == 0
            || HuntRouteBetweenAreas) return null;
        var position = objects.LocalPlayer?.Position;
        var favourites = playerState.FavoriteAetherytes;
        var favoured = new uint[favourites.Count];
        for (int i = 0; i < favoured.Length; i++) favoured[i] = favourites[i].RowId;
        return new(bills.Rows, clientState.TerritoryType, clientState.MapId,
            position is { } p && float.IsFinite(p.X) && float.IsFinite(p.Z) ? p : null,
            playerState.FreeAetheryte.RowId, favoured, huntRouteQuotes, local,
            local ? huntRouteFollower.Pinned ?? huntRouteFollower.Current : null,
            local ? [.. huntRouteFollower.Skipped] : [], configuration.SkipHuntFateTargets);
    }

    // Open targets only: a kill that does not finish a target does not re-plan (Reviewer N1; design section 3).
    private static string HuntRouteRows(HuntRouteCapture capture) {
        var text = new StringBuilder();
        foreach (var row in capture.Rows.OrderBy(row => row.Target.Key, StringComparer.Ordinal))
            text.Append(row.Target.Key).Append(row.Target.Complete ? "+;" : "-;");
        return text.ToString();
    }

    // A failed sheet read or plan stops the route for this session instead of throwing every tick, so isolation
    // does not pause "Hunt route" and routing hands back to the website (Reviewer N3).
    private void StopHuntRoute() {
        if (huntRouteBroken) return;
        huntRouteBroken = true;
        ResetHuntRouteFollower();
        huntRoutePlan = HuntRoutePlan.Empty;
        huntRouteSkipped = [];
        RecordDiagnostic("Hunt route stopped after an error this session; the website plans Hunt targets again.");
    }

    private string HuntRouteSignature(HuntRouteCapture capture) =>
        new StringBuilder().Append(capture.Local ? 'L' : 'W').Append(capture.Local ? huntRouteFollower.Version : 0).Append('|')
            .Append(capture.Territory).Append('|').Append(capture.Map).Append('|')
            .Append(capture.FreeAetheryte).Append('|').AppendJoin(',', capture.Favoured.Order()).Append('|')
            .Append(huntRouteQuoteVersion).Append('|').Append(capture.SkipFate ? 'F' : 'f').Append('|').Append(HuntRouteRows(capture)).ToString();

    // What made this re-plan: a pin, skip or zone release first, then a zone, bill or price change.
    private RouteChange HuntRouteTrigger(HuntRouteCapture capture) {
        (uint Territory, uint Map, string Rows, int Quotes) now = (capture.Territory, capture.Map, HuntRouteRows(capture), huntRouteQuoteVersion);
        var last = huntRouteLast;
        huntRouteLast = now;
        var pending = huntRoutePendingTrigger;
        huntRoutePendingTrigger = RouteChange.None;
        if (pending != RouteChange.None) return pending;
        if (now.Territory != last.Territory || now.Map != last.Map) return RouteChange.Zone;
        if (now.Rows != last.Rows) return RouteChange.Bill;
        return now.Quotes != last.Quotes ? RouteChange.Quote : RouteChange.None;
    }

    // Worker. Skipped targets wait until nothing else is left; then the whole list is routed again.
    private HuntRouteResult PlanHuntRoute(HuntRouteGeography geography, HuntRouteCapture capture) {
        var input = HuntRouteInputFrom(geography, capture);
        var skip = capture.Skipped.ToHashSet(StringComparer.Ordinal);
        var skipped = input.Stops.Where(stop => skip.Contains(stop.Key)).ToArray();
        if (skipped.Length > 0 && skipped.Length < input.Stops.Length) input = input with { Stops = input.Stops.Where(stop => !skip.Contains(stop.Key)).ToArray() };
        else skipped = [];
        var half = HuntRoutePlanner.Budget / 2;
        var fresh = HuntRoutePlanner.Plan(input, half);
        var kept = capture.Follow is { } key ? HuntRoutePlanner.PlanFrom(input, key, half) : null;
        return new(fresh, kept, skipped, capture.SkipFate);
    }

    // Framework thread.
    private void ApplyHuntRoute(HuntRouteResult result, RouteChange trigger, bool local) {
        huntRouteSkipped = result.Skipped;
        if (!local) { huntRoutePlan = result.Fresh; return; }
        var plan = huntRouteFollower.Choose(result.Fresh, result.Kept, trigger, out var change);
        huntRoutePlan = plan;
        huntRoutePlanned = true;
        huntRoutePlanSkipFate = result.SkipFate;
        var target = plan.Legs.FirstOrDefault();
        huntRouteShown.Planned(target?.Stop.Key, target is null ? null : HuntRouteReportPoint(target));
        // 0.0.127: a skipped row's click waits for this, the first plan applied after it; it flags before FollowHuntRoute runs.
        if (huntRouteClick.FlagWhenPlanned is { } awaited) {
            var first = plan.Legs.FirstOrDefault();
            switch (huntRouteClick.PlanApplied(first?.Stop.Key, plan.Legs.Any(leg => leg.Stop.Key == awaited))) {
                case HuntRouteClickLatch.Planned.Flag: FlagClickedTarget(first!, arm: true); break;
                case HuntRouteClickLatch.Planned.CantRoute:
                    chatGui.Print($"{HuntBillName(awaited)}: can't be routed right now.", "Gillions");
                    break;
            }
        }
        QueueHuntRouteReport(HuntRouteReport.Reason(change, trigger)); // sent only when the plan's signature changed
        if (change == RouteChange.None) return;
        huntRouteSiteChosen = huntRouteSiteChoice && change is RouteChange.Pin or RouteChange.Skip or RouteChange.Defer
            ? plan.Legs.FirstOrDefault()?.Stop.Key : null;
        huntRouteSiteChoice = false;
        var stop = plan.Legs.FirstOrDefault()?.Stop;
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Target) {
            Route = new JournalRouteTarget((int)(stop?.TargetId ?? 0), (int)(stop?.TerritoryId ?? 0), (int)(stop?.MapId ?? 0),
                HuntRouteChangeWord(change), plan.Legs.Length),
        });
    }

    private static RouteChangeWord HuntRouteChangeWord(RouteChange change) => change switch {
        RouteChange.Finished => RouteChangeWord.Finished,
        RouteChange.Zone => RouteChangeWord.Zone,
        RouteChange.Bill => RouteChangeWord.Bill,
        RouteChange.Pin => RouteChangeWord.Pin,
        RouteChange.Skip => RouteChangeWord.Skip,
        RouteChange.Quote => RouteChangeWord.Quote,
        RouteChange.Cleared => RouteChangeWord.Cleared,
        RouteChange.Defer => RouteChangeWord.Defer,
        _ => RouteChangeWord.Start,
    };

    // Framework thread, every frame while routing is on. Leaving the target's zone after reaching it releases it.
    // A flag is placed once when the target changes and once more on arrival on its map (at the spawn area nearest you).
    private void FollowHuntRoute() {
        if (HuntRouteBetweenAreas || !clientState.IsLoggedIn) return;
        // 0.0.127: the click's latch follows the followed target first. A pin the plan has not reached yet waits for it:
        // the old plan never runs once more after a pin (it overwrote the flagged key and, offline, flagged the old target).
        huntRouteClick.Follow(huntRouteFollower.Pinned, huntRouteFollower.Current);
        if (huntRouteFollower.Pinned is { } pinned && pinned != huntRouteFollower.Current) return;
        var leg = huntRoutePlan.Legs.FirstOrDefault();
        var current = leg is not null && leg.Stop.Key == huntRouteFollower.Current ? leg : null;
        uint map = clientState.MapId;
        if (huntRouteFollower.Observe(map, current?.Stop.MapId ?? 0)) {
            huntRoutePendingTrigger = RouteChange.Zone;
            huntRouteSignature = "";
            huntRouteNextCheck = 0;
            return;
        }
        if (current is null || !HuntRouteAutoFlags) return;
        bool arrived = map == current.Stop.MapId;
        // Once per target and once on arrival, even if the map did not open. 0.0.127.1 (owner 12-08; PP ruling 12-08): the
        // game flags both itself, in contact or not, with the Site's switch on or off, and never waits for a website flag.
        // Supersedes the 0.0.123 Site agreement (the website flagged a new target in contact; the arrival waited up to 15 s).
        // 0.0.129.6 (owner 12-16, PP 12-19): only in its zone or with a hunts page open (HuntFlagGate); otherwise it waits.
        bool allowed = huntFlagGate.Allows(arrived, HuntsPageOpen || huntRouteSiteChosen == current.Stop.Key);
        var flag = HuntRouteOwnFlags.Next(current.Stop.Key, arrived, allowed, ref huntRouteFlaggedKey, ref huntRouteArrivalKey);
        if (flag == HuntFollowFlag.None) return;
        if (FlagHuntRouteLeg(current) == HuntFlagResult.Placed)
            chatGui.Print(flag == HuntFollowFlag.Arrival ? $"{current.Stop.Name}: spawn area marked on your map." : $"Next Hunt target {current.Stop.Name} marked on your map.", "Gillions");
        // #1382: the target's point may be another than the one reported before (the area nearest you on arrival); an
        // unchanged point is not sent again (the report's signature holds the point).
        QueueHuntRouteReport(HuntRouteReason.Zone);
    }

    // 0.0.127 (design v9.1 section 2): a row click while Gillions follows, on the Hunts page or the overlay. Framework
    // thread (QueueUiAction). A pinned target always wins straight away. Re-clicking the pinned row only flags it again.
    private void FollowHuntRouteClick(RouteLeg leg) {
        if (huntRouteFollower.Pinned == leg.Stop.Key) { FlagClickedTarget(leg, arm: false); return; }
        huntRouteFollower.Pin(leg.Stop.Key);
        huntRoutePendingTrigger = RouteChange.Pin;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
        FlagClickedTarget(leg, arm: true);
    }

    // One map and one chat line for one click, from the first source that exists (FlagHuntTarget). The flagged and arrival
    // keys are set, so the follower's own new-target and arrival flags never repeat it; arm: the click changed the pin.
    // Reviewer 1 D1: the latch is armed only when the click's map really opened; when it did not (no point, or the map
    // couldn't open) the website's plan command for that stop is shown as usual, so the player still gets a map.
    private void FlagClickedTarget(RouteLeg leg, bool arm) {
        huntRouteFlaggedKey = leg.Stop.Key;
        huntRouteArrivalKey = clientState.MapId == leg.Stop.MapId ? leg.Stop.Key : null;
        var link = HuntRouteLegLink(leg, out var noPoint);
        bool shown = FlagHuntTarget(leg.Stop.TargetId, leg.Stop.MapId, leg.Stop.Name, HuntBillFate(leg.Stop.TargetId, leg.Stop.MapId), following: true, link, noPoint);
        if (arm) huntRouteClick.Arm(leg.Stop.Key, shown);
        if (shown) NoteHuntRouteFlag(leg);
        if (shown) ReportMovedHuntFlag(leg);
    }

    // A click that only marks a row, with the followed target not flagged yet: its own flag would come over the row on the next
    // frame, because the same click lets automatic flags start after a login. It counts as placed; reaching its zone still flags it.
    private void KeepClickedHuntFlag() {
        if (huntRoutePlan.Legs.FirstOrDefault()?.Stop is not { } stop || stop.Key != huntRouteFollower.Current) return;
        huntRouteFlaggedKey = stop.Key;
        if (clientState.MapId == stop.MapId) huntRouteArrivalKey = stop.Key;
    }

    // Framework thread (QueueUiAction): a Hunts page or overlay row, checked again here, when the click runs. While Gillions
    // follows: its route leg, else (a skipped target) a pin the next plan flags, else flag only. Otherwise flag only.
    private void ClickHuntTarget(uint targetId, uint mapId, string name, uint fateId) {
        NoteHuntClick(); // 0.0.129.6: a Hunts click
        if (!HuntRouteActive) { FlagHuntTarget(targetId, mapId, name, fateId, following: false); return; }
        var fares = huntRouteGeography is { IsCompletedSuccessfully: true } geography ? geography.Result.Fares : null;
        var (leg, pin) = HuntProgressChoice.Choose(huntRoutePlan, huntRouteSkipped, fares, targetId, mapId);
        if (leg is not null) { FollowHuntRouteClick(leg); return; }
        if (pin is null) {
            if (huntRouteSkipped.Any(stop => stop.TargetId == targetId && stop.MapId == mapId))
                chatGui.Print($"{name}: can't be routed right now.", "Gillions");
            else if (FlagHuntTarget(targetId, mapId, name, fateId, following: false)) KeepClickedHuntFlag(); // a target the planner left out
            return;
        }
        // Pin un-skips only that target; it has no leg yet, so the next plan flags it (one map, one line).
        huntRouteFollower.Pin(pin);
        huntRouteClick.AwaitPlan(pin);
        huntRoutePendingTrigger = RouteChange.Pin;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    // 0.0.127 (design v9.1 section 2): the followed row is gold while Gillions follows. 0.0.127.1: the game flags its route
    // itself whatever bill sharing or contact is, so the map always agrees with the gold row.
    private bool HuntRouteGold => HuntRouteActive;

    // The followed target (Pinned ?? Current) as (TargetId, MapId): from the plan, the skipped list, else the bill read.
    private (uint TargetId, uint MapId)? HuntRouteFollowedStop() {
        if ((huntRouteFollower.Pinned ?? huntRouteFollower.Current) is not { } key) return null;
        if (huntRoutePlan.Legs.Select(leg => leg.Stop).Concat(huntRouteSkipped).FirstOrDefault(stop => stop.Key == key) is { } stop)
            return (stop.TargetId, stop.MapId);
        return huntLocal.TabBills.Rows.FirstOrDefault(row => row.Target.Key == key) is { } bill ? (bill.TargetId, bill.MapId) : null;
    }

    // 0.0.127: is this website hunt_map the one command a click stands for (HuntRouteClickLatch.Take)? It is a plan flag
    // (PlanRevision), the first candidate, for the followed stop (Pinned ?? Current), and the latch is armed for that key.
    private bool HuntRouteClickTakes(HuntMapRequest r) {
        var followed = huntRouteFollower.Pinned ?? huntRouteFollower.Current;
        return huntRouteClick.Take(r.PlanRevision, r.CandidateIndex, followed, followed is not null && HuntRouteStopIs(followed, r.TargetId, r.MapId));
    }

    private bool HuntRouteStopIs(string key, uint targetId, uint mapId) {
        var stop = huntRoutePlan.Legs.Select(leg => leg.Stop).FirstOrDefault(stop => stop.Key == key);
        if (stop is not null) return stop.TargetId == targetId && stop.MapId == mapId;
        return huntLocal.TabBills.Rows.FirstOrDefault(row => row.Target.Key == key) is { } bill && bill.TargetId == targetId && bill.MapId == mapId;
    }

    // 0.0.127: "Mark only" on the Hunts page: the map, without changing the followed target.
    private void MarkHuntRouteLeg(RouteLeg leg) {
        var link = HuntRouteLegLink(leg, out var noPoint);
        bool marked = FlagHuntTarget(leg.Stop.TargetId, leg.Stop.MapId, leg.Stop.Name, HuntBillFate(leg.Stop.TargetId, leg.Stop.MapId), following: true, link, noPoint);
        if (marked) KeepClickedHuntFlag();
        if (!marked || !IsCurrentHuntRouteLeg(leg)) return;
        NoteHuntRouteFlag(leg);
        ReportMovedHuntFlag(leg);
    }

    private bool IsCurrentHuntRouteLeg(RouteLeg leg) => huntRoutePlan.Legs.FirstOrDefault()?.Stop.Key == leg.Stop.Key;

    // #1382: a click on the current target may have moved its flag. Another target's click is reported with its own plan.
    private void ReportMovedHuntFlag(RouteLeg leg) {
        if (IsCurrentHuntRouteLeg(leg)) QueueHuntRouteReport(HuntRouteReason.Pin);
    }

    private RouteLeg? HuntRouteLegFor(uint targetId, uint mapId) =>
        huntRoutePlan.Legs.FirstOrDefault(leg => leg.Stop.TargetId == targetId && leg.Stop.MapId == mapId);

    // Hunts page and overlay menus (framework thread): Skip and Mark only use the leg's own key, found by (TargetId, MapId).
    // 0.0.129.6: each of these (Skip, Mark only, a route-order flag, Restore) counts as the player acting (HuntFlagGate).
    private void SkipHuntTarget(uint targetId, uint mapId) {
        huntFlagGate.Act();
        if (HuntRouteActive && HuntRouteLegFor(targetId, mapId) is { } leg) SkipHuntRoute(leg.Stop.Key);
    }

    private void MarkHuntTarget(uint targetId, uint mapId) {
        huntFlagGate.Act();
        if (HuntRouteLegFor(targetId, mapId) is { } leg) MarkHuntRouteLeg(leg);
    }

    // Route order while Gillions does not follow: flag only, from the "does not follow" sources, then the leg's own point.
    private void FlagHuntRouteRow(uint targetId, uint mapId, string name, uint fateId) {
        NoteHuntClick();
        if (HuntRouteLegFor(targetId, mapId) is not { } leg) { FlagHuntTarget(targetId, mapId, name, fateId, following: false); return; }
        var link = HuntRouteLegLink(leg, out var noPoint);
        FlagHuntTarget(targetId, mapId, name, fateId, following: false, link, noPoint);
    }

    private void SkipHuntRoute(string key) {
        huntRouteFollower.Skip(key);
        huntRoutePendingTrigger = RouteChange.Skip;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    private void RestoreSkippedHuntRoute() {
        huntFlagGate.Act();
        huntRouteFollower.RestoreSkipped();
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    private void ResetHuntRouteFollower() {
        huntRouteFollower.Reset();
        huntRouteClick.Reset();
        huntRouteFlaggedKey = huntRouteArrivalKey = null;
        huntRouteShown.Clear();
        huntFlagGate.Reset(); // 0.0.129.6: logout, login or another character: nothing is flagged by itself until something happens
        huntHeldWebsiteFlag.Clear();
        huntRouteSiteChoice = false;
        huntRouteSiteChosen = null;
        huntOverlayPlayerOpened = false;
        huntRoutePendingTrigger = RouteChange.None;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    // Framework thread, from a successful presence response only (Reviewer A3: a failed or missing response changes
    // nothing, so routing carries on through a connection drop). With hunt_route_follow_v1 alone, a response without
    // huntRoute keeps the member's own setting: Sites before the route interface do not send it.
    private void ApplyHuntRoutePresence(string json) {
        HuntRouteSiteState? state;
        try {
            using var document = JsonDocument.Parse(json);
            state = HuntRoutePresence.Parse(document.RootElement);
        } catch (JsonException) { return; }
        if (state is null) return; // a huntRoute this build cannot read keeps what it had
        // 0.0.123 reports (hunt_route_report_v1): a successful presence without huntRoute means website (A3, section 1.3).
        bool website = state.Website ?? true;
        if (website != huntRouteSiteWebsite) {
            huntRouteSiteWebsite = website; // 0.0.127.1: the switch stops the report only; following carries on as it is
        }
        NoteHuntRouteFields(state.SkipFateField);
        if (state.Preferences is not { } preferences) return;
        var change = huntRouteFollower.ApplySite(preferences);
        if (huntFlagGate.Site(change)) huntRouteSiteChoice = true; // the first presence brings back the saved /hunts state
        if (change == RouteChange.None) return;
        huntRoutePendingTrigger = change;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    // 0.0.123 (design v3): no "Route planner" setting, only what the route is doing when it is not the normal case. 0.0.127
    // (design v9.1 section 3.1): the Hunts page notice line, a short form with the full sentence on hover.
    private (string Short, string Full)? HuntRouteNotice() {
        // 0.0.127.1: the game follows and flags its route itself whenever routing runs; the Site's switch, lost contact and
        // bill sharing only change whether the route is reported.
        if (!HuntRouteActive)
            return ("Game routing stopped until restart.", "Hunt routing in the game has stopped for this session. The website chooses your Hunt targets until you restart the game.");
        if (huntRouteSiteWebsite)
            return ("Route reports paused by Gillions.", "Gillions isn't taking Hunt route reports right now. The game still follows your route and flags each target itself.");
        if (huntRouteHandBack.LocalFlags)
            return ("Offline: route report waits.", "Gillions can't be reached. The game still follows and flags your Hunt route; its report waits for the connection.");
        if (HuntRouteSharing == false)
            return ("Bill sharing off: route stays on this PC.", "Hunt bill sharing is off, so your route stays on this PC. The game still follows and flags it.");
        return null;
    }

    // Worker: game sheets and the shipped spawn file, once per load.
    private HuntRouteGeography BuildHuntRouteGeography() {
        var places = new Dictionary<uint, TelepoPlace>();
        foreach (var row in dataManager.GetExcelSheet<TerritoryTypeTelepo>())
            places[row.RowId] = new(row.X, row.Y, row.Expansion, (int)row.Relay.RowId);
        var relays = new Dictionary<int, TelepoRelayLeg[]>();
        foreach (var row in dataManager.GetExcelSheet<TelepoRelay>())
            relays[(int)row.RowId] = row.Relays.Select(leg => new TelepoRelayLeg(leg.EnterTerritory.RowId, leg.ExitTerritory.RowId, leg.Cost)).ToArray();
        var maps = dataManager.GetExcelSheet<Map>();
        var markers = dataManager.GetSubrowExcelSheet<MapMarker>();
        var aetherytes = new List<RouteAetheryte>();
        foreach (var aetheryte in dataManager.GetExcelSheet<Aetheryte>()) {
            if (!aetheryte.IsAetheryte || aetheryte.Territory.RowId == 0 || maps.GetRowOrDefault(aetheryte.Map.RowId) is not { SizeFactor: > 0 } map
                || map.TerritoryType.RowId != aetheryte.Territory.RowId || !markers.TryGetRow(map.MapMarkerRange, out var subrows)) continue;
            foreach (var marker in subrows) {
                // MapMarker DataType 3 is an aetheryte; X/Y are map texture pixels (HuntBuddy, HaselCommon, HuntTrainAssistant).
                if (marker.DataType != 3 || marker.DataKey.RowId != aetheryte.RowId) continue;
                double scale = 2048.0 * map.SizeFactor / 100.0;
                aetherytes.Add(new(aetheryte.RowId, aetheryte.Territory.RowId, map.RowId,
                    new(41.0 * marker.X / scale + 1, 41.0 * marker.Y / scale + 1),
                    aetheryte.PlaceName.ValueNullable?.Name.ExtractText() ?? ""));
                break;
            }
        }
        HuntSpawnFile? spawns = null;
        using (var stream = typeof(Plugin).Assembly.GetManifestResourceStream(HuntSpawnFile.ResourceName)) {
            if (stream is not null && stream.Length is > 0 and <= HuntSpawnFile.MaximumFileBytes) {
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                spawns = HuntSpawnFile.Parse(bytes);
            }
        }
        log.Information("Hunt targets known to appear only in a FATE: {Count}.", HuntFateSkip.FateOnly.Count);
        // The wiki points: a file of their own beside the DLL (licensed apart); missing or damaged, every other point is used.
        var main = spawns is null ? "refused" : "read";
        var wiki = HuntSpawnFile.ReadWiki(pluginInterface.AssemblyLocation.DirectoryName, out var read);
        spawns = HuntSpawnFile.Join(spawns, wiki, out var joined);
        log.Information("Hunt spawn points: built-in file {Main}; wiki file {Read}, {Joined}.", main, read, joined);
        return new(new TeleportFares(places, relays), [.. aetherytes], spawns);
    }

    // Worker: turns the copied rows into stops. A target's spawn points are used only when the file's map is the
    // bill's map (design section 5); a hunt FATE target goes to its FATE area.
    private HuntRouteInput HuntRouteInputFrom(HuntRouteGeography geography, HuntRouteCapture capture) {
        var maps = dataManager.GetExcelSheet<Map>();
        var regionNames = new Dictionary<uint, string>();
        var stops = new List<RouteStop>();
        // #1479: with "Skip FATE targets" on, a target that only appears in its FATE is no stop at all, so the plan, its counts and Skip leave it out.
        var routable = HuntFateSkip.Split(capture.Rows.Where(row => !row.Target.Complete), row => row.TargetId, row => row.FateId, capture.SkipFate).Kept;
        foreach (var group in routable.GroupBy(row => (row.TargetId, row.MapId))) {
            var row = group.OrderBy(row => row.Target.Key, StringComparer.Ordinal).First();
            uint territory = 0;
            if (row.MapId > 0 && maps.GetRowOrDefault(row.MapId) is { } map) {
                territory = map.TerritoryType.RowId;
                regionNames[territory] = map.PlaceNameRegion.ValueNullable?.Name.ExtractText() ?? "";
            }
            // 0.0.127.1: the same points a bill row flags with no leg (HuntBillSpawn).
            var (points, fateArea) = HuntBillSpawn.Points(geography.Spawns, row.TargetId, row.MapId, row.FateId);
            HuntSpawnArea.Of(points); // here, on the worker: the flag and the report then only look them up
            stops.Add(new(row.Target.Key, row.TargetId, row.Target.Name, row.Zone, territory, row.MapId, points, fateArea));
        }
        RoutePoint? start = null;
        if (capture.Position is { } position && maps.GetRowOrDefault(capture.Map) is { SizeFactor: > 0 } here
            && here.TerritoryType.RowId == capture.Territory) {
            var mapped = MapUtil.WorldToMap(new Vector2(position.X, position.Z), here);
            if (HuntSpawnFile.MapCoordinate(new(mapped.X, mapped.Y), here.SizeFactor)) start = new(mapped.X, mapped.Y);
        }
        return new(new(capture.Territory, capture.Map, start), [.. stops], geography.Aetherytes, geography.Fares,
            capture.FreeAetheryte, capture.Favoured.ToHashSet(), capture.Quotes, regionNames);
    }

    // Framework thread. Teleport-list prices come only from the existing travel reader, which reads them only with
    // the location permission ON and the Teleport window open. Each new (from, aetheryte, price) is kept for the
    // planner and written once to the journal beside the formula's estimate.
    private void RecordHuntRouteQuotes(HuntRouteGeography geography, DateTime now) {
        var character = activeRetainerCharacterContentId;
        if (character != huntRouteCharacter) {
            huntRouteCharacter = character;
            huntRouteQuotes.Clear();
            huntRouteLogged.Clear();
            huntRouteQuoteVersion++;
            ResetHuntRouteFollower(); // logout or another character: the followed target, pin and skips go
            ForgetHuntRouteReport();
            huntRoutePlan = HuntRoutePlan.Empty;
            huntRouteSkipped = [];
        }
        var observation = travelLocal.Current(character, now);
        if (observation is null || observation.Destinations.Length == 0 || observation.ObservedAtUtc == huntRouteQuotesAt) return;
        huntRouteQuotesAt = observation.ObservedAtUtc;
        foreach (var destination in observation.Destinations) {
            if (destination.ObservedListGil is not { } quote) continue;
            var key = (observation.TerritoryId, destination.AetheryteId);
            if (huntRouteQuotes.GetValueOrDefault(key, uint.MaxValue) != quote && (huntRouteQuotes.ContainsKey(key) || huntRouteQuotes.Count < HuntRouteQuoteLimit)) {
                huntRouteQuotes[key] = quote;
                huntRouteQuoteVersion++;
            }
            if (huntRouteLogged.Count >= HuntRouteQuoteLimit || !huntRouteLogged.Add((observation.TerritoryId, destination.AetheryteId, quote))) continue;
            var estimate = geography.Fares.Standard(observation.TerritoryId, destination.TerritoryId);
            int? adjusted = destination.Free == true ? 0 : destination.Favored == true ? estimate / 2 : estimate;
            JournalAdd(new JournalEntry(now, null, JournalEvent.Fare) {
                Route = new JournalFare((int)observation.TerritoryId, (int)destination.TerritoryId, (int)destination.AetheryteId, (int)quote, estimate, adjusted,
                    destination.Free == true ? JournalDiscount.Free : destination.Favored == true ? JournalDiscount.Favoured : JournalDiscount.None),
            });
        }
    }

    private static string HuntRouteFareText(RouteLeg leg) => leg.Fare switch {
        RouteFare.Here => "Fly",
        RouteFare.Free => "Free",
        RouteFare.Quote => $"{leg.Gil:N0} gil",
        RouteFare.Estimate => $"~{leg.Gil:N0} gil",
        _ => "? gil",
    };

    // 0.0.127 (design v9.1 section 3.1): the short fare line for a row's tooltip and its zone heading.
    private static string HuntRouteFareTip(RouteLeg leg) => leg.Fare switch {
        RouteFare.Here => "Fly there (no teleport).",
        RouteFare.Free => "Teleport, free.",
        RouteFare.Quote => "Teleport, price from your Teleport list.",
        RouteFare.Estimate => $"Teleport, ~{leg.Gil:N0} gil (estimate).",
        _ => "Teleport, no price estimate for this zone.",
    };

    // Framework thread. The leg's own point (RouteLeg.FlagPoint): the spawn area nearest you on its map, else the area with the
    // most points (#1382); a target with no points gets the zone's aetheryte. Checked against the map's own coordinate range. Null when there is none (noPoint is then the line to print).
    private MapLinkPayload? HuntRouteLegLink(RouteLeg leg, out string noPoint) {
        noPoint = $"{leg.Stop.Name}: no known spawn point or aetheryte in {leg.Stop.Zone}. Search the zone.";
        var map = dataManager.GetExcelSheet<Map>().GetRowOrDefault(leg.Stop.MapId);
        if (!clientState.IsLoggedIn || map is not { SizeFactor: > 0 } || map.Value.TerritoryType.RowId != leg.Stop.TerritoryId) return null;
        if (HuntRouteLegPoint(leg) is not { } point || !HuntSpawnFile.MapCoordinate(point, map.Value.SizeFactor)) return null;
        return new MapLinkPayload(leg.Stop.TerritoryId, leg.Stop.MapId, (float)point.X, (float)point.Y);
    }

    // Framework thread. The point the game flags for a leg (RouteLeg.FlagPoint with the player's map position when on the
    // leg's map). #1382: the route report sends this same point, so the website shows the area the game flags.
    private RoutePoint? HuntRouteLegPoint(RouteLeg leg) => HuntRouteLegShown(leg)?.Point;

    private RouteShownPoint? HuntRouteLegShown(RouteLeg leg) {
        RoutePoint? player = null;
        if (clientState.IsLoggedIn && clientState.MapId == leg.Stop.MapId
            && dataManager.GetExcelSheet<Map>().GetRowOrDefault(leg.Stop.MapId) is { SizeFactor: > 0 } map
            && objects.LocalPlayer?.Position is { } position && float.IsFinite(position.X) && float.IsFinite(position.Z)) {
            var mapped = MapUtil.WorldToMap(new Vector2(position.X, position.Z), map);
            player = new(mapped.X, mapped.Y);
        }
        return leg.Shown(clientState.MapId, player);
    }

    // #1382, framework thread: a leg's point for the report, checked against its own map as the flag is (HuntRouteLegLink).
    // located: false gives the point that has nothing to do with where the player stands (RouteLeg.Shown off the leg's map).
    private RouteShownPoint? HuntRouteReportPoint(RouteLeg leg, bool located = true) =>
        dataManager.GetExcelSheet<Map>().GetRowOrDefault(leg.Stop.MapId) is { SizeFactor: > 0 } map && map.TerritoryType.RowId == leg.Stop.TerritoryId
        && (located ? HuntRouteLegShown(leg) : leg.Shown(0, null)) is { } shown && HuntSpawnFile.MapCoordinate(shown.Point, map.SizeFactor) ? shown : null;

    // #1382, framework thread: a flag was put for a leg. The report names the leg's own point, whatever the flag shows: a flag
    // on a position this PC read (a monster nearby, a FATE that is up, a chat message) stays here, and so does that position.
    private void NoteHuntRouteFlag(RouteLeg leg) => huntRouteShown.Flagged(leg.Stop.Key, HuntRouteReportPoint(leg));

    // 0.0.127.1: the shipped spawn file, once the route geography is built (the Hunts page or overlay asks for it).
    private HuntSpawnFile? HuntSpawns => huntRouteGeography is { IsCompletedSuccessfully: true } geography ? geography.Result.Spawns : null;

    // Draw side: does a bill target have its own spawn point to flag (HuntBillSpawn)? Plain reads, no map call.
    private bool HuntBillSpawnKnown(uint targetId, uint mapId, uint fateId) =>
        HuntBillSpawn.Points(HuntSpawns, targetId, mapId, fateId).Points.Length > 0;

    // Framework thread. A bill target's own spawn point as a map link, when no leg holds it: the same map checks as a leg.
    private MapLinkPayload? HuntBillSpawnLink(uint targetId, uint mapId, uint fateId) {
        var map = dataManager.GetExcelSheet<Map>().GetRowOrDefault(mapId);
        if (!clientState.IsLoggedIn || map is not { SizeFactor: > 0 } || map.Value.TerritoryType.RowId == 0) return null;
        RoutePoint? player = null;
        if (clientState.MapId == mapId && objects.LocalPlayer?.Position is { } position && float.IsFinite(position.X) && float.IsFinite(position.Z)) {
            var mapped = MapUtil.WorldToMap(new Vector2(position.X, position.Z), map.Value);
            player = new(mapped.X, mapped.Y);
        }
        if (HuntBillSpawn.Point(HuntSpawns, targetId, mapId, fateId, clientState.MapId, player) is not { } point
            || !HuntSpawnFile.MapCoordinate(point, map.Value.SizeFactor)) return null;
        return new MapLinkPayload(map.Value.TerritoryType.RowId, mapId, (float)point.X, (float)point.Y);
    }

    // Framework thread: the follower's own automatic flags (new target while contact is lost, and arrival). 0.0.127: three
    // results, so a map that did not open is told apart from a target with no point.
    // 0.0.127.1 (PP ruling 12-08): a live sighting of the target (an exact point, read on this PC or from chat) is the better point for
    // this one flag; otherwise the leg's own point. Still the game's flag, never a second one.
    private HuntFlagResult FlagHuntRouteLeg(RouteLeg leg) {
        var sighting = CurrentHuntTabPoint() is { Exact: true } point && point.Matches(leg.Stop.TargetId, leg.Stop.MapId) ? point.Link : null;
        string noPoint = "";
        if ((sighting ?? HuntRouteLegLink(leg, out noPoint)) is not { } link) {
            // Reviewer C1: never do nothing silently. Only a target with no points in a zone with no aetheryte gets here.
            if (clientState.IsLoggedIn) chatGui.Print(noPoint, "Gillions");
            return HuntFlagResult.NoPoint;
        }
        if (!huntMapGui.OpenMapWithMapLink(link)) return HuntFlagResult.NotOpened;
        NoteHuntRouteFlag(leg);
        return HuntFlagResult.Placed;
    }
}
#endif
