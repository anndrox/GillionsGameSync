using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

// Display-only rows from the existing admitted bill and Hunt map observations.
internal sealed record HuntTabBillRow(byte BillId, uint OrderId, bool Weekly, byte Tier,
    HuntProgressRow Target, string Zone, uint TargetId, uint MapId, uint FateId, string? FateName);
internal sealed record HuntTabBills(HuntTabBillRow[] Rows, bool EmptyConfirmed, long ExpiresAt) {
    internal static readonly HuntTabBills Unknown = new([], false, 0);
}

internal sealed record HuntTabMapPoint(uint TargetId, uint MapId, uint World, uint Territory, uint PlayerMap, uint Instance,
    MapLinkPayload Link, WebsiteResponseClock Clock, DateTime ExpiresAt) {
    internal DateTime? RelayUntil { get; init; }
    // 0.0.127 (design v9.1 section 2): a live sighting (the exact B-rank link or a Sonar relay), not the website's usual area.
    internal bool Exact { get; init; }
    internal bool AppliesTo(uint world, uint territory, uint map, uint instance) =>
        World != 0 && World == world && Territory == territory && PlayerMap == map && Instance == instance
        && Clock.Unexpired(ExpiresAt);
    internal bool Matches(uint targetId, uint mapId) => TargetId == targetId && MapId == mapId;
}

internal sealed record HuntTabMark(uint TargetId, string Name, string Zone, DateTime? SeenAt, HuntTabMapPoint? Point);
internal sealed record HuntsTabView(string Location, HuntTabBills Bills, HuntTabMark[] Marks, HuntTabMapPoint? Point) {
    internal static readonly HuntsTabView Empty = new("", HuntTabBills.Unknown, [], null);
}

public sealed partial class Plugin {
    private long huntTabRequestedUntil;
    private volatile HuntsTabView huntTab = HuntsTabView.Empty;
    private HuntTabMapPoint? huntTabMap;
    // 0.0.127: the website point PublishUiState last read, for the overlay's draw (framework thread writes, draw reads).
    private volatile HuntTabMapPoint? huntOverlayPoint;

    private void RememberHuntTabMap(HuntMapRequest request, MapLinkPayload link, WebsiteResponseClock clock) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // A relay link is still subject to the source toggle at presentation and click.
        DateTime? relayUntil = huntSonar is { } relay && ReferenceEquals(link, relay.Link) ? relay.Until : null;
#else
        DateTime? relayUntil = null;
#endif
        // 0.0.127: a link that is not the command's own point is a live sighting (callers pass the exact link or the relay).
        var own = new MapLinkPayload(request.TerritoryId, request.MapId, request.MapX, request.MapY);
        bool exact = link.RawX != own.RawX || link.RawY != own.RawY;
        if (huntTabMap is { } previous && previous.Matches(request.TargetId, request.MapId)
            && previous.Clock == clock && previous.RelayUntil == relayUntil && previous.Exact == exact
            && previous.Link.RawX == link.RawX && previous.Link.RawY == link.RawY
            && previous.AppliesTo(playerState.CurrentWorld.RowId, clientState.TerritoryType, clientState.MapId, clientState.Instance)) return;
        huntTabMap = new(request.TargetId, request.MapId, playerState.CurrentWorld.RowId,
            clientState.TerritoryType, clientState.MapId, clientState.Instance, link, clock, request.ExpiresAtUtc) {
            RelayUntil = relayUntil, Exact = exact
        };
    }

    // 0.0.127 (design v9.1 sections 2 and 6): one map and one chat line for a Hunts row click (page or overlay) or a B-rank
    // or FATE flag. Framework thread (QueueUiAction). The first source that exists:
    // - while Gillions follows: a live sighting the website holds, the linked FATE while it is up, the route leg's own point
    //   (legLink), then the website's usual-area point, so clicking never swaps a precise flag for a coarser one;
    // - otherwise: the website's current point for the target (any kind), the linked FATE while it is up, then legLink.
    // 0.0.127.1: then, in Testing, the target's own spawn point (HuntBillSpawn), so a bill row's flag always flags when the
    // row draws one. The order is HuntFlagChoice. None: noPoint, or a line that there is no map point (never silent).
    private HuntFlagSource huntFlagPlaced; // what the last FlagHuntTarget put on the map; None when it put nothing

    private bool FlagHuntTarget(uint targetId, uint mapId, string name, uint fateId, bool following,
        MapLinkPayload? legLink = null, string? noPoint = null) {
        var point = CurrentHuntTabPoint() is { } current && current.Matches(targetId, mapId) ? current : null;
        var fate = LiveFateLink(fateId, mapId);
        MapLinkPayload? spawn = null;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (point is null && fate is null && legLink is null) spawn = HuntBillSpawnLink(targetId, mapId, fateId);
#endif
        huntFlagPlaced = HuntFlagSource.None;
        var source = HuntFlagChoice.Choose(following, point is not null, point is { Exact: true }, fate is not null,
            legLink is not null, spawn is not null);
        MapLinkPayload? link = source switch {
            HuntFlagSource.Website => point!.Link,
            HuntFlagSource.Fate => fate,
            HuntFlagSource.Leg => legLink,
            HuntFlagSource.Spawn => spawn,
            _ => null,
        };
        if (link is null) {
            chatGui.Print(noPoint ?? $"{name}: no map point right now. Search the zone.", "Gillions");
            return false;
        }
        if (!huntMapGui.OpenMapWithMapLink(link)) {
            chatGui.Print($"{name}: couldn't open the map.", "Gillions");
            return false;
        }
        huntFlagPlaced = source;
        chatGui.Print(point is { Exact: true } && ReferenceEquals(link, point.Link) ? $"{name}: sighting marked on your map." : $"{name} marked on your map.", "Gillions");
        return true;
    }

    // The linked FATE's live position, while it is up on the player's own map (the same checks as the FATE flag).
    private MapLinkPayload? LiveFateLink(uint fateId, uint mapId) {
        var snapshot = fateLocal.Hunts;
        if (fateId == 0 || snapshot.Map != mapId || !fateLocal.CanFlag(snapshot)) return null;
        var row = Array.Find(snapshot.Rows, candidate => candidate.Id == fateId);
        if (row?.Position is not { } position || !HuntsFateRow.ValidPosition(position)) return null;
        var territory = snapshot.Context!.Territory;
        var map = dataManager.GetExcelSheet<Map>().GetRowOrDefault(snapshot.Map);
        if (map is not { SizeFactor: > 0 } || map.Value.TerritoryType.RowId != territory) return null;
        return new MapLinkPayload(territory, snapshot.Map, (int)Math.Round(position.X * 1000), (int)Math.Round(position.Z * 1000));
    }

    private string HuntBillName(string key) =>
        huntLocal.TabBills.Rows.FirstOrDefault(row => row.Target.Key == key)?.Target.Name ?? "That target";

    private uint HuntBillFate(uint targetId, uint mapId) =>
        huntLocal.TabBills.Rows.FirstOrDefault(row => row.TargetId == targetId && row.MapId == mapId)?.FateId ?? 0;

    private HuntTabMapPoint? CurrentHuntTabPoint() {
        if (!HuntReceivingEnabled || !clientState.IsLoggedIn || !playerState.IsLoaded
            || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
            || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]) return null;
        var point = huntTabMap;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (point?.RelayUntil is { } until && (!configuration.UseSonarChatMessages || until <= DateTime.UtcNow)) return null;
#endif
        return point?.AppliesTo(playerState.CurrentWorld.RowId, clientState.TerritoryType,
            clientState.MapId, clientState.Instance) == true ? point : null;
    }

    private HuntsTabView ReadHuntsTab(DateTime now) {
        var point = CurrentHuntTabPoint();
        var marks = new List<HuntTabMark>();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (huntDeferSupported && HuntReceivingEnabled && HuntAwarenessReady()) {
            var world = AwarenessWorld();
            var command = CurrentAwareHunt(world);
            var active = command is not null && HuntDeferState.Reason(command) == HuntDeferState.BRankNotSeen ? command : null;
            string Zone(uint territory) =>
                dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory)?.PlaceName.Value.Name.ExtractText() is { Length: > 0 } name
                    ? name : "Zone unknown";
            if (active is not null)
                marks.Add(new(active.TargetId, HuntMonsterName.Display(active.TargetName), Zone(active.TerritoryId),
                    currentBRankSeenAt, point?.Matches(active.TargetId, active.MapId) == true ? point : null));
            foreach (var mark in huntDefer.DeferredBRanks(world, now)) {
                if (mark.TargetId == active?.TargetId) continue;
                marks.Add(new(mark.TargetId, HuntMonsterName.Display(mark.Name), Zone(mark.TerritoryId), null,
                    point?.Matches(mark.TargetId, mark.MapId) == true ? point : null));
            }
        }
#endif
        return new(travelStatus, huntLocal.TabBills, marks.ToArray(), point);
    }

    private static string FateLevel(HuntsFateRow row) => row.Level is { } level ? $"Level {level}" : "Level unknown";

    private static void DrawWatchedFateStar(ImDrawListPtr ink, Vector2 center, float size) {
        uint colour = ImGui.GetColorU32(new Vector4(.95f, .77f, .37f, 1));
        Vector2 Tip(int i, float radius) {
            float angle = (i * MathF.PI / 5) - MathF.PI / 2;
            return center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * size * radius;
        }
        for (int i = 0; i < 10; i += 2) {
            var inner = Tip(i + 1, .19f);
            ink.AddTriangleFilled(center, Tip(i, .43f), inner, colour);
            ink.AddTriangleFilled(center, inner, Tip(i + 2, .43f), colour);
        }
    }

    // 0.0.127: the FATEs-here row click (framework thread): the FATE's live position, one map and one chat line.
    private void FlagFate(ushort fateId, uint mapId, string name) {
        if (LiveFateLink(fateId, mapId) is not { } link) return;
        if (!huntMapGui.OpenMapWithMapLink(link)) { chatGui.Print($"{name}: couldn't open the map.", "Gillions"); return; }
        chatGui.Print($"{name} marked on your map.", "Gillions");
    }

    private static string LastSeenLabel(DateTime seen, DateTime now) {
        var age = now - seen;
        if (age.TotalMinutes < 1) return "Last seen <1 min ago";
        if (age.TotalHours < 1) return $"Last seen {(int)age.TotalMinutes} min ago";
        return $"Last seen {seen.ToLocalTime():t}";
    }
}
