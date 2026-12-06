#if GILLIONS_TEST_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Utility;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

// Hunt routing phase 1 (12-06, Testing only). Shows a suggested route in the Hunts tab and logs Teleport-list
// prices against the formula to the sync journal. Nothing here acts on its own: no flag, teleport or upload
// happens without the player's click, and nothing new is sent to Gillions.
// Threading: the framework thread copies plain values (bill rows, territory, map, position, the session's
// Teleport-list prices) and starts a worker. Game sheets are read on the worker (Lumina reads are thread-safe;
// LUMINA-THREAD-SAFETY-0121). The plan is applied back on the framework thread, as TickWatchedFates does.
internal sealed record HuntRouteGeography(TeleportFares Fares, RouteAetheryte[] Aetherytes, HuntSpawnFile? Spawns);
internal sealed record HuntRouteCapture(HuntTabBillRow[] Rows, uint Territory, uint Map, Vector3? Position, uint FreeAetheryte,
    uint[] Favoured, Dictionary<(uint From, uint Aetheryte), uint> Quotes);

public sealed partial class Plugin {
    internal const int HuntRouteQuoteLimit = 4096;
    private Task<HuntRouteGeography>? huntRouteGeography;
    private (string Signature, Task<HuntRoutePlan> Task)? huntRouteRequest;
    private string huntRouteSignature = "";
    private volatile HuntRoutePlan huntRoutePlan = HuntRoutePlan.Empty;
    // Teleport-list prices seen this session, per character: (from territory, aetheryte) -> gil. RAM only.
    private readonly Dictionary<(uint From, uint Aetheryte), uint> huntRouteQuotes = [];
    private readonly HashSet<(uint From, uint Aetheryte, uint Gil)> huntRouteLogged = [];
    private int huntRouteQuoteVersion;
    private ulong huntRouteCharacter;
    private DateTime huntRouteQuotesAt;
    private long huntRouteNextCheck;

    private void TickHuntRoute(DateTime now) {
        long tick = Environment.TickCount64;
        bool tabOpen = tick < Volatile.Read(ref huntTabRequestedUntil);
        if (huntRouteGeography is null) {
            // Built on first use, not at load: when the Hunts tab is drawn or the travel reader has Teleport-list prices.
            if (!tabOpen && travelLocal.Current(activeRetainerCharacterContentId, now) is not { Destinations.Length: > 0 }) return;
            huntRouteGeography = Task.Run(BuildHuntRouteGeography);
        }
        if (!huntRouteGeography.IsCompleted) return;
        var geography = huntRouteGeography.GetAwaiter().GetResult();
        RecordHuntRouteQuotes(geography, now);
        if (huntRouteRequest is { } request) {
            if (!request.Task.IsCompleted) return;
            huntRouteRequest = null;
            var plan = request.Task.GetAwaiter().GetResult();
            if (request.Signature == huntRouteSignature) huntRoutePlan = plan;
        }
        // Plans only while the Hunts tab is drawn; the journal lines above do not depend on it.
        if (!tabOpen || tick < huntRouteNextCheck) return;
        huntRouteNextCheck = tick + 500; // a changed bill, zone or price shows within half a second
        var capture = CaptureHuntRoute();
        if (capture is null) {
            huntRouteSignature = "";
            huntRoutePlan = HuntRoutePlan.Empty;
            return;
        }
        var signature = HuntRouteSignature(capture);
        if (signature == huntRouteSignature) return;
        huntRouteSignature = signature;
        var copied = capture with { Quotes = new(huntRouteQuotes) }; // the worker gets its own copy
        huntRouteRequest = (signature, Task.Run(() => HuntRoutePlanner.Plan(HuntRouteInputFrom(geography, copied))));
    }

    // Framework thread: plain copies only. The route never re-plans on movement alone (design section 3), so
    // the position is not in the signature; it is the starting point of the next plan.
    private HuntRouteCapture? CaptureHuntRoute() {
        var bills = huntLocal.TabBills;
        if (!clientState.IsLoggedIn || !playerState.IsLoaded || Environment.TickCount64 >= bills.ExpiresAt || bills.Rows.Length == 0
            || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
            || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]) return null;
        var position = objects.LocalPlayer?.Position;
        var favourites = playerState.FavoriteAetherytes;
        var favoured = new uint[favourites.Count];
        for (int i = 0; i < favoured.Length; i++) favoured[i] = favourites[i].RowId;
        return new(bills.Rows, clientState.TerritoryType, clientState.MapId,
            position is { } p && float.IsFinite(p.X) && float.IsFinite(p.Z) ? p : null,
            playerState.FreeAetheryte.RowId, favoured, huntRouteQuotes);
    }

    private string HuntRouteSignature(HuntRouteCapture capture) {
        var text = new StringBuilder().Append(capture.Territory).Append('|').Append(capture.Map).Append('|')
            .Append(capture.FreeAetheryte).Append('|').AppendJoin(',', capture.Favoured.Order()).Append('|')
            .Append(huntRouteQuoteVersion).Append('|');
        foreach (var row in capture.Rows.OrderBy(row => row.Target.Key, StringComparer.Ordinal))
            text.Append(row.Target.Key).Append(':').Append(row.Target.Current).Append('/').Append(row.Target.Required).Append(';');
        return text.ToString();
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
                Fare = new((int)observation.TerritoryId, (int)destination.TerritoryId, (int)destination.AetheryteId, (int)quote, estimate, adjusted,
                    destination.Free == true ? JournalDiscount.Free : destination.Favored == true ? JournalDiscount.Favoured : JournalDiscount.None),
            });
        }
    }

    private void DrawHuntRoute(HuntTabBills bills, long tick) {
        var plan = huntRoutePlan;
        if (tick >= bills.ExpiresAt || bills.Rows.Length == 0 || plan.Legs.Length + plan.Unrouted.Length == 0) return;
        DrawHuntTabHeading("Suggested route");
        string unpriced = plan.UnknownFares > 0 ? $" and {plan.UnknownFares} unpriced" : "";
        Label($"{plan.Legs.Length} {(plan.Legs.Length == 1 ? "stop" : "stops")} · about {plan.Gil:N0} gil in teleports{unpriced} · about {Math.Max(1, (int)Math.Ceiling(plan.Seconds / 60))} min");
        if (plan.Legs.Length > 0) {
            var next = plan.Legs[0];
            if (ImGui.Button($"Flag next: {next.Stop.Name}##Flag next")) QueueUiAction(() => FlagHuntRouteLeg(next));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Puts a flag on your map. Nothing else happens on its own.");
        }
        int number = 0;
        for (int index = 0; index < plan.Groups.Length; index++) {
            var group = plan.Groups[index];
            ImGui.PushID(index);
            Label($"{group.Label} · {group.Gil:N0} gil");
            if (BeginHuntRows("Route rows", false)) {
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
                    if (DrawFlagButton(false)) QueueUiAction(() => FlagHuntRouteLeg(leg));
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
            ImGui.PopID();
        }
        if (plan.Unrouted.Length > 0)
            Label("Not routed (zone unknown): " + string.Join(", ", plan.Unrouted.Select(stop => stop.Name)));
        ImGui.TextDisabled("Prices with ~ are estimates. Prices from your Teleport list replace them.");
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
    private void FlagHuntRouteLeg(RouteLeg leg) {
        var map = dataManager.GetExcelSheet<Map>().GetRowOrDefault(leg.Stop.MapId);
        if (!clientState.IsLoggedIn || map is not { SizeFactor: > 0 } || map.Value.TerritoryType.RowId != leg.Stop.TerritoryId) return;
        RoutePoint? player = null;
        if (clientState.MapId == leg.Stop.MapId && objects.LocalPlayer?.Position is { } position && float.IsFinite(position.X) && float.IsFinite(position.Z)) {
            var mapped = MapUtil.WorldToMap(new Vector2(position.X, position.Z), map.Value);
            player = new(mapped.X, mapped.Y);
        }
        if (leg.FlagPoint(clientState.MapId, player) is not { } point || !HuntSpawnFile.MapCoordinate(point)) return;
        huntMapGui.OpenMapWithMapLink(new MapLinkPayload(leg.Stop.TerritoryId, leg.Stop.MapId, (float)point.X, (float)point.Y));
    }
}
#endif
