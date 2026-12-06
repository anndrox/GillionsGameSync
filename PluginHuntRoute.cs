#if GILLIONS_TEST_BUILD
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
    uint[] Favoured, Dictionary<(uint From, uint Aetheryte), uint> Quotes, bool Local, string? Follow, string[] Skipped);
internal sealed record HuntRouteResult(HuntRoutePlan Fresh, HuntRoutePlan? Kept, RouteStop[] Skipped);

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
    private (uint Target, uint Map) huntRouteWebsiteFlag; // the target and map of the last website hunt_map shown (D3)
    private long huntRouteFlaggedTick; // when the followed target last changed
    private const long HuntRouteWebsiteFlagWaitMs = 15_000; // no website flag by then: the arrival flag goes anyway
    private RouteChange huntRoutePendingTrigger;
    private (uint Territory, uint Map, string Rows, int Quotes) huntRouteLast;

    // The game routes, reports and (only while contact is lost) flags. After a route error this session (huntRouteBroken),
    // while isolation has paused "Hunt route", or while the Site's last successful presence said planner "website" (its
    // off switch, A3) or refused a report as HUNT_ROUTE_DISABLED, it is off: no reports, no local flags, today's website flow.
    private bool HuntRouteActive => !huntRouteSiteWebsite && !huntRouteBroken && !Isolation.IsPaused("Hunt route");
    private bool huntRouteBroken;
    private bool huntRouteSiteWebsite;
    private bool HuntRouteBetweenAreas => marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
        || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];
    // The same readiness as Hunt awareness (HuntAwarenessReady) plus the automatic Hunt maps permission allowed.
    private bool HuntRouteFlagsAllowed => !inDuty && SitePermissionOrigin && HasPairedSession && activeOwnedState is not null
        && permissionAuthority.AutomaticHuntRouteFlags(configuration.AutomaticallyShowHuntMap, huntRouteHandBack.LocalFlags, Environment.TickCount64);
    private bool HuntRouteAutoFlags => HuntRouteActive && HuntRouteFlagsAllowed && clientState.IsLoggedIn
        && objects.LocalPlayer is not null && !HuntRouteBetweenAreas
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.LoggingOut]
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.ReadyingVisitOtherWorld]
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.WaitingToVisitOtherWorld];

    private void TickHuntRoute(DateTime now) {
        long tick = Environment.TickCount64;
        bool tabOpen = tick < Volatile.Read(ref huntTabRequestedUntil);
        bool local = HuntRouteActive;
        TickHuntRouteContact(local);
        if (huntRouteGeography is null) {
            // Built on first use, not at load: routing on, the Hunts tab drawn, or Teleport-list prices held.
            if (!local && !tabOpen && travelLocal.Current(activeRetainerCharacterContentId, now) is not { Destinations.Length: > 0 }) return;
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
            if (request.Signature == huntRouteSignature) ApplyHuntRoute(request.Task.Result, request.Trigger, local);
        }
        if (local) FollowHuntRoute();
        TickHuntRouteReport();
        // Plans while the Hunts tab is drawn, or always while routing is on; the journal lines above do not depend on it.
        if (!(tabOpen || local) || tick < huntRouteNextCheck) return;
        huntRouteNextCheck = tick + 500; // a changed bill, zone or price shows within half a second
        var capture = CaptureHuntRoute(local);
        if (capture is null) return; // between areas or no fresh bill read: keep what is shown
        var signature = HuntRouteSignature(capture);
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
            local ? [.. huntRouteFollower.Skipped] : []);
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
            .Append(huntRouteQuoteVersion).Append('|').Append(HuntRouteRows(capture)).ToString();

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
        return new(fresh, kept, skipped);
    }

    // Framework thread.
    private void ApplyHuntRoute(HuntRouteResult result, RouteChange trigger, bool local) {
        huntRouteSkipped = result.Skipped;
        if (!local) { huntRoutePlan = result.Fresh; return; }
        var plan = huntRouteFollower.Choose(result.Fresh, result.Kept, trigger, out var change);
        huntRoutePlan = plan;
        huntRoutePlanned = true;
        QueueHuntRouteReport(HuntRouteReport.Reason(change, trigger)); // sent only when the plan's signature changed
        if (change == RouteChange.None) return;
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
    // A flag is placed once when the target changes and once more on arrival on its map (at the spawn point nearest you).
    private void FollowHuntRoute() {
        if (HuntRouteBetweenAreas || !clientState.IsLoggedIn) return;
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
        // Once per target and once on arrival, even if the map did not open. 0.0.123 (design v3, Site agreement point 1):
        // a new target is flagged here only while contact is lost or the hand-back is not acknowledged; in contact the
        // website flags it from the report. The arrival flag, at the spawn point nearest you, is always the game's.
        if (huntRouteFlaggedKey != current.Stop.Key) {
            huntRouteFlaggedKey = current.Stop.Key;
            huntRouteFlaggedTick = Environment.TickCount64;
            if (!huntRouteHandBack.LocalFlags) return; // in contact the website flags it; the arrival flag follows (below)
            if (arrived) huntRouteArrivalKey = current.Stop.Key;
        } else {
            if (!arrived || huntRouteArrivalKey == current.Stop.Key) return;
            // Reviewer D3: in contact, the nearest spawn is flagged once the website's flag for this target has been shown,
            // never before it (that flag would replace ours about 1 s later). If none comes within 15 s, it goes anyway.
            if (!huntRouteHandBack.LocalFlags && huntRouteWebsiteFlag != (current.Stop.TargetId, current.Stop.MapId)
                && Environment.TickCount64 - huntRouteFlaggedTick < HuntRouteWebsiteFlagWaitMs) return;
            huntRouteArrivalKey = current.Stop.Key;
        }
        if (FlagHuntRouteLeg(current))
            chatGui.Print(arrived ? $"{current.Stop.Name}: nearest spawn point marked on your map." : $"Next Hunt target {current.Stop.Name} marked on your map.", "Gillions");
    }

    // Framework thread (QueueUiAction). A pinned target always wins straight away.
    private void PinHuntRouteLeg(RouteLeg leg) {
        huntRouteFollower.Pin(leg.Stop.Key);
        huntRoutePendingTrigger = RouteChange.Pin;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
        FlagHuntRouteLeg(leg);
        huntRouteFlaggedKey = leg.Stop.Key;
        huntRouteArrivalKey = clientState.MapId == leg.Stop.MapId ? leg.Stop.Key : null;
    }

    // Framework thread (QueueUiAction). 0.0.125: a Hunt Progress row click (HuntProgressChoice). Reviewer R3: the route and
    // the row are checked again here, when the click runs, not only when it was drawn; an unroutable target leaves no pin.
    private void ChooseHuntProgressRow(string key) {
        if (!HuntRouteActive || huntProgress.Display.Rows.FirstOrDefault(row => row.Key == key && !row.Complete) is not { } row) return;
        var fares = huntRouteGeography is { IsCompletedSuccessfully: true } geography ? geography.Result.Fares : null;
        var (leg, pin) = HuntProgressChoice.Choose(huntRoutePlan, huntRouteSkipped, fares, key);
        if (leg is not null) { PinHuntRouteLeg(leg); return; }
        if (pin is null) {
            chatGui.Print($"{row.Name}: not in the route right now (its zone can't be routed). Search the zone.", "Gillions");
            return;
        }
        huntRouteFollower.Pin(pin);
        huntRoutePendingTrigger = RouteChange.Pin;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    private void SkipHuntRoute(string key) {
        huntRouteFollower.Skip(key);
        huntRoutePendingTrigger = RouteChange.Skip;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    private void RestoreSkippedHuntRoute() {
        huntRouteFollower.RestoreSkipped();
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    private void ResetHuntRouteFollower() {
        huntRouteFollower.Reset();
        huntRouteFlaggedKey = huntRouteArrivalKey = null;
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
            huntRouteSiteWebsite = website;
            ResetHuntRouteFollower(); // the website's own flow carries on unchanged either way; nothing to clear
        }
        if (state.Preferences is not { } preferences) return;
        var change = huntRouteFollower.ApplySite(preferences);
        if (change == RouteChange.None) return;
        huntRoutePendingTrigger = change;
        huntRouteSignature = "";
        huntRouteNextCheck = 0;
    }

    // 0.0.123 (design v3): no "Route planner" setting, only what the route is doing when it is not the normal case.
    private void DrawHuntRouteSettings() {
        if (huntRouteSiteWebsite)
            ImGui.TextDisabled("Gillions has switched Hunt routing to the website for now; the website chooses your Hunt targets.");
        else if (!HuntRouteActive)
            ImGui.TextDisabled("Hunt routing in the game has stopped for this session. The website chooses your Hunt targets until you restart the game.");
        else if (huntRouteHandBack.LocalFlags)
            ImGui.TextDisabled("Gillions can't be reached: the game is flagging your Hunt route itself until the connection returns.");
        else if (HuntRouteSharing == false)
            ImGui.TextDisabled("Hunt bill sharing is off, so your route stays on this PC; the website chooses your Hunt targets.");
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
            if (stream is not null && stream.Length is > 0 and <= 4 * 1024 * 1024) {
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                spawns = HuntSpawnFile.Parse(bytes);
            }
        }
        return new(new TeleportFares(places, relays), [.. aetherytes], spawns);
    }

    // Worker: turns the copied rows into stops. A target's spawn points are used only when the file's map is the
    // bill's map (design section 5); a hunt FATE target goes to its FATE area.
    private HuntRouteInput HuntRouteInputFrom(HuntRouteGeography geography, HuntRouteCapture capture) {
        var maps = dataManager.GetExcelSheet<Map>();
        var regionNames = new Dictionary<uint, string>();
        var stops = new List<RouteStop>();
        foreach (var group in capture.Rows.Where(row => !row.Target.Complete).GroupBy(row => (row.TargetId, row.MapId))) {
            var row = group.OrderBy(row => row.Target.Key, StringComparer.Ordinal).First();
            uint territory = 0;
            if (row.MapId > 0 && maps.GetRowOrDefault(row.MapId) is { } map) {
                territory = map.TerritoryType.RowId;
                regionNames[territory] = map.PlaceNameRegion.ValueNullable?.Name.ExtractText() ?? "";
            }
            RoutePoint[] points = [];
            bool fateArea = false;
            if (row.FateId != 0 && geography.Spawns?.Fates.GetValueOrDefault(row.FateId) is { } fate && fate.MapId == row.MapId) {
                points = [fate.Area];
                fateArea = true;
            } else if (geography.Spawns?.Targets.GetValueOrDefault(row.TargetId) is { } target && target.MapId == row.MapId)
                points = target.Points;
            stops.Add(new(row.Target.Key, row.TargetId, row.Target.Name, row.Zone, territory, row.MapId, points, fateArea));
        }
        RoutePoint? start = null;
        if (capture.Position is { } position && maps.GetRowOrDefault(capture.Map) is { SizeFactor: > 0 } here
            && here.TerritoryType.RowId == capture.Territory) {
            var mapped = MapUtil.WorldToMap(new Vector2(position.X, position.Z), here);
            if (HuntSpawnFile.MapCoordinate(new(mapped.X, mapped.Y))) start = new(mapped.X, mapped.Y);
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

    private void DrawHuntRoute(HuntTabBills bills, long tick) {
        var plan = huntRoutePlan;
        var skipped = huntRouteSkipped;
        if (tick >= bills.ExpiresAt || bills.Rows.Length == 0 || plan.Legs.Length + plan.Unrouted.Length + skipped.Length == 0) return;
        bool local = HuntRouteActive;
        DrawHuntTabHeading("Suggested route");
        string unpriced = plan.UnknownFares > 0 ? $" and {plan.UnknownFares} unpriced" : "";
        Label($"{plan.Legs.Length} {(plan.Legs.Length == 1 ? "stop" : "stops")} · about {plan.Gil:N0} gil in teleports{unpriced} · about {Math.Max(1, (int)Math.Ceiling(plan.Seconds / 60))} min");
        if (local && plan.Legs.FirstOrDefault() is { } followed && followed.Stop.Key == huntRouteFollower.Current)
            Label(huntRouteFollower.Pinned == followed.Stop.Key
                ? $"Following {followed.Stop.Name}, as you chose."
                : $"Following {followed.Stop.Name} until it is done or you leave {followed.Stop.Zone} after reaching it.");
        if (plan.Legs.Length > 0) {
            var next = plan.Legs[0];
            if (ImGui.Button($"Flag next: {next.Stop.Name}##Flag next")) QueueUiAction(() => { FlagHuntRouteLeg(next); });
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(local
                ? "Puts a flag on your map now. The route flags each target for you when automatic Hunt maps are allowed."
                : "Puts a flag on your map. Nothing else happens on its own.");
        }
        int number = 0;
        for (int index = 0; index < plan.Groups.Length; index++) {
            var group = plan.Groups[index];
            ImGui.PushID(index);
            Label($"{group.Label} · {group.Gil:N0} gil");
            if (BeginHuntRouteRows(local)) {
                foreach (var leg in plan.Legs) {
                    if (leg.Group != index) continue;
                    number++;
                    ImGui.PushID(number);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    if (leg.Stop.FateArea) {
                        DrawHuntBadge("FATE", true);
                        ImGui.SameLine();
                    }
                    DrawHuntCellText($"{number}. {leg.Stop.Name}");
                    if (ImGui.IsItemHovered()) {
                        ImGui.BeginTooltip();
                        ImGui.TextUnformatted(leg.Stop.Name);
                        ImGui.TextUnformatted(leg.Stop.Zone);
                        if (leg.Stop.Points.Length == 0) ImGui.TextUnformatted($"No known spawn points; search {leg.Stop.Zone}.");
                        ImGui.EndTooltip();
                    }
                    ImGui.TableNextColumn();
                    DrawHuntCellText(HuntRouteFareText(leg));
                    if (ImGui.IsItemHovered() && HuntRouteFareTip(leg) is { } tip) ImGui.SetTooltip(tip);
                    ImGui.TableNextColumn();
                    // While routing is on a row's flag also makes it the followed target (a pin always wins).
                    if (DrawFlagButton(false)) QueueUiAction(local ? () => PinHuntRouteLeg(leg) : () => { FlagHuntRouteLeg(leg); });
                    if (local && ImGui.IsItemHovered()) ImGui.SetTooltip("Follow this target next and flag it.");
                    if (local) {
                        ImGui.TableNextColumn();
                        var key = leg.Stop.Key;
                        if (ImGui.SmallButton("Skip")) QueueUiAction(() => SkipHuntRoute(key));
                        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Leave this target out of the route until you restore it or nothing else is left.");
                    }
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
            ImGui.PopID();
        }
        if (plan.Unrouted.Length > 0)
            Label("Not routed (zone unknown): " + string.Join(", ", plan.Unrouted.Select(stop => stop.Name)));
        if (local && skipped.Length > 0) {
            Label("Skipped: " + string.Join(", ", skipped.Select(stop => stop.Name)));
            if (ImGui.SmallButton("Restore skipped")) QueueUiAction(RestoreSkippedHuntRoute);
        }
        ImGui.TextDisabled("Prices with ~ are estimates. Prices from your Teleport list replace them.");
    }

    private static bool BeginHuntRouteRows(bool local) {
        if (!local) return BeginHuntRows("Route rows", false);
        if (!ImGui.BeginTable("Route rows", 4, ImGuiTableFlags.SizingFixedFit)) return false;
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 10);
        ImGui.TableSetupColumn("Map", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        ImGui.TableSetupColumn("Skip", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Skip").X + ImGui.GetStyle().FramePadding.X * 2);
        return true;
    }

    private static string HuntRouteFareText(RouteLeg leg) => leg.Fare switch {
        RouteFare.Here => "Fly",
        RouteFare.Free => "Free",
        RouteFare.Quote => $"{leg.Gil:N0} gil",
        RouteFare.Estimate => $"~{leg.Gil:N0} gil",
        _ => "? gil",
    };

    private static string? HuntRouteFareTip(RouteLeg leg) {
        string to = leg.Entry is { Name.Length: > 0 } entry ? $"Teleport to {entry.Name}" : "Teleport";
        return leg.Fare switch {
            RouteFare.Quote => $"{to}. Price from your Teleport list.",
            RouteFare.Free => $"{to}. Free destination.",
            RouteFare.Estimate => $"{to}. Estimated from the game's teleport formula.",
            RouteFare.Unknown => $"{to}. No price estimate for this zone.",
            _ => null,
        };
    }

    // Framework thread (QueueUiAction). The same map call as the other Hunts tab flags.
    private bool FlagHuntRouteLeg(RouteLeg leg) {
        var map = dataManager.GetExcelSheet<Map>().GetRowOrDefault(leg.Stop.MapId);
        if (!clientState.IsLoggedIn || map is not { SizeFactor: > 0 } || map.Value.TerritoryType.RowId != leg.Stop.TerritoryId) return false;
        RoutePoint? player = null;
        if (clientState.MapId == leg.Stop.MapId && objects.LocalPlayer?.Position is { } position && float.IsFinite(position.X) && float.IsFinite(position.Z)) {
            var mapped = MapUtil.WorldToMap(new Vector2(position.X, position.Z), map.Value);
            player = new(mapped.X, mapped.Y);
        }
        if (leg.FlagPoint(clientState.MapId, player) is not { } point || !HuntSpawnFile.MapCoordinate(point)) {
            // Reviewer C1: never do nothing silently. Only a target with no points in a zone with no aetheryte gets here.
            chatGui.Print($"{leg.Stop.Name}: no known spawn point or aetheryte in {leg.Stop.Zone}. Search the zone.", "Gillions");
            return false;
        }
        return huntMapGui.OpenMapWithMapLink(new MapLinkPayload(leg.Stop.TerritoryId, leg.Stop.MapId, (float)point.X, (float)point.Y));
    }
}
#endif
