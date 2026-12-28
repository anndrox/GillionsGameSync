#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_HUNT_ROUTE_TESTS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace GillionsGameSync;

// Hunt routing phase 1 (12-06; handoffs/plugin/DESIGN-LOCAL-HUNT-ROUTING-20261205.md, section 6).
// A suggested route for the open Hunt bills, shown in the Hunts tab. This file is pure: no game,
// Dalamud, network or configuration types, so the tests link it directly. Nothing here acts on
// its own. The only action in phase 1 is the player's "Flag next" click.

internal readonly record struct RoutePoint(double X, double Y) {
    internal double To(RoutePoint other) => double.Hypot(X - other.X, Y - other.Y);
}

internal sealed record HuntSpawnTarget(uint MapId, RoutePoint[] Points);
internal sealed record HuntSpawnFate(uint MapId, RoutePoint Area);

// The community spawn points shipped with the plugin (scripts/make-hunt-spawn-points.py, from the Site's pinned copy). Points are
// map coordinates. Stable 1.0.31.25 / Testing 0.0.129.8 (PC credits review 12-24, PP 12-24): two files, each licensed on its own.
// Teamcraft's points are built into the DLL (data/hunt-spawn-points-v1.json); the Console Games Wiki tables are a file of their
// own beside the DLL in the release ZIP (data/hunt-spawn-points-wiki-v1.json, with HUNT-POINTS-WIKI-LICENSE.txt). The wiki file
// may be left out: missing, damaged or overlapping, it is not used and every other point still is (Join).
internal sealed class HuntSpawnFile {
    internal const string ResourceName = "GillionsGameSync.HuntSpawnPoints.json";
    internal const string WikiFileName = "hunt-spawn-points-wiki-v1.json";
    internal const int MaximumFileBytes = 4 * 1024 * 1024;
    internal const int MaximumPointsPerTarget = 1024;
    internal IReadOnlyDictionary<uint, HuntSpawnTarget> Targets { get; }
    internal IReadOnlyDictionary<uint, HuntSpawnFate> Fates { get; }

    private HuntSpawnFile(IReadOnlyDictionary<uint, HuntSpawnTarget> targets, IReadOnlyDictionary<uint, HuntSpawnFate> fates) {
        Targets = targets;
        Fates = fates;
    }

    // 0.0.129.6 (#1382, PP 12-14): a map coordinate runs from 1 to 1 + 41 x 100 / SizeFactor of its map: 42 at scale 100,
    // 44.2 at scale 95 (Heavensward). Where the map is known the check uses its own SizeFactor; the file and the planner,
    // which hold no SizeFactor, use the widest game map (scale 95), and the flag is checked again against its own map.
    internal const ushort WidestSizeFactor = 95;
    internal static double MaximumCoordinate(ushort sizeFactor) => 1 + 4100.0 / sizeFactor;

    internal static bool MapCoordinate(RoutePoint point) => MapCoordinate(point, WidestSizeFactor);

    internal static bool MapCoordinate(RoutePoint point, ushort sizeFactor) {
        if (sizeFactor == 0) return false;
        double maximum = MaximumCoordinate(sizeFactor);
        return double.IsFinite(point.X) && double.IsFinite(point.Y) && point.X >= 1 && point.X <= maximum && point.Y >= 1 && point.Y <= maximum;
    }

    // Strict: any shape error refuses the whole file, and the planner then routes by zone only.
    internal static HuntSpawnFile? Parse(ReadOnlyMemory<byte> bytes) {
        try {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 1) return null;
            var targets = new Dictionary<uint, HuntSpawnTarget>();
            foreach (var property in root.GetProperty("targets").EnumerateObject()) {
                var value = property.Value;
                if (!Id(property.Name, out var id) || value.GetArrayLength() != 2) return null;
                var map = value[0].GetUInt32();
                var flat = value[1];
                int length = flat.GetArrayLength();
                if (map is 0 or > 65535 || length == 0 || length % 2 != 0 || length > 2 * MaximumPointsPerTarget) return null;
                var points = new RoutePoint[length / 2];
                for (int i = 0; i < points.Length; i++) {
                    points[i] = new(flat[2 * i].GetDouble(), flat[2 * i + 1].GetDouble());
                    if (!MapCoordinate(points[i])) return null;
                }
                targets[id] = new(map, points);
            }
            var fates = new Dictionary<uint, HuntSpawnFate>();
            foreach (var property in root.GetProperty("fates").EnumerateObject()) {
                var value = property.Value;
                if (!Id(property.Name, out var id) || value.GetArrayLength() != 3) return null;
                var map = value[0].GetUInt32();
                var area = new RoutePoint(value[1].GetDouble(), value[2].GetDouble());
                if (map is 0 or > 65535 || !MapCoordinate(area)) return null;
                fates[id] = new(map, area);
            }
            return targets.Count > 0 ? new(targets, fates) : null;
        } catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException
            or KeyNotFoundException or IndexOutOfRangeException or ArgumentException) {
            return null;
        }
    }

    // The wiki file beside the plugin's DLL; null and the reason when it is missing, too large, unreadable or malformed.
    internal static HuntSpawnFile? ReadWiki(string? directory, out string state) {
        try {
            if (string.IsNullOrEmpty(directory)) { state = "missing"; return null; }
            var info = new System.IO.FileInfo(System.IO.Path.Combine(directory, WikiFileName));
            if (!info.Exists) { state = "missing"; return null; }
            if (info.Length is 0 or > MaximumFileBytes) { state = "damaged"; return null; }
            var file = Parse(System.IO.File.ReadAllBytes(info.FullName));
            state = file is null ? "damaged" : "read";
            return file;
        } catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or NotSupportedException) {
            state = "damaged";
            return null;
        }
    }

    // The built-in file joined with the wiki file. Without a usable wiki file (null, or a target or FATE in both: a build error),
    // the built-in file alone; without a built-in file, the wiki file alone; neither, null (the planner routes by zone only).
    internal static HuntSpawnFile? Join(HuntSpawnFile? main, HuntSpawnFile? wiki, out string state) {
        if (wiki is null) { state = "not used"; return main; }
        if (main is null) { state = "alone"; return wiki; }
        if (wiki.Targets.Keys.Any(main.Targets.ContainsKey) || wiki.Fates.Keys.Any(main.Fates.ContainsKey)) { state = "overlaps, not used"; return main; }
        // In ascending id order, as Parse reads one file (the generator writes ids ascending): the planner's ties then fall as
        // they did with 1.0.31.24's single file.
        // No lambda here: a cached delegate would add a static constructor (tests/release-b-cctor-test.ps1).
        var targetIds = main.Targets.Keys.Concat(wiki.Targets.Keys).ToArray();
        Array.Sort(targetIds);
        var targets = new Dictionary<uint, HuntSpawnTarget>();
        foreach (var id in targetIds) targets[id] = main.Targets.TryGetValue(id, out var target) ? target : wiki.Targets[id];
        var fateIds = main.Fates.Keys.Concat(wiki.Fates.Keys).ToArray();
        Array.Sort(fateIds);
        var fates = new Dictionary<uint, HuntSpawnFate>();
        foreach (var id in fateIds) fates[id] = main.Fates.TryGetValue(id, out var fate) ? fate : wiki.Fates[id];
        state = "used";
        return new(targets, fates);
    }

    private static bool Id(string text, out uint id) =>
        uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0 && id.ToString(CultureInfo.InvariantCulture) == text;
}

// TerritoryTypeTelepo row (X, Y, Expansion, Relay) and TelepoRelay leg, read from the game sheets.
internal readonly record struct TelepoPlace(double X, double Y, int Expansion, int Relay);
internal readonly record struct TelepoRelayLeg(uint EnterTerritory, uint ExitTerritory, int Cost);

// The standard teleport fare: the Site's port of the game's formula (hunt-travel-model.mjs standardHuntFare,
// release 492702fe), with no favourite, free, Free Company or ticket modifier. An estimate, not a charge.
internal sealed class TeleportFares(IReadOnlyDictionary<uint, TelepoPlace> places, IReadOnlyDictionary<int, TelepoRelayLeg[]> relays) {
    internal int Territories => places.Count;

    internal static bool Valid(TelepoPlace place) => double.IsFinite(place.X) && double.IsFinite(place.Y)
        && place.Expansion >= 0 && place.Relay >= 0 && (place.X != 0 || place.Y != 0);

    private static double Raw(TelepoPlace a, TelepoPlace b) =>
        100 + double.Hypot(a.X - b.X, a.Y - b.Y) * Math.Max(1000, a.Expansion + b.Expansion + 600) / 5000;

    private bool Place(uint territory, out TelepoPlace place) => places.TryGetValue(territory, out place) && Valid(place);

    internal int? Standard(uint fromTerritory, uint toTerritory) {
        if (!Place(fromTerritory, out var a) || !Place(toTerritory, out var b)) return null;
        double gil;
        if (a.Relay == b.Relay) gil = Raw(a, b);
        else {
            if (!relays.TryGetValue(a.Relay, out var legs) || b.Relay >= legs.Length) return null;
            var relay = legs[b.Relay];
            if (relay.Cost < 0 || !Place(relay.EnterTerritory, out var enter) || !Place(relay.ExitTerritory, out var exit)) return null;
            gil = Raw(a, enter) + relay.Cost + Raw(exit, b);
        }
        return double.IsFinite(gil) ? (int)Math.Floor(gil > 1000 ? 1000 + (gil - 1000) / 2 : gil) : null;
    }

    // The planner's region: the TerritoryTypeTelepo relay plane and expansion.
    internal (int Relay, int Expansion)? Region(uint territory) => Place(territory, out var place) ? (place.Relay, place.Expansion) : null;
}

internal enum RouteFare : byte { Here, Quote, Free, Estimate, Unknown }

// One open bill target. Points are its spawn points (or its FATE area) on MapId; empty when none are known.
// Keys (0.0.123): every open bill key that shares this stop (two bills, one mob, one map), Key first; null means Key alone.
internal sealed record RouteStop(string Key, uint TargetId, string Name, string Zone, uint TerritoryId, uint MapId,
    RoutePoint[] Points, bool FateArea, string[]? Keys = null);
internal sealed record RouteAetheryte(uint Id, uint TerritoryId, uint MapId, RoutePoint Position, string Name);
internal sealed record RouteStart(uint TerritoryId, uint MapId, RoutePoint? Position);
internal sealed record HuntRouteInput(RouteStart Start, RouteStop[] Stops, IReadOnlyList<RouteAetheryte> Aetherytes,
    TeleportFares Fares, uint FreeAetheryte, IReadOnlySet<uint> Favoured,
    IReadOnlyDictionary<(uint From, uint Aetheryte), uint> Quotes, // prices seen in the Teleport list this session
    IReadOnlyDictionary<uint, string> RegionNames);

// Fallback: the zone's best entry aetheryte, on every leg in the zone (also "Here" and later legs, whose Entry is null).
internal sealed record RouteLeg(RouteStop Stop, int Group, RouteAetheryte? Entry, RouteFare Fare, int? Gil, double Seconds,
    RouteAetheryte? Fallback = null) {
    // Where "Flag next" puts the flag. 0.0.129.6 (#1382, PP 12-14): the anchor of a spawn area (HuntSpawnArea, the Site's
    // own rule), never a single raw point: on the target's map the area whose anchor is nearest the player, elsewhere the
    // area the Site picks (most points). A target with no known points gets the zone's aetheryte, or no flag when the
    // zone has none.
    internal RoutePoint? FlagPoint(uint playerMap, RoutePoint? player) {
        if (Stop.Points.Length == 0) return (Entry ?? Fallback)?.Position;
        return HuntSpawnArea.Choose(Stop.Points, playerMap == Stop.MapId ? player : null);
    }

    // #1382: the same point with its reason, as the route report names it.
    internal RouteShownPoint? Shown(uint playerMap, RoutePoint? player) => FlagPoint(playerMap, player) is { } point
        ? new(point, Stop.Points.Length == 0 ? RoutePointWhy.Aetheryte : Stop.FateArea ? RoutePointWhy.Fate : RoutePointWhy.Area) : null;
}

internal enum RoutePointWhy : byte { Area, Fate, Aetheryte }
internal sealed record RouteShownPoint(RoutePoint Point, RoutePointWhy Why);

// #1382: the point the report names for the current target: always one of the target's own (RouteLeg.Shown), never a position
// this PC read. The page should show the place the game flags, and the flag stays where it was put. So once a flag was put for
// the target, its point holds until the next flag or another target; before that each new plan sets it. Sending the held plan
// again never moves it. Framework thread.
internal sealed class HuntRouteShownFlag {
    private string? target;
    private RouteShownPoint? point;
    private bool flagged;

    internal void Planned(string? key, RouteShownPoint? fresh) {
        if (flagged && key == target) return;
        (target, point, flagged) = (key, fresh, false);
    }
    internal void Flagged(string key, RouteShownPoint? at) => (target, point, flagged) = (key, at, true);
    internal RouteShownPoint? For(string key) => key == target ? point : null;
    internal void Clear() => (target, point, flagged) = (null, null, false);
}
// 0.0.127.1 (owner 12-08: a bill row's flag must put a flag on the map): a bill target's own spawn points with no route leg
// (bill order, or a target the planner left out). The same points a route stop gets (HuntRouteInputFrom): a hunt FATE
// target's FATE area, else the target's points, each only when the file's map is the bill's map. Flagged like "Flag next"
// without an entry aetheryte: the point nearest the player when on that map, else the middle of the points (Medoid).
internal static class HuntBillSpawn {
    internal static (RoutePoint[] Points, bool FateArea) Points(HuntSpawnFile? spawns, uint targetId, uint mapId, uint fateId) {
        if (spawns is null || targetId == 0 || mapId == 0) return ([], false);
        if (fateId != 0 && spawns.Fates.GetValueOrDefault(fateId) is { } fate && fate.MapId == mapId) return ([fate.Area], true);
        if (spawns.Targets.GetValueOrDefault(targetId) is { } target && target.MapId == mapId) return (target.Points, false);
        return ([], false);
    }

    internal static RoutePoint? Point(HuntSpawnFile? spawns, uint targetId, uint mapId, uint fateId, uint playerMap, RoutePoint? player) {
        var points = Points(spawns, targetId, mapId, fateId).Points;
        if (points.Length == 0) return null;
        var point = HuntSpawnArea.Choose(points, playerMap == mapId ? player : null);
        return point is { } chosen && HuntSpawnFile.MapCoordinate(chosen) ? chosen : null;
    }
}

// 0.0.129.6 (#1382, PP 12-14): the Site's spawn areas (apps/web/src/hunt-area-model.mjs, model hunt-primary-radius-v2,
// Site bb65444b), so the game's flag and the website's point come from one rule. Points closer than 1.5 map units are
// linked into areas (connected components). Each area's anchor is its medoid, a real recorded point. Areas are ordered as
// the Site orders them: most points, then the smallest mean squared distance to the anchor, then the anchor's X, then Y.
// The flag goes to an area's anchor: the area whose anchor is nearest the player while on the map, else the first area.
internal static class HuntSpawnArea {
    internal const double LinkDistance = 1.5;

    internal sealed record Area(RoutePoint Anchor, int Count, double Compactness);

    internal static Area[] Areas(RoutePoint[] points) {
        // The Site's valid filter (0-100, finite), exact duplicates dropped, sorted by X then Y.
        var sorted = points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X is >= 0 and <= 100 && p.Y is >= 0 and <= 100)
            .Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        var remaining = new List<RoutePoint>(sorted);
        var areas = new List<Area>();
        while (remaining.Count > 0) {
            var group = new List<RoutePoint> { remaining[0] };
            remaining.RemoveAt(0);
            for (int i = 0; i < group.Count; i++)
                for (int j = 0; j < remaining.Count; j++)
                    if (group[i].To(remaining[j]) <= LinkDistance) { group.Add(remaining[j]); remaining.RemoveAt(j); j--; }
            group = [.. group.OrderBy(p => p.X).ThenBy(p => p.Y)];
            var anchor = group[0];
            double best = double.PositiveInfinity;
            foreach (var point in group) {
                double total = 0;
                foreach (var other in group) total += point.To(other);
                total = Math.Floor(total * 1e9 + 0.5) / 1e9; // JavaScript Math.round, as the Site rounds
                if (total < best) { best = total; anchor = point; }
            }
            var spread = group.Select(p => anchor.To(p)).OrderBy(d => d).ToArray();
            double squares = 0;
            foreach (var d in spread) squares += d * d;
            areas.Add(new(anchor, group.Count, squares / group.Count));
        }
        return [.. areas.OrderByDescending(a => a.Count).ThenBy(a => a.Compactness).ThenBy(a => a.Anchor.X).ThenBy(a => a.Anchor.Y)];
    }

    // The areas of one list of points, worked out once: up to several milliseconds for the longest lists. The planner's worker asks
    // first (HuntRouteInputFrom), so the framework thread only looks them up. A list of points is never changed.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoutePoint[], Area[]> Known = new();
    internal static Area[] Of(RoutePoint[] points) => Known.GetValue(points, Areas);

    // Null when no point is valid. A tie in distance keeps the Site's order.
    internal static RoutePoint? Choose(RoutePoint[] points, RoutePoint? player) {
        var areas = Of(points);
        if (areas.Length == 0) return null;
        return player is { } from ? areas.MinBy(a => a.Anchor.To(from))!.Anchor : areas[0].Anchor;
    }
}

internal sealed record RouteGroup(string Label, int Gil, int Stops);
// Score is the planner's own total, used to compare plans (phase 2 hysteresis): 0.0.128.3, the route as travelled
// (cheapest teleport from each zone in turn), in gil plus 10 per second; region changes no longer count.
internal sealed record HuntRoutePlan(RouteLeg[] Legs, RouteGroup[] Groups, RouteStop[] Unrouted, int Gil, int UnknownFares,
    double Seconds, bool Exact, double Score = 0) {
    internal static readonly HuntRoutePlan Empty = new([], [], [], 0, 0, 0, true);
}

internal static class HuntRoutePlanner {
    // Design section 2: 1 map unit = 50 yalms, flying ~20 yalms/s, ~18 s per teleport, 10 gil per second. Section 3: exact
    // in-zone orders up to 12 stops. 0.0.128.3: zones go cheapest teleport first (PlanAll); the region-change weight and the
    // exact zone and region orders are gone.
    internal const double SecondsPerMapUnit = 2.5;
    internal const double TeleportSeconds = 18;
    internal const double GilPerSecond = 10;
    internal const int UnknownFareGil = 1000; // scoring only, when no formula row prices a leg
    internal const int ExactStops = 12, MaximumStops = 128;
    internal static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(50);

    internal static RoutePoint Medoid(RoutePoint[] points) {
        if (points.Length <= 2) return points[0];
        var best = points[0];
        double bestSum = double.MaxValue;
        foreach (var candidate in points) {
            double sum = 0;
            foreach (var other in points) sum += candidate.To(other);
            if (sum < bestSum) { bestSum = sum; best = candidate; }
        }
        return best;
    }

    private sealed class Deadline(TimeSpan budget) {
        private readonly long end = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        internal bool Passed => Stopwatch.GetTimestamp() > end;
    }

    private sealed record Zone(int Index, uint TerritoryId, uint MapId, RouteStop[] Stops, RoutePoint?[] Anchors,
        RouteAetheryte[] Entries, string RegionName);
    private sealed record Visit(double Cost, RouteAetheryte? Entry, RouteFare Fare, int? Gil, double Seconds, int[] Order);

    internal static HuntRoutePlan Plan(HuntRouteInput input) => Plan(input, Budget);

    // Phase 2: the best route that starts with one given stop (the target being followed, or a pinned one).
    // The first stop is planned alone from the start; the rest from that stop's middle point. Null when it is not routable.
    // 0.0.128.3 (Reviewer 1, #107): the page shows this plan while the target is kept, so the rows after it are ordered and
    // priced from where the player stands (the rest planned from the start, Plan), as the fresh plan's are. Its gil and score
    // stay the trip as travelled (the target, then the rest from that stop's middle point), so the follower still compares
    // a kept trip with a fresh one.
    internal static HuntRoutePlan? PlanFrom(HuntRouteInput input, string firstKey, TimeSpan budget) {
        var first = input.Stops.FirstOrDefault(stop => stop.Key == firstKey);
        if (first is null) return null;
        var head = Plan(input with { Stops = [first] }, budget / 2);
        if (head.Legs.Length != 1) return null;
        var after = first.Points.Length > 0 ? Medoid(first.Points) : head.Legs[0].Entry?.Position;
        var others = input.Stops.Where(stop => stop.Key != firstKey).ToArray();
        var travelled = Plan(input with { Start = new(first.TerritoryId, first.MapId, after), Stops = others }, budget / 4);
        var shown = Plan(input with { Stops = others }, budget / 4);
        return Join(head, shown) with { Gil = head.Gil + travelled.Gil, Score = head.Score + travelled.Score };
    }

    // 0.0.125 (owner 12-06: "it told me to go to another zone rather than kill what is currently in the zone"): the open
    // targets on the player's own map come first, from where the player stands; the rest is planned from the last of them.
    // Until 0.0.128.3, PlanAll visited each teleport region once, as one block, and the player's zone was "Here" only when its
    // whole region went first, so a far region of its own could be put ahead of the targets the player stood among.
    // Another floor (same territory, another map) is not "here". Each part is the unchanged planner (PlanAll).
    internal static HuntRoutePlan Plan(HuntRouteInput input, TimeSpan budget) {
        var here = input.Stops.Where(stop => OnPlayerMap(stop, input.Start)).Select(stop => stop.Key).ToHashSet(StringComparer.Ordinal);
        if (here.Count == 0 || here.Count == input.Stops.Length) return PlanAll(input, budget);
        // One budget for the whole plan, as before the split (CI 12-06: two 25 ms halves missed "exact" on a cold runner):
        // the head is a few stops on one map and takes what it needs; the rest gets what is left.
        var started = Stopwatch.GetTimestamp();
        var head = PlanAll(input with { Stops = input.Stops.Where(stop => here.Contains(stop.Key)).ToArray() }, budget);
        if (head.Legs.Length == 0) return PlanAll(input, budget); // the player's zone is not routable: plan as before
        var last = head.Legs[^1].Stop;
        var left = budget - Stopwatch.GetElapsedTime(started);
        var rest = PlanAll(input with { Start = input.Start with { Position = last.Points.Length > 0 ? Medoid(last.Points) : input.Start.Position },
            Stops = input.Stops.Where(stop => !here.Contains(stop.Key)).ToArray() }, left > TimeSpan.Zero ? left : TimeSpan.Zero);
        return Join(head, rest);
    }

    internal static bool OnPlayerMap(RouteStop stop, RouteStart start) =>
        stop.TerritoryId != 0 && stop.TerritoryId == start.TerritoryId && stop.MapId == start.MapId;

    // One plan from a head and the rest planned after it (PlanFrom, Plan): groups with the same label meet as one.
    private static HuntRoutePlan Join(HuntRoutePlan head, HuntRoutePlan rest) {
        bool join = rest.Groups.Length > 0 && rest.Groups[0].Label == head.Groups[0].Label;
        int offset = join ? 0 : 1;
        var legs = head.Legs.Concat(rest.Legs.Select(leg => leg with { Group = leg.Group + offset })).ToArray();
        var groups = join
            ? [head.Groups[0] with { Gil = head.Groups[0].Gil + rest.Groups[0].Gil, Stops = head.Groups[0].Stops + rest.Groups[0].Stops }, .. rest.Groups.Skip(1)]
            : head.Groups.Concat(rest.Groups).ToArray();
        return new(legs, groups, [.. head.Unrouted, .. rest.Unrouted], head.Gil + rest.Gil, head.UnknownFares + rest.UnknownFares,
            head.Seconds + rest.Seconds, head.Exact && rest.Exact, head.Score + rest.Score);
    }

    // Every open stop, zone by zone, cheapest teleport first (0.0.128.3). Plan calls it for the player's map and for the rest.
    // Internal for the tests: the planner without 0.0.125's own-map split.
    internal static HuntRoutePlan PlanAll(HuntRouteInput input, TimeSpan budget) {
        var deadline = new Deadline(budget);
        var routable = new List<RouteStop>();
        var unrouted = new List<RouteStop>();
        foreach (var stop in input.Stops.OrderBy(stop => stop.Key, StringComparer.Ordinal).Take(MaximumStops))
            (stop.TerritoryId != 0 && stop.MapId != 0 && input.Fares.Region(stop.TerritoryId) is not null ? routable : unrouted).Add(stop);
        if (routable.Count == 0) return HuntRoutePlan.Empty with { Unrouted = [.. unrouted] };
        var zones = routable.GroupBy(stop => (stop.TerritoryId, stop.MapId)).OrderBy(group => group.Key.TerritoryId).ThenBy(group => group.Key.MapId)
            .Select((group, index) => {
                var stops = group.ToArray();
                return new Zone(index, group.Key.TerritoryId, group.Key.MapId, stops,
                    stops.Select(stop => stop.Points.Length > 0 ? Medoid(stop.Points) : (RoutePoint?)null).ToArray(),
                    input.Aetherytes.Where(a => a.TerritoryId == group.Key.TerritoryId && a.MapId == group.Key.MapId
                        && HuntSpawnFile.MapCoordinate(a.Position)).OrderBy(a => a.Id).ToArray(),
                    input.RegionNames.GetValueOrDefault(group.Key.TerritoryId, ""));
            }).ToArray();
        var origin = input.Start.TerritoryId;
        var visits = new Dictionary<(uint From, bool Start, int Zone), Visit>();
        var paths = new Dictionary<(int Zone, uint Entry, bool Here), (int[] Order, double Distance)>();
        bool exact = true;

        (int[] Order, double Distance) ZonePath(Zone zone, RoutePoint? from, uint entryId, bool here) {
            if (paths.TryGetValue((zone.Index, entryId, here), out var cached)) return cached;
            var result = OpenPath(from, zone.Anchors, deadline, ref exact);
            paths[(zone.Index, entryId, here)] = result;
            return result;
        }

        (RouteFare Fare, int? Gil) Price(uint from, RouteAetheryte? entry, uint territory) {
            if (entry is not null && input.Quotes.TryGetValue((from, entry.Id), out var quoted))
                return (RouteFare.Quote, (int)quoted);
            if (entry is not null && entry.Id == input.FreeAetheryte) return (RouteFare.Free, 0);
            if (input.Fares.Standard(from, territory) is not { } gil) return (RouteFare.Unknown, null);
            return (RouteFare.Estimate, entry is not null && input.Favoured.Contains(entry.Id) ? gil / 2 : gil);
        }

        Visit ZoneVisit(uint from, bool start, Zone zone) {
            if (visits.TryGetValue((from, start, zone.Index), out var cached)) return cached;
            Visit? best = null;
            void Consider(Visit visit) {
                if (best is null || visit.Cost < best.Cost - 1e-9) best = visit;
            }
            if (start && input.Start.TerritoryId == zone.TerritoryId && input.Start.MapId == zone.MapId) {
                var (order, distance) = ZonePath(zone, input.Start.Position, 0, true);
                double seconds = distance * SecondsPerMapUnit;
                Consider(new(GilPerSecond * seconds, null, RouteFare.Here, 0, seconds, order));
            }
            foreach (var entry in zone.Entries) {
                var (fare, gil) = Price(from, entry, zone.TerritoryId);
                var (order, distance) = ZonePath(zone, entry.Position, entry.Id, false);
                double seconds = TeleportSeconds + distance * SecondsPerMapUnit;
                Consider(new((gil ?? UnknownFareGil) + GilPerSecond * seconds, entry, fare, gil, seconds, order));
            }
            if (zone.Entries.Length == 0) {
                var (fare, gil) = Price(from, null, zone.TerritoryId);
                var (order, distance) = ZonePath(zone, null, 0, false);
                double seconds = TeleportSeconds + distance * SecondsPerMapUnit;
                Consider(new((gil ?? UnknownFareGil) + GilPerSecond * seconds, null, fare, gil, seconds, order));
            }
            visits[(from, start, zone.Index)] = best!;
            return best!;
        }

        // 0.0.128.3 (owner 12-11, Forgejo #1274, "Cheapest from here"): zones in the order of their teleport fare from where
        // the player stands, cheapest first. The player's own map comes first (by air), then priced zones (a free teleport
        // is 0), then zones with no fare. Equal fares go by zone name, then territory and map. Travel time and region
        // changes no longer order zones; inside a zone the targets keep the shortest flying order (ZonePath). The plugin
        // plans again after every teleport (the player's territory and map are in the plan's signature), so the list
        // re-sorts from the new zone.
        IEnumerable<Zone> Cheapest(IEnumerable<Zone> candidates, uint from, bool start) => candidates
            .Select(zone => (Zone: zone, Visit: ZoneVisit(from, start, zone)))
            .OrderBy(pair => pair.Visit.Fare == RouteFare.Here ? 0 : pair.Visit.Gil is null ? 2 : 1)
            .ThenBy(pair => pair.Visit.Gil ?? 0)
            .ThenBy(pair => pair.Zone.Stops[0].Zone, StringComparer.Ordinal)
            .ThenBy(pair => pair.Zone.TerritoryId)
            .ThenBy(pair => pair.Zone.MapId)
            .Select(pair => pair.Zone);

        // The route as travelled, for the gil total and the follower's score: from the start, each time the cheapest zone
        // from the zone before, as the list re-sorts after each teleport. The score is that route's visit costs (gil, an
        // unknown fare as UnknownFareGil, plus GilPerSecond per second), the same gil-equivalents the follower compares.
        int travelledGil = 0;
        double travelledScore = 0;
        {
            var left = zones.ToList();
            uint at = origin;
            bool first = true;
            while (left.Count > 0) {
                var next = Cheapest(left, at, first).First();
                var visit = ZoneVisit(at, first, next);
                travelledGil += visit.Gil ?? 0;
                travelledScore += visit.Cost;
                left.Remove(next);
                at = next.TerritoryId;
                first = false;
            }
        }

        // The list: every zone with its fare from where the player stands, so the fares read cheapest first. Consecutive
        // zones with the same region name share one group (the route report's region changes).
        var legs = new List<RouteLeg>();
        var groups = new List<RouteGroup>();
        foreach (var zone in Cheapest(zones, origin, true)) {
            var visit = ZoneVisit(origin, true, zone);
            var label = zone.RegionName.Length > 0 ? zone.RegionName : "Region unknown";
            if (groups.Count == 0 || groups[^1].Label != label) groups.Add(new(label, 0, 0));
            RoutePoint? at = visit.Entry?.Position ?? (visit.Fare == RouteFare.Here ? input.Start.Position : null);
            var fallback = visit.Entry ?? ZoneVisit(origin, false, zone).Entry; // the best teleport into this zone
            for (int i = 0; i < visit.Order.Length; i++) {
                var stopIndex = visit.Order[i];
                var anchor = zone.Anchors[stopIndex];
                double seconds = at is { } a && anchor is { } b ? a.To(b) * SecondsPerMapUnit : 0;
                if (i == 0) legs.Add(new(zone.Stops[stopIndex], groups.Count - 1, visit.Entry, visit.Fare, visit.Gil,
                    (visit.Fare == RouteFare.Here ? 0 : TeleportSeconds) + seconds, fallback));
                else legs.Add(new(zone.Stops[stopIndex], groups.Count - 1, null, RouteFare.Here, 0, seconds, fallback));
                if (anchor is not null) at = anchor;
            }
            groups[^1] = groups[^1] with { Gil = groups[^1].Gil + (visit.Gil ?? 0), Stops = groups[^1].Stops + visit.Order.Length };
        }
        return new([.. legs], [.. groups], [.. unrouted], travelledGil,
            legs.Count(leg => leg.Fare == RouteFare.Unknown), legs.Sum(leg => leg.Seconds), exact, travelledScore);
    }

    // An open path through the anchors from a start point (or from any anchor when there is none). Anchors with no
    // known point cost nothing and are visited first. Exact up to ExactStops, else nearest neighbour and 2-opt.
    private static (int[] Order, double Distance) OpenPath(RoutePoint? start, RoutePoint?[] anchors, Deadline deadline, ref bool exact) {
        var unknown = Enumerable.Range(0, anchors.Length).Where(i => anchors[i] is null).ToList();
        var known = Enumerable.Range(0, anchors.Length).Where(i => anchors[i] is not null).ToArray();
        int n = known.Length;
        if (n == 0) return ([.. unknown], 0);
        var points = known.Select(i => anchors[i]!.Value).ToArray();
        double From(int j) => start is { } s ? s.To(points[j]) : 0;
        int[] order;
        if (n <= ExactStops && !deadline.Passed) {
            var cost = new double[1 << n, n];
            var parent = new int[1 << n, n];
            for (int mask = 0; mask < 1 << n; mask++) for (int j = 0; j < n; j++) cost[mask, j] = double.PositiveInfinity;
            for (int j = 0; j < n; j++) { cost[1 << j, j] = From(j); parent[1 << j, j] = -1; }
            for (int mask = 1; mask < 1 << n; mask++)
                for (int last = 0; last < n; last++) {
                    if (double.IsPositiveInfinity(cost[mask, last])) continue;
                    for (int next = 0; next < n; next++) {
                        if ((mask & (1 << next)) != 0) continue;
                        double value = cost[mask, last] + points[last].To(points[next]);
                        int nextMask = mask | (1 << next);
                        if (value < cost[nextMask, next] - 1e-9) { cost[nextMask, next] = value; parent[nextMask, next] = last; }
                    }
                }
            int full = (1 << n) - 1, end = 0;
            for (int j = 1; j < n; j++) if (cost[full, j] < cost[full, end] - 1e-9) end = j;
            var path = new List<int>();
            for (int mask = full, at = end; at >= 0;) {
                path.Add(at);
                int previous = parent[mask, at];
                mask &= ~(1 << at);
                at = previous;
            }
            path.Reverse();
            order = [.. path];
        } else {
            exact = false;
            var left = Enumerable.Range(0, n).ToList();
            var path = new List<int>();
            int first = start is null ? 0 : left.MinBy(From);
            path.Add(first);
            left.Remove(first);
            while (left.Count > 0) {
                var last = points[path[^1]];
                var next = left.MinBy(j => last.To(points[j]));
                path.Add(next);
                left.Remove(next);
            }
            order = [.. path];
            TwoOpt(order, points, start, deadline);
        }
        double distance = Length(order, points, start);
        return ([.. unknown, .. order.Select(j => known[j])], distance);
    }

    private static double Length(int[] order, RoutePoint[] points, RoutePoint? start) {
        double total = start is { } s ? s.To(points[order[0]]) : 0;
        for (int i = 1; i < order.Length; i++) total += points[order[i - 1]].To(points[order[i]]);
        return total;
    }

    // 2-opt on an open path: reverse any segment that shortens it, until none does or time runs out.
    private static void TwoOpt(int[] order, RoutePoint[] points, RoutePoint? start, Deadline deadline) {
        bool improved = true;
        while (improved && !deadline.Passed) {
            improved = false;
            for (int i = 0; i < order.Length - 1; i++)
                for (int k = i + 1; k < order.Length; k++) {
                    double before = Length(order, points, start);
                    Array.Reverse(order, i, k - i + 1);
                    if (Length(order, points, start) < before - 1e-9) improved = true;
                    else Array.Reverse(order, i, k - i + 1);
                }
        }
    }

}

// #1479: "Skip FATE targets", off by default. With it on, a bill target that only appears in its hunt FATE is left out of the
// route, its counts and its Skip. The game links a target to a FATE (MobHuntTarget.FATE, the row's FateId) but has no list of
// ordinary spawns, so the link alone does not prove it: data/hunt-fate-only-v1.json names the targets that public sources
// place only in their FATE, each with that FATE. A target not on that list (not known, new, or linked to another FATE since)
// is never left out, and without a readable list nothing is. The website uses the same file.
internal static class HuntFateSkip {
    internal const string ResourceName = "GillionsGameSync.HuntFateOnly.json";
    internal const int MaximumFileBytes = 64 * 1024;
    private static readonly Lazy<IReadOnlyDictionary<uint, uint>> Shipped = new(ReadShipped);
    internal static IReadOnlyDictionary<uint, uint> FateOnly => Shipped.Value;

    internal static bool LeftOut(bool setting, uint targetId, uint fateId) =>
        setting && fateId != 0 && FateOnly.TryGetValue(targetId, out var fate) && fate == fateId;

    internal static (T[] Kept, T[] LeftOut) Split<T>(IEnumerable<T> rows, Func<T, uint> targetId, Func<T, uint> fateId, bool setting) {
        var kept = new List<T>();
        var left = new List<T>();
        foreach (var row in rows) (LeftOut(setting, targetId(row), fateId(row)) ? left : kept).Add(row);
        return ([.. kept], [.. left]);
    }

    private static IReadOnlyDictionary<uint, uint> ReadShipped() {
        using var stream = typeof(HuntFateSkip).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null || stream.Length is <= 0 or > MaximumFileBytes) return new Dictionary<uint, uint>();
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return Parse(bytes);
    }

    // Strict: any shape error refuses the whole list, and nothing is left out then.
    internal static IReadOnlyDictionary<uint, uint> Parse(ReadOnlyMemory<byte> bytes) {
        var none = new Dictionary<uint, uint>();
        try {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 1) return none;
            var list = new Dictionary<uint, uint>();
            foreach (var property in root.GetProperty("fateOnly").EnumerateObject()) {
                if (!uint.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var target) || target == 0
                    || !property.Value.TryGetUInt32(out var fate) || fate == 0 || !list.TryAdd(target, fate)) return none;
            }
            foreach (var property in root.GetProperty("notKnown").EnumerateObject())
                if (!uint.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var target) || list.ContainsKey(target)) return none;
            return list;
        } catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) {
            return none;
        }
    }
}

internal enum RouteChange : byte { None, Start, Finished, Zone, Bill, Pin, Skip, Quote, Cleared, Defer }

// 0.0.125 (PP ruling 3, Reviewer R3): what a Hunt Progress row click does. A target in the current plan: that leg, pinned
// and flagged as the Hunts tab's flag does. A skipped target the planner can route: its stop key, pinned (the pin restores
// it and the next plan starts with it). Anything else (finished, unroutable, unknown): nothing, so no pin is left behind.
// 0.0.127 (design v9.1 section 2): a row finds its stop by (TargetId, MapId), as the route merges duplicate bill rows (a key
// alone would miss the second bill's row); the stop's own key is pinned.
internal static class HuntProgressChoice {
    internal static (RouteLeg? Leg, string? Pin) Choose(HuntRoutePlan plan, RouteStop[] skipped, TeleportFares? fares, uint targetId, uint mapId) {
        if (targetId == 0 || mapId == 0) return (null, null);
        var leg = plan.Legs.FirstOrDefault(leg => leg.Stop.TargetId == targetId && leg.Stop.MapId == mapId);
        if (leg is not null) return (leg, leg.Stop.Key);
        var stop = skipped.FirstOrDefault(stop => stop.TargetId == targetId && stop.MapId == mapId);
        return stop is not null && fares is not null && stop.TerritoryId != 0 && fares.Region(stop.TerritoryId) is not null
            ? (null, stop.Key) : (null, null);
    }
}

// Phase 2 (design section 3, "Hysteresis"): which target the game follows. The current target is kept until it is
// finished, the player leaves its zone after reaching it, the player pins or skips, or a fresh plan is clearly better:
// at least 20% and at least 300 gil-equivalents cheaper than keeping it, or (0.0.129.6) its first teleport from here is
// cheaper while the player is not in the target's zone. A pinned target always wins.
// Framework thread only. Pure: the plugin feeds it plans and the player's map.
internal sealed class HuntRouteFollower {
    internal const double MinimumGainShare = 0.2, MinimumGain = 300;
    private readonly HashSet<string> skipped = new(StringComparer.Ordinal);
    private bool arrived;
    // The pinned target whose zone the player has left: the pin has ended (Observe), and that alone says that the player was there.
    // With location sharing off the route report keeps saying pinned, until the target changes, the player chooses on /hunts, or
    // the website knows it from a report with the location.
    private string? leftPin;
    internal bool ReportedPinned(string key, bool located) => Pinned == key || !located && leftPin == key;
    internal void LeftPinReported() => leftPin = null;
    internal string? Current { get; private set; }
    internal string? Pinned { get; private set; }
    internal IReadOnlySet<string> Skipped => skipped;
    // Changes whenever a pin, skip, release or reset changes what the next plan must start from.
    internal int Version { get; private set; }

    internal static bool ClearlyBetter(HuntRoutePlan fresh, HuntRoutePlan kept) =>
        fresh.Score <= kept.Score * (1 - MinimumGainShare) && kept.Score - fresh.Score >= MinimumGain;

    // 0.0.129.6 (owner 12-16, Forgejo #1274 "Cheapest from here": a 1,300 gil target was first above a 199 gil one). The
    // whole-route rule above kept a target whose teleport from here is dearer than the fresh plan's first, because on a long
    // route 1,100 gil is under 20%. While the player is not in the kept target's zone, a fresh first target with a cheaper
    // known fare from here replaces it. Fares change only on a zone change, so this does not flap; in the target's zone
    // (fare Here, 0 gil, which nothing beats) and for another target in the same zone the whole-route rule still decides.
    // An unknown kept fare is beaten by any known one. A pin is never replaced (Choose).
    internal static bool CheaperFromHere(HuntRoutePlan fresh, HuntRoutePlan kept) =>
        fresh.Legs.FirstOrDefault() is { Gil: { } gil } first && kept.Legs.FirstOrDefault() is { } held
        && first.Stop.TerritoryId != held.Stop.TerritoryId
        && (held.Gil is not { } heldGil || gil < heldGil);

    internal void Pin(string key) {
        Pinned = key;
        skipped.Remove(key);
        Version++;
    }

    internal void Skip(string key) {
        skipped.Add(key);
        if (Pinned == key) Pinned = null;
        Version++;
    }

    // The Site's preferences (Reviewer R1), applied when their revision changes. Reviewer S1: only what changed on the
    // Site since the last Site state applied is applied, so a revision change with nothing new for this choice (for
    // example a defer expiring) keeps an in-game pin or skip. A /hunts change made later replaces it: latest wins.
    // Reviewer P1 (PP ruling): a new pinStamp is a /hunts pin choice made again, even of the same target or a clear, so the
    // Site's pin is applied over an in-game pin; a new skipStamp re-skips every Site skipped and deferred key, even one
    // restored in game. An absent or unchanged stamp keeps the S1 diff rule.
    // Returns the reason for the re-plan, or None when nothing changed.
    private long? siteRevision, sitePinStamp, siteSkipStamp;
    private string? sitePin;
    private HashSet<string> siteSkipped = new(StringComparer.Ordinal), siteDeferred = new(StringComparer.Ordinal);
    internal RouteChange ApplySite(HuntRoutePreferences preferences) {
        bool pinStamped = preferences.PinStamp is not null && preferences.PinStamp != sitePinStamp;
        bool skipStamped = preferences.SkipStamp is not null && preferences.SkipStamp != siteSkipStamp;
        if (siteRevision == preferences.Revision && !pinStamped && !skipStamped) return RouteChange.None;
        siteRevision = preferences.Revision;
        var nextSkipped = preferences.Skipped.ToHashSet(StringComparer.Ordinal);
        var nextDeferred = preferences.Deferred.ToHashSet(StringComparer.Ordinal);
        var pinBefore = Pinned;
        var skippedBefore = skipped.ToHashSet(StringComparer.Ordinal);
        bool leftPinCleared = leftPin is not null && (pinStamped || preferences.Pin != sitePin); // the player's own choice is reported
        if (leftPinCleared) leftPin = null;
        if (pinStamped) Pinned = preferences.Pin;                       // the /hunts pin chosen again: it wins, null clears
        else if (preferences.Pin != sitePin) {
            if (preferences.Pin is not null) Pinned = preferences.Pin; // a new /hunts pin
            else if (Pinned == sitePin) Pinned = null;                  // the /hunts pin was cleared; an in-game pin stays
        }
        foreach (var key in siteSkipped.Concat(siteDeferred)) // keys that left the Site's lists come back
            if (!nextSkipped.Contains(key) && !nextDeferred.Contains(key)) skipped.Remove(key);
        bool deferEntered = false;
        foreach (var key in nextSkipped.Concat(nextDeferred)) { // keys that entered them, or all on a new skipStamp, are left out
            bool known = siteSkipped.Contains(key) || siteDeferred.Contains(key);
            if (known && !skipStamped) continue;
            deferEntered |= !known && nextDeferred.Contains(key);
            skipped.Add(key);
            if (Pinned == key && preferences.Pin != key) Pinned = null;
        }
        bool deferLeft = siteDeferred.Any(key => !nextDeferred.Contains(key));
        if (Pinned is not null) skipped.Remove(Pinned);
        sitePin = preferences.Pin;
        sitePinStamp = preferences.PinStamp;
        siteSkipStamp = preferences.SkipStamp;
        siteSkipped = nextSkipped;
        siteDeferred = nextDeferred;
        if (Pinned == pinBefore && !leftPinCleared && skipped.SetEquals(skippedBefore)) return RouteChange.None;
        Version++;
        return Pinned != pinBefore && Pinned is not null ? RouteChange.Pin : deferEntered || deferLeft ? RouteChange.Defer : RouteChange.Skip;
    }

    internal void RestoreSkipped() {
        if (skipped.Count == 0) return;
        skipped.Clear();
        Version++;
    }

    internal void Reset() {
        skipped.Clear();
        siteRevision = sitePinStamp = siteSkipStamp = null;
        sitePin = null;
        siteSkipped = new(StringComparer.Ordinal);
        siteDeferred = new(StringComparer.Ordinal);
        Current = Pinned = leftPin = null;
        arrived = false;
        Version++;
    }

    // Called every frame with the player's map. Reaching the target's map counts as arriving; leaving it afterwards
    // releases the target (the next plan starts afresh). Returns true when it released.
    internal bool Observe(uint playerMap, uint currentMap) {
        if (Current is null || currentMap == 0 || playerMap == 0) return false;
        if (playerMap == currentMap) { arrived = true; return false; }
        if (!arrived) return false;
        arrived = false;
        if (Pinned == Current) (Pinned, leftPin) = (null, Current);
        Current = null;
        Version++;
        return true;
    }

    // fresh: the best plan over the open, unskipped stops. kept: the best plan starting with Pinned (or else Current),
    // planned from the same inputs; null when that target is finished, skipped or no longer routable.
    internal HuntRoutePlan Choose(HuntRoutePlan fresh, HuntRoutePlan? kept, RouteChange trigger, out RouteChange change) {
        var before = Current;
        string? keptKey = kept?.Legs.FirstOrDefault()?.Stop.Key;
        if (Pinned is not null && keptKey != Pinned) Pinned = null; // the pin is finished or gone
        var chosen = kept is not null && (Pinned is not null || !(ClearlyBetter(fresh, kept) || CheaperFromHere(fresh, kept))) ? kept : fresh;
        Current = chosen.Legs.FirstOrDefault()?.Stop.Key;
        if (leftPin != Current) leftPin = null;
        if (Current == before) { change = RouteChange.None; return chosen; }
        arrived = false;
        change = Current is null ? RouteChange.Cleared
            : before is null ? (trigger is RouteChange.Pin or RouteChange.Skip or RouteChange.Defer or RouteChange.Zone ? trigger : RouteChange.Start)
            : keptKey is null && trigger is not (RouteChange.Pin or RouteChange.Skip or RouteChange.Defer) ? RouteChange.Finished
            : trigger == RouteChange.None ? RouteChange.Bill : trigger;
        return chosen;
    }
}
// Phase 2, Reviewer R1 and A3 (DESIGN v2 section 4; REQUEST-SHAPE-v2): what a successful presence response says
// about routing. Planner: true = the Site forces Website, false = game, null = no huntRoute in the response.
// Preferences: the member's /hunts pin, skips and defers, as huntTargetKeys, applied when Revision changes. PinStamp and
// SkipStamp (Reviewer P1) change on every /hunts pin or skip choice, even one that repeats; null when the Site sends none.
internal sealed record HuntRoutePreferences(long Revision, string? Pin, string[] Skipped, string[] Deferred,
    long? PinStamp = null, long? SkipStamp = null);
// SkipFateField (#1479): the response names "skipFateTargets" among the optional report fields this Site accepts.
internal sealed record HuntRouteSiteState(bool? Website, HuntRoutePreferences? Preferences, bool SkipFateField = false);

internal static class HuntRoutePresence {
    internal const string Header = "x-gillions-hunt-route-capability";
    internal const string Follow = "hunt_route_follow_v1";
    internal const string Report = "hunt_route_report_v1";
    // 0.0.123 (REQUEST-SHAPE-v2 section 1.1): both values; and the plan the plugin holds now, left out when it holds none.
    internal const string Capabilities = Follow + "," + Report;
    internal const string RevisionHeader = "x-gillions-hunt-route-revision";
    internal const int MaximumKeys = 110; // 22 bills x 5 targets (Reviewer R2)
    internal const long MaximumRevision = (1L << 52) - 1;

    // billTypeId:orderId:targetIndex:targetId, as HuntBillLocalView builds it and the Site's huntTargetKey reads it.
    internal static bool Key(string? key) {
        if (key is null || key.Length is 0 or > 40) return false;
        var parts = key.Split(':');
        if (parts.Length != 4) return false;
        foreach (var part in parts)
            if (part.Length is 0 or > 10 || !part.All(char.IsAsciiDigit) || (part.Length > 1 && part[0] == '0')) return false;
        return parts[2].Length == 1 && parts[2][0] <= '4';
    }

    // Null when the response is not one this parser trusts: the caller then keeps what it had (A3: never "absent").
    internal static HuntRouteSiteState? Parse(JsonElement root) {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("huntRoute", out var route) || route.ValueKind == JsonValueKind.Null) return new(null, null);
        if (route.ValueKind != JsonValueKind.Object) return null;
        if (!route.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number
            || !schema.TryGetInt32(out var version) || version != 1) return null;
        if (!route.TryGetProperty("planner", out var planner) || planner.ValueKind != JsonValueKind.String) return null;
        bool website = planner.GetString() switch { "website" => true, "game" => false, _ => true }; // unknown: the safe side
        // acceptsReports is false exactly when the planner is website (section 1.2); a Site that says otherwise is not
        // trusted to take reports, so it counts as website too (0.0.123 reports only when both say game).
        if (route.TryGetProperty("acceptsReports", out var accepts)) {
            if (accepts.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            website |= !accepts.GetBoolean();
        }
        HuntRoutePreferences? preferences = null;
        // REQUEST-SHAPE-v2 (0064252c) section 1.2: "preferences", its revision a whole number 0 to 2^52-1 (13 hex digits
        // of a sha256 over the Site's save stamp and the three values). Null when the Site could not read them: keep the last.
        if (route.TryGetProperty("preferences", out var given) && given.ValueKind != JsonValueKind.Null) {
            if (given.ValueKind != JsonValueKind.Object || !given.TryGetProperty("revision", out var revision)
                || revision.ValueKind != JsonValueKind.Number || !revision.TryGetInt64(out var number)
                || number is < 0 or > MaximumRevision) return null;
            string? pin = null;
            if (given.TryGetProperty("pin", out var pinned) && pinned.ValueKind != JsonValueKind.Null) {
                if (pinned.ValueKind != JsonValueKind.String || !Key(pinned.GetString())) return null;
                pin = pinned.GetString();
            }
            if (Keys(given, "skipped") is not { } skipped || Keys(given, "deferred") is not { } deferred) return null;
            if (!Stamp(given, "pinStamp", out var pinStamp) || !Stamp(given, "skipStamp", out var skipStamp)) return null;
            preferences = new(number, pin, skipped, deferred, pinStamp, skipStamp);
        }
        return new(website, preferences, NamesField(route, HuntRouteReport.SkipFateField));
    }

    // "reportFields": optional. A list that is not one, or an entry that is not a word, names nothing: the field then stays out.
    private static bool NamesField(JsonElement route, string field) =>
        route.TryGetProperty("reportFields", out var fields) && fields.ValueKind == JsonValueKind.Array
        && fields.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == field);

    // pinStamp and skipStamp: optional, a whole number 0 to 2^52-1 like the revision; absent or null is no stamp.
    private static bool Stamp(JsonElement owner, string name, out long? stamp) {
        stamp = null;
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number) || number is < 0 or > MaximumRevision) return false;
        stamp = number;
        return true;
    }

    private static string[]? Keys(JsonElement owner, string name) {
        if (!owner.TryGetProperty(name, out var list) || list.ValueKind == JsonValueKind.Null) return [];
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MaximumKeys) return null;
        var keys = new List<string>();
        foreach (var item in list.EnumerateArray()) {
            if (item.ValueKind != JsonValueKind.String || !Key(item.GetString())) return null;
            if (!keys.Contains(item.GetString()!)) keys.Add(item.GetString()!);
        }
        return [.. keys];
    }
}

// 0.0.123 (design v3; REQUEST-SHAPE-v2 section 2; Site agreement df90d714): the plan report the plugin sends on every plan
// change, and "contact", sent first when contact returns. Pure: the plugin passes the plan, follower state and clock.
internal enum HuntRouteReason : byte { Start, Finished, Zone, Bill, Pin, Skip, Defer, Quote, Cleared, Contact }

// Order: the keys the report lists, in its order. Points: whether it carries "points". Pinned: what it says of the target.
// SkipFate: the "Skip FATE targets" setting it carries, null when it leaves the field out.
internal sealed record HuntRouteReportBody(long PlanRevision, HuntRouteReason Reason, byte[] Json, string Signature, string[] Order, bool Points, bool Located = true, bool Pinned = false,
    bool? SkipFate = null);
internal sealed record HuntRoutePointReplaced(int Index, string Why);

internal static class HuntRouteReport {
    internal const string Path = "/api/game-sync/hunt-route/report";
    internal const string SkipFateField = "skipFateTargets";
    internal const int MaximumBytes = 8192;
    internal const long MaximumSafeInteger = (1L << 53) - 1;

    internal static string Word(HuntRouteReason reason) => reason switch {
        HuntRouteReason.Start => "start", HuntRouteReason.Finished => "finished", HuntRouteReason.Zone => "zone",
        HuntRouteReason.Bill => "bill", HuntRouteReason.Pin => "pin", HuntRouteReason.Skip => "skip",
        HuntRouteReason.Defer => "defer", HuntRouteReason.Quote => "quote", HuntRouteReason.Cleared => "cleared",
        _ => "contact",
    };

    // A re-plan with the same target (RouteChange.None) still reports when the order changed: its reason is the trigger.
    internal static HuntRouteReason Reason(RouteChange change, RouteChange trigger) => (change == RouteChange.None ? trigger : change) switch {
        RouteChange.Start => HuntRouteReason.Start, RouteChange.Finished => HuntRouteReason.Finished, RouteChange.Zone => HuntRouteReason.Zone,
        RouteChange.Pin => HuntRouteReason.Pin, RouteChange.Skip => HuntRouteReason.Skip, RouteChange.Defer => HuntRouteReason.Defer,
        RouteChange.Quote => HuntRouteReason.Quote, RouteChange.Cleared => HuntRouteReason.Cleared,
        _ => HuntRouteReason.Bill,
    };

    // A1: max(previous + 1, Unix ms), so a restarted plugin's first plan is higher anyway.
    internal static long NextRevision(long previous, long unixMilliseconds) =>
        Math.Min(MaximumSafeInteger, Math.Max(previous + 1, Math.Max(1, unixMilliseconds)));

    // The Site's key rule (hunt-route-plans.mjs KEY at Site 145471e9): the presence rule plus targetId at least 1.
    internal static bool Key(string key) => HuntRoutePresence.Key(key) && key[(key.LastIndexOf(':') + 1)..] != "0";

    private static double Coordinate(RoutePoint? point, bool x) =>
        point is { } p && HuntSpawnFile.MapCoordinate(p) ? Math.Round(x ? p.X : p.Y, 1, MidpointRounding.AwayFromZero) : 0;

    internal static string Word(RoutePointWhy why) => why switch {
        RoutePointWhy.Fate => "fate", RoutePointWhy.Aetheryte => "aetheryte", _ => "area",
    };

    // The order: every open key in plan order, keys sharing a stop side by side, then stops the planner could not route.
    // points: one for each leg, null where there is none; the first is the current target's flag (#1382).
    // Null when the plan cannot be sent within the contract (more than 110 keys, a bad key, over 8192 bytes): then the
    // plugin sends nothing and the website keeps its own picker, as with no plan. The signature leaves out the revision
    // and the estimate, so an unchanged plan is not sent again. Points that would pass the size limit are left out, and so are
    // points when withPoints is false (a Site that refused them); the website then shows its own. located is false with location
    // sharing off: no estimate then, because its time and Gil count from where the player stands, and no reason that says the
    // player changed zones (or saw a price there); "bill" is what most plan changes send anyway. The order stays the game's own.
    // skipFate: the setting this plan was made with, or null for a Site that does not take the field. It is part of the signature,
    // so a changed setting is sent also when the plan stays the same.
    internal static HuntRouteReportBody? Build(long planRevision, HuntRouteReason reason, string gameVersion, HuntRoutePlan plan,
        bool pinned, IEnumerable<string> skipped, IReadOnlyList<RouteShownPoint?> points, bool withPoints = true, bool located = true,
        bool? skipFate = null) {
        if (planRevision is < 1 or > MaximumSafeInteger || !GameVersion(gameVersion) || points.Count != plan.Legs.Length) return null;
        var order = new List<string>();
        var places = new List<(uint Map, RouteShownPoint Point)?>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < plan.Legs.Length; i++)
            foreach (var key in plan.Legs[i].Stop.Keys ?? [plan.Legs[i].Stop.Key]) {
                if (!seen.Add(key)) continue;
                bool fits = points[i] is { } point && HuntSpawnFile.MapCoordinate(point.Point);
                places.Add(fits ? (plan.Legs[i].Stop.MapId, points[i]!) : null);
                order.Add(key);
            }
        foreach (var stop in plan.Unrouted)
            foreach (var key in stop.Keys ?? [stop.Key])
                if (seen.Add(key)) { order.Add(key); places.Add(null); }
        var skips = skipped.Where(key => !seen.Contains(key)).Distinct(StringComparer.Ordinal).ToList();
        if (order.Count > HuntRoutePresence.MaximumKeys || skips.Count > HuntRoutePresence.MaximumKeys
            || !order.All(Key) || !skips.All(Key)) return null;
        var first = plan.Legs.FirstOrDefault()?.Stop;
        if (first is not null && (first.TerritoryId is 0 or > int.MaxValue || first.MapId is 0 or > int.MaxValue)) return null;
        if (first is null) { order.Clear(); places.Clear(); } // only unrouted stops left: no target, so the order is empty (Site rule)
        var flag = points.Count > 0 ? points[0]?.Point : null;
        bool carried = withPoints && order.Count > 0;
        var bytes = Write(carried);
        if (carried && bytes.Length > MaximumBytes) bytes = Write(carried = false);
        if (bytes.Length > MaximumBytes) return null;
        string signature = $"{first?.Key}|{(first is null ? "" : $"{first.TerritoryId}|{first.MapId}|{Coordinate(flag, true)}|{Coordinate(flag, false)}")}|{pinned}|"
            + string.Join(',', order) + "|" + string.Join(',', skips) + "|"
            + (carried ? string.Join(',', places.Select(place => place is { } at ? $"{at.Map}:{Coordinate(at.Point.Point, true)}:{Coordinate(at.Point.Point, false)}:{Word(at.Point.Why)}" : "")) : "none")
            + (skipFate is { } setting ? $"|{setting}" : "");
        return new(planRevision, reason, bytes, signature, [.. order], carried, located, pinned, skipFate);

        byte[] Write(bool withPlaces) {
            using var stream = new System.IO.MemoryStream();
            using (var json = new Utf8JsonWriter(stream)) {
                json.WriteStartObject();
                json.WriteNumber("schemaVersion", 1);
                json.WriteNumber("planRevision", planRevision);
                json.WriteString("reason", Word(!located && reason is HuntRouteReason.Zone or HuntRouteReason.Quote ? HuntRouteReason.Bill : reason));
                json.WriteString("gameVersion", gameVersion);
                if (first is null) json.WriteNull("target");
                else {
                    json.WriteStartObject("target");
                    json.WriteString("key", first.Key);
                    json.WriteNumber("territoryId", first.TerritoryId);
                    json.WriteNumber("mapId", first.MapId);
                    json.WriteNumber("mapX", Coordinate(flag, true));
                    json.WriteNumber("mapY", Coordinate(flag, false));
                    json.WriteBoolean("pinned", pinned);
                    json.WriteEndObject();
                }
                json.WriteStartArray("order");
                foreach (var key in order) json.WriteStringValue(key);
                json.WriteEndArray();
                if (withPlaces) {
                    json.WriteStartArray("points");
                    foreach (var place in places) {
                        if (place is not { } at) { json.WriteNullValue(); continue; }
                        json.WriteStartArray();
                        json.WriteNumberValue(at.Map);
                        json.WriteNumberValue(Coordinate(at.Point.Point, true));
                        json.WriteNumberValue(Coordinate(at.Point.Point, false));
                        json.WriteStringValue(Word(at.Point.Why));
                        json.WriteEndArray();
                    }
                    json.WriteEndArray();
                }
                if (skips.Count > 0) {
                    json.WriteStartArray("skipped");
                    foreach (var key in skips) json.WriteStringValue(key);
                    json.WriteEndArray();
                }
                if (first is not null && located) {
                    json.WriteStartObject("estimate");
                    json.WriteNumber("gil", Math.Clamp(plan.Gil, 0, 10_000_000));
                    json.WriteNumber("seconds", (int)Math.Clamp(Math.Round(plan.Seconds), 0, 864_000));
                    json.WriteNumber("regionChanges", Math.Clamp(plan.Groups.Length - 1, 0, 1000));
                    json.WriteEndObject();
                }
                if (skipFate is { } leftOut) json.WriteBoolean(SkipFateField, leftOut);
                json.WriteEndObject();
            }
            return stream.ToArray();
        }
    }

    // The points the Site did not use, from the same 200 answer: only for the logs. Anything malformed counts as none and never
    // voids the acknowledgement.
    internal static HuntRoutePointReplaced[] Replaced(JsonElement root, int order) {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("pointsReplaced", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() > order) return [];
        var replaced = new List<HuntRoutePointReplaced>();
        foreach (var item in list.EnumerateArray()) {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("index", out var at) || at.ValueKind != JsonValueKind.Number
                || !at.TryGetInt32(out var index) || index < 0 || index >= order
                || !item.TryGetProperty("why", out var why) || why.ValueKind != JsonValueKind.String || why.GetString() is not ("map" or "range")) return [];
            replaced.Add(new(index, why.GetString()!));
        }
        return [.. replaced];
    }

    internal static bool GameVersion(string? version) =>
        version is { Length: 20 } v && v.Select((c, i) => i is 4 or 7 or 10 or 15 ? c == '.' : char.IsAsciiDigit(c)).All(ok => ok);

    // The 200 answer: {"ok": true, "planRevision": n}. Only that is an acknowledgement (C2).
    internal static long? Acknowledged(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True
        && root.TryGetProperty("planRevision", out var revision) && revision.ValueKind == JsonValueKind.Number
        && revision.TryGetInt64(out var number) && number is >= 1 and <= MaximumSafeInteger ? number : null;
}

// Design v3 "Who flags" with C2 and the Site agreement: who places Hunt flags, and which website flags the game applies.
// - In contact: the website flags from the reported route (hunt-map poll); the plugin does not flag on its own.
// - Contact lost: the plugin follows its own plan and flags it.
// - Contact back: the plugin sends its newest plan as "contact" first and keeps flagging on its own; the hunt-map poll is
//   held and no hunt_map is applied until that report is acknowledged (Reviewer: hold the poll).
// - After the acknowledgement: a hunt_map that carries a planRevision is applied only if it is the newest acknowledged
//   revision; one without (an explicit "Show in FFXIV" click or the Site's own picker) is applied as today.
// - Off (the Site's planner "website", a 403 HUNT_ROUTE_DISABLED, or a route error): none of this; the website's flags as today.
// Pure and single-threaded (framework thread).
internal sealed class HuntRouteHandBack {
    private long contactRevision; // the "contact" report the hand-back waits for; 0 when none is waiting
    private long firstSent, newestSent; // this flow's reports sent: the oldest and the newest revision (0: none yet)
    internal bool On { get; private set; }
    internal bool ContactLost { get; private set; }
    internal bool AwaitingAck { get; private set; }
    internal long? Acked { get; private set; }

    internal bool LocalFlags => On && (ContactLost || AwaitingAck);
    internal bool HoldPoll => On && AwaitingAck;

    internal void Start() => On = true;

    internal void Leave() {
        On = ContactLost = AwaitingAck = false;
        Acked = null;
        contactRevision = firstSent = newestSent = 0;
    }

    internal void Lost() {
        if (On) ContactLost = true;
    }

    // True when contact came back while on: the caller then sends its newest plan as "contact".
    internal bool Back() {
        if (!On || !ContactLost) return false;
        ContactLost = false;
        AwaitingAck = true;
        contactRevision = 0;
        return true;
    }

    // No plan can be reported (none made yet, or the Site refused the contact report's shape with a 400): the hand-back
    // ends without one, so the website's flags are not held back for good. Nothing was flagged from a plan the Site lacks.
    internal void NoPlan() {
        AwaitingAck = false;
        contactRevision = 0;
    }

    // A report went out with this revision (a resend after 409 or 429 uses a new one); a "contact" one is what the
    // hand-back waits for.
    internal void Sent(long revision, bool contact) {
        if (!On) return;
        if (firstSent == 0) firstSent = revision;
        if (revision > newestSent) newestSent = revision;
        if (contact && AwaitingAck) contactRevision = revision;
    }

    internal void Acknowledged(long revision) {
        if (!On) return;
        if (Acked is null || revision > Acked) Acked = revision;
        if (AwaitingAck && contactRevision != 0 && revision >= contactRevision) {
            AwaitingAck = false;
            contactRevision = 0;
        }
    }

    // A hunt_map with a planRevision is shown only when it comes from a plan of this flow no older than the newest acked
    // one: from Acked (before any ack, the first sent) up to the newest sent. The Site queues the new target's hunt_map
    // before it answers the report, so the 1 s poll can bring it before the ack is applied (Reviewer D2); an older plan's
    // (one from before contact was lost) is never shown. No planRevision: an explicit click or the Site's picker, as today.
    internal bool Accept(long? planRevision) =>
        !On || (!ContactLost && !AwaitingAck && (planRevision is null
            || (Acked ?? (firstSent == 0 ? (long?)null : firstSent)) is { } floor && planRevision >= floor && planRevision <= newestSent));
}

#endif
