#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

public sealed partial class Plugin {
    private const string HuntDeferHeader = "x-gillions-hunt-defer-capability";
    private const string TrackedFatesHeader = "x-gillions-tracked-fates-capability";
    private readonly HuntDeferState huntDefer = new();
    private readonly FateAlertOccurrences fateAlerts = new();
    private readonly IFateTable huntFateTable;
    private readonly IPlayerState huntPlayerState;
    private bool huntDeferSupported;
    private TrackedFates? trackedFates;
    private uint trackedFateWorld, awarenessWorld;
    private int ignoredSonarLines;
    private long nextAwarenessRead;
    private WebsiteResponseClock? huntAwarenessClock;
    private uint currentHuntWorld;
    private bool exactHuntFlag;
    private (DateTime Until, int Instance, MapLinkPayload Link)? huntSonar;
    private readonly Dictionary<uint, (DateTime Until, MapLinkPayload Link)> sonarFates = new();
    private readonly Dictionary<uint, LocalFate> localFates = new();
    private (uint World, uint Territory, uint Map, uint Instance)? sampledFateZone;
    private (uint World, uint Territory, uint Map, uint Instance)? settledAwarenessZone;
    private HuntAvailability currentHuntAvailability;
    private DateTime? currentBRankSeenAt;

    private sealed record LocalFate(uint Territory, uint Map, uint Instance, int Start, DateTime Until, bool Running, MapLinkPayload? Link);

    private void ApplyHuntAwareness(string json, uint world) {
        using var response = JsonDocument.Parse(json);
        var root = response.RootElement;
        huntDeferSupported = root.TryGetProperty("huntDefer", out var defer) && HuntMapPolicy.Exact(defer, "schemaVersion")
            && defer.GetProperty("schemaVersion").ValueKind == JsonValueKind.Number
            && defer.GetProperty("schemaVersion").TryGetInt32(out var schema) && schema == 1;
        if (!huntDeferSupported) ForgetAwareHunt();

        TrackedFates? next = null;
        try {
            if (root.TryGetProperty("trackedFates", out var field)) next = TrackedFates.Parse(field, trackedFates);
        } catch (Exception e) when (e is InvalidOperationException or FormatException or OverflowException) {
            // An invalid optional field cannot interfere with ordinary presence.
        }
        trackedFates = next;
        trackedFateWorld = world;

    }

    private void ForgetAwareHunt() {
        huntDefer.ForgetCurrent();
        RetireAwareHuntFlag();
    }

    private void RetireAwareHuntFlag() {
        huntDefer.RetirePresentation();
        huntAwarenessClock = null;
        currentBRankSeenAt = null;
        huntSonar = null;
        currentHuntAvailability = HuntAvailability.Unknown;
    }

    private void ResetHuntAwareness() {
        SuspendHuntAwareness();
        huntDefer.Reset();
        awarenessWorld = 0;
        sonarFates.Clear(); localFates.Clear(); fateAlerts.Clear();
        sampledFateZone = settledAwarenessZone = null;
    }

    private void SuspendHuntAwareness() {
        huntDeferSupported = false;
        ForgetAwareHunt();
        trackedFates = null;
        trackedFateWorld = 0;
    }

    private uint AwarenessWorld() => huntPlayerState.IsLoaded ? huntPlayerState.CurrentWorld.RowId : 0;

    private bool HuntAwarenessReady() => !disposed && HasPairedSession && activeOwnedState is not null
        && clientState.IsLoggedIn && objects.LocalPlayer is not null
        && !marketConditions[ConditionFlag.BetweenAreas] && !marketConditions[ConditionFlag.BetweenAreas51]
        && !marketConditions[ConditionFlag.LoggingOut] && !marketConditions[ConditionFlag.ReadyingVisitOtherWorld]
        && !marketConditions[ConditionFlag.WaitingToVisitOtherWorld];

    private HuntMapRequest? LatestAwareHunt(uint world) => huntDeferSupported && HuntReceivingEnabled && world != 0
        && currentHuntWorld == world ? huntDefer.Current : null;

    private HuntMapRequest? CurrentAwareHunt(uint world) => LatestAwareHunt(world) is { } command && huntDefer.CanDefer
        && HuntDeferState.Reason(command) is not null && huntAwarenessClock?.Unexpired(command.ExpiresAtUtc) == true ? command : null;

    private HuntDeferAction? PlanHuntDefer(bool recheckObjectTable = false) {
        if (!HuntAwarenessReady()) return null;
        var world = AwarenessWorld();
        if (LatestAwareHunt(world) is not { } command) return null;
        var availability = CurrentAwareHunt(world) is null ? HuntAvailability.Unknown : currentHuntAvailability;
        var now = SiteClock.UtcNow;
        if (HasCurrentHuntRelay(command, now)) availability = HuntAvailability.Up;
        else if (sampledFateZone != (currentHuntWorld, (uint)clientState.TerritoryType, clientState.MapId, clientState.Instance)
            && HuntDeferState.Reason(command) == HuntDeferState.FateNotUp) availability = HuntAvailability.Unknown;
        var action = huntDefer.Plan(command, availability, world, now);
        if (action?.Reason == HuntDeferState.BRankNotSeen && recheckObjectTable)
            return huntDefer.Plan(command, ObserveBRank(command).Availability, world, now);
        return action;
    }

    // 0.0.129.6 (PP 12-19): both sighting paths (the command, and a B rank seen later) ask this before flagging.
    private bool HuntSightingAllowed(HuntMapRequest command) => !HuntRouteOwnFlags.DropsUnaskedSighting(command.ExplicitClick, sighting: true,
        permissionAuthority.Allows("automaticHuntMaps", configuration.AutomaticallyShowHuntMap, Environment.TickCount64));

    private bool OpenExactHuntFlag(HuntMapRequest command, MapLinkPayload link) {
        var opened = huntMapGui.OpenMapWithMapLink(link);
        if (opened) chatGui.Print($"{HuntMonsterName.Display(command.TargetName)}: sighting marked on your map.", "Gillions");
        return opened;
    }

    private MapLinkPayload? BeginAwareHunt(HuntMapRequest command, WebsiteResponseClock clock) {
        ForgetAwareHunt();
        if (!huntDeferSupported || command.ContractVersion != 2 || !HuntAwarenessReady()) return null;
        huntDefer.Consumed(command);
        currentHuntWorld = AwarenessWorld();
        huntAwarenessClock = clock;
        exactHuntFlag = false;
        if (HuntDeferState.Reason(command) != HuntDeferState.BRankNotSeen) return null;
        var mark = ObserveBRank(command);
        if (mark.Availability == HuntAvailability.Up) {
            currentHuntAvailability = mark.Availability;
            currentBRankSeenAt = BRankSightingTime(mark.Link, SiteClock.UtcNow);
        }
        exactHuntFlag = mark.Link is not null;
        return mark.Link;
    }

    private (HuntAvailability Availability, MapLinkPayload? Link) ObserveBRank(HuntMapRequest command) {
        var relay = HasCurrentHuntRelay(command, SiteClock.UtcNow) ? huntSonar!.Value.Link : null;
        if (clientState.TerritoryType != command.TerritoryId || clientState.MapId != command.MapId)
            return BRankSighting.Resolve(false, null, relay, false);
        if (ValidatedAwarenessMap(command.TerritoryId, command.MapId) is not { } map || objects.LocalPlayer is not { } player)
            return (HuntAvailability.Unknown, null);
        var nameId = HuntNpcNameId(command.TargetId);
        if (nameId == 0) return (HuntAvailability.Unknown, null);
        foreach (var actor in objects) {
            if (actor is not IBattleNpc npc || npc.NameId != nameId || npc.CurrentHp == 0) continue;
            return BRankSighting.Resolve(true, PositionLink(command.TerritoryId, map, npc.Position), relay, false);
        }
        if (relay is not null) return (HuntAvailability.Up, relay);
        // The spawn carries map XY only. Flight cannot establish that the spawn is within load range.
        var playerMap = MapUtil.WorldToMap(new Vector2(player.Position.X, player.Position.Z), map);
        var radiusOnMap = MapUtil.ConvertWorldCoordXZToMapCoord(40, map.SizeFactor, 0)
            - MapUtil.ConvertWorldCoordXZToMapCoord(0, map.SizeFactor, 0);
        var nearby = Vector2.DistanceSquared(playerMap, new(command.MapX, command.MapY)) <= radiusOnMap * radiusOnMap;
        return BRankSighting.Resolve(false, null, relay, nearby, inFlight: marketConditions[ConditionFlag.InFlight]);
    }

    private DateTime BRankSightingTime(MapLinkPayload? link, DateTime now) =>
        huntSonar is { } sighting && ReferenceEquals(link, sighting.Link) ? sighting.Until.AddSeconds(-60) : now;

    private bool HasCurrentHuntRelay(HuntMapRequest command, DateTime now) => configuration.UseSonarChatMessages
        && huntSonar is { } relay && relay.Until > now
        && (clientState.TerritoryType != command.TerritoryId || relay.Instance == clientState.Instance);

    private uint HuntNpcNameId(uint targetId) => dataManager.GetExcelSheet<MobHuntTarget>().GetRowOrDefault(targetId)?.Name.RowId ?? 0;

    private void ObserveWaitingBRanks(IEnumerable<HuntDeferState.WaitingTarget> waiting) {
        var ranks = waiting.Where(target => target.FateId is null)
            .Select(target => (Target: target, NameId: HuntNpcNameId(target.TargetId))).Where(rank => rank.NameId != 0)
            .ToLookup(rank => rank.NameId, rank => rank.Target);
        if (ranks.Count == 0) return;
        foreach (var actor in objects) {
            if (actor is not IBattleNpc npc || npc.CurrentHp == 0) continue;
            foreach (var target in ranks[npc.NameId]) huntDefer.SawUp(target);
        }
    }

    private void TickHuntAwareness() {
        var stamp = Environment.TickCount64;
        if (!permissionAuthority.Fresh(stamp)) SuspendHuntAwareness();
        var siteWatches = watchedFatePoll.WatchedIds(stamp);
        if (!huntDeferSupported && trackedFates is null && siteWatches is null) return;
        if (!HuntAwarenessReady()) { sampledFateZone = settledAwarenessZone = null; return; }
        if (stamp < nextAwarenessRead) return;
        nextAwarenessRead = stamp + 3000;
        var world = AwarenessWorld();
        if (world == 0) return;
        if (awarenessWorld != world) {
            awarenessWorld = world;
            localFates.Clear(); sonarFates.Clear(); fateAlerts.ClearLegacy();
        }
        var now = SiteClock.UtcNow;
        var legacy = watchedFatePoll.LegacyFallback ? trackedFates : null;
        IReadOnlyCollection<uint> watchIds = siteWatches ?? (IReadOnlyCollection<uint>?)legacy?.Items.Keys ?? Array.Empty<uint>();
        if (siteWatches is not null || legacy is not null) {
            fateAlerts.Retain(watchIds);
            foreach (var id in sonarFates.Keys.Where(id => !watchIds.Contains(id)).ToArray()) sonarFates.Remove(id);
            foreach (var id in localFates.Keys.Where(id => !watchIds.Contains(id)).ToArray()) localFates.Remove(id);
        }
        var command = CurrentAwareHunt(world);
        var zone = (World: world, Territory: (uint)clientState.TerritoryType, Map: clientState.MapId, Instance: clientState.Instance);
        var settled = settledAwarenessZone == zone;
        settledAwarenessZone = zone;
        var huntFateId = command?.FateId;
        var huntFate = huntFateId is not null && command!.TerritoryId == zone.Territory && command.MapId == zone.Map;
        var waiting = huntDeferSupported && HuntReceivingEnabled
            ? huntDefer.Waiting(world, now).Where(target => target.TerritoryId == zone.Territory && target.MapId == zone.Map).ToArray() : [];
        Dictionary<uint, LocalFate>? local = null;
        if (settled && !inDuty && !clientState.IsPvP && !clientState.IsGPosing) {
            var watchedFates = waiting.Where(target => target.FateId.HasValue).Select(target => target.FateId!.Value).ToHashSet();
            if (huntFate) watchedFates.Add(huntFateId!.Value);
            if (configuration.TrackedFateAlerts) watchedFates.UnionWith(watchIds);
            if (watchedFates.Count > 0) local = ReadAwarenessFates(zone.Territory, zone.Map, zone.Instance, watchedFates, now);
            if (waiting.Length > 0) ObserveWaitingBRanks(waiting);
        }
        sampledFateZone = local is null ? null : zone;
        if (local is not null) {
            foreach (var target in waiting)
                if (target.FateId is { } id && local.TryGetValue(id, out var running) && running.Running) huntDefer.SawUp(target);
            foreach (var id in localFates.Keys.Where(id => localFates[id].Territory == zone.Territory && localFates[id].Map == zone.Map
                && localFates[id].Instance == zone.Instance && !local.ContainsKey(id)).ToArray()) localFates.Remove(id);
            foreach (var (id, fate) in local) if (watchIds.Contains(id)) localFates[id] = fate;
        }
        if (command is not null) {
            if (HuntDeferState.Reason(command) == HuntDeferState.BRankNotSeen) {
                var mark = ObserveBRank(command);
                currentHuntAvailability = settled || mark.Availability == HuntAvailability.Up ? mark.Availability : HuntAvailability.Unknown;
                if (mark.Availability == HuntAvailability.Up) currentBRankSeenAt = BRankSightingTime(mark.Link, now);
                if (mark.Link is not null && huntAwarenessClock is { } clock)
                    RememberHuntTabMap(command, mark.Link, clock);
                if (!exactHuntFlag && !huntMapPollInFlight && mark.Link is not null && HuntSightingAllowed(command)) {
                    exactHuntFlag = true;
                    OpenExactHuntFlag(command, mark.Link);
                }
            } else {
                currentHuntAvailability = !huntFate || local is null ? HuntAvailability.Unknown
                    : local.TryGetValue(huntFateId!.Value, out var f) && f.Running ? HuntAvailability.Up : HuntAvailability.NotSeen;
            }
        }
        TickTrackedFateAlerts(now, stamp, world, settled, watchIds, legacy);
    }

    private Dictionary<uint, LocalFate>? ReadAwarenessFates(uint territory, uint mapId, uint instance, HashSet<uint> watchedFates, DateTime now) {
        if (!FatePolicy.Compatible(fateLocal.ObservedSource) || huntFateTable.Length is < 0 or > FatePolicy.MaximumRows
            || ValidatedAwarenessMap(territory, mapId) is not { } map) return null;
        var result = new Dictionary<uint, LocalFate>();
        var count = huntFateTable.Length;
        for (var index = 0; index < count; index++) {
            var fate = huntFateTable[index];
            if (fate is null || !huntFateTable.IsValid(fate)) continue;
            var id = fate.FateId;
            if (!watchedFates.Contains(id) || fate.TerritoryType.RowId != territory) continue;
            var state = FatePolicy.State((byte)fate.State);
            if (state?.Kind is not ("running" or "preparing")) continue;
            var running = state.Kind == "running";
            var until = now.AddSeconds(Math.Clamp(fate.TimeRemaining, 30, 3600));
            result[id] = new(territory, mapId, instance, running ? fate.StartTimeEpoch : 0, until, running, PositionLink(territory, map, fate.Position));
        }
        return count == huntFateTable.Length ? result : null;
    }

    private void TickTrackedFateAlerts(DateTime now, long stamp, uint world, bool settled,
        IReadOnlyCollection<uint> watchIds, TrackedFates? legacy) {
        if (!configuration.TrackedFateAlerts) return;
        var worldName = CurrentFateWorld();
        if (worldName.Length == 0) return;
        foreach (var id in watchIds) {
            var local = localFates.TryGetValue(id, out var seen) && seen.Until > now ? seen : null;
            MapLinkPayload? relay = configuration.UseSonarChatMessages
                && sonarFates.TryGetValue(id, out var sighting) && sighting.Until > now ? sighting.Link : null;
            var item = legacy?.Items.GetValueOrDefault(id);
            var inZone = clientState.TerritoryType == (local?.Territory ?? item?.TerritoryId ?? relay?.TerritoryType.RowId)
                && clientState.MapId == (local?.Map ?? item?.MapId ?? relay?.Map.RowId);
            if (inZone && !settled) continue; // Let the first in-zone table read supply the link.
            var remote = trackedFateWorld == world && legacy?.Running.Contains(id) == true;
            var link = inZone && local?.Instance == clientState.Instance ? local.Link : relay;
            if (item is null && local is not null) item = DescribeWatchedFate(id, local.Territory, local.Map);
            if (item is null && relay is not null) item = DescribeWatchedFate(id, relay.TerritoryType.RowId, relay.Map.RowId);
            if (fateAlerts.ObserveLocal(id, worldName, item is not null && (local is not null || relay is not null || remote),
                local?.Start ?? 0, enabled: true, now))
                PrintTrackedFateAlert(item!, link, endsAt: local is { Running: true } ? local.Until : null);
        }
        foreach (var occurrence in watchedFatePoll.Active(stamp)) {
            if (!fateAlerts.ObserveSite(occurrence.Id, occurrence.Fate.FateId, occurrence.World, now, occurrence.EndsAt)) continue;
            var elsewhere = string.Equals(worldName, occurrence.World, StringComparison.OrdinalIgnoreCase)
                ? null : $"{occurrence.World} ({occurrence.DataCentre})";
            PrintTrackedFateAlert(occurrence.Fate, null, elsewhere, occurrence.EndsAt);
        }
    }

    private TrackedFate? DescribeWatchedFate(uint id, uint territory, uint map) {
        if (dataManager.GetExcelSheet<Fate>().GetRowOrDefault(id)?.Name.ExtractText() is not { Length: > 0 } name) return null;
        var zone = dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory)?.PlaceName.ValueNullable?.Name.ExtractText();
        return new(id, name, territory, map, zone ?? "", null);
    }

    private void PrintTrackedFateAlert(TrackedFate fate, MapLinkPayload? link, string? elsewhere = null, DateTime? endsAt = null) {
        string place = string.IsNullOrEmpty(fate.ZoneName) ? "" : $" in {fate.ZoneName}";
        string region = elsewhere is null ? "" : $" on {elsewhere}";
        int seconds = endsAt is { } end ? (int)Math.Clamp(Math.Ceiling((end - SiteClock.UtcNow).TotalSeconds), 0, 32767) : 0;
        string time = seconds > 0 ? $" · {seconds / 60:00}:{seconds % 60:00} left" : "";
        var message = new SeStringBuilder().AddText($"[Gillions] Watched FATE {fate.Name}{place}{region}{time}");
        if (link is not null) message.AddText(" ").Append(SeString.CreateMapLink(fate.TerritoryId, fate.MapId, link.RawX, link.RawY));
        else if (fate.Location is { } point && ValidatedAwarenessMap(fate.TerritoryId, fate.MapId) is not null)
            message.AddText(" ").Append(SeString.CreateMapLink(fate.TerritoryId, fate.MapId, point.MapX, point.MapY));
        chatGui.Print(new XivChatEntry { Type = AlertChatType(configuration.TrackedFateChatTab), Message = message.Build(), Silent = true });
        watchedFateNotifications.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification {
            Title = fate.Name,
            Content = $"Watched FATE{place}{region}{time}",
            Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info
        });
        if (configuration.TrackedFateAlertSound) UIGlobals.PlayChatSoundEffect(1);
    }

    private Map? ValidatedAwarenessMap(uint territory, uint mapId) {
        var map = dataManager.GetExcelSheet<Map>().GetRowOrDefault(mapId);
        return map is { SizeFactor: > 0 } value && value.TerritoryType.RowId == territory ? value : null;
    }

    private static MapLinkPayload? PositionLink(uint territory, Map map, Vector3 position) {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Z) || Math.Abs(position.X) > 4096 || Math.Abs(position.Z) > 4096) return null;
        return new(territory, map.RowId, (int)Math.Round(position.X * 1000), (int)Math.Round(position.Z * 1000));
    }

    private void ReadSonarChat(IHandleableChatMessage message) {
        if (!configuration.UseSonarChatMessages || !SonarChatRelay.IsSender(message.OriginalSender.ExtractText())
            || !HuntAwarenessReady()) return;
        var siteWatches = watchedFatePoll.WatchedIds(Environment.TickCount64);
        if (!huntDeferSupported && trackedFates is null && siteWatches is not { Count: > 0 }) return;
        try {
            if (TryReadSonarChat(message, siteWatches)) return;
        } catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException or IOException) { }
        if (ignoredSonarLines < int.MaxValue) ignoredSonarLines++;
    }

    private bool TryReadSonarChat(IHandleableChatMessage message, IReadOnlyCollection<uint>? siteWatches) {
        if (message.OriginalMessage.ByteLength > 2048) return false;
        var links = SeString.Parse(message.OriginalMessage.Data.Span).Payloads.OfType<MapLinkPayload>().Take(2).ToArray();
        if (links.Length != 1) return false;
        var link = links[0];
        var territory = link.TerritoryType.RowId;
        var map = link.Map.RowId;
        if (ValidatedAwarenessMap(territory, map) is null || Math.Abs((long)link.RawX) > 4096000 || Math.Abs((long)link.RawY) > 4096000) return false;
        var worldId = AwarenessWorld();
        if (worldId == 0 || awarenessWorld != worldId) return false;
        var world = huntPlayerState.CurrentWorld.Value.Name.ExtractText();
        var content = message.OriginalMessage.ExtractText();
        var instance = SonarChatRelay.Instance(content);
        var now = SiteClock.UtcNow;
        var command = CurrentAwareHunt(worldId);
        var bRank = command is not null && HuntDeferState.Reason(command) == HuntDeferState.BRankNotSeen;
        var matched = command is not null && command.TerritoryId == territory && command.MapId == map
            && SonarChatRelay.Matches(content, world, bRank ? HuntMonsterName.Display(command.TargetName) : command.FateName ?? "", bRank);
        if (matched) huntSonar = (now.AddSeconds(60), instance, link);
        if (huntDeferSupported && HuntReceivingEnabled && (territory != clientState.TerritoryType || instance == clientState.Instance)) {
            foreach (var target in huntDefer.Waiting(worldId, now)) {
                if (target.TerritoryId != territory || target.MapId != map
                    || !SonarChatRelay.Matches(content, world, target.Name, target.FateId is null)) continue;
                huntDefer.SawUp(target);
                matched = true;
            }
        }
        if (!configuration.TrackedFateAlerts) return matched;
        var candidates = siteWatches is not null
            ? siteWatches.Select(id => DescribeWatchedFate(id, territory, map)).OfType<TrackedFate>()
            : watchedFatePoll.LegacyFallback && trackedFates is { } tracked ? tracked.Items.Values : Enumerable.Empty<TrackedFate>();
        var matches = candidates.Where(f => f.TerritoryId == territory && f.MapId == map
            && SonarChatRelay.Matches(content, world, f.Name, false)).Take(2).ToArray();
        if (matches.Length != 1) return matched;
        var id = matches[0].FateId;
        if (!sonarFates.TryGetValue(id, out var prior) || prior.Until <= now) sonarFates[id] = (now.AddMinutes(30), link);
        return true;
    }

    private static XivChatType AlertChatType(int tab) => tab switch {
        1 => XivChatType.SystemMessage,
        2 => XivChatType.Notice,
        _ => XivChatType.Echo,
    };

    private void DrawHuntAwarenessSettings() {
        var alerts = configuration.TrackedFateAlerts;
        var sound = configuration.TrackedFateAlertSound;
        var tab = Math.Clamp(configuration.TrackedFateChatTab, 0, 2);
        var sonar = configuration.UseSonarChatMessages;
        SettingsGroup("Alerts");
        if (ImGui.Checkbox("FATE alerts in game", ref alerts)) QueueUiAction(() => { configuration.TrackedFateAlerts = alerts; RequestConfigurationSave(); });
        SettingsHelp("Show a notification and chat line when a watched FATE is spotted.");
        ImGui.BeginDisabled(!alerts);
        if (ImGui.Checkbox("Alert sound", ref sound)) QueueUiAction(() => { configuration.TrackedFateAlertSound = sound; RequestConfigurationSave(); });
        SettingsHelp("Play a sound with the chat alert.");
        if (ImGui.Combo("Chat tab", ref tab, "Echo\0System messages\0Notices\0"))
            QueueUiAction(() => { configuration.TrackedFateChatTab = tab; RequestConfigurationSave(); });
        ImGui.EndDisabled();
        SettingsGroup("Sighting sources");
        if (ImGui.Checkbox("Use Sonar's chat messages", ref sonar)) QueueUiAction(() => {
            configuration.UseSonarChatMessages = sonar;
            if (!sonar) { huntSonar = null; sonarFates.Clear(); currentHuntAvailability = HuntAvailability.Unknown; }
            RequestConfigurationSave();
        });
        SettingsHelp("Use Sonar chat reports for supported Hunt and FATE sightings.");
    }
}
#endif
