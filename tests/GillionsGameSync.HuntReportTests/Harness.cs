// The game's and Dalamud's side as plain values, and the plugin's other parts reduced to what the real Hunt path reads.
// The path itself (generated/PluginPaths.cs and PluginHuntRouteReport.cs) is the plugin's own code.
using System.Collections;
using System.Net;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Lumina.Excel.Sheets;

namespace Dalamud.Game.ClientState.Conditions {
    internal enum ConditionFlag { BetweenAreas, BetweenAreas51, LoggingOut, ReadyingVisitOtherWorld, WaitingToVisitOtherWorld, InFlight }
}

namespace Dalamud.Game.Text.SeStringHandling.Payloads {
    // Dalamud's own conversions for a map with no offset; 100 is the size factor of the maps used here.
    internal sealed class MapLinkPayload(uint territory, uint map, int rawX, int rawY) {
        internal MapLinkPayload(uint territory, uint map, float x, float y) : this(territory, map, Raw(x), Raw(y)) { }
        internal uint Territory => territory;
        internal uint MapRow => map;
        internal int RawX => rawX;
        internal int RawY => rawY;
        internal float XCoord => Shown(rawX);
        internal float YCoord => Shown(rawY);
        private static int Raw(float shown) => (int)((((shown - 1f) / 41f * 2048f) - 1024f) * 1000f);
        private static float Shown(int raw) => (41f * ((raw / 1000f + 1024f) / 2048f)) + 1f;
    }
}

namespace Dalamud.Utility {
    internal static class MapUtil {
        internal static float ConvertWorldCoordXZToMapCoord(float value, uint scale, int offset) => 0.02f * offset + 2048f / scale + 0.02f * value + 1f;
        internal static Vector2 WorldToMap(Vector2 world, Map map) =>
            new(ConvertWorldCoordXZToMapCoord(world.X, map.SizeFactor, 0), ConvertWorldCoordXZToMapCoord(world.Y, map.SizeFactor, 0));
    }
}

namespace Lumina.Excel.Sheets {
    internal readonly record struct RowReference(uint RowId);
    internal readonly record struct Map(uint RowId, ushort SizeFactor, RowReference TerritoryType);
    internal readonly record struct MobHuntTarget(uint RowId, RowReference Name);
}

namespace GillionsGameSync {
    internal interface IBattleNpc { uint NameId { get; } uint CurrentHp { get; } Vector3 Position { get; } }
    internal sealed record Monster(uint NameId, uint CurrentHp, Vector3 Position) : IBattleNpc;
    internal sealed record Player(Vector3 Position);
    internal sealed class Objects : IEnumerable {
        internal Player? LocalPlayer;
        internal readonly List<object> Loaded = [];
        public IEnumerator GetEnumerator() => Loaded.GetEnumerator();
    }
    internal sealed class Sheet<T>(Func<uint, T?> row) where T : struct { internal T? GetRowOrDefault(uint id) => row(id); }
    internal sealed record Repository(string Version);
    internal sealed class GameFiles { internal readonly Dictionary<string, Repository> Repositories = new() { ["ffxiv"] = new("2026.11.25.0000.0000") }; }
    internal sealed class GameSheets {
        internal readonly GameFiles GameData = new();
        internal Sheet<T> GetExcelSheet<T>() where T : struct => new(id =>
            typeof(T) == typeof(Map) ? (T)(object)new Map(id, 100, new(Fixture.Territory))
            : typeof(T) == typeof(MobHuntTarget) ? (T)(object)new MobHuntTarget(id, new(Fixture.NameId)) : null);
    }
    internal sealed class Client { internal bool IsLoggedIn = true; internal uint TerritoryType = Fixture.Territory, MapId = Fixture.MapId, Instance = 0; }
    internal sealed class PlayerFacts { internal bool IsLoaded = true; internal RowReference CurrentWorld = new(66); }
    internal sealed class Conditions { internal bool this[ConditionFlag flag] => false; }
    internal sealed class Chat { internal readonly List<string> Lines = []; internal void Print(string line, string tag) => Lines.Add(line); }
    internal sealed class GameMap {
        internal readonly List<MapLinkPayload> Flags = [];
        internal bool OpenMapWithMapLink(MapLinkPayload link) { Flags.Add(link); return true; }
    }
    internal sealed class Log { internal void Information(string line, params object?[] values) { } }
    internal sealed record Session(string Origin);
    internal sealed class Configuration {
        internal bool UseSonarChatMessages = true, AutomaticallyShowHuntMap = true, SkipHuntFateTargets;
        internal Session ActiveSession = new("https://test.gillions.app");
    }
    internal sealed class Authority {
        internal bool Fresh(long tick) => true;
        internal bool Allows(string key, bool local, long tick) => local;
    }
    internal sealed class Frame { internal Task RunOnFrameworkThread(Action action) { action(); return Task.CompletedTask; } }
    internal sealed record ClientProfile(string ProductName);
    public enum SyncRequestMode { Personal }
    public sealed record SyncRequestPermit(string Origin, string Token, CancellationToken Cancellation, ulong ContentId = 0, int Session = 0);
    internal sealed record TravelDestination(uint AetheryteId, uint TerritoryId, uint? ObservedListGil, bool? Free, bool? Favored);
    internal sealed record TravelObservation(uint TerritoryId, DateTime ObservedAtUtc, TravelDestination[] Destinations);
    internal sealed class TravelView { internal TravelObservation? Current(ulong character, DateTime now) => null; }
    internal sealed record HuntProgressRow(string Key, string Name, bool Complete = false);
    internal sealed class BillView { internal HuntTabBills TabBills = HuntTabBills.Unknown; }
    internal sealed record FateTiming(int StartTimeEpoch, short DurationSeconds);
    internal sealed record FateContext(ulong LocalCharacter, uint World, uint Territory, uint Instance);
    internal sealed class FateView { internal HuntsFates Hunts = HuntsFates.Unavailable; internal bool CanFlag(HuntsFates snapshot) => ReferenceEquals(snapshot, Hunts); }
    internal sealed class Contact { internal bool Lost = false; }
    internal sealed class Behind { internal int Count; internal void Pending(SyncCategory category, long now, JournalReason reason) => Count++; }

    // The website: keeps the bytes of every request and acknowledges the plan, unless a case gives other answers.
    internal sealed class Website : HttpMessageHandler {
        internal readonly List<byte[]> Bodies = [];
        internal Func<(int Status, string Text, int RetryAfter)?>? Answer;
        internal Action? Under; // what happens while a request is under way
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) {
            var body = await request.Content!.ReadAsByteArrayAsync(cancellation);
            Bodies.Add(body);
            Under?.Invoke();
            if (Answer?.Invoke() is { } answer) {
                var other = new HttpResponseMessage((HttpStatusCode)answer.Status) { RequestMessage = request, Content = new StringContent(answer.Text) };
                if (answer.RetryAfter > 0) other.Headers.RetryAfter = new(TimeSpan.FromSeconds(answer.RetryAfter));
                return other;
            }
            long revision = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("planRevision").GetInt64();
            return new(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent($$"""{"ok":true,"planRevision":{{revision}}}""") };
        }
    }

    public sealed partial class Plugin {
        private const string PluginVersion = "0.0.0";
        internal readonly Objects objects = new();
        internal readonly Client clientState = new();
        internal readonly PlayerFacts playerState = new(), huntPlayerState = new();
        internal readonly Configuration configuration = new();
        internal readonly GameMap huntMapGui = new();
        internal readonly Chat chatGui = new();
        internal readonly FateView fateLocal = new();
        internal readonly BillView huntLocal = new();
        internal readonly Website Site = new();
        private readonly GameSheets dataManager = new();
        private readonly Conditions marketConditions = new();
        private readonly Log log = new();
        private readonly Authority permissionAuthority = new();
        private readonly Frame framework = new();
        private readonly ClientProfile RetainerClient = new("GillionsGameSync");
        internal readonly Contact contact = new();
        private readonly TravelView travelLocal = new();
        private readonly Behind behind = new();
        private readonly HttpClient personalHttp;
        private readonly object? activeOwnedState = new();
        private readonly bool disposed = false;
        internal Plugin() => personalHttp = new(Site);

        // What the generated methods read and write; each is the plugin's own field of the same name.
        private readonly HuntDeferState huntDefer = new();
        private readonly HuntRouteFollower huntRouteFollower = new();
        private readonly HuntRouteShownFlag huntRouteShown = new();
        private readonly HuntFlagGate huntFlagGate = new();
        private readonly HuntRouteClickLatch huntRouteClick = new();
        private readonly HuntHeldWebsiteFlag<HeldWebsiteFlag> huntHeldWebsiteFlag = new();
        private bool huntDeferSupported = true, exactHuntFlag, huntMapPollInFlight, huntRouteSiteChoice, huntRouteSiteWebsite;
        private uint currentHuntWorld;
        private WebsiteResponseClock? huntAwarenessClock;
        private HuntAvailability currentHuntAvailability;
        private DateTime? currentBRankSeenAt;
        private (DateTime Until, int Instance, MapLinkPayload Link)? huntSonar;
        private HuntTabMapPoint? huntTabMap;
        private HuntRoutePlan huntRoutePlan = HuntRoutePlan.Empty;
        private RouteStop[] huntRouteSkipped = [];
        private string? huntRouteFlaggedKey, huntRouteArrivalKey, huntRouteSiteChosen;
        private string huntRouteSignature = "";
        private long huntRouteNextCheck;
        private RouteChange huntRoutePendingTrigger;
        private const int HuntRouteQuoteLimit = 4096;
        private readonly Dictionary<(uint From, uint Aetheryte), uint> huntRouteQuotes = [];
        private readonly HashSet<(uint From, uint Aetheryte, uint Gil)> huntRouteLogged = [];
        private int huntRouteQuoteVersion;
        private ulong huntRouteCharacter, activeRetainerCharacterContentId;
        private DateTime huntRouteQuotesAt;
        private bool huntOverlayPlayerOpened;
        internal bool TravelEnabled = true; // the location permission
        internal int Session, ContactsProven;
        internal readonly List<Exception?> Failures = [];

        private static bool SitePermissionOrigin => true;
        private static bool HasPairedSession => true;
        private static bool HuntReceivingEnabled => true;
        private static bool HuntRouteAutoFlags => true;
        private static bool HuntRouteReporting => true;
        private static bool HuntRouteBetweenAreas => false;
        internal bool PageOpen = true; // the Hunts page, or an overlay that counts as one
        private bool HuntsPageOpen => PageOpen;
        private static bool HuntRouteActive => true;
        private readonly Task<HuntRouteGeography>? huntRouteGeography = null;
        private static HuntSpawnFile? HuntSpawns => null;
        private static bool ExplicitPermission(string key) => true;
        private static bool PersonalEnabled(string key) => true;
        private static bool HuntFocusActive(DateTime now) => false;
        private bool PermitIsCurrent(SyncRequestPermit permit) => permit.ContentId == activeRetainerCharacterContentId && permit.Session == Session;
        private SyncRequestPermit CapturePermit(SyncRequestMode mode) => new(configuration.ActiveSession.Origin, "fixture", default, activeRetainerCharacterContentId, Session);
        private static void RequireDispatch(HttpRequestMessage request, SyncRequestPermit permit) { }
        private static async Task<GillionsHttpException?> ReadPersonalUploadFailureAsync(HttpResponseMessage response, CancellationToken cancellation) =>
            response.IsSuccessStatusCode ? null : await SyncResponsePolicy.ReadFailureAsync(response, cancellation);
        private void ContactProven(long now) => ContactsProven++;
        private static void SyncSucceeded(SyncCategory category) { }
        private static void ForgetSyncCategory(SyncCategory category) { }
        private void SyncFailed(SyncCategory category, Exception? error, TimeSpan wait) => Failures.Add(error);
        private static void JournalAdd(JournalEntry entry) { }
        private static void RecordDiagnostic(string line) { }

        // The steps a case takes; each calls the real method the game would.
        internal bool CommandArrives(HuntMapRequest command, WebsiteResponseClock clock) => PresentHuntMap(command, clock, new());
        internal void AwarenessTick(HuntMapRequest command) => SeeBRank(command, true, DateTime.UtcNow);
        internal void ChatPosition(MapLinkPayload link) => huntSonar = (DateTime.UtcNow.AddSeconds(60), 0, link);
        internal void Planned(HuntRoutePlan plan, bool skipFate = false) => ApplyHuntRoute(new(plan, null, [], skipFate), RouteChange.Start, local: true);
        internal void Presence(string json) => ApplyHuntRoutePresence(json);
        // A later plan as the planner makes it: fresh, and kept when the followed target can still be routed.
        internal void Replanned(HuntRoutePlan plan, RouteChange trigger, bool skipFate = false) =>
            ApplyHuntRoute(new(plan, plan.Legs.FirstOrDefault()?.Stop.Key == (huntRouteFollower.Pinned ?? huntRouteFollower.Current) ? plan : null, [], skipFate), trigger, local: true);
        internal void Pin(HuntRoutePlan plan) { huntRouteFollower.Pin(plan.Legs[0].Stop.Key); Replanned(plan, RouteChange.Pin); }
        internal bool GamePinned => huntRouteFollower.Pinned is not null;
        // The player's choice on /hunts, as presence brings it.
        internal RouteChange OnHunts(HuntRoutePreferences choice) => huntRouteFollower.ApplySite(choice);
        // Into the followed target's zone and out again; the next plan follows as in the game.
        internal void InAndOut(HuntRoutePlan plan) {
            clientState.MapId = Fixture.MapId;
            FollowHuntRoute();
            clientState.MapId = Fixture.OtherMap;
            FollowHuntRoute();
            Replanned(plan, RouteChange.Zone);
        }
        internal void Report(HuntRouteReason reason) => QueueHuntRouteReport(reason, force: true);
        internal void Follow() => FollowHuntRoute();
        internal void Click() => FollowHuntRouteClick(huntRoutePlan.Legs[0]);
        internal void MarkOnly(int leg = 0) => MarkHuntTarget(huntRoutePlan.Legs[leg].Stop.TargetId, huntRoutePlan.Legs[leg].Stop.MapId);
        internal void ClickRow(uint target, uint map, uint fateId) => ClickHuntTarget(target, map, "Row", fateId);
        internal string? Target => huntRoutePlan.Legs.FirstOrDefault()?.Stop.Key;
        // The game's side of a login, a logout and another character; the plugin's own code runs on the next frame.
        internal void Character(ulong id) {
            activeRetainerCharacterContentId = id;
            clientState.IsLoggedIn = id != 0;
            RecordHuntRouteQuotes(new(new TeleportFares(new Dictionary<uint, TelepoPlace>(), new Dictionary<int, TelepoRelayLeg[]>()), [], null), DateTime.UtcNow);
        }
        internal void ContactIs(bool lost) { contact.Lost = lost; TickHuntRouteContact(true); }
        internal bool AwaitsContactReport => huntRouteHandBack.AwaitingAck;
        internal int Behind => behind.Count;
        internal double WaitSeconds => Math.Max(0, (huntRouteReportNotBefore - Environment.TickCount64) / 1000.0);
        internal void WaitOver() => huntRouteReportNotBefore = 0;
        internal async Task SendReports() {
            for (int i = 0; i < 4; i++) {
                TickHuntRouteReport();
                if (huntRouteReportRequest is { } sending) await sending.Task;
            }
        }
    }
}
