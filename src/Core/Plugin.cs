using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Configuration;
using Dalamud.Game.Inventory;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

internal static class GillionsEndpoints {
    public static string DefaultServerUrl {
        get {
            var configured = typeof(Plugin).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(attribute => string.Equals(attribute.Key, "GillionsPublicBaseUrl", StringComparison.Ordinal))
                ?.Value;
            return string.IsNullOrWhiteSpace(configured)
                ? throw new InvalidOperationException("GillionsPublicBaseUrl build metadata is missing.")
                : configured.TrimEnd('/');
        }
    }
}

public sealed partial class Plugin : IDalamudPlugin {
    public string Name => "Gillions Game Sync";
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IClientState clientState;
    private readonly IObjectTable objects;
    private readonly IFramework framework;
    private readonly IDataManager dataManager;
    private readonly IUnlockState unlockState;
    private readonly IGameInventory gameInventory;
    private readonly IChatGui chatGui;
    private readonly IPluginLog log;
    private readonly HuntBillLocalView huntLocal;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
#if GILLIONS_TEST_BUILD
    private readonly BeastmasterLocalView beastmasterLocal;
    private readonly DashboardLocalView dashboardLocal;
    // Testing 0.0.129.3 (Forgejo #1350): housing storage diagnostics, read-only and local only.
    private readonly HousingStorageLocal housingStorageLocal;
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // Testing 0.0.128.0: today's GC supply and provisioning missions, local only until the Site registers gc_missions.
    private readonly GcMissionsLocal gcMissionsLocal;
#endif
    private readonly SubmarineLocalView submarineLocal;
    private readonly FateLocalView fateLocal;
    private readonly FateSenderState fateSender=new();
    private readonly TravelContextLocalView travelLocal;
    private readonly TravelSyncState travelSync = new();
    private bool travelAccepted, travelInFlight;
    private readonly ResourceRetry travelRetries = new();
    private string travelBinding = "";
    private volatile string travelStatus = "";
    private string lastTravelUploadStatus = "";
    private readonly ICondition marketConditions;
    private readonly IPlayerState playerState;
    private readonly MarketContributor marketContributor;
    private readonly MarketContributionSource marketSource;
    private readonly HttpClient marketHttp = PartyFinderHttp.CreateClient();
    private string marketAcceptedGeneration = "";
    private DateTime nextMarketMaintenanceUtc;
    private readonly HttpClient personalHttp = GillionsHttp.CreateClient();
    private readonly HashSet<string> personalAccepted = new(StringComparer.Ordinal);
    private bool huntCoverageAccepted;
    private readonly HuntBillItemSync huntCoverageSync = new();
    private readonly Dictionary<string, CancellationTokenSource> personalCancellation = new(StringComparer.Ordinal);
    private bool personalInFlight;
    private string lastPersonalDispatch = "";
    private DateTime nextPersonalUtc;
    private DateTime personalRetryUtc;
    private bool observedPersonalHunts, observedPersonalSubmarines;
    private volatile string personalStatus = "Private Hunt/submarine sync OFF. Local retention and ordinary sync are independent.";
    private PartyFinderLinkRequestProcessor partyFinderLinkProcessor = new();
    private bool observedPartyFinderLinks;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private bool observedMapFlags;
#endif
    private volatile string partyFinderLinkStatus = "Party Finder website links OFF; existing item links unchanged.";
    private readonly IGameGui huntMapGui;
    private HuntMapProcessor huntMapProcessor = new();
    private readonly HuntMapNegotiation huntMapNegotiation = new();
    private readonly HuntFocusState huntFocus = new();
    private DateTime nextHuntFocusPresenceUtc;
    private volatile bool huntFocusActiveDiagnostic;
    private volatile string huntMapCapabilityDiagnostic = "negotiating V2";
    private CancellationTokenSource huntMapCancellation = new();
    private bool observedHuntMapGuidance;
    private readonly WebsiteCommandPollClock huntMapPoll = new();
    private readonly WebsiteCommandPollClock websiteItemPoll = new();
    private bool huntMapPollInFlight;
    private volatile string huntMapStatus = "Automatic Hunt maps OFF.";
#endif
    private readonly HttpClient http = GillionsHttp.CreateClient();
    private readonly HttpClient partyFinderHttp = PartyFinderHttp.CreateClient();
    private readonly PluginConfiguration configuration;
    private readonly IPartyFinderContributor partyFinderContributor;
    private readonly SyncRequestLifetime requestLifetime = new();
    private readonly DurableEvidenceBudget evidenceBudget = new();
    private readonly ObservationSavePolicy savePolicy = new();
    private readonly PluginUiRefreshPolicy uiRefreshPolicy = new();
    private OwnedCharacterState? activeOwnedState;
    private string activeGeneration = "";
    private volatile bool disposed;
    private bool logoutPending;
    private volatile PluginUiSnapshot uiState = PluginUiSnapshot.Empty;
    private string uiServerAddress = "";
    private volatile string pairingFailureMessage = "";
    private string uiPairingCode = "";
    private bool pairingInFlight;
    private CancellationTokenSource? disconnectAttempt;
    private bool observedAutomaticSync;
    private bool observedItemLinks;
    private DateTime nextRetainerUploadUtc = DateTime.MinValue;
    private DateTime nextTransientMaintenanceUtc = DateTime.MinValue;
    private readonly BackgroundObservation backgroundObservation;
    // In memory per session: a restart or character change refreshes Retainer freshness once.
    private DateTime retainerUploadedAtUtc = DateTime.MinValue;
    private string settingsMessage = "";
    // A paired background sync must never interrupt login with its settings
    // window. Open it explicitly from Dalamud configuration when needed.
    private volatile bool settingsVisible;
    private DateTime nextAutomaticSyncUtc = DateTime.MinValue;
    private DateTime nextRetainerListingCaptureUtc = DateTime.MinValue;
    private DateTime nextGilLedgerPollUtc = DateTime.MinValue;
    private DateTime nextGilLedgerUploadUtc = DateTime.MaxValue;
    private readonly InventoryUploadSchedule inventoryUploads = new();
    // A section the game says has changed goes out within seconds (EventSendSchedule).
    // Framework thread only, except the event counters, which the game's events bump with Interlocked.
    private readonly EventSendSchedule eventSends = new();
    private readonly UnlockJournal unlockJournal = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> unlockSheets = new();
    private readonly List<string> unlockSheetBatch = new(64);
    private long questRevision, characterEventRevision, currencyEventRevision, achievementEventRevision;
    private bool achievementsWereLoaded; // the game's own achievement list, as the last frame saw it
    // Only an unlock of a kind Collections holds queues a Collections send.
    private long collectibleEventRevision;
    // A Sync now pressed while another sync runs starts as soon as that one ends; framework thread only.
    // SyncNowQueue also decides the button and the window's line.
    private readonly SyncNowQueue syncNowQueue = new();
    // Background section lines that only repeat the last one are folded into a count; framework thread only.
    private readonly SectionJournalThinning sectionJournal = new();
    private readonly CharacterRefusalBackoff characterRefusals = new();
    private DateTime nextGilLedgerFlushUtc = DateTime.MinValue;
#if !GILLIONS_TEST_BUILD && !GILLIONS_PUBLIC_BUILD
    private DateTime nextItemLinkPollUtc = DateTime.MinValue;
#endif
    private DateTime nextRetainerVentureResultCaptureUtc = DateTime.MinValue;
    private DateTime nextRetainerVentureRosterCaptureUtc = DateTime.MinValue;
    private DateTime nextRetainerPresenceUtc = DateTime.MinValue;
    private string lastRetainerVentureResultProbeStatus = "inactive";
    private bool presenceInFlight;
    private int presenceFailureCount;
    // The last presence Gillions accepted this session; the Connected row reads it.
    private DateTime? lastPresenceSuccessUtc;
    private static readonly TimeSpan SitePresenceInterval = TimeSpan.FromSeconds(15);
    private ulong activeRetainerCharacterContentId;
    private bool retainerUploadServerSupported;
    // Per-section sync diagnostics for the logged-in character, this session only (framework thread).
    private bool syncStatusServerSupported;
    private readonly Dictionary<string, SyncSectionStatus> sectionStatuses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> sectionLastSent = new(StringComparer.Ordinal);
    private object? sectionStatusOwner;
    private long? lastObservedGil;
    private string? lastObservedRetainerId;
    private long? lastObservedRetainerGil;
    private RetainerBalanceRead? pendingRetainerBalance;
    private DateTime pendingRetainerBalanceSinceUtc = DateTime.MinValue;
    private readonly List<RetainerWithdrawalObservation> recentRetainerWithdrawals = [];
    private bool gilLedgerDirty;
    // The balances seen since the last ledger row, so that two actions in one burst keep a cause each.
    private readonly GilBurst gilBurst = new();
    private bool gilStepDue; // an inventory event came in: the next frame notes the balance
    private readonly List<GilLedgerLogEvidence> recentGilLedgerLogs = [];
    private readonly List<GilLedgerChatEvidence> recentGilLedgerChat = [];
    private readonly Dictionary<string, DateTime> emittedRetainerChatEvidence = new(StringComparer.Ordinal);
    private bool syncInFlight;
    private bool itemLinkPollInFlight;
    private ItemLinkRequestProcessor itemLinkRequestProcessor = new();
    private readonly PairedClientHydrationState pairedClientHydration = new();
    private int automaticScopeIndex;
    private readonly object diagnosticsLock = new();
    // Testing 0.0.129.8: the character the login flags line was last written for; framework thread only.
    private ulong loginFlagsContentId;
    // Testing 0.0.129.8, diagnostics only: the login load measure's per-frame inputs (framework thread only, no
    // allocation per frame): the FATE tab keys, and which parts changed for the first time in this frame.
    private readonly LoginPartKey[] loginFateTabKeys = new LoginPartKey[NativeLoginLoads.FateTabs];
    private readonly bool[] loginFateTabChanged = new bool[NativeLoginLoads.FateTabs];
    private readonly bool[] loginSaddlebagChanged = new bool[NativeLoginLoads.SaddlebagMeasures.Length];
    private readonly bool[] loginPlatesChanged = new bool[1];
    private readonly IGameGui saddlebagWindowGui;
    private const string SaddlebagWindow = "InventoryBuddy";
    private readonly List<string> diagnostics = [];
    private DateTime diagnosticRecordingUntilUtc = DateTime.MinValue;
    private static readonly string PluginVersion = typeof(Plugin).Assembly.GetName().Version?.ToString(4) ?? "unavailable";
#if GILLIONS_TEST_BUILD
    private const string CommandName = "/gillionssynctest";
#else
    private const string CommandName = "/gillionssync";
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // Testing 0.0.129.0: today's GC missions, now that the Site registers gc_missions (FFXIV-Gillions #1268).
    // Declared before SyncScopes, which reads it.
    private static readonly string[] TestingOnlySyncScopes = [GcMissionsPolicy.Resource];
#else
    private static readonly string[] TestingOnlySyncScopes = [];
#endif
    private static readonly string[] SyncScopes = ["inventory", "currencies", "achievements", "collectibles", "character", "quest_journal", "reputation", "shared_fates", "glamour_plates", .. TestingOnlySyncScopes];
#if GILLIONS_TEST_BUILD
    private static readonly RetainerClientProfile RetainerClient = RetainerClientPolicy.Testing;
#else
    private static readonly RetainerClientProfile RetainerClient = RetainerClientPolicy.Stable;
#endif
    private static readonly string[] CurrentChangelog = [
#if GILLIONS_TEST_BUILD
        "This Testing build keeps Hunt kills syncing through connection drops: retries at 5, 15, 30 and 60 seconds, a quick resend when Gillions finds a sample late, no permission reset on a brief drop, and an \"Export sync log\" button in Advanced. A dot in the window header shows sync health; hover it for details.",
        "Testing 0.0.109 tells Gillions when it reads a retainer's market listings again, so unchanged listings show as seen now.",
        "Testing 0.0.108 sends Collections even when one list isn't ready, names what was left out in Sync now and the log, and shows each section's last sync in Advanced.",
        "Testing 0.0.107 sends your glamour dresser contents with your inventory, after you open a dresser.",
        "Testing 0.0.106 sends facewear, hairstyle and outfit ownership for the collection galleries.",
        "Testing 0.0.103 shows location upload status and names the site used when pairing fails.",
        "Testing 0.0.102 adds Hunt target awareness and tracked FATE alerts.",
        "Testing 0.0.101.1 recovers background observation and shows appearance upload status.",
        "Testing 0.0.101 shares your full look when a hat or weapon is hidden.",
        "Testing 0.0.100 reads appearance dyes from the rendered gear.",
        "Testing 0.0.99 moves sharing controls to Gillions and sends Hunt coverage separately from bill updates.",
        "Testing90 qualifies Hunt, submarine and travel reads and the FATE source for the 7.57 hotfix (Dalamud 15.0.3.9) from one per-collector compatibility table. FATE, Hunt coverage and travel uploads still need Gillions admission of the new patch.",
        "October Hunt/FATE sources are qualified with exact future-build guards. Connected FATE testing requires matching Gillions source/reference admission and independent policy.",
        "Testing88 uses a dedicated public Testing feed, separate configuration and TEST-only HTTPS requests. No production pairing is imported; historical Testing production bindings remain preserved but inactive.",
        "Main, Settings and Pairing share the accepted Public1.0.31.3 resizing/reconnect/Hunt-status corrections. This separate Testing DLL is not the frozen Public binary.",
        "Testing85 adds temporary Advanced FATE diagnostics: bounded read-only public overworld observations and cost measurements in RAM. No remote contributions until an exact independent Site policy/admission contract is wired. Missing FATEs are UNKNOWN; no player coordinates or persistent history.",
        "Testing84 refreshes acknowledged Hunt coverage at a six-second observation deadline using newer RAM snapshots, without waiting for the routine personal tick. Reads remain three seconds; permission, single-flight, backoff and the 15-second freshness boundary remain unchanged.",
        "Testing83 reports private Hunt bill Key Item absence only after a complete loaded snapshot. Presence remains unresolved; unavailable state never supersedes history. Exact order/acquisition/reset is unsupported, and historical progress is unchanged.",
        "Hunt item coverage uses latest-only RAM, existing Hunt consent and unchanged three-second reads. It uploads only after Site explicitly admits hunt_bills_v2; older Site keeps positive-only v1 sync. No new local history, public sharing or travel permission.",
        "Testing80 binds typed numeric Hunt progress to a recent exact bill/order/target. Raw/accessor disagreement fails closed; stale same-order reads never undo positive progress. No localized chat parsing or completion from absence.",
        "Hunts use three-second bounded reads and prompt semantic-change sync. Sync now refreshes eligible Hunt data and skips connection retry waits, never consent, server waits or refusals. Recent same-session final counters can survive bill-item removal; disappearance alone remains UNKNOWN.",
        "Automatic Hunt map guidance has its own default-OFF permission. Secure TEST V2 requests consume the current Site revision before opening a public reference map; never teleport, move or target. Site Next intentionally selects the next possible B-rank location; V1 remains a single-anchor fallback.",
        "Active Hunt focus is a short-lived server signal, not consent. It prioritizes existing requests only while private Hunt sync is permitted; no location sharing or faster native collection is enabled.",
        "Testing PF contribution now uses the approved secure TEST paired origin, never production. Website PF links require a new separate opt-in and compatible Site request contract; they deliver a native chat link requiring a final in-game click, never join or apply.",
        "Hunt routing context has separate OFF-by-default location consent and server travel grant. Rounded location and naturally visible public Teleport cache use authenticated HTTPS TEST only, RAM-only, latest-only, 15-second read/send admission and 45-second expiry. Cached Gil is a quote, not final charge. OFF cancels travel only; no movement history.",
        "Private daily/weekly native facts are a separate OFF-by-default Testing experiment with bounded local retention and explicit PRIVATE export. No Dashboard configuration or uploads; unavailable sources preserve prior state, and reset/cache ownership remains unverified.",
        "Observed market contribution is on by default and has its own off switch. Only naturally received partial listings/recent sales go to compatible Gillions intake; no scanning or buyer/retainer identities. Existing pairing is authentication, not anonymous transport.",
        "Submarine voyage retention remains read-only and separate from community preparation. Private Hunt/submarine sync has separate OFF-by-default permissions, uses only the approved HTTPS shared TEST with explicit compatible Testing pairing, and never uploads community voyage results.",
        "Hunt Bills and private submarine snapshots preserve positive/unknown/provisional semantics. Missing data never means empty. Dashboard facts remain local: no server Dashboard intake contract is activated.",
        "Testing Party Finder contribution requires fresh Testing pairing with site permission and a separate local opt-in. Public listings go to Gillions HTTPS, not directly to xivpf.com or localhost.",
        "Gillions keeps only an expiring, runtime current-listing cache; the paired token is used only for Gillions Authorization, never listing data. Permission denials stay stopped across logout/reload until fresh pairing.",
#else
        "One Gillions window with Hunts, Status, Settings and Support pages. Hunts: the game plans your route from the cheapest teleport, flags it, and keeps going without the website. Grand Company missions for Crafting Lists, watched FATE alerts and the glamour dresser. Appearance and desynthesis sharing arrive when Gillions turns them on. Works with Dalamud 15.0.4.3.",
        "Game Sync starts more smoothly: it gets ready in the background before its first frame, then starts in small steps. Presence is built off the game's frame, a feature that keeps failing pauses on its own while everything else keeps syncing, and busy features slow down until they are fast again (Settings > Advanced > Frame time). Hunt uploads keep working after an update, and if Gillions refuses an upload, dalamud.log says why.",
        "Hunt kills keep syncing through connection drops: retries at 5, 15, 30 and 60 seconds, a quick resend when Gillions finds a sample late, no permission reset on a brief drop, and an \"Export sync log\" button in Advanced for support. A dot in the window header shows sync health; hover it for details.",
        "Hunt Progress supports the current 7.57 hotfix game version with Dalamud 15.0.3.9. Each Hunt, submarine, routing and FATE reader still checks its own exact compatibility first.",
        "Main, Settings and Pairing are manually resizable with readable minimum widths and scrolling; saved window identities are preserved.",
        "October Hunt/FATE compatibility retains exact source and Site permission guards; unsupported future patches still fail closed.",
        "Hunt Progress distinguishes observed current-area targets from unknown bill coverage. No observed rows is not proof of no bills or completion.",
        "Updating from Public 1.0.31.2 preserves existing verified pairing and preferences; no configuration reset or new sharing permission is needed.",
        "Optional public Party Finder listings use authenticated Gillions intake; Gillions supplies the established xivpf.com contribution path.",
        "Private Hunts, submarines, routing and website commands require independent Gillions permission and exact compatible admission. Unsupported or missing state remains unknown.",
        "Public FATE observations run automatically only under fresh exact Gillions source and policy admission. No diagnostic command or gameplay automation is required.",
#endif
        "Retainer observations, venture results, inventory, listings and ordinary character sync remain available.",
        "Venture planning and AutoRetainer integration have been removed. Existing stored plans and backups are preserved without further control.",
        "Only older credentials from before 1.0.30 need a fresh pairing. Existing verified pairing and older inactive local history are preserved.",
        "Offline storage keeps admitted records and reports a coverage gap if it fills. The main window now focuses on connection and sync controls.",
    ];
    // Automatic work must remain below a visible frame hitch. One resource is
    // collected per cadence; changed inventory gets its own short debounce.
    private const int AutomaticSyncIntervalSeconds = 30;
    // Listing state changes only while a retainer is active. Five seconds is
    // responsive enough for a read-only market snapshot while avoiding a
    // recurring native-container walk during normal gameplay.
    private const int RetainerCaptureIntervalSeconds = 5;
    // Inventory events still flush after their short debounce. This fallback
    // catches Gil-only changes that do not produce an inventory event without
    // repeatedly reading native state during ordinary movement.
    private const int GilLedgerPollIntervalMilliseconds = 2000;
    private const int InventoryChangeDebounceMilliseconds = 1500;
    // Retainer UI transitions briefly expose another container's balance.
    // Require the same native retainer/balance pair to remain present before
    // treating it as an accounting observation.
    private const int RetainerBalanceStabilityMilliseconds = 1500;
    private const int RetainerReceiptCorrelationSeconds = 5;
    private const int AutomaticFailureRetrySeconds = 10;
    private const int ItemLinkPollIntervalSeconds = 5;
    // The link poll waits out a refusal from Gillions (WebsitePollRefusal) until Sync now or a returning connection.
    private bool itemLinkRefusalPause;
    private const int NormalVentureResultCaptureIntervalMilliseconds = 250;
    private const int NormalVentureRosterCaptureIntervalMilliseconds = 30000;
    private const int ActiveVentureRosterCaptureIntervalMilliseconds = 1000;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commands, IClientState clientState, IObjectTable objects, IFramework framework, IDataManager dataManager, IUnlockState unlockState, IGameInventory gameInventory, IPartyFinderGui partyFinderGui, IChatGui chatGui, IPluginLog log, ICondition marketConditions, ITextureProvider textureProvider
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        , IAddonLifecycle addonLifecycle, IMarketBoard marketBoard, IGameGui gameGui, IPlayerState travelPlayerState, IFateTable fateTable
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        , INotificationManager notificationManager
#endif
    ) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        watchedFateNotifications = notificationManager;
#endif
        this.pluginInterface = pluginInterface;
        this.textureProvider = textureProvider;
        this.commands = commands;
        this.clientState = clientState;
        this.objects = objects;
        this.framework = framework;
        this.dataManager = dataManager;
        this.unlockState = unlockState;
        this.gameInventory = gameInventory;
        this.chatGui = chatGui;
        this.log = log;
        backgroundObservation = new((component, error) =>
            log.Warning("Gillions background observation failed in {Component} ({ExceptionType}).\n{StackTrace}",
                component, error.GetType().Name, error.StackTrace ?? ""), NewFeatureIsolation());
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        this.marketConditions = marketConditions;
        playerState = travelPlayerState;
#endif
        var savedConfiguration = pluginInterface.GetPluginConfig() as PluginConfiguration;
        bool freshInstall = savedConfiguration is null; // #1666: a new install opens no update window
        configuration = savedConfiguration ?? new PluginConfiguration();
        // #1967: without this list no time moves, so settings that can't be walked never stop the plugin or make an old time new.
        try { timesAtStart = configuration.TimesAtStart(); } catch (Exception error) when (error is not OutOfMemoryException) { timesAtStart = null; }
        var pairingUpgraded = configuration.UpgradeDevicePairing();
        if (configuration.CredentialStorageChanged || pairingUpgraded) RequestConfigurationSave();
        // #1668: Settings no longer offers a chat channel; a saved other channel moves to Echo once.
        if (configuration.TrackedFateChatTab != SettingsChoices.EchoChatTab) {
            configuration.TrackedFateChatTab = SettingsChoices.EchoChatTab;
            RequestConfigurationSave();
        }
        if (configuration.ApplyPairingDestinationForVersion(PluginVersion, IsTesting,
            pluginInterface.Reason is PluginLoadReason.Installer or PluginLoadReason.Update)) RequestConfigurationSave();
        partyFinderContributor = PartyFinderContributorFactory.Create(partyFinderGui, partyFinderHttp, log,
            () => PartyFinderContributionEnabled, CapturePartyFinderSession, RecordDiagnostic);
        uiServerAddress = configuration.ServerUrl;
        // 0.0.127 (design v9.1 section 3): one Gillions window. The first open after the update shows 600×460 once (UiV2Sized);
        // "Open" and /gillionssync open the last page used (LastPage), Status the first time.
        publicUi = new PublicGameSyncUi(DrawMainPublic, DrawPairingPublic, DrawHuntProgress,
            huntProgress, () => configuration.LockHuntProgressPosition,
            () => QueueUiAction(() => { configuration.LockHuntProgressPosition = !configuration.LockHuntProgressPosition; RequestConfigurationSave(); }),
            () => QueueUiAction(()=>huntProgress.Close()),
            page => QueueUiAction(() => { configuration.LastPage = (int)page; RequestConfigurationSave(); }),
            () => QueueUiAction(() => { configuration.UiV2Sized = true; RequestConfigurationSave(); }),
            Enum.IsDefined((GillionsPage)configuration.LastPage) ? (GillionsPage)configuration.LastPage : GillionsPage.Status,
            !configuration.UiV2Sized, !HasPairedSession && !configuration.OnboardingCompleted, IsTesting);
        // #1666: the update window, once after an update (never on a new install).
        publicUi.AddUpdateNotes(DrawUpdateNotes, IsTesting);
        OpenUpdateNotesAfterUpdate(freshInstall);
        // The pill font is optional: without an atlas (a host that has none) the pills use the normal font.
        pillFont = pluginInterface.UiBuilder.FontAtlas?.NewDelegateFontHandle(build => Dalamud.Interface.ManagedFontAtlas.FontAtlasBuildToolkitUtilities.OnPreBuild(build,
            toolkit => toolkit.AddDalamudDefaultFont(Math.Max(10f, Dalamud.Interface.UiBuilder.DefaultFontSizePx * .8f))));
        configuration.OwnedCharacters ??= new(StringComparer.Ordinal);
        saddlebagWindowGui = gameGui;
        configuration.CoverageGap ??= new();
        if (configuration.ActiveSession is null || !configuration.ActiveSession.IsValid(configuration.DeviceId, configuration.DeviceToken)) {
            if (!string.IsNullOrWhiteSpace(configuration.DeviceToken)) { configuration.PairingRequired = true; RequestConfigurationSave(); }
        }
        observedAutomaticSync = configuration.AutomaticSync; observedItemLinks = configuration.EnableItemLinkRequests;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        observedMapFlags = configuration.EnableMapFlagRequests;
#endif
        if (!evidenceBudget.Measure(configuration.OwnedCharacters.Values).Fits && !configuration.CoverageGap.Paused) {
            configuration.CoverageGap.Reject(SiteClock.UtcNow); RequestConfigurationSave();
        }
        pairedClientHydration.PluginStarted(HasPairedSession);
        configuration.HuntBills ??= new();
        huntLocal = new HuntBillLocalView(pluginInterface, commands, framework, clientState, dataManager,
            marketConditions, chatGui, configuration.HuntBills, () => { RequestConfigurationSave(); FlushConfigurationSave(); });
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        huntMapGui = gameGui;
        observedHuntMapGuidance = configuration.AutomaticallyShowHuntMap;
#if GILLIONS_TEST_BUILD
        beastmasterLocal = new BeastmasterLocalView(pluginInterface, commands, framework, clientState, dataManager);
#endif
        configuration.SubmarineVoyages ??= new();
        submarineLocal = new SubmarineLocalView(pluginInterface, commands, framework, clientState, dataManager,
            addonLifecycle, configuration.SubmarineVoyages, () => { RequestConfigurationSave(); FlushConfigurationSave(); });
        // Evaluate the lease at each read/export boundary, not at a cached UI tick.
        // A fresh explicit Site decision authorizes bounded private retention;
        // legacy preferences remain unchanged and are never rewritten.
        huntLocal.SiteRetentionAuthorized = () => ExplicitPermission("personalHunts") && PersonalEnabled("hunt_bills");
        // 0.0.126 (lost kills): the custody of the last explicit ON decision, for kills held in memory while its lease has
        // lapsed. Event-driven (PermissionAuthority.HeldCustody), never the clock or contact.Lost. 0.0.126.1: the
        // Site's explicit ON decision alone, as for uploads; the local Hunts flag is not read (pairing sets it false).
        huntLocal.SiteRetentionCustody = HuntHeldCustody;
        submarineLocal.SiteRetentionAuthorized = () => ExplicitPermission("personalSubmarines") && PersonalEnabled("submarine_personal");
        configuration.PersonalSync ??= new();
#if GILLIONS_TEST_BUILD
        configuration.DashboardFacts ??= new();
        dashboardLocal = new DashboardLocalView(pluginInterface, commands, framework, clientState, dataManager,
            gameGui, marketConditions, addonLifecycle, configuration.DashboardFacts, () => { RequestConfigurationSave(); FlushConfigurationSave(); });
        housingStorageLocal = new HousingStorageLocal(framework, clientState, dataManager, addonLifecycle, ReportHousing, ReportHousingWindow);
        WatchSaddlebagOpen(addonLifecycle);
#endif
        travelLocal = new TravelContextLocalView(pluginInterface,clientState,objects,travelPlayerState,dataManager,gameGui,marketConditions);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        appearanceCollector = new CharacterAppearanceCollector(clientState, objects, travelPlayerState, dataManager, marketConditions);
        desynthesisSource = new DesynthesisResultSource(addonLifecycle, gameGui, dataManager, framework, AuthorizeDesynthesisCapture, desynthesisQueue);
        gcMissionsLocal = new GcMissionsLocal(addonLifecycle, framework, dataManager, clientState, ReportGcMissions, ReportGcAddon, ReportGcValues,
            pluginInterface.GetPluginConfigDirectory());
#endif
        fateLocal = new FateLocalView(pluginInterface,commands,clientState,travelPlayerState,dataManager,marketConditions,fateTable,framework);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        huntFateTable = fateTable;
        huntPlayerState = travelPlayerState;
#endif
        fateLocal.Invalidated += InvalidateFateSender;
        travelLocal.Invalidated += ClearTravelPending;
        travelLocal.SetEnabled(configuration.ShareHuntRoutingLocation);
        marketContributor = new MarketContributor(RecordDiagnostic);
        marketContributor.SetEnabled(configuration.ContributeObservedMarketData);
        marketSource = new MarketContributionSource(marketBoard, marketContributor, CaptureMarketSession);
#endif
        // These callbacks can run on the framework thread during construction.
        clientState.Login += OnLogin;
        clientState.Logout += OnLogout;
        commands.AddHandler(CommandName, new CommandInfo(OnCommand) { HelpMessage = "Open Gillions Game Sync; 'sync' syncs now and 'pair' opens connection setup." });
        pluginInterface.UiBuilder.Draw += DrawSettings;
        pluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        // Release B: Dalamud shows "Open" beside "Settings" only when OpenMainUi is handled.
        pluginInterface.UiBuilder.OpenMainUi += OpenMain;
        gameInventory.InventoryChangedRaw += OnInventoryChangedRaw;
        unlockState.Unlock += OnProgressionUnlock;
        clientState.LevelChanged += OnLevelChanged;
        clientState.ClassJobChanged += OnClassJobChanged;
        chatGui.LogMessage += OnLogMessage;
        chatGui.ChatMessage += OnChatMessage;
        StartJournal();
        // Release B item 2(a): compile the plugin's own code on a worker before the first frame needs it.
        StartPreJit();
        framework.Update += OnFrameworkUpdate;
    }

    private void OnCommand(string command, string arguments) {
        if (arguments.Trim().Equals("pair", StringComparison.OrdinalIgnoreCase)) {
            pairingRepair = HasPairedSession;
            publicUi.ShowPairing();
        }
        // The chat command answers in chat with the line the window shows.
        else if (arguments.Trim().Equals("sync", StringComparison.OrdinalIgnoreCase)) { settingsMessage = ""; _ = SyncFromChatAsync(); }
#if GILLIONS_TEST_BUILD
        // Testing 0.0.129.5 (Forgejo #1321 item 2): where the game shows each stack of an item.
        else if (arguments.TrimStart().StartsWith("where ", StringComparison.OrdinalIgnoreCase)) ItemOrderWhere(arguments.TrimStart()[6..].Trim());
        // Forgejo #1847, the check in the game: the currencies outside the Currency container.
        else if (arguments.Trim().Equals("currencies", StringComparison.OrdinalIgnoreCase)) SpecialCurrencyCheck();
#endif
        else publicUi.ShowMain();
        settingsVisible = publicUi.Visible;
    }

    private async Task SyncFromChatAsync() {
        await SyncAsync();
        await framework.RunOnFrameworkThread(() => { if (!disposed) chatGui.Print(PublicConnectionPresentation.ChatLine(settingsMessage), "Gillions"); });
    }

    private unsafe ulong ReadLocalContentId() {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        return playerState.IsLoaded ? playerState.ContentId : 0;
#else
        var player = PlayerState.Instance();
        return player is null || !player->IsLoaded ? 0 : player->ContentId;
#endif
    }

    // 0.0.127: the Dalamud cog opens the Gillions window on Settings.
    private void OpenSettings() { publicUi.ShowPage(GillionsPage.Settings); settingsVisible = true; }

    // The installer's "Open" button: the same window as /gillionssync with no argument, on the last page used.
    private void OpenMain() { publicUi.ShowMain(); settingsVisible = publicUi.Visible; }

    // Pairing code is entered locally by the user in the plugin configuration UI.
    // It is single-use; Gillions returns a revocable per-device credential.
    private async Task PairAsync() {
        SyncRequestPermit? permit = null;
        var ownsPairAttempt = false;
        try {
            permit = await framework.RunOnFrameworkThread(() => {
                if (disposed || pairingInFlight || disconnectAttempt is not null) throw new OperationCanceledException();
                if (string.IsNullOrWhiteSpace(configuration.PairingCode) || !SyncOrigin.TryNormalize(configuration.ServerUrl, out var origin)
                    || !NativeProduct.RequestOrigin(origin))
                    throw new InvalidOperationException("Enter a pairing code and a supported HTTPS server address for this channel.");
                pairingInFlight = true;
                ownsPairAttempt = true;
                pairingFailureMessage = "";
                // A working pairing is kept until Gillions accepts the new code; a wrong or used code, or a
                // failed connection, leaves it as it was. Nothing read under the old pairing goes out under the new one: every send
                // carries its pairing's session and token (SyncRequestLifetime.Accepts), and the new pairing's generation resets
                // the session context below.
                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";
                RequestConfigurationSave();
                return requestLifetime.Capture(SyncRequestMode.Pair, activeRetainerCharacterContentId, null, origin, pairingCode);
            });
            using var request = Request("/api/game-sync/enroll", permit, new { version = PluginVersion });
            using var response = await SendAsync(request, permit);
            await EnsureSuccessfulResponse(response, permit.Cancellation);
            var enrolled = JsonSerializer.Deserialize<EnrollmentResponse>(await SyncResponsePolicy.ReadAsync(response.Content, permit.Cancellation), SyncResponsePolicy.Options);
            if (enrolled is null || !enrolled.ok) throw new InvalidOperationException("Invalid pairing response.");
            var session = PairedSession.Create(permit.Origin, enrolled.device_id, enrolled.token);
            await framework.RunOnFrameworkThread(() => {
                RequirePermit(permit);
                configuration.DeviceToken = enrolled.token; configuration.DeviceId = enrolled.device_id;
                configuration.ActiveSession = session; configuration.PairingRequired = false; configuration.PairingCode = "";
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                configuration.SyncPersonalHunts = false; configuration.SyncPersonalSubmarines = false;
#endif
                // Automatic sync that the plugin turned off for a blocked account comes back on,
                // but only when it was on at the block, so a member's own "off" stays off.
                if (!string.IsNullOrEmpty(configuration.SyncBlockedCode) && configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;
                configuration.SyncBlockedCode = ""; configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false;
                RefreshSessionContext(); pairedClientHydration.PairingSucceeded();
                presenceFailureCount = 0; nextRetainerPresenceUtc = DateTime.MinValue;
                // Links and map flags that the old pairing was refused start again at once.
                if (itemLinkRefusalPause) BackoffItemLinkPoll(TimeSpan.Zero);
                itemLinkRefusalPause = false;
                RequestConfigurationSave(); settingsMessage = "Connected. Gillions will load your selected character.";
                pairingRepair = false;
                publicConnectionFailure = "";
            });
        } catch (Exception error) {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                // A refused local input or overlapping attempt never reached Gillions.
                if (disposed || disconnectAttempt is not null || permit is null && pairingInFlight) return;
                // A login, a logout or another character ended this attempt. The code may be used up, and a pairing from before stays.
                if (permit is not null && !PermitIsCurrent(permit)) {
                    pairingFailureMessage = settingsMessage = PluginWindowModel.PairingInterrupted;
                    return;
                }
                pairingFailureMessage = PublicUrlConfiguration.PairingFailure(error, permit?.Origin);
                settingsMessage = OperationFailureMessage(error);
                if (permit is not null) ObserveConnectionFailure(error);
            });
            log.Warning("Gillions pairing did not complete ({Type}).", error.GetType().Name);
        } finally {
            if (ownsPairAttempt && !disposed) await framework.RunOnFrameworkThread(() => { if (!disposed) pairingInFlight = false; });
        }
    }

    private async Task DisconnectAsync() {
        // The UI queues this on the framework thread. Pause other sends and
        // enrollment until Site responds or the bounded revocation attempt ends.
        if (disposed || pairingInFlight || !HasPairedSession) return;
        var origin = configuration.ActiveSession!.Origin;
        var token = configuration.DeviceToken;
        using var attempt = new CancellationTokenSource();
        disconnectAttempt = attempt;
        var revoked = false;
        try {
            ResetSessionContext();
            revoked = await DeviceRevocation.TryRevokeAsync(http, origin, token, PluginVersion, attempt.Token);
        } catch (Exception error) {
            log.Warning("Gillions device revocation did not complete ({Type}).", error.GetType().Name);
        } finally {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (!disposed && ReferenceEquals(disconnectAttempt, attempt)) FinishDisconnect(revoked);
            });
        }
    }

    private void FinishDisconnect(bool revoked) {
        disconnectAttempt = null;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        ClearHuntOutbox(); // P5: unlink clears the hunt outbox.
#endif
        ClearSyncHealth();
        configuration.ClearDevicePairing();
        RequestConfigurationSave();
        settingsMessage = revoked ? PublicConnectionPresentation.Disconnected : PublicConnectionPresentation.DisconnectedLocally;
    }

    // 0.0.121 item 3: what presence needs from the game, read on the frame before the send leaves it.
    private readonly record struct PresenceFrameInputs(bool RequestFocus, uint AwarenessWorld);

    private async Task SendRetainerPresenceAsync(SyncRequestPermit permit, RetainerPresenceDocument presence, PresenceFrameInputs frame) {
        (SiteTime? Time, TimeSpan Sent, TimeSpan Received)? answered = null; // #1967
        try {
            using var request = Request("/api/game-sync/presence", permit, presence);
            var permissionRequestStarted = Stopwatch.GetTimestamp();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            var requestFocus = frame.RequestFocus;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            uint awarenessPresenceWorld = 0;
#endif
            if (requestFocus) request.Headers.Add(HuntFocusState.Header, HuntFocusState.Contract);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(25));
            using var focusDeadline = requestFocus ? HuntMapTransport.Deadline(deadline.Token, CancellationToken.None) : null;
            var responseCancellation = focusDeadline?.Token ?? deadline.Token;
            if (NativeProduct.TransportOrigin(permit.Origin))
                request.Headers.Add("X-Gillions-Market-Contract", "1"); // Optional capability; existing body/identity unchanged.
            if (NativeProduct.TransportOrigin(permit.Origin)) {
                request.Headers.Add("X-Gillions-Personal-Contract", PersonalSyncPolicy.Contract);
                request.Headers.Add("X-Gillions-Personal-Capability", TravelSyncPolicy.Capability);
                request.Headers.Add(PersonalSyncPolicy.HuntCoverageHeader, PersonalSyncPolicy.HuntCoverageCapability);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                awarenessPresenceWorld = frame.AwarenessWorld;
                request.Headers.Add("X-Gillions-Appearance-Capability",AppearancePolicy.Capability);
                request.Headers.Add("X-Gillions-Desynthesis-Capability", DesynthesisResults.Capability);
                request.Headers.Add(HuntDeferHeader, "hunt_defer_v1");
                request.Headers.Add(TrackedFatesHeader, "tracked_fates_v1");
                request.Headers.Add(HuntRoutePresence.Header, HuntRoutePresence.Capabilities); // 0.0.123: follow and report
                if (HuntRoutePresenceRevision is { } heldPlan) // the plan held now (REQUEST-SHAPE-v2 1.1); none when not routing
                    request.Headers.Add(HuntRoutePresence.RevisionHeader, heldPlan.ToString(System.Globalization.CultureInfo.InvariantCulture));
#endif
            }
#endif
            var clockSent = SiteClock.Shared.Elapsed;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            var focusRequestStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            using var response = await SendPresenceAsync(request, permit, responseCancellation);
#else
            using var response = await SendAsync(request, permit);
            var responseCancellation = permit.Cancellation;
#endif
            answered = (SiteTime.Read(response, permit.Origin), clockSent, SiteClock.Shared.Elapsed);
            await EnsureSuccessfulResponse(response, responseCancellation);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            WebsiteResponseClock? focusClock = null;
#endif
            var responseJson = await SyncResponsePolicy.ReadBoundedAsync(response.Content, 131_072, responseCancellation);
            if (!RetainerPresenceResponsePolicy.TryParse(responseJson, RetainerClient, out var uploadSupported))
                throw new InvalidOperationException("Invalid presence response.");
            await CommitAsync(permit, _ => {
                // #1967: the clock first; every time below is then on Gillions' time.
                if (answered is { } clock && !ClockMeasured(SiteClock.Shared.Observe(clock.Time, clock.Sent, clock.Received))) return;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                if (requestFocus && request.Headers.Contains(HuntFocusState.Header)) {
                    // The round trip up to here, a little longer than the real one, so a focus never lasts too long.
                    try { focusClock = CommandResponseClock(response, permit, System.Diagnostics.Stopwatch.GetElapsedTime(focusRequestStarted)); }
                    catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentOutOfRangeException) { /* Focus fails closed; ordinary presence remains independent. */ }
                }
#endif
                if (presenceFailureCount > 0) log.Information("{Line}", RetainerPresencePolicy.RecoveredLine(presenceFailureCount));
                retainerUploadServerSupported = uploadSupported; presenceFailureCount = 0; lastPresenceSuccessUtc = SiteClock.UtcNow;
                presenceBackoff.Clear();
                SyncSucceeded(SyncCategory.Presence);
                ObserveSyncStatusContract(responseJson);
                achievementsAddedServerSupported = EarnedAchievementsPolicy.SiteAccepts(responseJson);
                ClearConnectionFailure(presence: true);
                var permissionsAccepted = ApplyPermissions(responseJson, permit, response, Stopwatch.GetElapsedTime(permissionRequestStarted));
                // 0.0.129.4: after this presence's permissions, so "private: Hunts/Submarines" shows them.
                ReportSelfCheck(true, null, (int)Stopwatch.GetElapsedTime(permissionRequestStarted).TotalMilliseconds);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                marketAcceptedGeneration = NativeProduct.TransportOrigin(permit.Origin) && MarketContributor.Compatible(responseJson) ? permit.Session!.Generation : "";
                personalAccepted.Clear();
                huntCoverageAccepted = NativeProduct.TransportOrigin(permit.Origin) && PersonalSyncPolicy.HuntCoverageCompatible(responseJson, permit.Origin);
                // Ignored older authority preserves the newer lease and its support.
                if (permissionsAccepted) huntCoverageSync.ObserveSupport(huntCoverageAccepted && PersonalEnabled("hunt_bills")
                    && response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin ? responseJson : null, permit.Origin);
                if (NativeProduct.TransportOrigin(permit.Origin)) foreach (var resource in PersonalSyncPolicy.Resources)
                    if (PersonalSyncPolicy.Compatible(responseJson, resource, permit.Origin)) personalAccepted.Add(resource);
                if (huntCoverageAccepted) personalAccepted.Add("hunt_bills");
                travelAccepted = NativeProduct.TransportOrigin(permit.Origin) && TravelSyncPolicy.Compatible(responseJson, permit.Origin);
                if (!travelAccepted) ClearTravelPending();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                if (permissionsAccepted) {
                    ApplySharingStatus(responseJson, permit);
                    desynthesisSupported = DesynthesisResults.Compatible(responseJson, permit.Origin);
                } else if (!permissionAuthority.Fresh(Environment.TickCount64)) {
                    PauseAppearance();
                    desynthesisSupported = false;
                }
                if (permissionsAccepted && request.Headers.Contains(TrackedFatesHeader)
                    && response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin)
                    ApplyHuntAwareness(responseJson, awarenessPresenceWorld);
                else if (!permissionAuthority.Fresh(Environment.TickCount64)) SuspendHuntAwareness();
                if (permissionsAccepted && request.Headers.Contains(HuntRoutePresence.Header)
                    && response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin)
                    ApplyHuntRoutePresence(responseJson);
#endif
                if (requestFocus && focusClock is not null) huntFocus.Apply(responseJson, focusClock.UtcNow, HuntFocusEligible() && personalAccepted.Contains("hunt_bills"), SiteClock.UtcNow);
                else huntFocus.Clear();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                // FATE sharing turned back on: end a Site idle wait so discovery asks now.
                if (NativeProduct.TransportOrigin(permit.Origin) && FateIdleDiscovery.PresenceAuthorized(responseJson)) fateSender.Wake(Environment.TickCount64);
#endif
#endif
                nextRetainerPresenceUtc = SiteClock.UtcNow.Add(SitePermissionOrigin ? SitePresenceInterval
                    : RetainerPresencePolicy.NextSuccessDelay(Random.Shared.Next(-5, 6)));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                nextHuntFocusPresenceUtc = huntFocus.Supported
                    ? SiteClock.UtcNow.AddSeconds(HuntFocusActive(SiteClock.UtcNow) ? 12 : 20) : nextRetainerPresenceUtc;
#endif
            });
        } catch (Exception error) {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (!PermitIsCurrent(permit)) return;
                if (error is NullReferenceException) backgroundObservation.Report("presence", error);
                // #1967: a refusal names the time as well. Without it a Sync now would wait for the clock instead of saying what is wrong.
                if (answered is { Time: { } time } clock) ClockMeasured(SiteClock.Shared.Observe(time, clock.Sent, clock.Received));
                ObserveConnectionFailure(error);
                // P3: a transport blip keeps the 30 s lease, its acceptance and any in-flight
                // Hunt upload. Only an answer from Gillions (refusal, bad response) or lease
                // expiry revokes permission.
                var transportBlip = TransportRetryPolicy.IsNetwork(error);
                if (!transportBlip) { permissionAuthority.Invalidate(TransportRetryPolicy.ServerError(error)); ReconcilePermissions(force: true); }
                if (presenceFailureCount == 0)
                    log.Information("{Line}", RetainerPresencePolicy.LostLine(error.GetType().Name, (error as GillionsHttpException)?.Status));
                if (!transportBlip) ClearRetainerServerAcceptance();
                presenceFailureCount++;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                PauseAppearance();
                SuspendHuntAwareness();
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                travelAccepted = false; ClearTravelPending();
                huntFocus.Clear();
#endif
                // Transport failures probe at 5, 15, 30, 60 s, then once a minute while contact is
                // lost; Retry-After and other answers keep the existing capped schedule.
                var delay = TransportRetryPolicy.Classify(error) == SyncFailureKind.Transport
                    ? presenceBackoff.Next(60)
                    : RetainerPresencePolicy.FailureDelay(presenceFailureCount, Random.Shared.Next(-5, 6), (error as GillionsHttpException)?.RetryAfter);
                SyncFailed(SyncCategory.Presence, error, delay);
                ReportSelfCheck(false, error, null);
                nextRetainerPresenceUtc = SiteClock.UtcNow.Add(delay);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                nextHuntFocusPresenceUtc = nextRetainerPresenceUtc; // Priority cannot bypass existing failure backoff.
#endif
            });
            log.Debug("Gillions presence will retry ({Type}).", error.GetType().Name);
        } finally {
            if (!disposed) await framework.RunOnFrameworkThread(() => { if (!disposed) presenceInFlight = false; });
        }
    }

    // The local values PermissionEnabled applies under a Site "legacy" decision. A
    // key that was explicit earlier in this binding no longer falls back (Allows),
    // so it reports false rather than a local value the plugin is not applying.
    private PresenceLocalPreferences? LocalPreferences() {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        bool Local(string key, bool historical) => historical && !permissionAuthority.ExplicitSeen(key);
        return new(
            MarketContribution: Local("marketContribution", configuration.ContributeObservedMarketData),
            PartyFinderContribution: Local("partyFinderContribution", configuration.EnableGillionsPartyFinderContributions),
            PersonalHunts: Local("personalHunts", configuration.SyncPersonalHunts && configuration.HuntBills.LocalRetentionEnabled),
            PersonalSubmarines: Local("personalSubmarines", configuration.SyncPersonalSubmarines && configuration.SubmarineVoyages.LocalRetentionEnabled),
            HuntRoutingLocation: Local("huntRoutingLocation", configuration.ShareHuntRoutingLocation),
            ItemLinks: Local("itemLinks", configuration.EnableItemLinkRequests),
            PartyFinderLinks: Local("partyFinderLinks", configuration.EnableItemLinkRequests && configuration.EnablePartyFinderLinkRequests),
            AutomaticHuntMaps: Local("automaticHuntMaps", configuration.AutomaticallyShowHuntMap),
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            DesynthesisResults: Local("desynthesisResults", false)
#else
            DesynthesisResults: null
#endif
        );
#else
        return null;
#endif
    }

    private void ClearRetainerServerAcceptance() {
        retainerUploadServerSupported = false;
        syncStatusServerSupported = false;
        achievementsAddedServerSupported = false;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        personalAccepted.Clear();
        huntCoverageAccepted = false;
#endif
    }

    private void SendCurrentRetainerPresence(ulong contentId, DateTime now, SyncRequestMode mode = SyncRequestMode.Automatic) {
        if (!HasPairedSession || presenceInFlight) return;
        var permit = CapturePermit(mode);
        var presence = RetainerPresencePolicy.CreateNative(new(contentId.ToString(), CurrentState.CharacterName, CurrentState.CharacterWorld), now, RetainerClient, PluginVersion,
            SitePermissionOrigin ? LocalPreferences() : null,
            SitePermissionOrigin && dataManager.GameData.Repositories.TryGetValue("ffxiv", out var game) ? game.Version : null);
#if GILLIONS_TEST_BUILD
        // A95: TEST may admit an unchanged native family by fingerprint, not only by version.
        presence = presence with { NativeFingerprints = NativeFingerprints.ByFamily };
#endif
        // P3: acceptance lives with the permission lease. A renewal inside a fresh lease
        // keeps it, so a slow presence no longer pauses Hunt uploads; an expired lease clears it.
        if (!permissionAuthority.Fresh(Environment.TickCount64)) ClearRetainerServerAcceptance();
        // 0.0.121 item 3: the game reads stay here, on the frame; serialization, headers and the rest run on a worker
        // (as SendPersonalAsync does). The document holds only records and fresh or static read-only arrays.
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        var frame = new PresenceFrameInputs(NativeProduct.TransportOrigin(permit.Origin) && HuntFocusEligible(),
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            AwarenessWorld());
#else
            0);
#endif
#else
        var frame = new PresenceFrameInputs(false, 0);
#endif
        presenceInFlight = true;
        try {
            _ = Task.Run(() => SendRetainerPresenceAsync(permit, presence, frame));
        } catch (Exception) {
            presenceInFlight = false;
            throw;
        }
    }

    private void OnFrameworkUpdate(IFramework frameworkInstance) {
        if (disposed) return;
        // 0.0.121: local consent is noted on every frame, held and staggered frames included
        // (ReconcilePermissions notes it again; a second call in the same frame sees no change).
        try { NoteLocalConsent(); } catch (Exception error) { backgroundObservation.Report("sharing permissions", error); }
        // 0.0.121 item 4: no component runs until the worker's pre-JIT and sheet warm-up finish (5 s cap).
        if (HoldForWarmUp()) return;
        var now = SiteClock.UtcNow;
        var frameStarted = Stopwatch.GetTimestamp();
        Isolation.BeginFrame();
        try {
            Observe("sync reliability", now, static (plugin, at) => plugin.TickReliability(at));
            Observe("observation recovery", now, static (plugin, _) => {
                if (!plugin.backgroundObservation.RecoverIfStalled(Environment.TickCount64, plugin.HasPairedSession)) return;
                var generation = plugin.activeGeneration;
                plugin.ResetSessionContext(plugin.activeRetainerCharacterContentId, samePairing: true);
                // Refresh still has to reacquire the character and renew authority.
                plugin.activeGeneration = generation;
            });
            if (!Observe("session context", now, static (plugin, _) => {
                plugin.frameworkTickContentId = plugin.CurrentContentId();
                plugin.RefreshSessionContext();
            })) return;
            // #1781: whether an empty saddlebag page counts as empty (SaddlebagEmptyReads). Every frame, before any read of this frame.
            // Only on a checked game version (Appearance covers the item containers); elsewhere no empty page counts and the kept copy stays.
            Observe("saddlebag pages", now, static (plugin, at) => {
                if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, plugin.GameBuildVersion)) return;
                Span<ContainerState> pages = stackalloc ContainerState[InventoryObservationPolicy.CarriedLocations.Length];
                if (plugin.BetweenAreas()) pages.Clear(); // ContainerState.NotLoaded
                else NativeInventoryCollector.ReadSaddlebagStates(pages);
                if (!NativeInventoryCollector.SaddlebagEmpties.Observe(plugin.frameworkTickContentId ?? 0, plugin.SaddlebagOnScreen(), pages, Environment.TickCount64)) return;
                // As after an item change: without a new revision the read is skipped as not due.
                plugin.inventoryRevision++;
                if (plugin.configuration.AutomaticSync && plugin.HasPairedSession)
                    plugin.inventoryUploads.Changed(at, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));
            });
            // Testing 0.0.129.8, diagnostics only: the login load measure, for a check with two characters. It
            // holds nothing back: plates and Shared FATEs are read and sent as in Stable 1.0.31.25, saddlebags by the rule above, and
            // nothing here is read by a read, a send or a store. It reads game memory and the saddlebag window only where both the Appearance and the
            // Fate family are supported (an unchecked runtime measures nothing, and its logins say so once), and writes only fixed
            // names to the sync log.
            Observe("login load measure", now, static (plugin, _) => {
                var game = plugin.GameBuildVersion;
                if (!NativeCompatibility.SupportsRuntime(NativeFamily.Appearance, game) || !NativeCompatibility.SupportsRuntime(NativeFamily.Fate, game)) {
                    var offId = plugin.frameworkTickContentId ?? 0;
                    if (offId != plugin.loginFlagsContentId) {
                        plugin.loginFlagsContentId = offId;
                        if (offId != 0) plugin.RecordLoginMeasureOff();
                    }
                    return;
                }
                var contentId = plugin.frameworkTickContentId ?? 0;
                var plates = GlamourPlateCollector.Probe(out var platesShown, out var platesLoaded);
                plugin.loginPlatesChanged[0] = NativeLoginLoads.Plates.Observe(contentId, platesShown, plates);
                if (plugin.loginPlatesChanged[0])
                    plugin.RecordLoginChange(NativeLoginLoads.PlatesWindow, NativeLoginLoads.ChangeFlags(NativeLoginLoads.PlatesWindow, plugin.loginPlatesChanged, (NativeLoginLoads.PlatesLoaded, platesLoaded)));
                var fateWhole = SharedFateCollector.ProbeTabs(out var fatesShown, plugin.loginFateTabKeys);
                var fateChanged = false;
                for (var tab = 0; tab < NativeLoginLoads.FateTabs; tab++)
                    fateChanged |= plugin.loginFateTabChanged[tab] = NativeLoginLoads.FateTabMeasures[tab].Observe(contentId, fatesShown, plugin.loginFateTabKeys[tab]);
                if (fateChanged)
                    plugin.RecordLoginChange(NativeLoginLoads.FateWindow, NativeLoginLoads.ChangeFlags(NativeLoginLoads.FateWindow, plugin.loginFateTabChanged, (NativeLoginLoads.FateSetNow, fateWhole)));
                var bagShown = plugin.SaddlebagWindowShown();
                var bagChanged = false;
                for (var bag = 0; bag < NativeLoginLoads.SaddlebagMeasures.Length; bag++)
                    bagChanged |= plugin.loginSaddlebagChanged[bag] = NativeLoginLoads.SaddlebagMeasures[bag].Observe(contentId, bagShown, NativeInventoryCollector.CarriedKey(bag));
                if (bagChanged)
                    plugin.RecordLoginChange(NativeLoginLoads.SaddlebagWindow, NativeLoginLoads.ChangeFlags(NativeLoginLoads.SaddlebagWindow, plugin.loginSaddlebagChanged));
                // Which loaded flags and parts are there at a character's first frame, after the parts above were measured.
                if (contentId != plugin.loginFlagsContentId) {
                    plugin.loginFlagsContentId = contentId;
                    if (contentId != 0) plugin.RecordLoginFlags(SharedFateCollector.LoginFlags(plugin.unlockState), fateWhole);
                }
            });
            if (Observe("framework update", now, static (plugin, _) => plugin.UpdateOwnedState()))
                backgroundObservation.Completed(Environment.TickCount64);
        } finally {
            frameworkTickContentId = null;
            Observe("settings save", now, static (plugin, _) => plugin.FlushConfigurationSave());
            Observe("status display", now, static (plugin, _) => plugin.PublishUiState());
            Isolation.EndFrame();
            DrainPauseNotes();
            ReportFirstFrame(frameStarted);
        }
    }

    private bool Observe(string component, DateTime now, Action<Plugin, DateTime> tick) =>
        backgroundObservation.Run(component, this, now, tick);

    private void UpdateOwnedState() {
        var now = SiteClock.UtcNow;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (!Observe("duty state", now, static (plugin, _) => plugin.UpdateDutyPause())) {
            inDuty = true;
            Observe("travel duty pause", now, static (plugin, _) => plugin.travelLocal.SetDutyPaused(true));
        }
#endif
        Observe("transient state", now, static (plugin, at) => {
            var listShown = plugin.OnScreen("RetainerList");
            if (plugin.retainerListShown && !listShown) NativeInventoryCollector.RetainerListClosed();
            plugin.retainerListShown = listShown;
            plugin.MaintainTransientState(at);
        });
        if (!IsTesting && !string.IsNullOrEmpty(configuration.PairingDestinationNotice))
            Observe("pairing destination notice", now, static (plugin, _) => plugin.ShowPairingDestinationNotice());
        Observe("sharing permissions", now, static (plugin, _) => plugin.ReconcilePermissions());
        Observe("Party Finder", now, static (plugin, now) => plugin.partyFinderContributor.Tick(now));
        // Release B: registered and counted like the others; a paused, deferred or failed tick reads as unchanged.
        var huntChanged = backgroundObservation.Run("Hunt observation", this, now, static (plugin, at) => plugin.TickHuntObservation(at), false);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
#if GILLIONS_TEST_BUILD
        Observe("dashboard", now, static (plugin, at) => plugin.dashboardLocal.Tick(at));
#endif
        Observe("FATE observation", now, static (plugin, at) => plugin.TickFateObservation(at));
        Observe("FATE upload", now, static (plugin, at) => plugin.TickFateSender(at));
        Observe("travel observation", now, static (plugin, at) => plugin.travelLocal.Tick(at));
        Observe("travel upload", now, static (plugin, at) => plugin.TickTravelSync(at));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        Observe("appearance permission", now, static (plugin, at) => {
            if (!plugin.AppearanceAuthorized(at) && plugin.appearanceGrant is not null) plugin.PauseAppearance();
        });
        Observe("character appearance", now, static (plugin, at) => plugin.TickAppearance(at));
        Observe("Watched FATEs", now, static (plugin, _) => plugin.TickWatchedFates());
        Observe("desynthesis results", now, static (plugin, _) => plugin.TickDesynthesis());
        Observe("Hunt awareness", now, static (plugin, _) => plugin.TickHuntAwareness());
        Observe("Hunt route", now, static (plugin, at) => plugin.TickHuntRoute(at));
#endif
        if (now >= nextMarketMaintenanceUtc) {
            nextMarketMaintenanceUtc = now.AddMilliseconds(250);
            Observe("market", now, static (plugin, at) => {
                plugin.marketContributor.RefreshSession(plugin.CaptureMarketSession());
                plugin.marketContributor.Tick(at);
            });
        }
#endif
        if (!HasPairedSession || activeOwnedState is null || !clientState.IsLoggedIn) return;
        // One ordinary presence flight/lease/backoff, independent of automatic
        // gameplay collection. No per-permission request or increased native reads.
        if (SitePermissionOrigin && !presenceInFlight && now >= nextRetainerPresenceUtc)
            Observe("presence", now, static (plugin, at) =>
                plugin.SendCurrentRetainerPresence(plugin.activeRetainerCharacterContentId, at, SyncRequestMode.Personal));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        Observe("Hunt bills", now, static (plugin, at) => plugin.TickHuntSplit(at));
#endif
        Observe("private permission changes", now, static (plugin, _) => plugin.ApplyPrivatePermissionChanges());
        backgroundObservation.Run("private uploads", (Plugin: this, HuntChanged: huntChanged), now,
            static (state, at) => state.Plugin.TickPersonalSync(at, prompt: state.HuntChanged));
        Observe("Hunt focus", now, static (plugin, at) => plugin.TickHuntFocus(at));
#endif
        var state = CurrentState;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        PollWebsiteRequests(now);
#else
        Observe("website item links", now, static (plugin, at) => {
            if (ItemLinkPollPolicy.ShouldPoll(plugin.ItemLinksEnabled, true, plugin.configuration.DeviceToken, plugin.itemLinkPollInFlight, at, plugin.nextItemLinkPollUtc)) {
                plugin.nextItemLinkPollUtc = at.AddSeconds(ItemLinkPollIntervalSeconds);
                _ = plugin.PollItemLinkRequestsAsync();
            }
        });
#endif
        // A queued Sync now starts as soon as the sync it waited for has ended, before any automatic sync.
        // Not during a loading screen; the press stays queued, and the line says why, until it starts.
        var betweenAreas = BetweenAreas();
        if (syncNowQueue.Ready(syncInFlight || ClockPending, betweenAreas)) {
            JournalAdd(new JournalEntry(now, SyncCategory.Sections, JournalEvent.Started));
            _ = SyncAsync(queued: true);
            return;
        }
        if (syncNowQueue.Queued && !syncInFlight && settingsMessage != SyncNowQueue.Line(betweenAreas)) settingsMessage = SyncNowQueue.Line(betweenAreas);
        if (pairedClientHydration.TryBeginCharacterSync(syncInFlight, now)) {
            _ = SyncAutomaticallyAsync([PairedClientHydrationState.CharacterResource], SyncRequestMode.Hydration);
            return;
        }
        if (pairedClientHydration.TryBeginPresence(presenceInFlight)) {
            Observe("presence", now, static (plugin, at) =>
                plugin.SendCurrentRetainerPresence(plugin.activeRetainerCharacterContentId, at, SyncRequestMode.Hydration));
            return;
        }
        // #1967: an unsettled clock holds back what has a time, a Sync now's too, so presence measures it with automatic sync off as
        // well: not as a request of automatic sync, which isn't allowed then.
        if (!SiteClock.Shared.Settled && !presenceInFlight && now >= nextRetainerPresenceUtc)
            Observe("presence", now, static (plugin, at) =>
                plugin.SendCurrentRetainerPresence(plugin.activeRetainerCharacterContentId, at, SyncRequestMode.Personal));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // Forgejo #1847, #1884: the login's quiet time ends with automatic sync off as well; until then Sync now leaves the scrips
        // out. The currencies are read once as soon as it ends, not on their next turn; unchanged amounts are not sent.
        eventSends.InWorld(now, "currencies");
        // Forgejo #1847: with automatic sync off nothing below runs. A Sync now pressed during the quiet time is completed here, once
        // it ends: the currencies again, with the scrips. It is a part of that Sync now: a request of automatic sync isn't allowed while
        // automatic sync is off.
        if (!configuration.AutomaticSync && !syncInFlight && !betweenAreas && !characterRefusals.Waiting(now) && eventSends.DueLeftOut(now) is { } leftOut) {
            _ = SyncAutomaticallyAsync([leftOut], SyncRequestMode.Manual);
            return;
        }
#endif
        if (!configuration.AutomaticSync) return;
        if (!presenceInFlight && now >= nextRetainerPresenceUtc)
            Observe("presence", now, static (plugin, at) => plugin.SendCurrentRetainerPresence(plugin.activeRetainerCharacterContentId, at));
        Observe("Retainer ventures", now, static (plugin, at) => plugin.ObserveRetainerVentures(at));
        if (gilStepDue) {
            gilStepDue = false;
            Observe("Gil ledger", now, static (plugin, at) => plugin.gilBurst.Note(plugin.lastObservedGil, NativeInventoryCollector.ReadGil(), at));
        }
        if (now >= nextGilLedgerPollUtc || (gilLedgerDirty && now >= nextGilLedgerFlushUtc)) {
            nextGilLedgerPollUtc = now.AddMilliseconds(GilLedgerPollIntervalMilliseconds);
            Observe("Gil ledger", now, static (plugin, _) => plugin.CaptureOwnedGilLedgerChange());
        }
        if (now >= nextRetainerListingCaptureUtc) {
            nextRetainerListingCaptureUtc = now.AddSeconds(RetainerCaptureIntervalSeconds);
            Observe("Retainer listings", now, static (plugin, at) => {
                if (!DirectGameSnapshotCollector.CaptureLoadedRetainerListings()) return;
                plugin.inventoryRevision++;
                plugin.inventoryUploads.Changed(at, TimeSpan.FromMilliseconds(250));
            });
        }
        // A game event queues its section within seconds (EventSendSchedule) instead of waiting for its turn in the
        // rotation: an unlock Collections, a completed quest the quest journal and allied societies, a level or job change the
        // character, a currency change the currencies. Observed every frame, even while a sync is in flight.
        eventSends.Observe(now, CollectibleSnapshotPolicy.Resource, Volatile.Read(ref collectibleEventRevision));
        var quests = Volatile.Read(ref questRevision);
        eventSends.Observe(now, "quest_journal", quests);
        eventSends.Observe(now, "reputation", quests);
        eventSends.Observe(now, "character", Volatile.Read(ref characterEventRevision));
        eventSends.Observe(now, "currencies", Volatile.Read(ref currencyEventRevision));
        // #1968: the list goes out as soon as the Achievements window has loaded it. Observed first, so that a list already loaded
        // when the plugin starts counts as a change too.
        eventSends.Observe(now, "achievements", Volatile.Read(ref achievementEventRevision));
        var achievementsLoaded = unlockState.IsAchievementListLoaded;
        if (achievementsLoaded && !achievementsWereLoaded) Interlocked.Increment(ref achievementEventRevision);
        achievementsWereLoaded = achievementsLoaded;
        unlockSheetBatch.Clear();
        while (unlockSheetBatch.Count < 64 && unlockSheets.TryDequeue(out var sheet)) unlockSheetBatch.Add(sheet);
        foreach (var line in unlockJournal.Drain(now, eventSends.Quiet(now), unlockSheetBatch)) JournalAdd(line);
        // Captures above keep running; queued uploads go out once the wait ends.
        if (syncInFlight || characterRefusals.Waiting(now)) return;
        // While contact is lost only presence probes; on return ordinary sync follows hunts.
        if (!ContactReady(SyncCategory.Retainer)) return;
        // A due ordinary resource keeps its cadence even during repeated Retainer
        // changes. Every sync also drains its captured owner's queued Gil events.
        if (now >= nextAutomaticSyncUtc) {
            nextAutomaticSyncUtc = now.AddSeconds(AutomaticSyncIntervalSeconds);
            _ = SyncAutomaticallyAsync([NextAutomaticScope()]);
            return;
        }
        if (inventoryUploads.TryDispatch(now)) {
            _ = SyncAutomaticallyAsync(["inventory"]);
            return;
        }
        // Not during a loading screen: the sync would refuse, and each refusal uses up one of the send's tries.
        if (!betweenAreas && eventSends.Due(now) is { } changed) {
            _ = SyncAutomaticallyAsync([changed]);
            return;
        }
        if (retainerUploadServerSupported && now >= nextRetainerUploadUtc) {
            nextRetainerUploadUtc = now.AddSeconds(AutomaticSyncIntervalSeconds);
            _ = SyncAutomaticallyAsync([RetainerClientPolicy.ResourceType]);
            return;
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // 0.0.129.0: a newly kept GC missions capture goes out now, not on its turn in the scope rotation.
        if (now >= nextGcMissionsUploadUtc) {
            nextGcMissionsUploadUtc = DateTime.MaxValue;
            _ = SyncAutomaticallyAsync([GcMissionsPolicy.Resource]);
            return;
        }
#endif
        if (earnedAchievements.Due(now, EarnedAchievementsWaiting)) {
            _ = SyncAutomaticallyAsync([]);
            return;
        }
        if (state.PendingGilLedgerEvents.Count > 0 && nextGilLedgerUploadUtc == DateTime.MaxValue) nextGilLedgerUploadUtc = now;
        if (now >= nextGilLedgerUploadUtc) {
            nextGilLedgerUploadUtc = DateTime.MaxValue;
            _ = SyncAutomaticallyAsync([]);
        }
    }

    private bool TickHuntObservation(DateTime now) {
        huntLocal.ProgressRequested = configuration.ShowHuntProgress
            || Environment.TickCount64 < Volatile.Read(ref huntTabRequestedUntil);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (HuntRouteActive) huntLocal.ProgressRequested = true; // the route reads the bills it follows (0.0.123: always)
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        var huntRevision = huntLocal.SemanticRevision;
        var coverageRevision = huntLocal.CoverageRevision;
        var huntRawRevision = huntLocal.RawRevision;
        // P4: a new hunt grant forces one read now (re-stamping rows below the floor).
        var forced = huntReadForced && PersonalEnabled("hunt_bills");
        huntReadForced = false;
        huntLocal.Tick(now, force: forced);
        if (huntLocal.SemanticRevision != huntRevision || huntRawRevision != huntLocal.RawRevision)
            RecordDiagnostic(huntLocal.LastDiagnostic);
        if (huntLocal.SemanticRevision != huntRevision && HuntJournalEnabled)
            Observe("Hunt journal", now, static (plugin, at) => {
                var key = HuntBillRetentionPolicy.CharacterKey(plugin.activeRetainerCharacterContentId);
                plugin.JournalHuntQueued(plugin.huntLocal.CoveragePayload(key, at) ?? plugin.huntLocal.HeldExport(key)); // 0.0.126: held kills too
            });
        return forced || huntLocal.SemanticRevision != huntRevision || huntLocal.CoverageRevision != coverageRevision;
#else
        huntLocal.Tick(now);
        return false;
#endif
    }

#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private void TickFateObservation(DateTime now) {
        var clock = Environment.TickCount64;
        fateSender.Maintain(now, clock);
        fateLocal.SetAuthorized(HasPairedSession && activeOwnedState is not null && fateSender.Authorized(now, clock));
        fateLocal.Tick(now);
    }
#endif

    private void ObserveRetainerVentures(DateTime now) {
        var state = CurrentState;
        if (now >= nextRetainerVentureResultCaptureUtc) {
            nextRetainerVentureResultCaptureUtc = now.AddMilliseconds(NormalVentureResultCaptureIntervalMilliseconds);
            var changed = CaptureRetainerResult(state, out var resultProbeStatus);
            if (changed) { QueueRetainerUpload(now); RequestConfigurationSave(); }
            if (resultProbeStatus != lastRetainerVentureResultProbeStatus) {
                if (resultProbeStatus != "inactive") RecordDiagnostic($"Retainer result observation: {resultProbeStatus}.");
                lastRetainerVentureResultProbeStatus = resultProbeStatus;
            }
        }
        if (now >= nextRetainerVentureRosterCaptureUtc) {
            var retainerWindowActive = lastRetainerVentureResultProbeStatus is not ("" or "inactive" or "read_error");
            nextRetainerVentureRosterCaptureUtc = now.AddMilliseconds(retainerWindowActive
                ? ActiveVentureRosterCaptureIntervalMilliseconds : NormalVentureRosterCaptureIntervalMilliseconds);
            var changed = DirectGameSnapshotCollector.CaptureRetainerVentureRosterAndGear(state.RetainerState);
            if (changed) { QueueRetainerUpload(now); RequestConfigurationSave(); }
            savePolicy.Refresh();
        }
    }

    private void QueueRetainerUpload(DateTime now) {
        var due = now.AddMilliseconds(250);
        if (nextRetainerUploadUtc > due) nextRetainerUploadUtc = due;
    }

    private long inventoryRevision;
    private long inventoryCaptureRevision = -1;
    private DateTime nextInventoryAuditUtc;
    private long unlockRevision;
#if GILLIONS_TEST_BUILD
    // Portrait lists never shrink: the shorter lists seen this session, for the way out.
    private readonly PortraitShrinkSession portraitShrinkSession = new();
#endif
    private long collectibleCaptureRevision = -1;
    private DateTime nextCollectibleAuditUtc;

    private void OnProgressionUnlock(Lumina.Excel.RowRef unlock) {
        Interlocked.Increment(ref unlockRevision);
        var sheet = unlock.RowType?.Name;
        // A recipe, trait, action, quest or duty is not in Collections and no longer reads it again.
        if (EventSendSchedule.CountsForCollections(sheet)) Interlocked.Increment(ref collectibleEventRevision);
        // #1968: an earned achievement goes out by itself, and sends the list again once the game has loaded it.
        if (unlock.Is<Lumina.Excel.Sheets.Achievement>()) {
            KeepEarnedAchievement(unlock.RowId);
            if (unlockState.IsAchievementListLoaded) Interlocked.Increment(ref achievementEventRevision);
        }
        // A completed quest also queues the quest journal and allied societies; the sheet name goes to the journal.
        if (unlock.Is<Lumina.Excel.Sheets.Quest>()) Interlocked.Increment(ref questRevision);
        if (unlockSheets.Count < 256) unlockSheets.Enqueue(sheet ?? "other");
    }

    // A job level or a job change queues the Character section.
    private void OnLevelChanged(uint classJobId, uint level) => Interlocked.Increment(ref characterEventRevision);
    private void OnClassJobChanged(uint classJobId) => Interlocked.Increment(ref characterEventRevision);

    private void OnInventoryChangedRaw(IReadOnlyCollection<InventoryEventArgs> changes) {
        if (disposed || !framework.IsInFrameworkUpdateThread || !clientState.IsLoggedIn || !configuration.AutomaticSync || !HasPairedSession) return;
        RefreshSessionContext();
        if (activeOwnedState is null) return;
        // A change in a currency container queues the Currencies section (EventSendSchedule).
        if (changes.Any(change => change.Item.ContainerType == GameInventoryType.Currency)) Interlocked.Increment(ref currencyEventRevision);
        inventoryRevision++;
        NativeInventoryCollector.InvalidateRetainerBags();
        // The event itself is a copied native state notification. We take the
        // balance once the game has finished its short update burst so a single
        // action becomes one ledger row rather than slot-level noise.
        gilLedgerDirty = gilStepDue = true;
        nextGilLedgerFlushUtc = SiteClock.UtcNow.AddMilliseconds(750);
        if (configuration.AutomaticSync && !string.IsNullOrWhiteSpace(configuration.DeviceToken))
            inventoryUploads.Changed(SiteClock.UtcNow, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));
    }

    private async Task PollItemLinkRequestsAsync() {
        SyncRequestPermit? permit = null;
        ItemLinkRequestProcessor? processor = null;
        var ownsPoll = false;
        try {
            permit = await framework.RunOnFrameworkThread(() => {
                if (disposed || itemLinkPollInFlight) throw new OperationCanceledException();
                var result = CapturePermit(SyncRequestMode.ItemLink);
                itemLinkPollInFlight = true; ownsPoll = true; processor = itemLinkRequestProcessor;
                return result;
            });
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            var pfAllowed = await framework.RunOnFrameworkThread(() => PartyFinderLinksPermitted(permit));
            // Each delivery advertises only its own effective permission.
            // The existing item-link lane owns the single request in flight.
            // With map flags off this is the body Stable sent before map flags: the PF capability only when PF is permitted.
            var mapFlagsAllowed = await framework.RunOnFrameworkThread(() => MapFlagPermitted(permit));
            var itemLinksAllowed = await framework.RunOnFrameworkThread(() => ItemLinksEnabled);
            using var pollRequest = Request("/api/game-sync/item-links/poll", permit,
                MapFlagPolicy.PollBody(PluginVersion, itemLinksAllowed, pfAllowed, mapFlagsAllowed));
#else
            using var pollRequest = Request("/api/game-sync/item-links/poll", permit, new { capability = "native_item_link", pluginVersion = PluginVersion });
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            var commandPollStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            using var pollResponse = pfAllowed
                ? await SendNativePartyFinderAsync(pollRequest, permit, sharedPoll: true)
                : await SendAsync(pollRequest, permit);
            var commandHeaderRoundTrip = System.Diagnostics.Stopwatch.GetElapsedTime(commandPollStarted);
#else
            using var pollResponse = await SendAsync(pollRequest, permit);
#endif
            // Only a refusal from Gillions itself pauses links and map flags; a proxy or login page with the
            // same status is a connection failure (the catch below). Sync now and a returning connection end the pause.
            if (WebsitePollRefusal.Pauses((int)pollResponse.StatusCode)) {
                var refusal = await SyncResponsePolicy.ReadFailureAsync(pollResponse, permit.Cancellation);
                if (WebsitePollRefusal.Pause(refusal) is not { } pause) throw refusal;
                await CommitAsync(permit, _ => { BackoffItemLinkPoll(pause); itemLinkRefusalPause = true; });
                return;
            }
            await EnsureSuccessfulResponse(pollResponse, permit.Cancellation);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            var commandClock = CommandResponseClock(pollResponse, permit, commandHeaderRoundTrip);
#endif
            var pollJson = await SyncResponsePolicy.ReadAsync(pollResponse.Content, permit.Cancellation);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            using var pollDocument = JsonDocument.Parse(pollJson);
            if (pollDocument.RootElement.TryGetProperty("request", out var typedRequest) && typedRequest.ValueKind == JsonValueKind.Object
                && typedRequest.TryGetProperty("requestType", out var requestType)
                && !(requestType.ValueKind == JsonValueKind.String && requestType.GetString() == "item")) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                if (requestType.ValueKind == JsonValueKind.String && requestType.GetString() == MapFlagPolicy.RequestType) {
                    await ProcessMapFlagAsync(permit, pollDocument.RootElement, commandClock);
                } else
#endif
                if (requestType.ValueKind == JsonValueKind.String && requestType.GetString() == PartyFinderLinkPolicy.RequestType) {
                    var pfRequest = PartyFinderLinkPolicy.Parse(pollDocument.RootElement);
                    var pfProcessor = await framework.RunOnFrameworkThread(() => { RequirePermit(permit); return partyFinderLinkProcessor; });
                    var pfResult = await pfProcessor.ProcessAsync(pfRequest, () => commandClock.UtcNow,
                        () => !permit.Cancellation.IsCancellationRequested,
                        r => ConsumePartyFinderLinkAsync(permit, r, commandClock),
                        r => framework.RunOnFrameworkThread(() => {
                            RequirePermit(permit);
                            if (!PartyFinderLinksPermitted(permit) || !PartyFinderLinkPolicy.Valid(r, commandClock.UtcNow)) throw new OperationCanceledException();
                            chatGui.Print(NativePartyFinderLinkFactory.Create(r), "Gillions");
                        }));
                    await CommitAsync(permit, _ => { partyFinderLinkStatus = pfResult; RecordDiagnostic($"Party Finder link: {pfResult}."); });
                } else await CommitAsync(permit, _ => RecordDiagnostic("Website request type unsupported; no action."));
                return;
            }
            await CommitAsync(permit, _ => {
                if (configuration.EnablePartyFinderLinkRequests) partyFinderLinkStatus = "Awaiting compatible Site native PF request contract; existing item links remain available.";
            });
#endif
            var response = JsonSerializer.Deserialize<ItemLinkPollResponse>(pollJson, SyncResponsePolicy.Options);
            if (response?.Ok != true) throw new InvalidOperationException("Invalid item-link response.");
            // 0.0.126.1 item 1: a valid Gillions poll answer is contact for item links. Without it the category
            // stayed behind after any outage that caught a poll ("Behind: Item links", amber dot) until a restart.
            await CommitAsync(permit, _ => { itemLinkBackoff.Clear(); SyncSucceeded(SyncCategory.ItemLink); });
            if (response.Request is null) return;
            var result = await processor!.ProcessAsync(response.Request,
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                commandClock.UtcNow,
#else
                SiteClock.UtcNow,
#endif
                itemId => ResolveItemNameAsync(itemId, permit),
                request => ConsumeItemLinkRequestAsync(permit, request
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    , commandClock
#endif
                ),
                link => framework.RunOnFrameworkThread(() => {
                    RequirePermit(permit);
                    if (!ItemLinksEnabled ||
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                        commandClock.UtcNow
#else
                        SiteClock.UtcNow
#endif
                        >= response.Request.ExpiresAtUtc) throw new OperationCanceledException();
                    chatGui.Print(link, "Gillions");
                }));
            await CommitAsync(permit, _ => RecordDiagnostic($"Item-link request: {result}."));
        } catch (Exception error) {
            if (!disposed && permit is not null) await framework.RunOnFrameworkThread(() => {
                if (!PermitIsCurrent(permit)) return;
                var itemLinkWait = TransportRetryPolicy.IsNetwork(error) ? itemLinkBackoff.Next(30) : TimeSpan.FromSeconds(30);
                BackoffItemLinkPoll(itemLinkWait);
                if (TransportRetryPolicy.IsNetwork(error)) SyncFailed(SyncCategory.ItemLink, error, itemLinkWait);
            });
            log.Debug("Gillions item-link request did not complete ({Type}).", error.GetType().Name);
        } finally {
            if (ownsPoll && !disposed) await framework.RunOnFrameworkThread(() => { if (!disposed) itemLinkPollInFlight = false; });
        }
    }

    private void BackoffItemLinkPoll(TimeSpan delay) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        websiteItemPoll.Backoff(SiteClock.UtcNow, delay);
#else
        nextItemLinkPollUtc = SiteClock.UtcNow.Add(delay);
#endif
    }

    private Task<string?> ResolveItemNameAsync(long itemId, SyncRequestPermit permit) => framework.RunOnFrameworkThread(() => {
        RequirePermit(permit);
        if (!NativeItemLinkFactory.IsValidItemId(itemId)) return null;
        var item = dataManager.GetExcelSheet<Item>()?.GetRowOrDefault((uint)itemId);
        return item is { RowId: > 0 } ? item.Value.Name.ExtractText() : null;
    });

#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // Existing endpoints, independent single flights. A slow item/PF response
    // cannot hold a Hunt command behind it (or vice versa). Reserve deadlines
    // exactly once here, before dispatch; never quantize an inner due check by
    // a second outer deadline. This path reads no Hunt/travel native source.
    private void PollWebsiteRequests(DateTime now) {
        Observe("Hunt map requests", now, static (plugin, at) => plugin.PollHuntMap(at));
        Observe("website links", now, static (plugin, at) => plugin.PollWebsiteLinks(at));
    }

    private void PollHuntMap(DateTime now) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (huntRouteHandBack.HoldPoll) return; // 0.0.123 C2: no hunt-map poll between contact return and the "contact" ack
#endif
        if (HuntReceivingEnabled && NativeProduct.TransportOrigin(configuration.ActiveSession?.Origin)
            && !huntMapPollInFlight && ContactReady(SyncCategory.HuntMap) && huntMapPoll.TryBegin(now, HuntFocusActive(now)))
            _ = PollHuntMapRequestAsync();
    }

    private void PollWebsiteLinks(DateTime now) {
        if (WebsiteLinksEnabled && HasPairedSession && !itemLinkPollInFlight && ContactReady(SyncCategory.ItemLink)
            && websiteItemPoll.TryBegin(now, HuntFocusActive(now)))
            _ = PollItemLinkRequestsAsync();
    }
    private static WebsiteResponseClock CommandResponseClock(HttpResponseMessage response, SyncRequestPermit permit, TimeSpan roundTrip) {
        // Never trust a Date value from an unrelated redirect or origin.
        var trusted = NativeProduct.TransportOrigin(permit.Origin)
            && response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin;
        var date = trusted ? response.Headers.Date : null;
        if (trusted && response.Headers.TryGetValues("Date", out var values) && (values.Count() != 1 || date is null))
            throw new InvalidOperationException("Malformed issuer clock.");
        return WebsiteResponseClock.Capture(date, SiteClock.UtcNow, roundTrip);
    }
    private bool HuntMapPermitted(SyncRequestPermit permit, CancellationToken cancellation) => !cancellation.IsCancellationRequested
        && HuntMapPolicy.Admit(HuntReceivingEnabled, HasPairedSession, permit.Origin, PermitIsCurrent(permit))
        && clientState.IsLoggedIn && objects.LocalPlayer is not null
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
        && !marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];
    private void ClearHuntMapRequests() {
        CancelHuntMapPoll();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        ForgetAwareHunt();
#endif
        huntTabMap = null;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        huntHeldWebsiteFlag.Clear();
#endif
        huntMapNegotiation.Reset();
#if !GILLIONS_TEST_BUILD && !GILLIONS_PUBLIC_BUILD
        huntMapProcessor = new();
#endif
        huntMapStatus = "No active Hunt map request; local observations preserved.";
    }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // 0.0.129.6 (option A): a held website flag is shown once its map is allowed, if it is still current, the
    // Hunt map lane may present, and the game does not follow its own route (then no website flag is shown, as on arrival).
    private void TickHuntHeldWebsiteFlag() {
        if (huntHeldWebsiteFlag.Release(HuntWebsiteFlagAllowed) is not { } held) return;
        var r = held.Request;
        if (!HuntReceivingEnabled || !clientState.IsLoggedIn || HuntRouteBetweenAreas || !HuntMapPolicy.Valid(r, held.Clock.UtcNow)
            || HuntRouteOwnFlags.Following(HuntRouteAutoFlags, huntRouteFollower.Pinned, huntRouteFollower.Current)) {
            RecordDiagnostic($"Hunt map: held command {r.RequestId[..8]} dropped; no longer current or not presentable (target ID {r.TargetId}).");
            return;
        }
        var link = new MapLinkPayload(r.TerritoryId, r.MapId, r.MapX, r.MapY);
        bool opened = huntMapGui.OpenMapWithMapLink(link);
        if (opened) { RememberHuntTabMap(r, link, held.Clock); chatGui.Print(r.Guidance, "Gillions"); }
        RecordDiagnostic($"Hunt map: held command {r.RequestId[..8]} shown now its zone or a hunts page allows it; presentation={(opened ? "shown" : "unavailable")} (target ID {r.TargetId}).");
        log.Information("{Line}", $"Gillions Hunt map: held website flag {(opened ? "shown" : "unavailable")} (target ID {r.TargetId}).");
    }
#endif
    private void CancelHuntMapPoll() {
        huntMapCancellation.Cancel(); huntMapCancellation.Dispose(); huntMapCancellation = new();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        RetireAwareHuntFlag();
#endif
    }
    private async Task PollHuntMapRequestAsync() {
        SyncRequestPermit? permit = null;
        var ownsPoll = false;
        var commandCancellation = CancellationToken.None;
        var timing = new WebsiteCommandTrace();
        try {
            var context = await framework.RunOnFrameworkThread(() => {
                if (disposed || huntMapPollInFlight) throw new OperationCanceledException();
                var p = CapturePermit(SyncRequestMode.Personal);
                var token = huntMapCancellation.Token;
                if (!HuntMapPermitted(p, token)) throw new OperationCanceledException();
                huntMapPollInFlight = true; ownsPoll = true;
                return (Permit: p, Token: token, Processor: huntMapProcessor, Capability: huntMapNegotiation.Capability(SiteClock.UtcNow));
            });
            permit = context.Permit;
            commandCancellation = context.Token;
            using var linked = HuntMapTransport.Deadline(permit.Cancellation, context.Token);
            var cancellation = linked.Token;
            HuntDeferAction? action = null;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            if (context.Capability == HuntMapPolicy.CapabilityV2) action = await framework.RunOnFrameworkThread(() => PlanHuntDefer());
#endif
            using var request = Request("/api/game-sync/item-links/poll", permit, action?.Body() ?? new { capability = context.Capability });
            var headersStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            using var response = await SendHuntMapAsync(request, permit, cancellation, timing, action: action);
            var headerRoundTrip = System.Diagnostics.Stopwatch.GetElapsedTime(headersStarted);
            if (response.StatusCode != HttpStatusCode.OK) {
                await framework.RunOnFrameworkThread(() => {
                    if (!HuntMapPermitted(permit, cancellation)) return;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    if (action is not null) {
                        if (response.StatusCode == HttpStatusCode.Conflict && ReferenceEquals(action.Command, huntDefer.Current)) ForgetAwareHunt();
                        return;
                    }
#endif
                    if (context.Capability == HuntMapPolicy.CapabilityV2 && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.NotImplemented)
                        huntMapNegotiation.Unsupported(SiteClock.UtcNow);
                    huntMapStatus = "Hunt map unavailable or permission denied; no map opened.";
                    huntMapPoll.Backoff(SiteClock.UtcNow, TimeSpan.FromSeconds(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? 60 : 30));
                    RecordDiagnostic($"Hunt command poll: HTTP {(int)response.StatusCode}; focus={(HuntFocusActive(SiteClock.UtcNow) ? "active" : "background")}; {timing.PollSummary()}; retry {(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? 60 : 30)} seconds. No map.");
                });
                return;
            }
            var commandClock = CommandResponseClock(response, permit, headerRoundTrip);
            var json = await HuntMapTransport.ReadAsync(response.Content, cancellation);
            DateTime? deferredUntil = null;
            var valid = action is null ? HuntMapPolicy.TryPoll(json, commandClock.UtcNow, context.Capability, out var parsed)
                : HuntMapPolicy.TryDeferPoll(json, commandClock.UtcNow, action, out parsed, out deferredUntil);
            if (!valid) {
                await framework.RunOnFrameworkThread(() => {
                    if (!HuntMapPermitted(permit, cancellation)) return;
                    if (action is null && context.Capability == HuntMapPolicy.CapabilityV2 && huntMapNegotiation.LegacyEmpty(json, commandClock.UtcNow)) {
                        huntMapNegotiation.Unsupported(SiteClock.UtcNow);
                        huntMapBackoff.Clear(); SyncSucceeded(SyncCategory.HuntMap); // a Gillions V1 answer is contact
                        huntMapStatus = "Site V1-only response; next normal poll uses unchanged V1. No V2 claim interpreted.";
                    } else { huntMapStatus = "Unsupported/malformed Hunt response; no command consumed or presented."; huntMapPoll.Backoff(SiteClock.UtcNow, TimeSpan.FromSeconds(30)); RecordDiagnostic($"Hunt command poll: malformed response; {timing.PollSummary()}; retry 30 seconds. No map."); }
                });
                return;
            }
            // Contact only once the body is a valid Gillions poll answer (a 200 portal page is not).
            _ = framework.RunOnFrameworkThread(() => { huntMapBackoff.Clear(); SyncSucceeded(SyncCategory.HuntMap); });
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            await framework.RunOnFrameworkThread(() => {
                if (!HuntMapPermitted(permit, cancellation)) return;
                if (action is not null) {
                    var now = SiteClock.UtcNow;
                    var end = deferredUntil is { } until ? now.Add(until - commandClock.UtcNow) : (DateTime?)null;
                    var seenUp = end is not null && (currentHuntAvailability == HuntAvailability.Up || HasCurrentHuntRelay(action.Command, now));
                    huntDefer.Acknowledge(action, currentHuntWorld, end, seenUp);
                    RetireAwareHuntFlag();
                }
                if (parsed is not null) ForgetAwareHunt();
            });
            if (action is not null && parsed is null) return;
#endif
            if (parsed is not null) timing.Claimed();
            var result = await context.Processor.ProcessAsync(parsed, () => commandClock.UtcNow,
                () => framework.RunOnFrameworkThread(() => HuntMapPermitted(permit, cancellation)),
                async r => { timing.ConsumeStarted(); try { return await ConsumeHuntMapAsync(permit, r, cancellation, commandClock, timing); } finally { timing.ConsumeFinished(); } },
                r => framework.RunOnFrameworkThread(() => {
                    if (!HuntMapPermitted(permit, cancellation) || !HuntMapPolicy.Valid(r, commandClock.UtcNow)) return false;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    // 0.0.123 C2 and the Site agreement: a flag from a followed plan only when it is the newest acknowledged
                    // plan, and none at all between contact return and the "contact" ack. Clicks (no planRevision) as today.
                    if (!huntRouteHandBack.Accept(r.PlanRevision)) {
                        JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.HuntMap, JournalEvent.Result) { Reason = JournalReason.Stale });
                        RecordDiagnostic($"Hunt map: command {r.RequestId[..8]} not shown; it was built from an older Hunt route plan, or the hand-back after a lost connection is not acknowledged yet.");
                        return false;
                    }
#endif
                    // Supported public API, human-readable map XY. No native
                    // offsets, callbacks, teleport, movement or targeting.
                    timing.MapStarted();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    var exact = BeginAwareHunt(r, commandClock);
                    // 0.0.127 (design v9.1 section 2): the first plan flag for a stop the player just clicked shows no second
                    // map. 0.0.127.1 (superseding the 0.0.123 agreement with the Site on next-target
                    // flags): while the game follows its route, no website flag is shown (a plan flag, or the Site's own
                    // picker); the game flags its route itself. Awareness above still ran, and a live sighting is still shown (0.0.129.6: if clicked, or with automatic Hunt maps on),
                    // and so is a flag the Site marks "source":"click". Its point is kept for the Hunts page, and the command
                    // counts as shown, so it is not retried.
                    huntHeldWebsiteFlag.Clear(); // a newer command replaces a held one (option A)
                    bool clickTaken = HuntRouteClickTakes(r);
                    bool whileFollowing = HuntRouteOwnFlags.DropsWebsiteFlag(
                        HuntRouteOwnFlags.Following(HuntRouteAutoFlags, huntRouteFollower.Pinned, huntRouteFollower.Current), r.ExplicitClick, sighting: false);
                    // 0.0.129.6: a flag the member did not click is shown only in the target's zone or
                    // with a hunts page open (HuntFlagGate), like the game's own.
                    bool unasked = !clickTaken && !whileFollowing
                        && HuntRouteOwnFlags.DropsUnaskedWebsiteFlag(r.ExplicitClick, sighting: exact is not null, HuntWebsiteFlagAllowed(r.MapId));
                    // 0.0.129.6: a sighting the member did not click needs the automatic Hunt maps permission.
                    if (exact is not null && !HuntSightingAllowed(r)) {
                        RememberHuntTabMap(r, exact, commandClock);
                        timing.MapFinished();
                        RecordDiagnostic($"Hunt map: command {r.RequestId[..8]} not shown; a sighting not clicked on the website, and automatic Hunt maps are off (target ID {r.TargetId}).");
                        log.Information("{Line}", $"Gillions Hunt map: sighting not shown, not clicked and automatic Hunt maps off (target ID {r.TargetId}).");
                        return true;
                    }
                    if (exact is null && (clickTaken || whileFollowing || unasked)) {
                        RememberHuntTabMap(r, new MapLinkPayload(r.TerritoryId, r.MapId, r.MapX, r.MapY), commandClock);
                        if (unasked) huntHeldWebsiteFlag.Hold(new(r, commandClock), r.MapId); // flagged once its zone or a page allows it
                        timing.MapFinished();
                        RecordDiagnostic(clickTaken
                            ? $"Hunt map: command {r.RequestId[..8]} not shown; the player's click already flagged target ID {r.TargetId}."
                            : unasked
                            ? $"Hunt map: command {r.RequestId[..8]} not shown; not clicked on the website, and the player is neither in its zone nor on a hunts page (target ID {r.TargetId})."
                            : $"Hunt map: command {r.RequestId[..8]} not shown; website flag ignored while following (target ID {r.TargetId}). The game flags its own route; stop following or Skip to see a website pick.");
                        if (!clickTaken) log.Information("{Line}", unasked
                            ? $"Gillions Hunt map: website flag not shown, not clicked and outside its zone with no hunts page open (target ID {r.TargetId})."
                            : $"Gillions Hunt map: website flag ignored while following (target ID {r.TargetId}).");
                        return true;
                    }
                    var opened = exact is not null ? OpenExactHuntFlag(r, exact) :
#else
                    var opened =
#endif
                        huntMapGui.OpenMapWithMapLink(new MapLinkPayload(r.TerritoryId, r.MapId, r.MapX, r.MapY));
                    if (opened) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                        var tabPoint = exact;
#else
                        MapLinkPayload? tabPoint = null;
#endif
                        RememberHuntTabMap(r, tabPoint ?? new MapLinkPayload(r.TerritoryId, r.MapId, r.MapX, r.MapY), commandClock);
                    }
                    timing.MapFinished();
                    RecordDiagnostic($"Hunt command timing: command {r.RequestId[..8]}; focus={(HuntFocusActive(SiteClock.UtcNow) ? "active" : "background")}; {timing.Describe()}. Consume precedes presentation; no browser/queue timing inferred.");
                    RecordDiagnostic($"Hunt map: new one-time Site request consumed; target ID {r.TargetId}, candidate {r.CandidateId}, revision {r.Revision[..12]}; presentation={(opened ? "shown" : "unavailable")}. No Native target inference.");
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    if (exact is null && opened) chatGui.Print(r.Guidance, "Gillions");
#else
                    if (opened) chatGui.Print(r.Guidance, "Gillions");
#endif
                    return opened;
                }));
            await framework.RunOnFrameworkThread(() => {
                if (HuntMapPermitted(permit, cancellation)) huntMapStatus = result;
            });
        } catch (Exception error) {
            if (!disposed && permit is not null) await framework.RunOnFrameworkThread(() => {
                if (!inDuty && !commandCancellation.IsCancellationRequested && PermitIsCurrent(permit)) {
                    huntMapStatus = "Hunt map request interrupted; no retry of a consumed action.";
                    var huntMapWait = TransportRetryPolicy.IsNetwork(error) ? huntMapBackoff.Next(30) : TimeSpan.FromSeconds(30);
                    huntMapPoll.Backoff(SiteClock.UtcNow, huntMapWait);
                    JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.HuntMap, JournalEvent.Result) { Reason = TransportRetryPolicy.Reason(error), Wait = huntMapWait.TotalSeconds });
                    if (TransportRetryPolicy.IsNetwork(error)) SyncFailed(SyncCategory.HuntMap, error, huntMapWait);
                    RecordDiagnostic($"Hunt command poll: interrupted ({error.GetType().Name}); eligible now={HuntMapPermitted(permit, huntMapCancellation.Token)}; command cancelled={commandCancellation.IsCancellationRequested}; focus={(HuntFocusActive(SiteClock.UtcNow) ? "active" : "background")}; {timing.PollSummary()}; retry 30 seconds. No replay of an attempted request.");
                }
            });
            log.Debug("Gillions Hunt map request did not complete ({Type}).", error.GetType().Name);
        } finally {
            if (ownsPoll && !disposed) await framework.RunOnFrameworkThread(() => { if (!disposed) huntMapPollInFlight = false; });
        }
    }
    private async Task<HttpResponseMessage> SendHuntMapAsync(HttpRequestMessage request, SyncRequestPermit permit, CancellationToken cancellation,
        WebsiteCommandTrace? timing = null, bool consume = false, HuntDeferAction? action = null) {
        Task<HttpResponseMessage>? pending = null;
        await framework.RunOnFrameworkThread(() => {
            RequireDispatch(request, permit);
            if (!HuntMapPermitted(permit, cancellation)) throw new OperationCanceledException();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            if (action is not null) {
                var current = PlanHuntDefer(recheckObjectTable: true);
                if (current is null || !ReferenceEquals(current.Command, action.Command) || current.Reason != action.Reason)
                    throw new OperationCanceledException();
                huntDefer.Sent(action, SiteClock.UtcNow);
            }
#endif
            if (consume) timing?.ConsumeDispatched(); else timing?.PollDispatched();
            pending = personalHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        });
        var response = await pending!;
        if (consume) timing?.ConsumeHeadersReceived();
        return response;
    }
    private async Task<bool> ConsumeHuntMapAsync(SyncRequestPermit permit, HuntMapRequest r, CancellationToken cancellation, WebsiteResponseClock commandClock, WebsiteCommandTrace timing) {
        var catalogValid = await framework.RunOnFrameworkThread(() => {
            if (!HuntMapPermitted(permit, cancellation) || !HuntMapPolicy.Valid(r, commandClock.UtcNow)) return false;
            var map = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(r.MapId);
            return map is { RowId: > 0 } && map.Value.SizeFactor > 0 && map.Value.TerritoryType.RowId == r.TerritoryId
                && dataManager.GetExcelSheet<TerritoryType>().HasRow(r.TerritoryId)
                && dataManager.GetExcelSheet<MobHuntTarget>().HasRow(r.TargetId)
                && (r.FateId is null || dataManager.GetExcelSheet<Fate>().HasRow(r.FateId.Value))
                && (r.RecommendedAetheryteId is null || dataManager.GetExcelSheet<Aetheryte>().HasRow(r.RecommendedAetheryteId.Value));
        });
        if (!catalogValid) return false;
        // Parent bounds the whole poll/consume turn; known claim expiry may
        // shorten it, never extend it or retain a stale claim while reading.
        using var claimDeadline = HuntMapTransport.Deadline(cancellation, CancellationToken.None, r.ExpiresAtUtc, commandClock.UtcNow);
        cancellation = claimDeadline.Token;
        using var request = Request("/api/game-sync/item-links/consume", permit, new {
            requestType = HuntMapPolicy.RequestType, capability = r.Capability,
            requestId = r.RequestId, claimToken = r.ClaimToken, revision = r.Revision,
        });
        using var response = await SendHuntMapAsync(request, permit, cancellation, timing, consume: true);
        var consumed = response.StatusCode == HttpStatusCode.OK && HuntMapPolicy.Consumed(await HuntMapTransport.ReadAsync(response.Content, cancellation));
        if (consumed) timing.ConsumeAcknowledged();
        return consumed;
    }
    private bool PartyFinderLinksPermitted(SyncRequestPermit permit) => PermitIsCurrent(permit)
        && PartyFinderLinksEnabled
        && NativeProduct.TransportOrigin(permit.Origin);
    private async Task<bool> ConsumePartyFinderLinkAsync(SyncRequestPermit permit, PartyFinderLinkRequest request, WebsiteResponseClock commandClock) {
        if (!await framework.RunOnFrameworkThread(() => PartyFinderLinksPermitted(permit) && PartyFinderLinkPolicy.Valid(request, commandClock.UtcNow))) return false;
        using var consumeRequest = Request("/api/game-sync/item-links/consume", permit, new {
            requestId = request.RequestId, claimToken = request.ClaimToken, requestType = PartyFinderLinkPolicy.RequestType,
            listingKey = request.ListingKey, contract = PartyFinderLinkPolicy.Contract
        });
        using var response = await SendNativePartyFinderAsync(consumeRequest, permit);
        if (!response.IsSuccessStatusCode) return false;
        using var document = JsonDocument.Parse(await SyncResponsePolicy.ReadAsync(response.Content, permit.Cancellation));
        var root = document.RootElement;
        return root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True
            && root.TryGetProperty("consumed", out var consumed) && consumed.ValueKind == JsonValueKind.True
            && root.TryGetProperty("contract", out var contract) && contract.GetString() == PartyFinderLinkPolicy.Contract
            && root.TryGetProperty("requestType", out var type) && type.GetString() == PartyFinderLinkPolicy.RequestType
            && root.TryGetProperty("requestId", out var id) && id.GetString() == request.RequestId;
    }
    // Same authenticated item-request channel, but PF-capable polls/consumes
    // must never follow redirects or forward a claim body to another origin.
    private async Task<HttpResponseMessage> SendNativePartyFinderAsync(HttpRequestMessage request, SyncRequestPermit permit, bool sharedPoll = false) {
        Task<HttpResponseMessage>? pending = null;
        await framework.RunOnFrameworkThread(() => {
            RequireDispatch(request, permit);
            if (!(sharedPoll ? PermitIsCurrent(permit) && WebsiteLinksEnabled : PartyFinderLinksPermitted(permit))) throw new OperationCanceledException();
            pending = partyFinderHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, permit.Cancellation);
        });
        return await pending!;
    }
#endif
    private async Task<bool> ConsumeItemLinkRequestAsync(SyncRequestPermit permit, ItemLinkRequest request
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        , WebsiteResponseClock commandClock
#endif
    ) {
        if (!await framework.RunOnFrameworkThread(() => PermitIsCurrent(permit) && ItemLinksEnabled)) return false;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (!commandClock.Unexpired(request.ExpiresAtUtc)) return false;
#else
        if (SiteClock.UtcNow >= request.ExpiresAtUtc) return false;
#endif
        using var consumeRequest = Request("/api/game-sync/item-links/consume", permit, new { requestId = request.RequestId, claimToken = request.ClaimToken });
        using var consumeResponse = await SendAsync(consumeRequest, permit);
        if (!consumeResponse.IsSuccessStatusCode) return false;
        using var document = JsonDocument.Parse(await SyncResponsePolicy.ReadAsync(consumeResponse.Content, permit.Cancellation));
        var root = document.RootElement;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True
            && root.TryGetProperty("consumed", out var consumed) && consumed.ValueKind == JsonValueKind.True;
    }

    private void OnLogMessage(ILogMessage message) {
        if (!CanCaptureLedgerEvidence() || message.ParameterCount > 8
            || message.LogMessageId is not (1605 or 952 or 1603 or 1606 or 1607 or 3231 or 10452 or 533 or 1385 or 734 or 735 or 1687 or 1688 or 736 or 737 or 550)) return;
        // Never retain raw message text, entity names, or string parameters.
        // IDs and integer arguments are sufficient to map known transaction
        // contracts during beta validation without collecting chat content.
        var values = new List<int>();
        for (var index = 0; index < Math.Min(message.ParameterCount, 8); index++) {
            if (message.TryGetIntParameter(index, out var value)) values.Add(value);
        }
        recentGilLedgerLogs.Add(new GilLedgerLogEvidence(SiteClock.UtcNow, message.LogMessageId, values.ToArray()));
        TransientEvidencePolicy.Prune(recentGilLedgerLogs, SiteClock.UtcNow, TimeSpan.FromSeconds(5), entry => entry.ObservedAtUtc);
    }

    private void OnChatMessage(IHandleableChatMessage message) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        ReadSonarChat(message);
#endif
        if (!CanCaptureLedgerEvidence() || message.LogKind is not (XivChatType.SystemMessage or XivChatType.RetainerSale)) return;
        // Some itemized vendor messages do not arrive with usable LogMessage
        // integer parameters. Keep only the structured sale facts needed to
        // correlate the message with the native gil balance; never retain raw
        // chat text or upload it.
        if (message.OriginalMessage.ByteLength > 4096) return;
        var match = VendorSaleChatRegex.Match(message.OriginalMessage.ExtractText());
        if (!match.Success) return;
        var quantityToken = match.Groups["quantity"].Value;
        var quantity = quantityToken.Equals("a", StringComparison.OrdinalIgnoreCase) || quantityToken.Equals("an", StringComparison.OrdinalIgnoreCase)
            ? 1
            : int.TryParse(quantityToken.Replace(",", ""), out var parsedQuantity) ? parsedQuantity : 0;
        if (quantity is <= 0 or > 9999) return;
        if (!long.TryParse(match.Groups["amount"].Value.Replace(",", ""), out var amount) || amount is <= 0 or > 999999999) return;
        var itemId = SeString.Parse(message.OriginalMessage.Data.Span).Payloads.OfType<ItemPayload>().FirstOrDefault()?.ItemId;
        if (itemId is null or 0 or > int.MaxValue) return;
        var retainer = message.LogKind == XivChatType.RetainerSale ? NativeInventoryCollector.FindLoadedRetainerItem(itemId.Value) : null;
        recentGilLedgerChat.Add(new GilLedgerChatEvidence(SiteClock.UtcNow, itemId > 0 ? (int)itemId : null, quantity, amount, retainer?.RetainerId, retainer?.RetainerName));
        TransientEvidencePolicy.Prune(recentGilLedgerChat, SiteClock.UtcNow, TimeSpan.FromSeconds(5), entry => entry.ObservedAtUtc);
    }

    private GilLedgerEvent CreateGilLedgerEvent(long gilDelta, string kind, string confidence, int? itemId, int? itemQuantity, string? retainerId, string? retainerName, uint? logMessageId, int[] logIntegerParameters) => new(
        Guid.NewGuid().ToString("N"), SiteClock.UtcNow, gilDelta, kind, confidence, itemId, itemQuantity, retainerId, retainerName, logMessageId, logIntegerParameters,
        objects.LocalPlayer?.Name.TextValue ?? "", objects.LocalPlayer?.HomeWorld.Value.Name.ToString() ?? "");

    // Null: the burst stays one row.
    private GilLedgerEvent[]? SeparateGilChanges(long before) => gilBurst.Separate(before, recentGilLedgerLogs, recentGilLedgerChat)?.Select(part =>
        CreateGilLedgerEvent(part.Change, part.Cause.Kind, part.Cause.Confidence, part.Cause.ItemId, part.Cause.ItemQuantity, null, null,
            part.Log.LogMessageId, part.Log.IntegerParameters) with { OccurredAtUtc = part.AtUtc }).ToArray();

    private void CaptureGilLedgerChange() {
        if (!clientState.IsLoggedIn) {
            lastObservedGil = null;
            lastObservedRetainerId = null;
            lastObservedRetainerGil = null;
            pendingRetainerBalance = null;
            pendingRetainerBalanceSinceUtc = DateTime.MinValue;
            recentRetainerWithdrawals.Clear();
            gilLedgerDirty = false;
            gilBurst.Clear(SiteClock.UtcNow);
            return;
        }

        var observedRetainerBalance = DirectGameSnapshotCollector.ReadActiveRetainerGil();
        RetainerBalanceRead? retainerBalance = null;
        if (observedRetainerBalance is null) {
            lastObservedRetainerId = null;
            lastObservedRetainerGil = null;
            pendingRetainerBalance = null;
            pendingRetainerBalanceSinceUtc = DateTime.MinValue;
        }
        else if (pendingRetainerBalance is null
                 || pendingRetainerBalance.RetainerId != observedRetainerBalance.RetainerId
                 || pendingRetainerBalance.Gil != observedRetainerBalance.Gil) {
            pendingRetainerBalance = observedRetainerBalance;
            pendingRetainerBalanceSinceUtc = SiteClock.UtcNow;
        }
        else if (SiteClock.UtcNow >= pendingRetainerBalanceSinceUtc.AddMilliseconds(RetainerBalanceStabilityMilliseconds)) {
            retainerBalance = observedRetainerBalance;
        }

        ObserveStableRetainerBalance(retainerBalance);
        if (FlushExpiredRetainerGilReceipts() || FlushExpiredRetainerGilDeposits()) {
            RequestConfigurationSave();
            QueueGilLedgerUpload();
        }
        var currentGil = NativeInventoryCollector.ReadGil();
        if (currentGil is null) return;
        if (lastObservedGil is null) { lastObservedGil = currentGil; return; }
        // Gil changes are not guaranteed to raise InventoryChangedRaw (the
        // vendor-sale reports reproduced in 0.0.17/0.0.18 are one example).
        // Poll the already-resident native balance so the ledger does not
        // depend on an unrelated inventory notification.
        gilBurst.Note(lastObservedGil, currentGil, SiteClock.UtcNow);
        if (currentGil.Value != lastObservedGil.Value && !gilLedgerDirty) {
            gilLedgerDirty = true;
            nextGilLedgerFlushUtc = SiteClock.UtcNow.AddMilliseconds(750);
        }
        if (FlushRetainerChatEvidence()) RequestConfigurationSave();
        if (!gilLedgerDirty || SiteClock.UtcNow < nextGilLedgerFlushUtc) return;
        gilLedgerDirty = false;
        var delta = currentGil.Value - lastObservedGil.Value;
#if GILLIONS_TEST_BUILD
        // Forgejo #1615: whether one teleport or one market purchase writes one message or two shows in the sync log only.
        if (gilBurst.MessageCounts(recentGilLedgerLogs) is { } counts)
            JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Gil, JournalEvent.GilNotes) { Route = new JournalGilNotes(counts.Changes, counts.Teleports, counts.Purchases) });
#endif
        var separate = SeparateGilChanges(lastObservedGil.Value);
        var logsSinceRow = gilBurst.SinceLastRow(recentGilLedgerLogs); // before the burst is cleared
        lastObservedGil = currentGil;
        gilBurst.Clear(SiteClock.UtcNow);
        if (separate is not null) {
            CurrentState.PendingGilLedgerEvents ??= [];
            CurrentState.PendingGilLedgerEvents.AddRange(separate);
            RequestConfigurationSave();
            QueueGilLedgerUpload();
            foreach (var entry in separate) RecordDiagnostic($"Gil ledger: {entry.GilDelta:+#,##0;-#,##0} gil; {entry.Confidence}/{entry.Kind}; one of {separate.Length} changes in a burst.");
            return;
        }
        if (delta == 0) return;
        var recent = recentGilLedgerLogs.LastOrDefault(entry => entry.ObservedAtUtc >= SiteClock.UtcNow.AddSeconds(-3));
        var recentChatSale = recentGilLedgerChat.LastOrDefault(entry => entry.ObservedAtUtc >= SiteClock.UtcNow.AddSeconds(-3));
        if (delta < 0 && recent?.LogMessageId == 737) {
            QueueRetainerGilDeposit(CreateGilLedgerEvent(delta, "unclassified", "inferred", null, null, null, null, recent.LogMessageId, recent.IntegerParameters));
            RequestConfigurationSave();
            RecordDiagnostic($"Pending retainer Gil deposit: {delta:#,##0} gil; awaiting a matching retainer balance increase.");
            return;
        }
        CurrentState.PendingGilLedgerEvents ??= [];
        if (delta > 0 && recent?.LogMessageId == 736) {
            var confirmedRetainerSales = ConfirmPendingRetainerSales(delta, null);
            if (confirmedRetainerSales.Count > 0) {
                foreach (var sale in confirmedRetainerSales) CurrentState.PendingGilLedgerEvents.Add(CreateGilLedgerEvent(
                    sale.Amount, "retainer_sale", "confirmed", sale.ItemId, sale.ItemQuantity, sale.RetainerId, sale.RetainerName, recent.LogMessageId, recent.IntegerParameters));
                RequestConfigurationSave();
                QueueGilLedgerUpload();
                RecordDiagnostic($"Gil ledger: +{delta:#,##0} gil; confirmed/retainer_sale; items={confirmedRetainerSales.Count}; retainer={confirmedRetainerSales[0].RetainerName ?? "unknown"}.");
                return;
            }
            QueueRetainerGilReceipt(CreateGilLedgerEvent(delta, "retainer_gil_receipt", "inferred", null, null, null, null, recent.LogMessageId, recent.IntegerParameters));
            RequestConfigurationSave();
            RecordDiagnostic($"Pending retainer Gil receipt: +{delta:#,##0} gil; awaiting a matching retainer balance withdrawal.");
            return;
        }
        var classification = GilLedgerCause.Single(delta, recent, recentChatSale, logsSinceRow);
        CurrentState.PendingGilLedgerEvents.Add(CreateGilLedgerEvent(
            delta, classification.Kind, classification.Confidence, classification.ItemId, classification.ItemQuantity,
            classification.RetainerId, classification.RetainerName, recent?.LogMessageId, recent?.IntegerParameters ?? []));
        if (recentChatSale?.IsRetainerSale == true) emittedRetainerChatEvidence[recentChatSale.EvidenceId] = SiteClock.UtcNow;
        RequestConfigurationSave();
        QueueGilLedgerUpload();
        RecordDiagnostic($"Gil ledger: {delta:+#,##0;-#,##0} gil; {classification.Confidence}/{classification.Kind}{(classification.ItemId is null ? "" : $"; item={classification.ItemId} x{classification.ItemQuantity}")}{(recent is null ? "" : $"; log {recent.LogMessageId}, ints=[{string.Join(",", recent.IntegerParameters)}]")}{(recentChatSale is null ? "" : "; chat=vendor_sale")}.");
    }

    // Native stabilization stays in CaptureGilLedgerChange; this consumes only the stable read.
    private void ObserveStableRetainerBalance(RetainerBalanceRead? retainerBalance) {
        if (retainerBalance is not null
            && (CurrentState.RetainerGilBaselinesNeedingRefresh ??= new(StringComparer.Ordinal)).Remove(retainerBalance.RetainerId)) {
            // Retain old values through the gap, but never use them to infer a missed transfer.
            (CurrentState.RetainerGilBalances ??= new(StringComparer.Ordinal))[retainerBalance.RetainerId] = retainerBalance.Gil;
            lastObservedRetainerId = retainerBalance.RetainerId;
            lastObservedRetainerGil = retainerBalance.Gil;
            RequestConfigurationSave();
            return;
        }
        if (retainerBalance is not null && lastObservedRetainerId != retainerBalance.RetainerId) {
            CurrentState.RetainerGilBalances ??= new Dictionary<string, long>(StringComparer.Ordinal);
            if (CurrentState.RetainerGilBalances.TryGetValue(retainerBalance.RetainerId, out var priorGil)) {
                if (priorGil != retainerBalance.Gil) RecordRetainerBalanceChange(retainerBalance, retainerBalance.Gil - priorGil);
            } else {
                CurrentState.RetainerGilBalances[retainerBalance.RetainerId] = retainerBalance.Gil;
                RequestConfigurationSave();
            }
            lastObservedRetainerId = retainerBalance.RetainerId;
            lastObservedRetainerGil = retainerBalance.Gil;
        }
        else if (retainerBalance is not null && lastObservedRetainerGil is not null && retainerBalance.Gil > lastObservedRetainerGil.Value) {
            var retainerDelta = retainerBalance.Gil - lastObservedRetainerGil.Value;
            lastObservedRetainerGil = retainerBalance.Gil;
            var confirmedRetainerDeposit = RecordRetainerBalanceChange(retainerBalance, retainerDelta);
            var confirmedRetainerSales = confirmedRetainerDeposit ? new List<PendingRetainerSale>() : ConfirmPendingRetainerSales(retainerDelta, retainerBalance.RetainerId);
            if (confirmedRetainerSales.Count > 0) {
                CurrentState.PendingGilLedgerEvents ??= [];
                foreach (var sale in confirmedRetainerSales) CurrentState.PendingGilLedgerEvents.Add(CreateGilLedgerEvent(sale.Amount, "retainer_sale", "confirmed", sale.ItemId, sale.ItemQuantity, sale.RetainerId, sale.RetainerName, null, []));
                RequestConfigurationSave();
                QueueGilLedgerUpload();
                RecordDiagnostic($"Retainer gil ledger: +{retainerDelta:#,##0} gil; confirmed/retainer_sale; retainer={retainerBalance.RetainerName}; town={retainerBalance.Town}; items={confirmedRetainerSales.Count}.");
            }
        }
        else if (retainerBalance is not null && lastObservedRetainerGil is not null && retainerBalance.Gil < lastObservedRetainerGil.Value) {
            var retainerDelta = retainerBalance.Gil - lastObservedRetainerGil.Value;
            lastObservedRetainerGil = retainerBalance.Gil;
            RecordRetainerBalanceChange(retainerBalance, retainerDelta);
        }
    }

    private bool RecordRetainerBalanceChange(RetainerBalanceRead retainer, long delta) {
        if (delta == 0) return false;
        CurrentState.RetainerGilBalances ??= new Dictionary<string, long>(StringComparer.Ordinal);
        CurrentState.RetainerGilBalances[retainer.RetainerId] = retainer.Gil;
        var confirmedDeposit = false;
        if (delta > 0) confirmedDeposit = ConfirmPendingRetainerGilDeposits(retainer, delta);
        if (delta < 0) {
            recentRetainerWithdrawals.Add(new RetainerWithdrawalObservation(SiteClock.UtcNow, -delta, retainer.RetainerId, retainer.RetainerName));
            TransientEvidencePolicy.Prune(recentRetainerWithdrawals, SiteClock.UtcNow, TimeSpan.FromSeconds(RetainerReceiptCorrelationSeconds), entry => entry.ObservedAtUtc);
            ConfirmPendingRetainerGilReceipts(retainer, -delta);
        }
        RequestConfigurationSave();
        RecordDiagnostic($"Retainer balance: {delta:+#,##0;-#,##0} gil; retainer={retainer.RetainerName}; current={retainer.Gil:#,##0}; retained locally for receipt correlation.");
        return confirmedDeposit;
    }

    private void QueueRetainerGilReceipt(GilLedgerEvent receipt) {
        CurrentState.PendingRetainerGilReceipts ??= [];
        var withdrawal = recentRetainerWithdrawals.LastOrDefault(entry => entry.Amount == receipt.GilDelta && entry.ObservedAtUtc >= SiteClock.UtcNow.AddSeconds(-RetainerReceiptCorrelationSeconds));
        if (withdrawal is not null) {
            QueueGilLedgerEvent(receipt with { RetainerId = withdrawal.RetainerId, RetainerName = withdrawal.RetainerName });
            QueueGilLedgerUpload();
            return;
        }
        CurrentState.PendingRetainerGilReceipts.Add(receipt);
    }

    private void ConfirmPendingRetainerGilReceipts(RetainerBalanceRead retainer, long amount) {
        if (CurrentState.PendingRetainerGilReceipts is not { Count: > 0 }) return;
        var receipt = CurrentState.PendingRetainerGilReceipts.LastOrDefault(entry => entry.GilDelta == amount && entry.OccurredAtUtc >= SiteClock.UtcNow.AddSeconds(-RetainerReceiptCorrelationSeconds));
        if (receipt is null) return;
        CurrentState.PendingRetainerGilReceipts.Remove(receipt);
        QueueGilLedgerEvent(receipt with { RetainerId = retainer.RetainerId, RetainerName = retainer.RetainerName });
        QueueGilLedgerUpload();
        RecordDiagnostic($"Gil ledger: +{amount:#,##0} gil; inferred/retainer_gil_receipt; retainer={retainer.RetainerName}.");
    }

    private bool FlushExpiredRetainerGilReceipts() {
        if (CurrentState.PendingRetainerGilReceipts is not { Count: > 0 }) return false;
        var cutoff = SiteClock.UtcNow.AddSeconds(-RetainerReceiptCorrelationSeconds);
        var expired = CurrentState.PendingRetainerGilReceipts.Where(entry => entry.OccurredAtUtc <= cutoff).ToArray();
        if (expired.Length == 0) return false;
        CurrentState.PendingRetainerGilReceipts.RemoveAll(entry => entry.OccurredAtUtc <= cutoff);
        foreach (var receipt in expired) QueueGilLedgerEvent(receipt);
        return true;
    }

    private void QueueRetainerGilDeposit(GilLedgerEvent deposit) {
        CurrentState.PendingRetainerGilDeposits ??= [];
        CurrentState.PendingRetainerGilDeposits.Add(deposit);
    }

    private bool ConfirmPendingRetainerGilDeposits(RetainerBalanceRead retainer, long amount) {
        if (CurrentState.PendingRetainerGilDeposits is not { Count: > 0 }) return false;
        var deposit = CurrentState.PendingRetainerGilDeposits.LastOrDefault(entry => -entry.GilDelta == amount && entry.OccurredAtUtc >= SiteClock.UtcNow.AddSeconds(-RetainerReceiptCorrelationSeconds));
        if (deposit is null) return false;
        CurrentState.PendingRetainerGilDeposits.Remove(deposit);
        QueueGilLedgerEvent(deposit with { Kind = "retainer_gil_deposit", RetainerId = retainer.RetainerId, RetainerName = retainer.RetainerName });
        QueueGilLedgerUpload();
        RecordDiagnostic($"Gil ledger: -{amount:#,##0} gil; inferred/retainer_gil_deposit; retainer={retainer.RetainerName}.");
        return true;
    }

    private bool FlushExpiredRetainerGilDeposits() {
        if (CurrentState.PendingRetainerGilDeposits is not { Count: > 0 }) return false;
        var cutoff = SiteClock.UtcNow.AddSeconds(-RetainerReceiptCorrelationSeconds);
        var expired = CurrentState.PendingRetainerGilDeposits.Where(entry => entry.OccurredAtUtc <= cutoff).ToArray();
        if (expired.Length == 0) return false;
        CurrentState.PendingRetainerGilDeposits.RemoveAll(entry => entry.OccurredAtUtc <= cutoff);
        foreach (var deposit in expired) QueueGilLedgerEvent(deposit);
        return true;
    }

    private void QueueGilLedgerEvent(GilLedgerEvent entry) {
        CurrentState.PendingGilLedgerEvents ??= [];
        CurrentState.PendingGilLedgerEvents.Add(entry);
    }

    private bool FlushRetainerChatEvidence() {
        var changed = false;
        var cutoff = SiteClock.UtcNow.AddSeconds(-1.5);
        foreach (var evidence in recentGilLedgerChat.Where(entry => entry.IsRetainerSale && entry.ObservedAtUtc <= cutoff && !emittedRetainerChatEvidence.ContainsKey(entry.EvidenceId)).ToArray()) {
            CurrentState.PendingRetainerSales ??= [];
            if (!CurrentState.PendingRetainerSales.Any(sale => sale.SaleId == evidence.EvidenceId)) {
                CurrentState.PendingRetainerSales.Add(new PendingRetainerSale(
                    evidence.EvidenceId, evidence.ObservedAtUtc, evidence.Amount, evidence.ItemId, evidence.ItemQuantity, evidence.RetainerId, evidence.RetainerName));
                changed = true;
            }
            emittedRetainerChatEvidence[evidence.EvidenceId] = SiteClock.UtcNow;
            RecordDiagnostic($"Pending retainer sale: +{evidence.Amount:#,##0} gil{(evidence.ItemId is null ? "" : $"; item={evidence.ItemId} x{evidence.ItemQuantity}")}{(evidence.RetainerName is null ? "" : $"; retainer={evidence.RetainerName}")}.");
        }
        return changed;
    }

    private List<PendingRetainerSale> ConfirmPendingRetainerSales(long withdrawalAmount, string? retainerId) {
        CurrentState.PendingRetainerSales ??= [];
        return GilLedgerPolicy.Confirm(CurrentState.PendingRetainerSales, withdrawalAmount, retainerId);
    }

    private static readonly Regex VendorSaleChatRegex = new(
        @"^You sell (?<quantity>[0-9,]+|a|an) .+? for (?<amount>[0-9,]+) gil\.?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private string NextAutomaticScope() {
        var scopes = SyncScopes;
        if (automaticScopeIndex >= scopes.Length) automaticScopeIndex = 0;
        var scope = scopes[automaticScopeIndex];
        automaticScopeIndex = (automaticScopeIndex + 1) % scopes.Length;
        return scope;
    }

    private void QueueGilLedgerUpload() {
        if (configuration.AutomaticSync && !string.IsNullOrWhiteSpace(configuration.DeviceToken))
            nextGilLedgerUploadUtc = SiteClock.UtcNow.AddMilliseconds(250);
    }

    private async Task SyncAutomaticallyAsync(IEnumerable<string> scopes, SyncRequestMode mode = SyncRequestMode.Automatic) {
        await SyncAsync(force: false, background: true, scopes: scopes, mode: mode);
    }

    // queued: a Sync now that waited for another sync; its waits were skipped and its private refresh ran when it was pressed.
    private async Task SyncAsync(bool force = true, bool background = false, IEnumerable<string>? scopes = null, SyncRequestMode mode = SyncRequestMode.Manual,
        bool queued = false) {
        CapturedSnapshotBatch? captured = null;
        SyncRequestPermit? operationPermit = null;
        var ownsSync = false;
        var failureStage = "capture_scheduled";
        var failureResource = "none";
        int? failureHttpStatus = null;
        var withheld = new List<string>(); // framework thread only
        string[] laterScopes = [];
        try {
            captured = await framework.RunOnFrameworkThread(() => {
                failureStage = "capture_framework";
                var captureStopwatch = Stopwatch.StartNew();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                // Manual personal refresh is independent of ordinary-sync flight
                // and opt-out. It skips transport waits only, never
                // Retry-After, 429, a refusal or permissions.
                if (!disposed && force && mode == SyncRequestMode.Manual && !queued) {
                    SyncNowSkipWaits();
                    RefreshSessionContext();
                    // Release B: Sync now does not run a paused Hunt read either.
                    if (PersonalEnabled("hunt_bills") && !Isolation.IsPaused("Hunt observation")) {
                        huntLocal.Tick(SiteClock.UtcNow, force: true);
                        RecordDiagnostic(huntLocal.LastDiagnostic);
                    }
                    // Release B: Sync now does not resume a paused feature.
                    if (HasPairedSession && activeOwnedState is not null && clientState.IsLoggedIn && !Isolation.IsPaused("private uploads"))
                        TickPersonalSync(SiteClock.UtcNow, prompt: true);
                }
#endif
                // Local preconditions are not connection failures.
                if (disposed) throw new SyncNotStartedException("Game Sync is shutting down.");
                // #1967: nor to the moment before the first answer, which would leave out what has a time.
                if (syncInFlight || ClockPending && force && mode == SyncRequestMode.Manual) {
                    // Sync now is never lost to a sync already in flight (the start-up syncs, a rotation turn).
                    if (force && mode == SyncRequestMode.Manual) {
                        syncNowQueue.Press();
                        JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Sections, JournalEvent.Queued));
                        throw new SyncNotStartedException(SyncNowQueue.WaitingForSync);
                    }
                    throw new SyncNotStartedException("A sync is already in progress. Please wait.");
                }
                RefreshSessionContext();
                if (!HasPairedSession || activeOwnedState is null) throw new SyncNotStartedException("Pair and log into a character before syncing.");
                if (BetweenAreas())
                    throw new SyncNotStartedException(queued ? SyncNowQueue.WaitingForLoadingScreen : "Wait for the loading screen to finish, then sync again.");
                var permit = CapturePermit(mode);
                operationPermit = permit;
                syncInFlight = true; ownsSync = true;
                // The queued press is used only now that its sync holds the sync, and the line says so.
                if (queued) { syncNowQueue.Clear(); settingsMessage = SyncNowQueue.StartedLine; }
                var state = CurrentState;
                var selectedScopes = (scopes ?? RetainerClientPolicy.BuildSyncScopes(SyncScopes, retainerUploadServerSupported))
                    .Where(scope => retainerUploadServerSupported || scope != RetainerClientPolicy.ResourceType).ToArray();
                failureStage = "capture_native";
                failureResource = selectedScopes.Length == 1 ? selectedScopes[0] : "multiple";
                // An empty Gil flush and unrelated resources do no Retainer work.
                if (selectedScopes.Contains(RetainerClientPolicy.ResourceType, StringComparer.Ordinal)) {
                    if (CaptureRetainerResult(state, out _)) RequestConfigurationSave();
                    var now = SiteClock.UtcNow;
                    if (now >= nextRetainerVentureRosterCaptureUtc || !background) {
                        if (DirectGameSnapshotCollector.CaptureRetainerVentureRosterAndGear(state.RetainerState)) RequestConfigurationSave();
                        nextRetainerVentureRosterCaptureUtc = now.AddMilliseconds(NormalVentureRosterCaptureIntervalMilliseconds);
                    }
                    if (DirectGameSnapshotCollector.CaptureRetainerInventoryCoverage(state.RetainerState)) RequestConfigurationSave();
                    savePolicy.Refresh();
                }
                laterScopes = selectedScopes;
                return new CapturedSnapshotBatch(state.CharacterName, state.CharacterWorld, permit, [],
                    !SiteClock.Shared.Settled ? [] : state.PendingGilLedgerEvents.Select(entry => entry with { LogIntegerParameters = entry.LogIntegerParameters.ToArray() }).ToArray(),
                    state.GilLedgerSessionId, new(state.LastPayloadHashes, StringComparer.Ordinal),
                    new(state.LastInventoryComponentHashes, StringComparer.Ordinal), IsDiagnosticRecording,
                    achievementsAddedServerSupported ? state.PendingEarnedAchievements.ToArray() : []);
            });
            long? scannedInventoryRevision = null;
            long? scannedCollectibleRevision = null;
            // For the journal: the scopes a background turn did not read (nothing new, audit not due), and each read's time.
            var notDue = new HashSet<string>(StringComparer.Ordinal);
            var readMilliseconds = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var scope in laterScopes) {
                var permit = captured.Permit;
                var budget = new NativeRowBudget();
                (long Inventory, long Unlock, uint Territory, uint Map)? revision = null;
                // Release B: one summary line per scope, not one INF line per tick while the scan is pending.
                var collectTicks = 0;
                double collectTotalMs = 0, collectMaxMs = 0;
                while (true) {
                    var more = await framework.RunOnTick(() => {
                        RequirePermit(permit);
                        var inventoryVersion = scope is "inventory" or "character" ? inventoryRevision : 0;
                        var progressionVersion = scope is "collectibles" or "character" or "quest_journal" ? Volatile.Read(ref unlockRevision) : 0;
                        var context = (inventoryVersion, progressionVersion, clientState.TerritoryType, clientState.MapId);
                        revision ??= context;
                        if (revision != context) {
                            withheld.Add(scope + ":" + NativeAvailability.StaleContext);
                            return Array.Empty<GameSnapshot>();
                        }
                        var now = SiteClock.UtcNow;
                        if (background && (scope == "inventory" && inventoryCaptureRevision == inventoryVersion && now < nextInventoryAuditUtc
                            || scope == "collectibles" && collectibleCaptureRevision == progressionVersion && now < nextCollectibleAuditUtc)) {
                            notDue.Add(scope);
                            return Array.Empty<GameSnapshot>();
                        }
                        budget.NextTick();
                        var stopwatch = Stopwatch.StartNew();
                        try {
                            var result = CollectScopes(CurrentState, [scope], background, withheld, budget);
                            if (result.Length > 0) {
                                if (scope == "inventory") scannedInventoryRevision = inventoryVersion;
                                if (scope == "collectibles") scannedCollectibleRevision = progressionVersion;
                            }
                            return result;
                        } catch (NativeScanPendingException) {
                            return null;
                        } catch (NativeScanChangedException) {
                            withheld.Add(scope + ":" + NativeAvailability.StaleContext);
                            return Array.Empty<GameSnapshot>();
                        } finally {
                            var tickMs = stopwatch.Elapsed.TotalMilliseconds;
                            collectTicks++;
                            collectTotalMs += tickMs;
                            if (tickMs > collectMaxMs) collectMaxMs = tickMs;
                            if (captured.RecordDiagnostics) log.Debug("[Gillions diagnostics] Native collection [{Scope}] tick {Tick}: {Milliseconds:N2} ms", scope, collectTicks, tickMs);
                        }
                    }, delayTicks: 1, cancellationToken: permit.Cancellation);
                    if (more is null) continue;
                    captured = captured with { Snapshots = [.. captured.Snapshots, .. more] };
                    break;
                }
                if (collectTicks > 0 && !notDue.Contains(scope)) readMilliseconds[scope] = (int)Math.Min(int.MaxValue, Math.Round(collectTotalMs));
                if (captured.RecordDiagnostics && collectTicks > 0)
                    RecordDiagnostic(NativeCollectionSummary(scope, collectTicks, collectTotalMs, collectMaxMs));
            }
            var snapshots = captured.Snapshots;
            if (captured.GilEvents.Length > 0 || snapshots.Any(snapshot => snapshot.AcknowledgedEventIds is { Length: > 0 })) {
                await framework.RunOnTick(() => {
                    RequirePermit(captured.Permit);
                    return FlushConfigurationSave(force: true);
                });
            }
            failureStage = "prepare_snapshots";
            // Managed preparation receives only copied data and no live config.
            var preparedSnapshots = await Task.Run(() => snapshots.Select(snapshot => PrepareSnapshot(snapshot, captured.RecordDiagnostics)).ToArray(), captured.Permit.Cancellation);
            var submitted = 0;
            var parked = new List<string>();
            var sent = new HashSet<string>(StringComparer.Ordinal);
            var parks = new Dictionary<string, SyncSectionPark>(StringComparer.Ordinal);
            foreach (var snapshot in preparedSnapshots) {
                if (!force && snapshot.SentResultFingerprints.Count == 0 && captured.PayloadHashes.TryGetValue(snapshot.ResourceType, out var previousHash)
                    && previousHash == snapshot.PayloadHash) continue;
                if (snapshot.SemanticHash is { } semantic && !RetainerUploadPolicy.ShouldUpload(force, snapshot.SentResultFingerprints.Count, semantic,
                    captured.PayloadHashes.GetValueOrDefault(RetainerUploadPolicy.SemanticHashKey), retainerUploadedAtUtc, SiteClock.UtcNow)) continue;
                var semanticRevision = snapshot.SemanticHash is { } retainerHash
                    ? retainerHash + ":" + string.Join(",", snapshot.SentResultFingerprints.Values.Order(StringComparer.Ordinal))
                    : snapshot.PayloadHash;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                // 0.0.129.0: a GC missions payload the Site refused for its shape is not sent again (no request).
                if (snapshot.ResourceType == GcMissionsPolicy.Resource && !await GcMissionsUploadAllowedAsync(captured.Permit, semanticRevision, parks)) {
                    parked.Add(snapshot.ResourceType);
                    continue;
                }
#endif
                if (!await OrdinaryReadyAsync(captured.Permit, snapshot.ResourceType, semanticRevision, parks)) {
                    parked.Add(snapshot.ResourceType);
                    continue;
                }
                var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                failureResource = snapshot.ResourceType; failureHttpStatus = null;
                failureStage = "snapshot_request";
                using var request = SnapshotRequest("/api/game-sync/sync", captured.Permit, snapshot.ResourceType, nonce, snapshot.PayloadUtf8);
                failureStage = "snapshot_http";
                using var response = await SendAsync(request, captured.Permit);
                failureHttpStatus = (int)response.StatusCode; failureStage = "snapshot_status";
                if (!await OrdinaryResponseAcceptedAsync(response, captured.Permit, snapshot.ResourceType, semanticRevision, parks)) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    // 0.0.129.1: a refused gc_missions send, with the Site's status and code.
                    if (snapshot.ResourceType == GcMissionsPolicy.Resource && parks.GetValueOrDefault(GcMissionsPolicy.Resource) is { Waiting: false } gcRefusal)
                        await framework.RunOnFrameworkThread(() => JournalGcUpload(snapshot.PayloadUtf8, gcRefusal.HttpStatus, gcRefusal.Code));
#endif
                    parked.Add(snapshot.ResourceType);
                    continue;
                }
                failureStage = "snapshot_receipt";
                var receipt = await SyncResponsePolicy.ReadAsync(response.Content, captured.Permit.Cancellation);
                string[] acceptedEventIds = [];
                if (snapshot.ResourceType == RetainerClientPolicy.ResourceType) {
                    if (!RetainerAcknowledgementPolicy.TryParseExact(receipt, snapshot.SentResultFingerprints.Keys, out acceptedEventIds))
                        throw new InvalidOperationException("Invalid Retainer receipt.");
                } else if (!SyncResponsePolicy.IsSnapshotReceipt(receipt, snapshot.ResourceType, snapshot.AllowEmptySnapshotReceipt))
                    throw new InvalidOperationException("Invalid sync receipt.");
                failureStage = "snapshot_commit";
                await CommitAsync(captured.Permit, state => {
                    var retired = 0;
                    if (snapshot.ResourceType == RetainerClientPolicy.ResourceType) {
                        var pendingBefore = state.RetainerState.PendingResultEvents.Count;
                        RetainerVentureSnapshotPolicy.AcknowledgeResults(state.RetainerState, acceptedEventIds, snapshot.SentResultFingerprints);
                        retired = pendingBefore - state.RetainerState.PendingResultEvents.Count;
                        if (state.RetainerState.PendingResultEvents.Count > 0) {
                            if (acceptedEventIds.Length < snapshot.SentResultFingerprints.Count)
                                nextRetainerUploadUtc = SiteClock.UtcNow.AddSeconds(AutomaticFailureRetrySeconds);
                            else QueueRetainerUpload(SiteClock.UtcNow);
                        }
                    }
                    state.LastPayloadHashes[snapshot.ResourceType] = snapshot.PayloadHash;
                    if (snapshot.SemanticHash is { } accepted) { state.LastPayloadHashes[RetainerUploadPolicy.SemanticHashKey] = accepted; retainerUploadedAtUtc = SiteClock.UtcNow; }
                    if (snapshot.InventoryComponentHashes is not null) state.LastInventoryComponentHashes = snapshot.InventoryComponentHashes;
#if GILLIONS_TEST_BUILD
                    // Portrait lists never shrink: what Gillions accepted becomes the kept portrait lists.
                    if (snapshot.ResourceType == CollectibleSnapshotPolicy.Resource && GameBuildVersion is { Length: > 0 } acceptedVersion)
                        state.PortraitKeptLists = PortraitShrinkGuard.AfterAccepted(state.PortraitKeptLists, acceptedVersion, snapshot.PayloadUtf8);
#endif
                    state.LastSyncUtc = SiteClock.UtcNow;
                    AfterAcknowledgedDrain(retired);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    // 0.0.129.1: an accepted gc_missions send, with its counts.
                    if (snapshot.ResourceType == GcMissionsPolicy.Resource) JournalGcUpload(snapshot.PayloadUtf8, null, null);
#endif
#if GILLIONS_TEST_BUILD
                    // 0.0.129.4 (saddlebags #1349): an accepted inventory send, as its location names only.
                    if (snapshot.ResourceType == "inventory" && Journal.InventoryLocations(snapshot.PayloadUtf8) is { } locations)
                        JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Inventory, JournalEvent.InventoryLocations) { Route = locations });
#endif
                    if (captured.RecordDiagnostics) RecordDiagnostic($"Uploaded {snapshot.ResourceType}: HTTP {(int)response.StatusCode}; {snapshot.PayloadUtf8.Length:N0} bytes.");
                });
                submitted++;
                sent.Add(snapshot.ResourceType);
            }
            foreach (var events in captured.GilEvents.Chunk(200)) {
                failureResource = "gil_ledger"; failureHttpStatus = null; failureStage = "gil_prepare";
                var payload = GilLedgerPolicy.PreparePayload(captured.CharacterName, captured.CharacterWorld, captured.GilSessionId, events);
                var ledgerRevision = Convert.ToHexString(SHA256.HashData(payload));
                if (!await OrdinaryReadyAsync(captured.Permit, "gil_ledger", ledgerRevision, parks)) {
                    parked.Add("gil_ledger");
                    break;
                }
                var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                failureStage = "gil_request";
                using var request = SnapshotRequest("/api/game-sync/sync", captured.Permit, "gil_ledger", nonce, payload);
                failureStage = "gil_http";
                using var response = await SendAsync(request, captured.Permit);
                failureHttpStatus = (int)response.StatusCode; failureStage = "gil_status";
                if (!await OrdinaryResponseAcceptedAsync(response, captured.Permit, "gil_ledger", ledgerRevision, parks)) {
                    parked.Add("gil_ledger");
                    break;
                }
                failureStage = "gil_receipt";
                if (!SyncResponsePolicy.IsSnapshotReceipt(await SyncResponsePolicy.ReadAsync(response.Content, captured.Permit.Cancellation), "gil_ledger"))
                    throw new InvalidOperationException("Invalid Gil receipt.");
                failureStage = "gil_commit";
                await CommitAsync(captured.Permit, state => {
                    var retired = GilLedgerPolicy.Acknowledge(state.PendingGilLedgerEvents, events);
                    state.LastSyncUtc = SiteClock.UtcNow; AfterAcknowledgedDrain(retired);
                    RecordDiagnostic($"Uploaded Gil records: {events.Length}; HTTP {(int)response.StatusCode}.");
                });
                submitted++;
                sent.Add("gil_ledger");
            }
            // #1968: achievements earned since, with the list unopened as well.
            foreach (var ids in captured.EarnedAchievements.Chunk(EarnedAchievementsPolicy.MaxPerSend)) {
                failureResource = EarnedAchievementsPolicy.Resource; failureHttpStatus = null; failureStage = "earned_prepare";
                var payload = EarnedAchievementsPolicy.Payload(captured.CharacterName, captured.CharacterWorld, ids);
                var revision = Convert.ToHexString(SHA256.HashData(payload));
                if (!await OrdinaryReadyAsync(captured.Permit, EarnedAchievementsPolicy.Resource, revision, parks)) {
                    parked.Add(EarnedAchievementsPolicy.Resource);
                    break;
                }
                var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                failureStage = "earned_request";
                using var request = SnapshotRequest("/api/game-sync/sync", captured.Permit, EarnedAchievementsPolicy.Resource, nonce, payload);
                failureStage = "earned_http";
                using var response = await SendAsync(request, captured.Permit);
                failureHttpStatus = (int)response.StatusCode; failureStage = "earned_status";
                if (!await OrdinaryResponseAcceptedAsync(response, captured.Permit, EarnedAchievementsPolicy.Resource, revision, parks)) {
                    parked.Add(EarnedAchievementsPolicy.Resource);
                    break;
                }
                failureStage = "earned_receipt";
                if (!SyncResponsePolicy.IsSnapshotReceipt(await SyncResponsePolicy.ReadAsync(response.Content, captured.Permit.Cancellation), EarnedAchievementsPolicy.Resource))
                    throw new InvalidOperationException("Invalid achievements receipt.");
                failureStage = "earned_commit";
                await CommitAsync(captured.Permit, state => {
                    EarnedAchievementsPolicy.Acknowledge(state.PendingEarnedAchievements, ids);
                    state.LastSyncUtc = SiteClock.UtcNow; RequestConfigurationSave();
                    JournalAdd(SectionJournal.Entry(new(EarnedAchievementsPolicy.Resource, SyncSectionOutcome.Sent, "", [], null, "", SiteClock.UtcNow, null), false, null, !background, SiteClock.UtcNow));
                    RecordDiagnostic($"Uploaded new achievements: {ids.Length}; HTTP {(int)response.StatusCode}.");
                });
                submitted++;
                sent.Add(EarnedAchievementsPolicy.Resource);
            }
            failureStage = "final_commit";
            IReadOnlyList<SyncSectionStatus>? sectionReport = null;
            var sendSectionReport = false;
            await CommitAsync(captured.Permit, _ => {
                if (submitted > 0) characterRefusals.Reset();
                if (submitted > 0) { ordinaryBackoff.Clear(); ordinaryTransportWait = false; SyncSucceeded(SyncCategory.Sections); }
                if (submitted > 0 && !string.IsNullOrEmpty(configuration.SyncBlockedCode)) {
                    // An accepted sync ends the block; automatic sync comes back on only if the block turned
                    // it off (a member's own "off", or a block an older plugin saved without a record, stays
                    // off, and the window offers the switch).
                    if (configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;
                    configuration.SyncBlockedCode = ""; configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false; RequestConfigurationSave();
                }
                // Only an upload that was actually accepted proves the character is linked.
                // A sync that sent nothing proves nothing about an earlier refusal.
                if (submitted > 0 || publicConnectionFailure is not (SiteRefusalPolicy.CharacterNotLinked or SiteRefusalPolicy.Rejected)) ClearConnectionFailure(presence: false);
                if (scannedInventoryRevision is { } inventoryScanned && !parked.Contains("inventory")) {
                    inventoryCaptureRevision = inventoryScanned;
                    nextInventoryAuditUtc = SiteClock.UtcNow.AddMinutes(5);
                }
                if (scannedCollectibleRevision is { } collectiblesScanned && !parked.Contains("collectibles")) {
                    collectibleCaptureRevision = collectiblesScanned;
                    nextCollectibleAuditUtc = SiteClock.UtcNow.AddMinutes(5);
                }
                var notReady = WithheldResources(withheld);
                if (background && notReady.Contains("inventory", StringComparer.Ordinal)) inventoryUploads.Requeue(SiteClock.UtcNow, TimeSpan.FromSeconds(2));
                // An event's section whose read was withheld whole (changed during the read, not loaded) is tried again
                // shortly, a few times; Every event section, not only Collections. A section read
                // whole ends its event send.
                if (background && scopes is not null)
                    foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains))
                        if (notReady.Contains(resource, StringComparer.Ordinal)) RequeueEventSend(resource, SiteClock.UtcNow, UnlockUploadSchedule.Settle);
                        else if (!parked.Contains(resource)) eventSends.Sent(resource);
                if (mode == SyncRequestMode.Hydration && notReady.Contains(PairedClientHydrationState.CharacterResource, StringComparer.Ordinal))
                    pairedClientHydration.RetryCharacterSync(SiteClock.UtcNow.AddSeconds(5));
                if (notReady.Length > 0) RecordDiagnostic($"Not ready, not uploaded (Site keeps prior data): {string.Join("; ", withheld.Distinct(StringComparer.Ordinal))}.");
                sectionReport = RecordSectionStatuses(laterScopes, sent, withheld, parks, background, notDue, readMilliseconds);
                sendSectionReport = syncStatusServerSupported;
                // Sync now's line says when it finished; anything held back is named in plain words (Message).
                if (!background) settingsMessage = SyncSectionReport.Stamped(SyncSectionReport.Message(sectionReport, submitted > 0), submitted > 0, SiteClock.LocalNow);
            });
            // Not awaited: the status never holds the sync open; it fails silently on its own.
            if (sendSectionReport && sectionReport is not null && !SyncSectionReport.OnlyLocalSections(sectionReport))
                _ = SendSectionStatusAsync(captured.Permit, captured.CharacterName, captured.CharacterWorld, sectionReport);
        } catch (SyncNotStartedException notStarted) {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (disposed) return;
                if (!background) settingsMessage = notStarted.Message;
                // Hydration is one character sync per pairing/start; keep it pending.
                if (mode == SyncRequestMode.Hydration) pairedClientHydration.RetryCharacterSync(SiteClock.UtcNow.AddSeconds(5));
                // A loading screen refuses every frame; retry a Gil flush after a short wait instead.
                if (background && activeOwnedState?.PendingGilLedgerEvents.Count > 0 && nextGilLedgerUploadUtc == DateTime.MaxValue)
                    nextGilLedgerUploadUtc = SiteClock.UtcNow.AddSeconds(2);
                if (background) earnedAchievements.Retry(SiteClock.UtcNow, TimeSpan.FromSeconds(2), EarnedAchievementsWaiting);
                if (background && scopes?.Contains("inventory") == true) inventoryUploads.Requeue(SiteClock.UtcNow, TimeSpan.FromSeconds(2));
                // Every event section, not only Collections, is tried again after a loading screen.
                if (background && scopes is not null)
                    foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains)) RequeueEventSend(resource, SiteClock.UtcNow, UnlockUploadSchedule.Settle);
                // A queued press that can never start (logged out, unpaired, shutting down) is dropped
                // with its reason shown; one that waits for a loading screen stays queued.
                if (queued && notStarted.Message != SyncNowQueue.WaitingForLoadingScreen) syncNowQueue.Clear();
            });
        } catch (Exception error) {
            // Record the original failure before framework recovery can fail or
            // become unavailable during unload. This helper reads no live state.
            log.Debug("Gillions sync did not complete: {Diagnostic}",
                SyncFailureDiagnostic.Describe(error, failureStage, failureResource, failureHttpStatus));
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (disposed || operationPermit is not null && !PermitIsCurrent(operationPermit)) return;
                // Only a request that reached, or failed to reach, Gillions is a
                // connection state; local collection/validation failures are not.
                if (SyncFailureDiagnostic.IsTransportStage(failureStage)) ObserveConnectionFailure(error);
                if (error is GillionsSyncRejectedException characterRefusal && CharacterRefusalBackoff.Counts(characterRefusal.Code))
                    characterRefusals.Refused(SiteClock.UtcNow);
                // Retry hydration only after an unreachable Gillions; a refusal or a
                // local failure would repeat on every attempt.
                if (mode == SyncRequestMode.Hydration && SyncFailureDiagnostic.IsTransportStage(failureStage) && error is not GillionsSyncRejectedException)
                    pairedClientHydration.RetryCharacterSync(SiteClock.UtcNow.AddSeconds(60));
                if (error is GillionsSyncRejectedException rejection && IsAccountAccessBlocked(rejection.Code)) {
                    // The first block records whether automatic sync was on; a later block keeps that record.
                    if (string.IsNullOrEmpty(configuration.SyncBlockedCode)) configuration.SyncBlockedAutomaticWasOn = configuration.AutomaticSync;
                    configuration.AutomaticSync = false; configuration.SyncBlockedCode = rejection.Code;
                    configuration.SyncBlockedMessage = OperationFailureMessage(error); RequestConfigurationSave(); RefreshSessionContext();
                } else if (background && ownsSync) {
                    var now = SiteClock.UtcNow;
                    // Transport failures: 5, 15, 30, 60 s, then the existing AutomaticFailureRetrySeconds
                    // schedule (never under 60 s); other failures keep the existing short retry.
                    var network = SyncFailureDiagnostic.IsTransportStage(failureStage) && TransportRetryPolicy.IsNetwork(error);
                    var delay = network ? ordinaryBackoff.Next(AutomaticFailureRetrySeconds)
                        : ResourceRetry.WithJitter(TimeSpan.FromSeconds(AutomaticFailureRetrySeconds));
                    if (network) {
                        ordinaryTransportWait = true; ordinaryInventoryWait |= scopes?.Contains("inventory") == true;
                        SyncFailed(SyncCategory.Sections, error, delay);
                    }
                    if (activeOwnedState?.PendingGilLedgerEvents.Count > 0) nextGilLedgerUploadUtc = now.Add(delay);
                    earnedAchievements.Retry(now, delay, EarnedAchievementsWaiting);
                    // A Retainer retry always schedules that resource explicitly.
                    if (activeOwnedState?.RetainerState.PendingResultEvents.Count > 0 || scopes?.Contains(RetainerClientPolicy.ResourceType) == true)
                        nextRetainerUploadUtc = now.Add(delay);
                    if (scopes?.Contains("inventory") == true) inventoryUploads.Requeue(now, delay);
                    // An event section whose sync failed is tried again on the same delay, a few times.
                    if (scopes is not null)
                        foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains)) RequeueEventSend(resource, now, delay);
                }
                // The connection state names a background refusal; only an account stop replaces the action message.
                if (!background || error is GillionsSyncRejectedException blockedAccount && IsAccountAccessBlocked(blockedAccount.Code)) settingsMessage = OperationFailureMessage(error);
                RecordDiagnostic($"Sync did not complete ({error.GetType().Name}); pending records were preserved.");
            });
        } finally {
            if (ownsSync && !disposed) await framework.RunOnFrameworkThread(() => { if (!disposed) syncInFlight = false; });
        }
    }

    private static readonly string[] ClockBoundScopes = ["inventory", GcMissionsPolicy.Resource, RetainerClientPolicy.ResourceType];

    // Framework thread only. Persists the saddlebag store when a loaded read
    // changed it; withheld resources are recorded with their availability.
    private GameSnapshot[] CollectScopes(OwnedCharacterState state, string[] scopes, bool background, List<string> withheld, NativeRowBudget budget) {
        state.InventoryContainers ??= new(StringComparer.Ordinal);
        state.InventoryContainerReadTimes ??= new(StringComparer.Ordinal);
        if (!state.KeptSaddlebagEmptiesProven) {
            KeptSaddlebagPolicy.DropUnprovenEmpties(state.InventoryContainers, state.InventoryContainerReadTimes);
            state.KeptSaddlebagEmptiesProven = true;
            RequestConfigurationSave();
        }
        var stamp = CarriedStamp(state.InventoryContainers);
        var readStamp = ReadTimeStamp(state.InventoryContainerReadTimes);
        var loginSettled = !eventSends.Quiet(SiteClock.UtcNow);
        // #1967: these carry the time of a read. Until Gillions' answer has settled the clock they wait; the others go.
        if (!SiteClock.Shared.Settled) {
            foreach (var scope in scopes.Where(ClockBoundScopes.Contains)) withheld.Add(scope + ":" + NativeAvailability.NotLoaded);
            scopes = [.. scopes.Where(scope => !ClockBoundScopes.Contains(scope))];
            if (scopes.Length == 0) return [];
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // Forgejo #1847, #1884: the scrips can't be read during the login. An automatic sync leaves the currencies out until then: one
        // send follows when the quiet time ends, so no upload goes out only because the scrips are missing from it.
        if (background && !loginSettled && scopes.Contains("currencies", StringComparer.Ordinal)) {
            withheld.Add("currencies:" + NativeAvailability.NotLoaded);
            scopes = [.. scopes.Where(scope => scope != "currencies")];
            if (scopes.Length == 0) return [];
        }
        // A Sync now sends them without the scrips; the scrips follow when the quiet time ends, with automatic sync off as well.
        if (!background && !loginSettled && scopes.Contains("currencies", StringComparer.Ordinal)) eventSends.LeftOut("currencies");
#endif
        var withheldBefore = withheld.Count;
        var snapshots = DirectGameSnapshotCollector.Collect(pluginInterface, clientState, objects, dataManager, unlockState,
            state.RetainerGilBalances, state.RetainerState, scopes, state.InventoryContainers, withheld, budget, state.InventoryContainerReadTimes, loginSettled).ToArray();
#if GILLIONS_TEST_BUILD
        GuardPortraitLists(state, snapshots, withheld, withheldBefore);
#endif
        if (CarriedStamp(state.InventoryContainers) != stamp) RequestConfigurationSave();
        // 0.0.129.5: only a saddlebag's read time moved: a timestamp-only checkpoint (at most one per FreshnessInterval).
        else if (ReadTimeStamp(state.InventoryContainerReadTimes) != readStamp) savePolicy.Refresh();
        if (!background && withheld.Count == withheldBefore && scopes.Contains("shared_fates", StringComparer.Ordinal)) RecordDiagnostic(SharedFateCollector.LastAttemptDiagnostic);
        return snapshots;
    }
#if GILLIONS_TEST_BUILD
    // Portrait lists never shrink: a portrait list lacking an id Gillions accepted for this character is left out
    // and named (PortraitShrinkGuard). "Every list loaded" means no Collections list was left out of this read for another reason.
    private void GuardPortraitLists(OwnedCharacterState state, GameSnapshot[] snapshots, List<string> withheld, int withheldBefore) {
        foreach (var snapshot in snapshots) {
            if (snapshot.ResourceType != CollectibleSnapshotPolicy.Resource || snapshot.Payload is not Dictionary<string, object> payload) continue;
            var allLoaded = PortraitShrinkGuard.EveryListLoaded(withheld.Skip(withheldBefore));
            var result = PortraitShrinkGuard.Apply(payload, state.PortraitKeptLists, state.CharacterContentId, GameBuildVersion ?? "", allLoaded,
                SiteClock.UtcNow, portraitShrinkSession);
            withheld.AddRange(result.Withheld);
            foreach (var key in result.AcceptedShorter)
                log.Information("Gillions Game Sync: Collections {Key} read shorter than the list Gillions has, {Reads} times at least {Minutes} minutes apart; sending the shorter list.",
                    key, PortraitShrinkGuard.AcceptReads, PortraitShrinkGuard.AcceptSpacing.TotalMinutes);
        }
    }
#endif
    private static int CarriedStamp(Dictionary<string, InventoryContainerObservation> store) {
        var stamp = new HashCode();
        foreach (var pair in store.OrderBy(entry => entry.Key, StringComparer.Ordinal)) { stamp.Add(pair.Key); stamp.Add(pair.Value?.ObservedAtUtc); }
        return stamp.ToHashCode();
    }
    private static int ReadTimeStamp(Dictionary<string, DateTime> readTimes) {
        var stamp = new HashCode();
        foreach (var pair in readTimes.OrderBy(entry => entry.Key, StringComparer.Ordinal)) { stamp.Add(pair.Key); stamp.Add(pair.Value); }
        return stamp.ToHashCode();
    }
    // Framework thread only. A presence response that names sync_status_v1 lets this session send the section report.
    private void ObserveSyncStatusContract(string presenceJson) => syncStatusServerSupported = SyncSectionReport.SiteSupportsStatus(presenceJson);

    // Framework thread only. Keeps the last status of each section for the logged-in character, logs it to /xllog (every
    // section on a manual sync; on a background sync only a section whose line changed) and returns this sync's report.
    private IReadOnlyList<SyncSectionStatus> RecordSectionStatuses(IReadOnlyList<string> sections, IReadOnlySet<string> sent,
        IReadOnlyList<string> withheld, IReadOnlyDictionary<string, SyncSectionPark> parks, bool background,
        IReadOnlySet<string> notDue, IReadOnlyDictionary<string, int> readMilliseconds) {
        if (!ReferenceEquals(activeOwnedState, sectionStatusOwner)) {
            sectionStatuses.Clear(); sectionLastSent.Clear(); sectionJournal.Clear(); sectionStatusOwner = activeOwnedState;
        }
        var now = SiteClock.UtcNow;
        var statuses = SyncSectionReport.Build(sections, sent, withheld, parks, now, sectionLastSent);
        foreach (var status in statuses) {
            sectionStatuses.TryGetValue(status.Resource, out var previous);
            if (SyncSectionReport.ShouldLog(!background, previous, status)) log.Information("{Line}", SyncSectionReport.LogLine(status));
            sectionStatuses[status.Resource] = status;
            if (status.LastSentUtc is { } last) sectionLastSent[status.Resource] = last;
            // Every section's read, send and skip, with its reason, in the sync journal (SectionJournal: names only).
            var entry = SectionJournal.Entry(status, notDue.Contains(status.Resource), readMilliseconds.TryGetValue(status.Resource, out var ms) ? ms : null,
                !background, now);
            if (sectionJournal.Next(entry, !background, now) is { } kept) JournalAdd(kept);
        }
        return statuses;
    }

    // Framework thread. An unlock whose Collections send could not go out is tried again after the settle time, up
    // to UnlockUploadSchedule.Retries times for that unlock; after that the rotation's turn sends it.
    // An event section that sent nothing is tried again (EventSendSchedule.NotSent: only a send an event
    // started, at most UnlockUploadSchedule.Retries times). Collections already read since the last unlock has nothing waiting.
    private void RequeueEventSend(string resource, DateTime now, TimeSpan delay) {
        if (resource == CollectibleSnapshotPolicy.Resource && collectibleCaptureRevision == Volatile.Read(ref unlockRevision)) { eventSends.Sent(resource); return; }
        eventSends.NotSent(resource, now, delay);
    }

    private bool BetweenAreas() => marketConditions[ConditionFlag.BetweenAreas] || marketConditions[ConditionFlag.BetweenAreas51];

    // Framework thread only. The Advanced tab and support summary lines, in sync order, for the logged-in character.
    private string[] SectionStatusLines(DateTime now) => [
        .. ReferenceEquals(activeOwnedState, sectionStatusOwner)
            ? SyncSectionReport.Resources.Where(sectionStatuses.ContainsKey).Select(resource => SyncSectionReport.StatusLine(sectionStatuses[resource], now))
            : [],
        .. configuration.SubmarineVoyages is { } submarines && SubmarineVoyageRetentionPolicy.HistoryFull(submarines) ? [SubmarineVoyageRetentionPolicy.HistoryFullLine] : Array.Empty<string>(),
    ];

    // Best effort, after the sync has finished: only a Site that advertised sync_status_v1 receives the section report.
    private async Task SendSectionStatusAsync(SyncRequestPermit permit, string characterName, string characterWorld, IReadOnlyList<SyncSectionStatus> statuses) {
        try {
            using var request = Request(SyncSectionReport.StatusPath, permit, SyncSectionReport.SiteStatus(new { name = characterName, world = characterWorld }, statuses));
            using var response = await SendAsync(request, permit);
        } catch (Exception) {
            // The status is diagnostic only and the sync itself already completed, so no failure here may turn it into a
            // failed sync, a connection error or a retry.
        }
    }

    private static string[] WithheldResources(IEnumerable<string> withheld) =>
        withheld.Select(entry => entry.Split(':')[0]).Distinct(StringComparer.Ordinal).ToArray();

    private void QueueUiAction(System.Action action) {
        if (disposed) return;
        _ = framework.RunOnFrameworkThread(() => {
            if (!disposed) { action(); uiRefreshPolicy.Reset(); }
        });
    }

    private void PublishUiState() {
        if (disposed) return;
        var now = SiteClock.UtcNow;
        if (now < nextPublicUiUtc) return;
        nextPublicUiUtc = now.AddMilliseconds(250);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        Observe("appearance status", now, static (plugin, at) => plugin.appearanceSharingStatus = plugin.AppearanceStatus(at));
#endif
        settingsVisible = publicUi.Visible;
        if (settingsVisible) Observe("Hunts tab", now, static (plugin, at) => plugin.huntTab = plugin.ReadHuntsTab(at));
        Observe("connection status", now, static (plugin, at) => plugin.PublishPublicHealth(at));
        Observe("Hunt progress display", now, static (plugin, _) => {
            var show = plugin.configuration.ShowHuntProgress;
            var territory = plugin.clientState.TerritoryType;
            var sample = plugin.huntLocal.Progress;
            var tick = Environment.TickCount64;
            bool freshRows = show && territory == sample.Territory && tick < sample.ExpiresAt && sample.Rows.Length > 0;
            uint targetNpcNameId = freshRows && plugin.objects.LocalPlayer?.TargetObject is IBattleNpc target
                ? target.NameId : 0;
            var bills = plugin.huntLocal.TabBills;
            // 0.0.127 (design v9.1 sections 2 and 7): one row per target, from the same bill read; the website point and
            // the followed target are matched to the merged row by (TargetId, MapId).
            if (freshRows && tick < bills.ExpiresAt)
                sample = sample with { Rows = HuntProgressMerge.Merge(sample.Rows, bills.Rows.Select(bill => new HuntProgressBill(bill.Target.Key,
                    bill.TargetId, bill.MapId, bill.FateId, bill.Weekly, bill.Tier)).ToArray()) };
            string? RowFor(uint targetId, uint mapId) => sample.Rows.FirstOrDefault(row => !row.Complete && row.TargetId == targetId && row.MapId == mapId)?.Key;
            // The overlay takes the website point from here, so a row knows it can be flagged with the Gillions window closed.
            var point = freshRows && tick < bills.ExpiresAt ? plugin.CurrentHuntTabPoint() : null;
            plugin.huntOverlayPoint = point;
            string? siteMarkKey = point is not null ? RowFor(point.TargetId, point.MapId) : null;
            string? followedKey = null;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            if (freshRows && plugin.HuntRouteGold && plugin.HuntRouteFollowedStop() is { } stop) followedKey = RowFor(stop.TargetId, stop.MapId);
#endif
            plugin.huntProgress.Update(show, territory, sample, tick, targetNpcNameId, siteMarkKey, followedKey);
            if (plugin.huntOverlayOpenPending) { plugin.huntOverlayOpenPending = false; if (show) plugin.huntProgress.Open(); } // #1668
        });
        if (!uiRefreshPolicy.ShouldRefresh(settingsVisible, now)) return;
        uiState = new PluginUiSnapshot(
            PluginWindowModel.Create(HasPairedSession, configuration.PairingRequired, clientState.IsLoggedIn,
                configuration.AutomaticSync, syncInFlight, configuration.CoverageGap.Paused,
                configuration.CoverageGap.StartedAtUtc is not null, configuration.SyncBlockedCode, syncNowQueue.Queued),
            HasPairedSession, pairingInFlight, configuration.AutomaticSync, configuration.EnableItemLinkRequests,
            PartyFinderContributionEnabled,
            configuration.ActiveSession?.Origin ?? "", activeOwnedState?.LastSyncUtc, settingsMessage,
            configuration.LastReadChangelogVersion, retainerUploadServerSupported,
            "", null, IsDiagnosticRecording, diagnosticRecordingUntilUtc, []);
    }

    private void DrawSettings() {
        if (disposed) return;
        publicUi.Draw();
        settingsVisible = publicUi.Visible;
    }

    private void DrawPairingControls(PluginUiSnapshot view) {
        ImGui.TextWrapped("Create a one-time code on Gillions, then paste it below. Never share your code.");
        Label("Pairing code");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("###Pairing code", ref uiPairingCode, 256, ImGuiInputTextFlags.Password);
        ImGui.BeginDisabled(view.Pairing || string.IsNullOrWhiteSpace(uiPairingCode) || !SyncOrigin.TryNormalize(uiServerAddress, out _));
        if (ImGui.Button(view.Pairing ? "Connecting…" : "Pair this device")) {
            var code = uiPairingCode.Trim(); var address = PublicConnectionPresentation.PairingOrigin(uiServerAddress); uiPairingCode = "";
            QueueUiAction(() => { configuration.PairingCode = code; configuration.ServerUrl = address; _ = PairAsync(); });
        }
        ImGui.EndDisabled();
    }

    private PairingValidationCache? pairingValidation;
    private ulong? frameworkTickContentId;
    private bool HasPairedSession => disconnectAttempt is null && LazyInitializer.EnsureInitialized(ref pairingValidation).IsBound(configuration.ActiveSession,
        configuration.PairingRequired, configuration.DeviceId, configuration.DeviceToken, NativeProduct.RequestOrigin);
    private OwnedCharacterState CurrentState => activeOwnedState ?? throw new InvalidOperationException("Pair and log into a character before syncing.");

    private readonly OrderedConfigurationWriter configurationWriter = new();
    private Task? observedConfigurationWrite;
    private void RequestConfigurationSave() => savePolicy.RequestDurable();

    private Task FlushConfigurationSave(bool receivedAuthorizationDenial = false, bool force = false, bool urgent = false) {
        if (disposed) return configurationWriter.Tail;
        var now = SiteClock.UtcNow;
        var preceding = configurationWriter.Tail;
        if (preceding.IsCompleted && preceding != observedConfigurationWrite) {
            observedConfigurationWrite = preceding;
            if (preceding.Exception is { } failure) {
                savePolicy.RequestDurable();
                if (savePolicy.Failed(now))
                    log.Warning("Gillions settings could not be saved ({Type}). Changes are kept for retry.", failure.GetBaseException().GetType().Name);
            }
        }
        if (!force && !receivedAuthorizationDenial && !urgent && !preceding.IsCompleted) return preceding;
        if (!force && !savePolicy.ShouldSave(now, ignoreBackoff: receivedAuthorizationDenial || urgent)) return preceding;
        var snapshot = configuration.Checkpoint();
        var write = configurationWriter.Enqueue(() => snapshot.Save(pluginInterface));
        savePolicy.Saved(now);
        return write;
    }

    private void ClearTransientState() {
        lastObservedGil = null; lastObservedRetainerId = null; lastObservedRetainerGil = null;
        pendingRetainerBalance = null; pendingRetainerBalanceSinceUtc = DateTime.MinValue;
        recentRetainerWithdrawals.Clear(); recentGilLedgerLogs.Clear(); recentGilLedgerChat.Clear(); emittedRetainerChatEvidence.Clear();
        inventoryCaptureRevision = collectibleCaptureRevision = -1;
        ordinaryRetries?.Clear();
        DirectGameSnapshotCollector.ClearTransientState(); itemLinkRequestProcessor = new();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        partyFinderLinkProcessor = new();
#endif
        lock (diagnosticsLock) diagnostics.Clear();
        uiState = PluginUiSnapshot.Empty;
        uiRefreshPolicy.Reset();
        earnedAchievements.Reset();
        gilLedgerDirty = false; gilBurst.Clear(SiteClock.UtcNow); inventoryUploads.Reset(); eventSends.Restart(); settingsMessage = syncNowQueue.Drop(settingsMessage); nextGilLedgerUploadUtc = DateTime.MaxValue;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        nextGcMissionsUploadUtc = DateTime.MaxValue;
#endif
    }

    private void OnLogin() { frameworkTickContentId = null; logoutPending = false; huntProgress.Invalidate(endTerritorySession: true); ResetSessionContext(); loginJournalPending = true; selfCheckState = 0; }
    private bool loginJournalPending;
    private void OnLogout(int type, int code) { frameworkTickContentId = null; logoutPending = true; huntProgress.Invalidate(endTerritorySession: true); ResetSessionContext(); }
    private void ResetSessionContext() => ResetSessionContext(0, samePairing: false);

    private void ResetSessionContext(ulong nextContentId, bool samePairing) {
        if (disposed) return;
        var now = SiteClock.UtcNow;
        requestLifetime.Invalidate(); ClearTransientState(); ClearRetainerServerAcceptance(); retainerUploadedAtUtc = DateTime.MinValue; ClearCharacterFailure();
        lastPresenceSuccessUtc = null; // A new session proves contact again with its own presence.
        permissionAuthority.Bind("", ""); permissionTransitions.Clear(); permissionFreshFrom.Clear(); permissionGranted.Clear();
#if GILLIONS_TEST_BUILD
        portraitShrinkSession.Reset();
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        backgroundObservation.Run("appearance reset", (Plugin: this, ContentId: nextContentId, SamePairing: samePairing), now,
            static (state, _) => state.Plugin.ResetAppearance(state.ContentId, state.SamePairing));
        Observe("Watched FATE reset", now, static (plugin, _) => plugin.watchedFatePoll.ClearSession());
        desynthesisSupported = false;
        Observe("desynthesis reset", now, static (plugin, _) => plugin.ResetDesynthesis());
        Observe("Hunt awareness reset", now, static (plugin, _) => plugin.ResetHuntAwareness());
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        nativeVersionReported = false;
#endif
        huntProgress.Invalidate();
        Observe("Hunt observation reset", now, static (plugin, _) => plugin.huntLocal.ClearProgress());
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        travelAccepted = false; travelBinding = "";
        lastTravelUploadStatus = ""; travelStatus = "";
        Observe("travel reset", now, static (plugin, _) => {
            plugin.ClearTravelPending();
            plugin.travelLocal.ClearSession();
            plugin.travelRetries.Clear();
        });
        Observe("FATE reset", now, static (plugin, _) => plugin.fateLocal.ClearAuthorization());
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        huntMapProcessor = new();
#endif
        Observe("Hunt map reset", now, static (plugin, _) => plugin.ClearHuntMapRequests());
        huntFocus.Clear(); nextHuntFocusPresenceUtc = DateTime.MinValue;
        foreach (var cancellation in personalCancellation.Values)
            backgroundObservation.Run("private upload cancellation", cancellation, now, static (source, _) => {
                try { source.Cancel(); } finally { source.Dispose(); }
            });
        personalCancellation.Clear(); privateRetries?.Clear(); nextPersonalUtc = DateTime.MinValue; personalRetryUtc = DateTime.MinValue;
        huntCoverageSync.Clear();
        Observe("Hunt coverage reset", now, static (plugin, _) => plugin.huntLocal.ClearCoverage());
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        ResetHuntSplit();
#endif
#endif
        activeOwnedState = null; activeRetainerCharacterContentId = 0; activeGeneration = "";
        nextRetainerPresenceUtc = DateTime.MinValue; nextRetainerUploadUtc = DateTime.MinValue; characterRefusals?.Reset();
    }

    private ulong CurrentContentId() => clientState.IsLoggedIn && !logoutPending ? ReadLocalContentId() : 0;

    private void RefreshSessionContext() {
        if (disposed) return;
        var contentId = frameworkTickContentId ?? CurrentContentId();
        var generation = HasPairedSession ? configuration.ActiveSession!.Generation : "";
        if (contentId != activeRetainerCharacterContentId || generation != activeGeneration) {
            if (contentId != activeRetainerCharacterContentId) huntProgress.Invalidate(endTerritorySession: true);
            ResetSessionContext(contentId, generation.Length != 0 && generation == activeGeneration);
            activeRetainerCharacterContentId = contentId; activeGeneration = generation;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            if (contentId != 0 && HasPairedSession) travelBinding = TravelBinding(requestLifetime.Capture(SyncRequestMode.Personal,
                contentId,configuration.ActiveSession,configuration.ActiveSession!.Origin,configuration.DeviceToken));
#endif
            nextAutomaticSyncUtc = DateTime.MinValue; nextGilLedgerPollUtc = DateTime.MinValue;
            nextRetainerListingCaptureUtc = DateTime.MinValue;
            nextRetainerVentureResultCaptureUtc = DateTime.MinValue; nextRetainerVentureRosterCaptureUtc = DateTime.MinValue;
            presenceFailureCount = 0;
        }
        if (activeOwnedState is null && contentId != 0 && HasPairedSession) {
            var name = objects.LocalPlayer?.Name.TextValue ?? "";
            var world = objects.LocalPlayer?.HomeWorld.Value.Name.ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(world)) {
                activeOwnedState = SyncOwnershipPolicy.GetCharacter(configuration.OwnedCharacters, configuration.ActiveSession!, contentId);
                activeOwnedState.CharacterName = name; activeOwnedState.CharacterWorld = world;
            }
        }
        if (observedAutomaticSync != configuration.AutomaticSync) {
            observedAutomaticSync = configuration.AutomaticSync;
            requestLifetime.InvalidateAutomatic(); ClearTransientState();
            if (observedAutomaticSync) nextAutomaticSyncUtc = DateTime.MinValue;
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (observedMapFlags != configuration.EnableMapFlagRequests) {
            observedMapFlags = configuration.EnableMapFlagRequests;
            requestLifetime.InvalidateItemLinks();
        }
#endif
        if (observedItemLinks != configuration.EnableItemLinkRequests) {
            observedItemLinks = configuration.EnableItemLinkRequests;
            requestLifetime.InvalidateItemLinks();
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (observedHuntMapGuidance != configuration.AutomaticallyShowHuntMap) {
            observedHuntMapGuidance = configuration.AutomaticallyShowHuntMap;
            ClearHuntMapRequests(); // Hunt consent cannot erase unrelated item/PF retry backoff.
        }
        if (observedPartyFinderLinks != configuration.EnablePartyFinderLinkRequests) {
            observedPartyFinderLinks = configuration.EnablePartyFinderLinkRequests;
            requestLifetime.InvalidateItemLinks();
        }
#endif
    }

    private SyncRequestPermit CapturePermit(SyncRequestMode mode) {
        RefreshSessionContext();
        if (!HasPairedSession || activeOwnedState is null) throw new InvalidOperationException("Pair and log into a character before syncing.");
        var permit = requestLifetime.Capture(mode, activeRetainerCharacterContentId, configuration.ActiveSession,
            configuration.ActiveSession!.Origin, configuration.DeviceToken);
        RequirePermit(permit);
        return permit;
    }
    private bool PartyFinderContributionEnabled {
        get {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            return PermissionEnabled("partyFinderContribution", configuration.EnableGillionsPartyFinderContributions);
#else
            return configuration.EnablePartyFinderContributions;
#endif
        }
    }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private GillionsPartyFinderSession? cachedPartyFinderSession;
    private (string Decision, string Blocked) partyFinderSessionKey;
#endif

    private GillionsPartyFinderSession? CapturePartyFinderSession() {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (disposed || !SiteClock.Shared.Settled || !framework.IsInFrameworkUpdateThread || !PartyFinderContributionEnabled || !clientState.IsLoggedIn) return null;
        RefreshSessionContext();
        if (!HasPairedSession || activeOwnedState is null || !NativeProduct.TransportOrigin(configuration.ActiveSession!.Origin)) return null;
        var key = (PermissionIdentity("partyFinderContribution"), configuration.GillionsPartyFinderBlockedGeneration);
        if (cachedPartyFinderSession is { } cached && !cached.Cancellation.IsCancellationRequested && partyFinderSessionKey == key) return cached;
        var permit = CapturePermit(SyncRequestMode.Manual);
        var authorizationGeneration = ContributionAuthority("partyFinderContribution");
        var enrollmentGeneration = permit.Session!.Generation;
        partyFinderSessionKey = key;
        return cachedPartyFinderSession = new GillionsPartyFinderSession($"{authorizationGeneration}:{permit.Epoch}:{permit.ContentId}", authorizationGeneration,
            configuration.GillionsPartyFinderBlockedGeneration == authorizationGeneration, permit.Cancellation,
            () => framework.RunOnTick(() => {
                // A denial belongs to the captured enrollment, not its character or
                // request epoch. Never apply an old enrollment's denial to a new one.
                if (!RecordContributionDenial("partyFinderContribution", enrollmentGeneration, authorizationGeneration,
                    configuration.GillionsPartyFinderBlockedGeneration)) return Task.CompletedTask;
                configuration.GillionsPartyFinderBlockedGeneration = authorizationGeneration;
                // Security state must survive an immediate reload; do not coalesce.
                RequestConfigurationSave();
                return FlushConfigurationSave(receivedAuthorizationDenial: true);
            }),
            async (body, cancellation) => {
                using var request = new HttpRequestMessage(HttpMethod.Post, GillionsPartyFinderContributor.SessionEndpoint(permit.Origin)) {
                    Content = new ByteArrayContent(body)
                };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", permit.Token);
                request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
                Task<HttpResponseMessage>? pending = null;
                await framework.RunOnFrameworkThread(() => {
                    RequireDispatch(request, permit);
                    if (!PartyFinderContributionEnabled || ContributionAuthority("partyFinderContribution") != authorizationGeneration) throw new OperationCanceledException();
                    cancellation.ThrowIfCancellationRequested();
                    pending = partyFinderHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
                });
                return await pending!;
            });
#else
        return null;
#endif
    }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private void InvalidateFateSender() {
        fateSender.Bind("",fateLocal.Epoch);
        fateLocal.CancelUnsent();
    }
    private (PairedSession? Session, ulong Character, long Epoch) fateBindingKey;
    private string cachedFateBinding = "";
    private FateSource? cachedFateSource;
    private bool fateSourceCompatible;

    private void TickFateSender(DateTime now) {
        long clock=Environment.TickCount64;
        var session=configuration.ActiveSession;
        var source=fateLocal.ObservedSource;
        if (!ReferenceEquals(cachedFateSource, source)) {
            cachedFateSource = source;
            fateSourceCompatible = FatePolicy.Compatible(source);
        }
        string binding = "";
        if (HasPairedSession && nativeVersionReported && activeOwnedState is not null
            && NativeProduct.TransportOrigin(session?.Origin) && fateSourceCompatible) {
            var key = (session, activeRetainerCharacterContentId, fateLocal.Epoch);
            if (key != fateBindingKey) {
                fateBindingKey = key;
                cachedFateBinding = $"{session!.Generation}:{activeRetainerCharacterContentId}:{fateLocal.Epoch}";
            }
            binding = cachedFateBinding;
        }
        fateSender.Bind(binding,fateLocal.Epoch);
        fateSender.Maintain(now,clock);
        if(binding.Length==0) { fateLocal.SetAuthorized(false); fateLocal.CancelUnsent(); fateLocal.RemoteStatus=fateSender.Status; return; }
        var fateContact = ContactReady(SyncCategory.Fate);
        if(fateContact && fateSender.Discover(clock)) {
            var dispatched = false;
            try {
                var permit = CapturePermit(SyncRequestMode.Manual);
                _ = DiscoverFateAsync(permit, binding, fateLocal.Epoch, source!, fateSender.Cancellation);
                dispatched = true;
            } finally {
                if (!dispatched) fateSender.DiscoveryFinished();
            }
        }
        fateLocal.SetAuthorized(fateSender.Authorized(now,clock));
        if(!fateSender.Authorized(now,clock)) fateLocal.CancelUnsent();
        else if(!fateContact) { } // P8: wait for Site contact before sending FATE batches.
        else if(fateLocal.ContextReady && fateSender.Take(fateLocal.Prepared,source!,session!.Generation,now,clock) is { } batch) {
            var dispatched = false;
            try {
                var permit = CapturePermit(SyncRequestMode.Manual);
                _ = ContributeFateAsync(permit, binding, batch, source!, fateSender.Cancellation);
                dispatched = true;
            } finally {
                if (!dispatched) fateSender.UploadFinished();
            }
        }
        fateLocal.RemoteStatus=fateSender.Status
            +(fateSender.LastAcknowledged is { } ack ? $" Last acknowledgement {ack:O}; request {fateSender.LastRequestMilliseconds:F2} ms." : "");
    }
    private bool FateRequestCurrent(SyncRequestPermit permit,string binding,long epoch,CancellationToken cancellation) =>
        FateTransportPolicy.CanCommit(PermitIsCurrent(permit),fateLocal.Epoch==epoch
            && fateSender.Binding==binding && NativeProduct.TransportOrigin(permit.Origin),cancellation);
    private async Task<HttpResponseMessage> DispatchFateAsync(HttpRequestMessage request,SyncRequestPermit permit,
        string binding,long epoch,CancellationToken cancellation,bool contribution) {
        Task<HttpResponseMessage>? pending=null;
        await framework.RunOnFrameworkThread(()=> {
            if(!FateRequestCurrent(permit,binding,epoch,cancellation)
                || !NativeProduct.CanDispatch(permit.Origin, request.RequestUri)
                || contribution && (!fateLocal.ContextReady || !fateSender.Authorized(SiteClock.UtcNow,Environment.TickCount64))) throw new OperationCanceledException();
            // Dispatch under the same framework gate used by existing personal
            // transports; no await gap between final admission and SendAsync.
            pending=personalHttp.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancellation);
        });
        return await pending!;
    }
    private async Task DiscoverFateAsync(SyncRequestPermit permit,string binding,long epoch,FateSource source,CancellationToken feature) {
        double? serverDelay=null;
        try {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation,feature);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            using var request=new HttpRequestMessage(HttpMethod.Get,permit.Origin+FateDiscovery.Path);
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",permit.Token);
            request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
            request.Headers.Add("X-Gillions-Fate-Dalamud-Revision",source.DalamudRevision);
            using var response=await DispatchFateAsync(request,permit,binding,epoch,deadline.Token,false);
            serverDelay=response.Headers.RetryAfter?.Delta?.TotalSeconds
                ?? (response.Headers.RetryAfter?.Date is { } at ? (at-SiteClock.OffsetNow).TotalSeconds : null);
            var text=await SyncResponsePolicy.ReadAsync(response.Content,deadline.Token);
            var now=SiteClock.UtcNow;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            // Testing: a valid "no" may carry the Site's idle delay (FFXIV-Gillions#745).
            var parsed=response.StatusCode==HttpStatusCode.OK ? FateIdleDiscovery.Parse(text,permit.Session!.Generation,permit.Session.DeviceId,source,now,permit.Origin) : null;
            var grant=parsed?.Grant; var idleRetry=parsed?.RetryAfterSeconds ?? 5;
#else
            var grant=response.StatusCode==HttpStatusCode.OK ? FateDiscovery.Parse(text,permit.Session!.Generation,permit.Session.DeviceId,source,now,permit.Origin) : null;
            const int idleRetry=5;
#endif
            FateDiscovery.Error(text,out _,out var retry);
            var header=response.Headers.RetryAfter;
            double? retrySeconds=header?.Delta?.TotalSeconds ?? (header?.Date is { } date ? (date-SiteClock.OffsetNow).TotalSeconds : retry);
            await framework.RunOnFrameworkThread(()=> {
                // Transport deadlines do not revoke authority to commit an
                // already-classified OFF/denial/backoff result on this session.
                if(!FateRequestCurrent(permit,binding,epoch,feature)) return;
                if(grant is not null) fateSender.InstallIdle(grant,SiteClock.UtcNow,Environment.TickCount64,idleRetry);
                else fateSender.DiscoveryFailed(Environment.TickCount64,retrySeconds);
                if(!fateSender.Authorized(SiteClock.UtcNow,Environment.TickCount64)) fateLocal.CancelUnsent();
            });
        } catch(Exception error) {
            await framework.RunOnFrameworkThread(()=> {
                // A deadline is a transport failure; feature/session cancellation
                // is not. Never install an old response into a successor epoch.
                if(FateRequestCurrent(permit,binding,epoch,feature)) {
                    if (error is NullReferenceException) backgroundObservation.Report("FATE discovery", error);
                    fateSender.DiscoveryFailed(Environment.TickCount64,serverDelay); fateLocal.CancelUnsent();
                }
            });
        } finally { await framework.RunOnFrameworkThread(()=>fateSender.DiscoveryFinished()); }
    }
    private async Task ContributeFateAsync(SyncRequestPermit permit,string binding,FatePrepared batch,FateSource source,CancellationToken feature) {
        long started=Stopwatch.GetTimestamp();
        int? responseStatus=null;
        double? serverDelay=null;
        try {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation,feature);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            using var request=FateTransportPolicy.Request(fateSender.Grant?.Admission,source,permit.Session!.Generation,
                fateSender.Grant?.Admission.Origin==permit.Origin,true,batch,batch.Epoch,SiteClock.UtcNow,permit.Token);
            if(request is null) throw new OperationCanceledException();
            request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
            using var response=await DispatchFateAsync(request,permit,binding,batch.Epoch,deadline.Token,true);
            responseStatus=(int)response.StatusCode;
            serverDelay=response.Headers.RetryAfter?.Delta?.TotalSeconds
                ?? (response.Headers.RetryAfter?.Date is { } at ? (at-SiteClock.OffsetNow).TotalSeconds : null);
            var text=await SyncResponsePolicy.ReadAsync(response.Content,deadline.Token);
            int count;
            using(var body=JsonDocument.Parse(batch.Body)) count=body.RootElement.GetProperty("observations").GetArrayLength();
            bool receipt=responseStatus is 200 or 201 && FateTransportPolicy.Receipt(text,batch,count,SiteClock.UtcNow);
            int accepted=0;
            if(receipt) {
                using var r=JsonDocument.Parse(text); accepted=r.RootElement.GetProperty("acceptedCount").GetInt32();
                JournalAdd(Journal.Upload(SiteClock.UtcNow,SyncCategory.Fate,accepted));
            }
            var named=FateDiscovery.Error(text,out var code,out var retry);
            var outcome=FateTransportPolicy.Response(responseStatus,receipt,code:code);
            var header=response.Headers.RetryAfter;
            double? retrySeconds=header?.Delta?.TotalSeconds ?? (header?.Date is { } date ? (date-SiteClock.OffsetNow).TotalSeconds : retry);
            await framework.RunOnFrameworkThread(()=> {
                if(!FateRequestCurrent(permit,binding,batch.Epoch,feature)) return;
                // Release B point 6: "this build can't send it" 3 times pauses FATE upload.
                if(named && responseStatus is not (200 or 201)) Isolation.Refused(SyncCategory.Fate,code);
                fateSender.LastRequestMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                fateSender.Complete(batch,outcome,SiteClock.UtcNow,Environment.TickCount64,accepted,retrySeconds);
                if(outcome==FateSendDisposition.Acknowledged) fateLocal.Acknowledge(batch.BatchId);
                else if(outcome is FateSendDisposition.Suspended or FateSendDisposition.Invalid) fateLocal.CancelUnsent();
            });
        } catch(Exception error) {
            await framework.RunOnFrameworkThread(()=> {
                if(FateRequestCurrent(permit,binding,batch.Epoch,feature)) {
                    if (error is NullReferenceException) backgroundObservation.Report("FATE upload", error);
                    Isolation.Refused(SyncCategory.Fate,(error as GillionsHttpException)?.ServerCode);
                    var result=FateTransportPolicy.Response(responseStatus,false,FateTransportPolicy.TransportFailure(error));
                    fateSender.Complete(batch,result,SiteClock.UtcNow,Environment.TickCount64,retry:serverDelay);
                    if(result is FateSendDisposition.Invalid or FateSendDisposition.Suspended) fateLocal.CancelUnsent();
                }
            });
        } finally { await framework.RunOnFrameworkThread(()=>fateSender.UploadFinished()); }
    }
    private MarketContributionSession? CaptureMarketSession() {
        if (disposed || !SiteClock.Shared.Settled || !MarketEnabled || !framework.IsInFrameworkUpdateThread
            || !clientState.IsLoggedIn || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
            || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]) return null;
        RefreshSessionContext();
        if (!HasPairedSession || activeOwnedState is null || marketAcceptedGeneration != configuration.ActiveSession!.Generation) return null;
        var world = objects.LocalPlayer?.CurrentWorld.RowId ?? 0;
        if (world is 0 or > ushort.MaxValue) return null;
        var permit = CapturePermit(SyncRequestMode.Manual);
        if (!NativeProduct.TransportOrigin(permit.Origin)) return null;
        var generation = permit.Session!.Generation;
        var authorization = ContributionAuthority("marketContribution");
        return new MarketContributionSession($"{authorization}:{permit.Epoch}:{world}", authorization,
            configuration.GillionsMarketBlockedGeneration == authorization, (ushort)world, permit.Cancellation,
            () => framework.RunOnTick(() => {
                if (!RecordContributionDenial("marketContribution", generation, authorization,
                    configuration.GillionsMarketBlockedGeneration)) return Task.CompletedTask;
                configuration.GillionsMarketBlockedGeneration = authorization;
                RequestConfigurationSave(); return FlushConfigurationSave(receivedAuthorizationDenial: true);
            }),
            async (body, cancellation) => {
                using var request = new HttpRequestMessage(HttpMethod.Post, permit.Origin + MarketContributor.Path) {
                    Content = new ByteArrayContent(body)
                };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", permit.Token);
                request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
                Task<HttpResponseMessage>? pending = null;
                await framework.RunOnFrameworkThread(() => {
                    RequireDispatch(request, permit);
                    if (!NativeProduct.TransportOrigin(permit.Origin) || !MarketEnabled || ContributionAuthority("marketContribution") != authorization || marketAcceptedGeneration != generation
                        || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
                        || marketConditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]
                        || objects.LocalPlayer?.CurrentWorld.RowId != world) throw new OperationCanceledException();
                    cancellation.ThrowIfCancellationRequested();
                    pending = marketHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
                });
                return await pending!;
            });
    }
#endif
    private bool PermitIsCurrent(SyncRequestPermit permit) {
        if (disposed || !NativeProduct.RequestOrigin(permit.Origin)) return false;
        RefreshSessionContext();
        return (permit.Mode == SyncRequestMode.Pair || HasPairedSession) && requestLifetime.Accepts(permit,
            activeRetainerCharacterContentId, configuration.ActiveSession, configuration.DeviceToken,
            configuration.AutomaticSync, WebsiteLinksEnabled);
    }
    private void RequirePermit(SyncRequestPermit permit) {
        if (!PermitIsCurrent(permit)) throw new OperationCanceledException("The connection or sync settings changed.");
    }

    private void RequireDispatch(HttpRequestMessage request, SyncRequestPermit permit) {
        if (!NativeProduct.CanDispatch(permit.Origin, request.RequestUri))
            throw new OperationCanceledException("Unsupported destination for this Game Sync channel.");
        RequirePermit(permit);
    }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private async Task<HttpResponseMessage> SendPresenceAsync(HttpRequestMessage request, SyncRequestPermit permit, CancellationToken cancellation) {
        Task<HttpResponseMessage>? pending = null;
        await framework.RunOnFrameworkThread(() => {
            // 0.0.121 item 3: this dispatch stays on the frame (RequireDispatch is the frame-side check); its cost,
            // HttpClient's synchronous part included, is charged to the Presence row.
            var started = Stopwatch.GetTimestamp();
            try {
                RequireDispatch(request, permit); cancellation.ThrowIfCancellationRequested();
                if (inDuty) request.Headers.Remove(HuntFocusState.Header);
                pending = personalHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            } finally {
                Isolation.Charge("presence", Stopwatch.GetTimestamp() - started);
            }
        });
        return await pending!;
    }
#endif
    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, SyncRequestPermit permit
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        , HttpClient? client = null
#endif
    ) {
        if (disposed) throw new OperationCanceledException();
        Task<HttpResponseMessage>? pending = null;
        await framework.RunOnFrameworkThread(() => {
            RequireDispatch(request, permit);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            pending = (client ?? http).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, permit.Cancellation);
#else
            pending = http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, permit.Cancellation);
#endif
        });
        return await pending!;
    }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    internal const string DutyPauseStatus = "Paused while in a duty.";
    private void UpdateDutyPause() {
        var paused = marketConditions[ConditionFlag.BoundByDuty]
            || marketConditions[ConditionFlag.BoundByDuty56]
            || marketConditions[ConditionFlag.BoundByDuty95];
        if (paused == inDuty) return;
        inDuty = paused;
        if (paused) ClearTravelPending();
        travelLocal.SetDutyPaused(paused);
        if (!paused) return;
        huntFocus.Clear();
        huntFocusActiveDiagnostic = false;
        CancelHuntMapPoll();
    }
    private bool HuntFocusEligible() => !inDuty && PersonalEnabled("hunt_bills") && HasPairedSession && activeOwnedState is not null
        && NativeProduct.TransportOrigin(configuration.ActiveSession?.Origin) && clientState.IsLoggedIn && objects.LocalPlayer is not null;
    private bool HuntFocusActive(DateTime now) => huntFocus.Active(now, HuntFocusEligible() && personalAccepted.Contains("hunt_bills"));
    private void TickHuntFocus(DateTime now) {
        huntMapCapabilityDiagnostic = huntMapNegotiation.Capability(now);
        if (!HuntFocusEligible()) { huntFocus.Clear(); huntFocusActiveDiagnostic = false; return; }
        huntFocusActiveDiagnostic = HuntFocusActive(now);
        // Reuse presence's one flight/backoff and unchanged body. No second
        // polling subsystem or native source reads. Private sends take priority.
        if (presenceInFlight || personalInFlight || huntInFlight || now < nextHuntFocusPresenceUtc) return;
        SendCurrentRetainerPresence(activeRetainerCharacterContentId, now, SyncRequestMode.Personal);
    }
    private void ClearTravelPending() => travelSync.Clear();
    private string TravelBinding(SyncRequestPermit permit) => $"{permit.Session!.Generation}:{permit.Epoch}:{permit.ContentId}";
    private bool TravelAdmitted() => !inDuty && TravelSyncPolicy.Admit(true, travelLocal.Available(activeRetainerCharacterContentId),
        TravelEnabled, HasPairedSession && activeOwnedState is not null,
        configuration.ActiveSession?.Origin ?? "", travelAccepted);
    private void TickTravelSync(DateTime now) {
        var decision = permissionAuthority.Identity("huntRoutingLocation", Environment.TickCount64);
        var sharingKnown = !SitePermissionOrigin || decision == "legacy" || decision.StartsWith("explicit:", StringComparison.Ordinal);
        var sharing = TravelEnabled;
        if (sharingKnown && !sharing) lastTravelUploadStatus = "";
        travelStatus = LocationUploadPresentation.Label(sharingKnown ? sharing : null, lastTravelUploadStatus);
        if (inDuty) return;
        var admitted = TravelAdmitted();
        var binding = travelBinding;
        var due = travelSync.Maintain(binding,admitted,now);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // 0.0.123 C1: while route reports flow the website follows the game's plan, so the location goes every 60 s. When
        // they stop (contact, a stale plan, the Site's switch, a route error) this gate is gone and the usual 15 s applies.
        if (now < travelRouteNextUtc && HuntRouteReportsFlowing) due = false;
#endif
        if (!sharing) return;
        if (HasPairedSession && activeOwnedState is not null && NativeProduct.TransportOrigin(configuration.ActiveSession!.Origin)
            && !presenceInFlight && now >= nextRetainerPresenceUtc)
            SendCurrentRetainerPresence(activeRetainerCharacterContentId,now,SyncRequestMode.Personal);
        if (!admitted) return;
        if (!due || travelInFlight) return;
        var observation = travelLocal.Current(activeRetainerCharacterContentId, now);
        if (observation is null) return;
        var revision = TravelUploadRevision(observation);
        if (!travelRetries.Ready(Environment.TickCount64, revision)) return;
        if (!ContactReady(SyncCategory.Travel) || !personalPacer.CanSend(Environment.TickCount64, hunt: false)) return;
        var prepared = travelSync.Prepare(binding, observation, now);
        if (prepared is null) return;
        var permit = CapturePermit(SyncRequestMode.Personal);
        if (binding != TravelBinding(permit)) { ClearTravelPending(); return; }
        var featureToken = prepared.Lifetime.Token;
        travelSync.Dispatched(now); travelInFlight = true; personalPacer.Record(Environment.TickCount64);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        travelRouteNextUtc = now.AddSeconds(HuntRouteLocationSeconds);
#endif
        _ = Task.Run(() => SendTravelAsync(permit, prepared, featureToken, revision));
    }

    private DateTime travelRevisionAt;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private DateTime travelRouteNextUtc; // C1: the next location upload while hunt route reports flow
#endif
    private string travelRevision = "";
    private string TravelUploadRevision(TravelObservation observation) {
        if (observation.ObservedAtUtc != travelRevisionAt) {
            travelRevision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                observation with { ObservedAtUtc = DateTime.UnixEpoch }, PersonalObservationCompatibility.Json)));
            travelRevisionAt = observation.ObservedAtUtc;
        }
        return travelRevision;
    }

    private async Task SendTravelAsync(SyncRequestPermit permit, TravelPrepared prepared, CancellationToken featureToken, string revision) {
        try {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation,featureToken);
            cancellation.CancelAfter(TimeSpan.FromSeconds(20));
            var token = cancellation.Token;
            using var request = SnapshotRequest("/api/game-sync/sync",permit,TravelSyncPolicy.Resource,prepared.Nonce,Encoding.UTF8.GetBytes(prepared.Payload));
            request.Headers.UserAgent.Clear(); request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
            request.Headers.Add("X-Gillions-Personal-Contract",TravelSyncPolicy.Contract);
            request.Headers.Add("X-Gillions-Personal-Resource",TravelSyncPolicy.Resource);
            request.Headers.Add("X-Gillions-Personal-Capability",TravelSyncPolicy.Capability);
            Task<HttpResponseMessage>? pending = null;
            await framework.RunOnFrameworkThread(() => {
                RequireDispatch(request, permit); token.ThrowIfCancellationRequested();
                if (!TravelAdmitted() || !ReferenceEquals(travelSync.Pending,prepared)
                    || TravelBinding(permit) != prepared.Binding || !prepared.Fresh(SiteClock.UtcNow)) throw new OperationCanceledException();
                pending = personalHttp.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            });
            using var response = await pending!;
            int status = (int)response.StatusCode;
            if (await ReadPersonalUploadFailureAsync(response, token) is { } refusal) throw refusal;
            if (status is not (200 or 201) || !TravelSyncPolicy.Receipt(status, await SyncResponsePolicy.ReadAsync(response.Content, token)))
                throw new InvalidOperationException("Invalid travel receipt.");
            JournalAdd(Journal.Upload(SiteClock.UtcNow, SyncCategory.Travel, 1));
            await framework.RunOnFrameworkThread(() => {
                if (!PermitIsCurrent(permit) || token.IsCancellationRequested || !TravelAdmitted()
                    || !ReferenceEquals(travelSync.Pending, prepared)) return;
                if (!prepared.Fresh(SiteClock.UtcNow)) { ClearTravelPending(); return; }
                travelSync.Complete(prepared, true, status, null, SiteClock.UtcNow);
                travelRetries.Clear();
                lastTravelUploadStatus = LocationUploadPresentation.Sent;
                travelStatus = lastTravelUploadStatus;
            });
        } catch (Exception error) {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (!PermitIsCurrent(permit) || featureToken.IsCancellationRequested || !ReferenceEquals(travelSync.Pending, prepared)) return;
                if (error is NullReferenceException) backgroundObservation.Report("travel upload", error);
                travelRetries.Failed(Environment.TickCount64, revision, error,
                    retryableRefusal: LocationUploadPresentation.Passing(error)
                        || error is GillionsHttpException { Status: 400, ServerCode: "INVALID_PERSONAL_BODY" });
                // Release B point 6: "this build can't send it" 3 times pauses travel upload.
                Isolation.Refused(SyncCategory.Travel, (error as GillionsHttpException)?.ServerCode);
                lastTravelUploadStatus = LocationUploadPresentation.Refusal(error);
                travelStatus = lastTravelUploadStatus;
            });
        } finally {
            if (!disposed) await framework.RunOnFrameworkThread(() => travelInFlight=false);
        }
    }
    private bool PersonalEnabled(string resource) => resource == "hunt_bills"
        ? PermissionEnabled("personalHunts", configuration.SyncPersonalHunts) && (configuration.HuntBills.LocalRetentionEnabled || ExplicitPermission("personalHunts"))
        : resource == "submarine_personal" && PermissionEnabled("personalSubmarines", configuration.SyncPersonalSubmarines) && (configuration.SubmarineVoyages.LocalRetentionEnabled || ExplicitPermission("personalSubmarines"));
    // 0.0.126 (lost kills): the custody kills read while the lease has lapsed are held under (HuntBills.cs SiteRetentionCustody).
    private string? HuntHeldCustody() {
        return SitePermissionOrigin && HasPairedSession ? permissionAuthority.HeldCustody("personalHunts") : null;
    }
    private void SetPersonalSync(string resource, bool enabled) {
        if (resource == "hunt_bills") configuration.SyncPersonalHunts = enabled;
        else configuration.SyncPersonalSubmarines = enabled;
        if (personalCancellation.Remove(resource, out var previous)) { previous.Cancel(); previous.Dispose(); }
        if (resource == "hunt_bills") huntCoverageSync.Clear();
        if (resource == "hunt_bills" && !enabled) ClearHuntOutbox(); // P5: Hunts off clears the hunt outbox.
        NoteLocalConsent(); // A local change ends any kept grant for this key, lease or no lease.
        nextPersonalUtc = DateTime.MinValue; nextRetainerPresenceUtc = DateTime.MinValue;
        personalStatus = enabled ? "Awaiting compatible Gillions permission and positive current-character observations."
            : "Private resource sync OFF; retained/pending state preserved. Ordinary sync unchanged.";
        RequestConfigurationSave();
    }
    private readonly Dictionary<string, ResourceRetry> privateRetries = new(StringComparer.Ordinal);
    private void PrivateFailed(PersonalPreparedSnapshot prepared, Exception error) {
        var retry = PrivateRetry(prepared.Resource);
        var clock = Environment.TickCount64;
        retry.Failed(clock, prepared.PayloadHash, error);
        SyncFailed(prepared.Resource == "hunt_bills" ? SyncCategory.Hunt : SyncCategory.Submarine, error, retry.Remaining(clock, prepared.PayloadHash));
    }
    private ResourceRetry PrivateRetry(string resource) {
        if (!privateRetries.TryGetValue(resource, out var retry)) privateRetries.Add(resource, retry = new());
        return retry;
    }

    private void TickPersonalSync(DateTime now, bool prompt = false) {
        // Also a core component of its own ("private permission changes"), so it runs while this feature is paused.
        ApplyPrivatePermissionChanges();
#if !GILLIONS_TEST_BUILD && !GILLIONS_PUBLIC_BUILD
        // P6: Hunts have their own lane, deadline and retry state. Release B: a refused lane stays paused.
        if (!PrivateLanePaused("hunt_bills")) TickHuntCoverage(now, prompt);
#endif
        if (!SiteClock.Shared.Settled || !ContactReady(SyncCategory.Submarine) && !prompt) return;
        if (!PersonalSyncPolicy.Due(now, nextPersonalUtc, personalRetryUtc, personalInFlight, prompt,
            PersonalEnabled("hunt_bills") && !PrivateLanePaused("hunt_bills")
            || PersonalEnabled("submarine_personal") && !PrivateLanePaused("submarine_personal"))) return;
        nextPersonalUtc = now.AddSeconds(5);
        if (!NativeProduct.TransportOrigin(configuration.ActiveSession!.Origin)) {
            personalStatus = "Private sync requires compatible Gillions HTTPS pairing. No personal data sent. Ordinary sync unchanged."; return;
        }
        // Presence remains useful with ordinary automatic sync OFF, but never
        // grants missing server pairing permissions or changes the paired origin.
        if (!presenceInFlight && now >= nextRetainerPresenceUtc) SendCurrentRetainerPresence(activeRetainerCharacterContentId, now, SyncRequestMode.Personal);
        if (!PersonalSyncPolicy.Valid(configuration.PersonalSync)) {
            personalStatus = "Private prepared state invalid/oversized; preserved and fail-closed. Ordinary sync unchanged."; return;
        }
        var owner = PersonalSyncPolicy.Owner(configuration.ActiveSession.Generation, HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId));
        // Alternate the first resource so one that keeps failing cannot starve the other.
        foreach (var resource in PersonalSyncPolicy.Resources.OrderBy(r => r == lastPersonalDispatch ? 1 : 0)) {
            if (!PersonalEnabled(resource) || !personalAccepted.Contains(resource) || PrivateLanePaused(resource)) continue;
            if (resource == "hunt_bills" && huntCoverageAccepted) continue; // The coverage lane has its own deadline.
            string? payload;
            try {
                payload = resource == "hunt_bills"
                    ? new HuntBillRetentionPolicy(configuration.HuntBills).PreparePrivateExport(HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId))
                    : submarineLocal.PersonalPayload(activeRetainerCharacterContentId);
            } catch (InvalidOperationException) { continue; }
            // No negative/empty replacement. Submarines wait for verified
            // workshop evidence in this character's session, including reload.
            if (payload is null) continue;
            payload = PermissionObservationFilter.FreshPersonal(resource, payload, resource == "hunt_bills" ? HuntFloor() : FreshFrom(PersonalPermission(resource)));
            if (payload is null) continue;
            if (resource == "hunt_bills") NoteSkippedHuntBills(HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId), HuntFloor());
            var prior = configuration.PersonalSync.Prepared.SingleOrDefault(p => p.OwnerKey == owner && p.Resource == resource);
            var clock = Environment.TickCount64;
            if (prior is { Blocked: true }) {
                if (!PersonalSyncPolicy.SameObservation(resource, prior.Payload, payload)) {
                    PersonalSyncPolicy.Withdraw(configuration.PersonalSync, owner, resource);
                    RequestConfigurationSave();
                    prior = null;
                } else {
                    if (!privateRetries.ContainsKey(resource)) PrivateRetry(resource).Failed(clock, prior.PayloadHash,
                        new GillionsHttpException("REJECTED", "Earlier refusal", 409, null));
                    if (!PrivateRetry(resource).Ready(clock, prior.PayloadHash)) continue;
                    prior.Blocked = false;
                    RequestConfigurationSave();
                }
            }
            var prepared = PersonalSyncPolicy.Prepare(configuration.PersonalSync, owner, resource, payload);
            if (prepared is null) { personalStatus = "Private preparation capacity/validation gate: existing pending state preserved; no new admission."; continue; }
            if (!ReferenceEquals(prior, prepared)) {
                RequestConfigurationSave();
            }
            if (!PersonalSyncPolicy.CanSend(true, true, configuration.ActiveSession.Origin, true, prepared)
                || !PrivateRetry(resource).Ready(clock, prepared.PayloadHash)) continue;
            var durable = FlushConfigurationSave(force: true);
            var permit = CapturePermit(SyncRequestMode.Personal);
            if (!personalCancellation.TryGetValue(resource, out var featureCancellation)) {
                featureCancellation = new CancellationTokenSource(); personalCancellation.Add(resource, featureCancellation);
            }
            var featureToken = featureCancellation.Token;
            if (!personalPacer.CanSend(clock, resource == "hunt_bills")) return;
            personalPacer.Record(clock);
            personalInFlight = true; lastPersonalDispatch = resource;
            _ = Task.Run(() => SendPersonalAsync(permit, prepared, featureToken, durable: durable));
            return;
        }
        personalStatus = "Private sync waiting for explicit server permission/new positive observations, or retained state already acknowledged. No empty replacement.";
    }
    // Hunt coverage retry (P1, P6): "not current" re-samples after 1 s up to 3 times;
    // transport failures wait 5, 15, 30, 60 s, then the existing 60·2^n schedule;
    // Retry-After, 429 and other answers keep the existing wait.
    private void DelayLegacyCoverage(Exception? error) {
        var delay = HuntRetryDelay(error);
        huntRetryUtc = SiteClock.UtcNow.Add(delay);
        nextHuntUtc = huntRetryUtc;
        SyncFailed(SyncCategory.Hunt, error, delay);
        if (error is not GillionsHttpException { HuntCoverageNotCurrent: true } || huntNotCurrentTries > 3) LogHuntRetry(error, delay);
    }

#if !GILLIONS_TEST_BUILD && !GILLIONS_PUBLIC_BUILD
    private void TickHuntCoverage(DateTime now, bool prompt) {
        if (huntInFlight || !huntCoverageAccepted || !PersonalEnabled("hunt_bills") || !personalAccepted.Contains("hunt_bills")) return;
        if (!NativeProduct.TransportOrigin(configuration.ActiveSession!.Origin) || !ContactReady(SyncCategory.Hunt)) return;
        var key = HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId);
        var refreshDue = huntCoverageSync.RefreshDue(now, System.Diagnostics.Stopwatch.GetTimestamp(), huntLocal.CoverageObservedAtUtc(key, now));
        if (!PersonalSyncPolicy.Due(now, nextHuntUtc, huntRetryUtc, huntInFlight, prompt || refreshDue, true)) return;
        nextHuntUtc = now.AddSeconds(5);
        var owner = PersonalSyncPolicy.Owner(configuration.ActiveSession.Generation, key);
        var coveragePayload = PermissionObservationFilter.FreshPersonal("hunt_bills", huntLocal.CoveragePayload(key, now), HuntFloor());
        if (coveragePayload is null) { huntCoverageSync.Clear(); return; }
        var current = huntCoverageSync.Prepare(owner, coveragePayload, huntLocal.CoverageEpoch, now, System.Diagnostics.Stopwatch.GetTimestamp());
        if (current is null || current.Acknowledged || current.Blocked) return;
        NoteSkippedHuntBills(key, HuntFloor());
        var clock = Environment.TickCount64;
        if (!personalPacer.CanSend(clock, hunt: true)) { nextHuntUtc = now.AddMilliseconds(PersonalPacer.GapMilliseconds); return; }
        personalPacer.Record(clock);
        var coveragePermit = CapturePermit(SyncRequestMode.Personal);
        if (!personalCancellation.TryGetValue("hunt_bills", out var coverageCancellation)) {
            coverageCancellation = new CancellationTokenSource(); personalCancellation.Add("hunt_bills", coverageCancellation);
        }
        var coverageToken = coverageCancellation.Token; // Capture before OFF/logout can dispose its source.
        huntInFlight = true;
        _ = Task.Run(() => SendPersonalAsync(coveragePermit, current, coverageToken, coverage: true));
    }
#endif

    private bool CoveragePreparedCurrent(PersonalPreparedSnapshot prepared, SyncRequestPermit permit) {
        if (!huntCoverageAccepted || !PermitIsCurrent(permit) || !PersonalEnabled("hunt_bills")) return false;
        var now = SiteClock.UtcNow;
        var key = HuntBillRetentionPolicy.CharacterKey(permit.ContentId);
        var owner = PersonalSyncPolicy.Owner(permit.Session!.Generation, key);
        return huntCoverageSync.Current(prepared, owner, PermissionObservationFilter.FreshPersonal("hunt_bills", huntLocal.CoveragePayload(key, now), HuntFloor()), huntLocal.CoverageEpoch, now, System.Diagnostics.Stopwatch.GetTimestamp());
    }
    private async Task SendPersonalAsync(SyncRequestPermit permit, PersonalPreparedSnapshot prepared, CancellationToken featureToken, bool coverage = false, Task? durable = null) {
        try {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(permit.Cancellation, featureToken);
            // Bound headers and receipt. Hunts: 12 s, since Site refuses a sample older than ~13 s anyway.
            cancellation.CancelAfter(TimeSpan.FromSeconds(coverage ? 12 : 30));
            var uploadId = "u" + prepared.Nonce[..6];
            long started = 0;
            var token = cancellation.Token;
            if (durable is not null) await durable.ConfigureAwait(false);
            using var request = SnapshotRequest("/api/game-sync/sync", permit, prepared.Resource, prepared.Nonce, Encoding.UTF8.GetBytes(prepared.Payload));
            request.Headers.Add("X-Gillions-Personal-Contract", PersonalSyncPolicy.Contract);
            request.Options.Set(GillionsHttp.Resendable, true); // Same nonce: Site replays the original receipt.
            Task<HttpResponseMessage>? pending = null;
            await framework.RunOnFrameworkThread(() => {
                RequireDispatch(request, permit); token.ThrowIfCancellationRequested();
                if (!PersonalEnabled(prepared.Resource) || !NativeProduct.TransportOrigin(permit.Origin) || !personalAccepted.Contains(prepared.Resource)) throw new OperationCanceledException();
                if (!coverage && !configuration.PersonalSync.Prepared.Contains(prepared)) throw new OperationCanceledException();
                if (coverage && !CoveragePreparedCurrent(prepared, permit)) throw new OperationCanceledException();
                if (coverage && !PersonalSyncPolicy.HuntCoverageFresh(prepared.Payload, SiteClock.UtcNow, forDispatch: true))
                    return; // Leave time for Site's freshness recheck. The next observation can supersede this one.
                started = Environment.TickCount64;
                if (coverage) HuntSent(uploadId, prepared.Payload);
                pending = personalHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            });
            if (pending is null) {
                await framework.RunOnFrameworkThread(() => huntCoverageSync.DiscardStale(prepared));
                return;
            }
            using var response = await pending;
            // Status controls stop/retry independently of an HTML/empty/broken
            // error body. Only success needs bounded receipt JSON validation.
            var terminal = PersonalSyncPolicy.TerminalStatus((int)response.StatusCode);
            var refusal = await ReadPersonalUploadFailureAsync(response, token);
            string? receiptJson = null;
            var receipt = await PersonalSyncPolicy.ReadReceiptAsync((int)response.StatusCode,
                async () => receiptJson = await SyncResponsePolicy.ReadAsync(response.Content, token));
            await framework.RunOnFrameworkThread(() => {
                var disposition = PersonalSyncPolicy.Disposition(PermitIsCurrent(permit), permit.Cancellation.IsCancellationRequested,
                    featureToken.IsCancellationRequested, PersonalEnabled(prepared.Resource), receipt, terminal);
                if (disposition == PersonalResponseDisposition.Canceled) return;
                if (coverage && disposition == PersonalResponseDisposition.Blocked) {
                    if (refusal is { HuntCoverageNotCurrent: true }) {
                        huntCoverageSync.DiscardStale(prepared);
                        DelayLegacyCoverage(refusal);
                        personalStatus = "Gillions could not use that Hunt sample. Waiting for a fresh observation.";
                        return;
                    }
                    huntCoverageSync.Block(prepared, (int)response.StatusCode);
                    SyncFailed(SyncCategory.Hunt, refusal, TimeSpan.Zero);
                    personalStatus = $"Hunt v2: HTTP {(int)response.StatusCode}; unchanged terminal input stopped in RAM. Historical progress and ordinary sync unchanged.";
                    return;
                }
                if (coverage && HuntBillItemSync.NeedsCurrentSample(disposition) && !CoveragePreparedCurrent(prepared, permit)) return;
                if (disposition == PersonalResponseDisposition.Acknowledged) {
                    prepared.Acknowledged = true;
                    if (coverage) {
                        huntFailures = 0; huntNotCurrentTries = 0; huntRetryUtc = DateTime.MinValue; nextHuntUtc = DateTime.MinValue;
                        HuntAcknowledged(uploadId, prepared.Payload, receiptJson, (int)response.StatusCode, started);
                    } else {
                        personalRetryUtc = DateTime.MinValue;
                        PrivateRetry(prepared.Resource).Clear();
                        SyncSucceeded(prepared.Resource == "hunt_bills" ? SyncCategory.Hunt : SyncCategory.Submarine);
                    }
                    nextPersonalUtc = DateTime.MinValue; // Drain a newer semantic successor immediately after this receipt.
                    personalStatus = coverage ? "Hunt v2 receipt accepted: bounded item absence/presence facts only. Historical progress unchanged; exact order/cycle unsupported."
                        : $"{prepared.Resource}: Receipt accepted by Gillions. Positive retained observations only; current ownership/reset/completion claims remain limited.";
                } else if (disposition == PersonalResponseDisposition.Blocked) {
                    prepared.Blocked = true;
                    PrivateRetry(prepared.Resource).Failed(Environment.TickCount64, prepared.PayloadHash, refusal!);
                    SyncFailed(prepared.Resource == "hunt_bills" ? SyncCategory.Hunt : SyncCategory.Submarine, refusal, TimeSpan.FromMinutes(5));
                    personalStatus = $"Gillions paused {prepared.Resource}. HTTP {refusal!.Status} ({refusal.Code}).";
                } else {
                    if (coverage) DelayLegacyCoverage(refusal ?? new InvalidOperationException("Invalid private sync receipt."));
                    else PrivateFailed(prepared, refusal ?? new InvalidOperationException("Invalid private sync receipt."));
                    personalStatus = $"{prepared.Resource} will retry.";
                }
                if (!coverage) RequestConfigurationSave();
            });
        } catch (Exception error) {
            if (!disposed) await framework.RunOnFrameworkThread(() => {
                if (!PermitIsCurrent(permit) || featureToken.IsCancellationRequested || permit.Cancellation.IsCancellationRequested) return;
                if (error is NullReferenceException) backgroundObservation.Report(coverage ? "Hunt coverage upload" : "private upload", error);
                if (coverage) DelayLegacyCoverage(error);
                else PrivateFailed(prepared, error);
                personalStatus = $"{prepared.Resource} will retry.";
            });
        } finally {
            if (!disposed) await framework.RunOnFrameworkThread(() => { if (coverage) huntInFlight = false; else personalInFlight = false; });
        }
    }
#endif
    private async Task CommitAsync(SyncRequestPermit permit, Action<OwnedCharacterState> change) {
        if (disposed) throw new OperationCanceledException();
        await framework.RunOnFrameworkThread(() => { RequirePermit(permit); change(CurrentState); });
    }
    private static string OperationFailureMessage(Exception error) => SyncErrorPolicy.Message(error);

    private async Task<GillionsHttpException?> ReadPersonalUploadFailureAsync(HttpResponseMessage response, CancellationToken token) {
        if (response.IsSuccessStatusCode) return null;
        // 0.0.121 item 2: one line with the code and the Site's filtered text, instead of the bare code.
        var failure = await SyncResponsePolicy.ReadFailureAsync(response, token);
        if (refusalLines.Allow(failure, Environment.TickCount64) is { } line) log.Information("{Line}", line);
        return failure;
    }

    private void MaintainTransientState(DateTime now) {
        if (now < nextTransientMaintenanceUtc) return;
        nextTransientMaintenanceUtc = now.AddSeconds(1);
        TransientEvidencePolicy.Prune(recentGilLedgerLogs, now, TimeSpan.FromSeconds(5), entry => entry.ObservedAtUtc);
        TransientEvidencePolicy.Prune(recentGilLedgerChat, now, TimeSpan.FromSeconds(5), entry => entry.ObservedAtUtc);
        TransientEvidencePolicy.Prune(recentRetainerWithdrawals, now, TimeSpan.FromSeconds(5), entry => entry.ObservedAtUtc);
        TransientEvidencePolicy.Prune(emittedRetainerChatEvidence, now, TimeSpan.FromSeconds(5), entry => entry);
        if (activeOwnedState is not null) NativeInventoryCollector.MaintainTransientState(now);
    }
    private bool CanCaptureLedgerEvidence() {
        if (disposed || !framework.IsInFrameworkUpdateThread || !clientState.IsLoggedIn || !configuration.AutomaticSync || !HasPairedSession) return false;
        RefreshSessionContext();
        return activeOwnedState is not null && !configuration.CoverageGap.Paused;
    }

    private bool CaptureRetainerResult(OwnedCharacterState state, out string status) {
        if (configuration.CoverageGap.Paused) { status = "recording_paused"; return false; }
        var result = DirectGameSnapshotCollector.ReadChangedRetainerResult(state.RetainerState, SiteClock.UtcNow, out status);
        if (result is null) return false;
        var checkpoint = new DurableEvidenceCheckpoint(state);
        var changed = RetainerVentureSnapshotPolicy.AddPendingResult(state.RetainerState, result);
        if (changed && !evidenceBudget.AcceptOrRestore(configuration.OwnedCharacters.Values, checkpoint, configuration.CoverageGap, SiteClock.UtcNow)) {
            RequestConfigurationSave(); return false;
        }
        return changed;
    }
    private void CaptureOwnedGilLedgerChange() {
        var state = CurrentState;
        if (configuration.CoverageGap.Paused) {
            lastObservedGil = NativeInventoryCollector.ReadGil();
            var balance = DirectGameSnapshotCollector.ReadActiveRetainerGil();
            lastObservedRetainerId = balance?.RetainerId; lastObservedRetainerGil = balance?.Gil;
            gilLedgerDirty = false;
            gilBurst.Clear(SiteClock.UtcNow);
            return;
        }
        var checkpoint = new DurableEvidenceCheckpoint(state);
        CaptureGilLedgerChange();
        if (!evidenceBudget.AcceptOrRestore(configuration.OwnedCharacters.Values, checkpoint, configuration.CoverageGap, SiteClock.UtcNow)) {
            // Keep observing balances while paused; no fabricated catch-up delta.
            pendingRetainerBalance = null; recentRetainerWithdrawals.Clear();
            RequestConfigurationSave();
        }
    }
    private void AfterAcknowledgedDrain(int retiredRecords) {
        if (retiredRecords > 0 && evidenceBudget.ResumeAfterDrain(configuration.OwnedCharacters.Values, configuration.CoverageGap, SiteClock.UtcNow)) {
            // Backpressure affected every partition, including retainers not currently loaded.
            // Persist invalidation alongside recovery; keep historical values and pending evidence intact.
            foreach (var state in configuration.OwnedCharacters.Values) {
                state.RetainerGilBalances ??= new(StringComparer.Ordinal);
                state.RetainerGilBaselinesNeedingRefresh ??= new(StringComparer.Ordinal);
                state.RetainerGilBaselinesNeedingRefresh.UnionWith(state.RetainerGilBalances.Keys);
            }
            ClearTransientState(); DirectGameSnapshotCollector.ResetResultView();
        }
        // Retired evidence must persist now. A hash/timestamp-only acknowledgement
        // is freshness: losing it re-sends identical data, so it saves on the slow cadence.
        if (retiredRecords > 0) RequestConfigurationSave(); else savePolicy.Refresh();
    }

    private HttpRequestMessage Request(string path, SyncRequestPermit permit, object body) {
        if (!NativeProduct.RequestOrigin(permit.Origin)) throw new InvalidOperationException("Unsupported destination for this Game Sync channel.");
        var request = new HttpRequestMessage(HttpMethod.Post, permit.Origin + path) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", permit.Token);
        request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
        return request;
    }

    private HttpRequestMessage SnapshotRequest(string path, SyncRequestPermit permit, string resourceType, string nonce, byte[] payloadUtf8) {
        if (!NativeProduct.RequestOrigin(permit.Origin)) throw new InvalidOperationException("Unsupported destination for this Game Sync channel.");
        var buffer = new ArrayBufferWriter<byte>(payloadUtf8.Length + 256);
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WriteString("resourceType", resourceType);
            writer.WriteString("nonce", nonce);
            writer.WritePropertyName("payload");
            writer.WriteRawValue(payloadUtf8);
            writer.WriteEndObject();
        }
        var content = new ByteArrayContent(buffer.WrittenSpan.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        var request = new HttpRequestMessage(HttpMethod.Post, permit.Origin + path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", permit.Token);
        request.Headers.UserAgent.ParseAdd($"{RetainerClient.ProductName}/{PluginVersion}");
        return request;
    }

    private static bool IsAccountAccessBlocked(string code) => code is "TRIAL_EXPIRED" or "ACCOUNT_DISABLED";

    private static Task EnsureSuccessfulResponse(HttpResponseMessage response, CancellationToken cancellation = default) =>
        SyncResponsePolicy.EnsureSuccessfulAsync(response, cancellation);

    private PreparedSnapshot PrepareSnapshot(GameSnapshot snapshot, bool recordDiagnostics) {
        var stopwatch = Stopwatch.StartNew();
        var payloadUtf8 = JsonSerializer.SerializeToUtf8Bytes(snapshot.Payload);
        using var document = JsonDocument.Parse(payloadUtf8);
        var payloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalizeJson(document.RootElement))));
        var inventoryComponents = snapshot.ResourceType == "inventory" ? GetInventoryComponentHashes(document.RootElement) : null;
        var description = recordDiagnostics ? DescribePayload(document.RootElement, payloadUtf8.Length) : "";
        var inventoryDelta = ".";
        stopwatch.Stop();
        return new PreparedSnapshot(snapshot.ResourceType, payloadUtf8, payloadHash, inventoryComponents, description, inventoryDelta, stopwatch.Elapsed.TotalMilliseconds,
            snapshot.ResourceType == "retainer_ventures"
                ? document.RootElement.GetProperty("resultEvents").EnumerateArray().ToDictionary(entry => entry.GetProperty("eventId").GetString()!, entry => entry.GetProperty("payloadFingerprint").GetString()!, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal),
            snapshot.ResourceType == "glamour_plates" && document.RootElement.TryGetProperty("plates", out var plates)
                && plates.ValueKind == JsonValueKind.Array && plates.GetArrayLength() == 0,
            snapshot.ResourceType == RetainerClientPolicy.ResourceType ? RetainerUploadPolicy.SemanticHash(document.RootElement) : null);
    }

    private static Dictionary<string, string> GetInventoryComponentHashes(JsonElement root) {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in new[] { "items", "armoireItems", "armoireObserved", "retainerListings", "retainerListingsObserved" }) if (root.TryGetProperty(name, out var value)) result[name] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalizeJson(value))));
        return result;
    }

    private static string CanonicalizeJson(JsonElement element) => element.ValueKind switch {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal).Select(property => JsonSerializer.Serialize(property.Name) + ":" + CanonicalizeJson(property.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(CanonicalizeJson).OrderBy(value => value, StringComparer.Ordinal)) + "]",
        JsonValueKind.String => JsonSerializer.Serialize(element.GetString()), JsonValueKind.Number => element.GetRawText(), JsonValueKind.True => "true", JsonValueKind.False => "false", JsonValueKind.Null => "null", _ => element.GetRawText(),
    };

    private bool IsDiagnosticRecording {
        get {
#if GILLIONS_TEST_BUILD
            return true;
#else
            return SiteClock.UtcNow < diagnosticRecordingUntilUtc;
#endif
        }
    }

    internal static string NativeCollectionSummary(string scope, int ticks, double totalMilliseconds, double maxMilliseconds) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Native collection [{scope}]: {ticks} {(ticks == 1 ? "tick" : "ticks")}, {totalMilliseconds:N2} ms total, max {maxMilliseconds:N2} ms on framework thread.");

    // Through Dalamud's own window wrapper.
    private bool SaddlebagOnScreen() => OnScreen(SaddlebagWindow);
    private bool retainerListShown;
    private bool OnScreen(string name) {
        var window = saddlebagWindowGui.GetAddonByName(name, 1);
        return !window.IsNull && window.IsVisible;
    }

    private unsafe bool SaddlebagWindowShown() {
        var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)saddlebagWindowGui.GetAddonByName(SaddlebagWindow, 1).Address;
        return addon != null && addon->IsVisible;
    }

    // Testing 0.0.129.8 (diagnostics only): a change of parts of one window in this login (the login load measure; each
    // part's first three changes).
    private void RecordLoginChange(LoginWindow window, (string Name, bool On)[] flags) {
        RecordDiagnostic("Login load measure, a change of " + window.Title + ": " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");
        JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.LoginFlags) {
            Route = new JournalLoginFlags(flags.Where(flag => flag.On).Select(flag => flag.Name).ToArray(), flags.Where(flag => !flag.On).Select(flag => flag.Name).ToArray()),
        });
    }

    // Testing 0.0.129.8: a login on a runtime the measure doesn't run on, once, so that its silence is no
    // "nothing seen".
    private void RecordLoginMeasureOff() {
        RecordDiagnostic("Login load measure: off, this game version isn't checked for the plates or Shared FATEs.");
        JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.LoginFlags) {
            Route = new JournalLoginFlags([NativeLoginLoads.Off], []),
        });
    }

    // Testing 0.0.129.8: the login flags, in the diagnostic log and in the sync log export (fixed names, on or off).
    private void RecordLoginFlags((string Name, bool On)[] native, bool fateSetSendable) {
        var flags = native.Concat(NativeLoginLoads.StartFlags(fateSetSendable)).ToArray();
        RecordDiagnostic("Login flags at a character's first frame: " + string.Join(", ", flags.Select(flag => flag.Name + "=" + (flag.On ? "on" : "off"))) + ".");
        JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.LoginFlags) {
            Route = new JournalLoginFlags(flags.Where(flag => flag.On).Select(flag => flag.Name).ToArray(), flags.Where(flag => !flag.On).Select(flag => flag.Name).ToArray()),
        });
    }

    private void RecordDiagnostic(string message) {
        if (!IsDiagnosticRecording) return;
        var line = $"{SiteClock.LocalNow:HH:mm:ss} {message}";
        lock (diagnosticsLock) {
            diagnostics.Insert(0, line);
            if (diagnostics.Count > 40) diagnostics.RemoveRange(40, diagnostics.Count - 40);
        }
        log.Information("[Gillions diagnostics] {Message}", message);
    }

    private static string DescribePayload(JsonElement root, int bytes) {
        var parts = new List<string> { $"{bytes:N0} B" };
        foreach (var name in new[] { "items", "armoireItems", "glamourDresserItems", "retainerListings", "retainerBags", "ids", "completedQuestIds", "alliedSocieties", "tabs", "cards", "minions", "mounts", "bardings", "emotes", "orchestrions", "fashions", "blueMageSpells", "sightseeingLogIds", "aetherCurrentIds", "portraitBackgrounds", "portraitConditions", "portraitDecorations", "portraitFacials", "portraitFrames", "portraitPoses", "masterRecipeBookIds", "folkloreBookIds", "jobs", "craftingRecipeIds", "gatheringLogIds", "facewearGlassesIds", "hairstyleUnlockLinks", "outfitSetIds" }) {
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array) parts.Add($"{name}={value.GetArrayLength()}");
        }
        if (root.TryGetProperty("eligibleCount", out var eligible) && eligible.TryGetInt32(out var eligibleCount)) parts.Add($"eligible={eligibleCount}");
        if (root.TryGetProperty("verifiedCount", out var verified) && verified.TryGetInt32(out var verifiedCount)) parts.Add($"verified={verifiedCount}");
        if (root.TryGetProperty("excludedByIdRangeCount", out var excluded) && excluded.TryGetInt32(out var excludedCount)) parts.Add($"excludedByIdRange={excludedCount}");
        if (root.TryGetProperty("ready", out var ready) && ready.ValueKind is JsonValueKind.True or JsonValueKind.False) parts.Add($"ready={ready.GetBoolean()}");
        if (root.TryGetProperty("armoireObserved", out var armoireObserved) && armoireObserved.ValueKind is JsonValueKind.True or JsonValueKind.False) parts.Add($"armoireObserved={armoireObserved.GetBoolean()}");
        if (root.TryGetProperty("glamourDresserObserved", out var dresserObserved) && dresserObserved.ValueKind is JsonValueKind.True or JsonValueKind.False) parts.Add($"glamourDresserObserved={dresserObserved.GetBoolean()}");
        return string.Join(", ", parts);
    }

    public void Dispose() {
        if (disposed) return;
        disposing = true; // Read first by the breaker: an ObjectDisposedException from here on never counts.
        StopPreJit();
        if (disconnectAttempt is { } attempt) {
            FinishDisconnect(revoked: false);
            attempt.Cancel();
        }
        framework.Update -= OnFrameworkUpdate;
        huntLocal.Dispose();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
#if GILLIONS_TEST_BUILD
        beastmasterLocal.Dispose();
        dashboardLocal.Dispose();
        UnwatchSaddlebagOpen();
        housingStorageLocal.Dispose();
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        desynthesisSource.Dispose();
        gcMissionsLocal.Dispose();
#endif
        submarineLocal.Dispose();
        fateSender.Dispose();
        fateLocal.Invalidated -= InvalidateFateSender;
        fateLocal.Dispose();
        travelLocal.Invalidated -= ClearTravelPending;
        travelLocal.Dispose();
        huntMapCancellation.Cancel(); huntMapCancellation.Dispose();
        marketSource.Dispose(); marketContributor.Dispose(); marketHttp.Dispose();
#endif
        // Unload drains the latest checkpoint before returning. Worker I/O
        // never calls back into the framework.
        // #1349: a pending timestamp-only checkpoint is saved too; the five-minute freshness spacing does not apply.
        try { FlushConfigurationSave(force: savePolicy.ShouldSaveAtUnload(), urgent: true).GetAwaiter().GetResult(); }
        catch (Exception) {
            try { FlushConfigurationSave(force: true, urgent: true).GetAwaiter().GetResult(); }
            catch (Exception error) { log.Warning("Gillions settings could not be saved on unload ({Type}).", error.GetType().Name); }
        }
        disposed = true; requestLifetime.Dispose(); ClearTransientState();
        journal?.Dispose(); // Drains queued journal lines (bounded to 200 ms).
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        appearanceCancellation.Cancel();appearanceCancellation.Dispose();appearanceQueue.Clear();
        ResetDesynthesis();
#endif
        clientState.Login -= OnLogin; clientState.Logout -= OnLogout;
        chatGui.ChatMessage -= OnChatMessage;
        chatGui.LogMessage -= OnLogMessage;
        gameInventory.InventoryChangedRaw -= OnInventoryChangedRaw;
        unlockState.Unlock -= OnProgressionUnlock;
        clientState.LevelChanged -= OnLevelChanged;
        clientState.ClassJobChanged -= OnClassJobChanged;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        foreach (var cancellation in personalCancellation.Values) { cancellation.Cancel(); cancellation.Dispose(); }
        personalCancellation.Clear(); personalHttp.Dispose();
#endif
        pluginInterface.UiBuilder.Draw -= DrawSettings;
        pluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        pluginInterface.UiBuilder.OpenMainUi -= OpenMain;
        pillFont?.Dispose();
        publicUi.Dispose();
        commands.RemoveHandler(CommandName);
        partyFinderContributor.Dispose();
        partyFinderHttp.Dispose();
        http.Dispose();
    }
}

internal sealed record PreparedSnapshot(
    string ResourceType,
    byte[] PayloadUtf8,
    string PayloadHash,
    Dictionary<string, string>? InventoryComponentHashes,
    string Description,
    string InventoryDelta,
    double PreparationMilliseconds,
    IReadOnlyDictionary<string, string> SentResultFingerprints,
    bool AllowEmptySnapshotReceipt,
    string? SemanticHash = null);

// A sync that never began (already running, not ready); not a connection failure.
internal sealed class SyncNotStartedException(string message) : OperationCanceledException(message);
internal sealed record CapturedSnapshotBatch(string CharacterName, string CharacterWorld, SyncRequestPermit Permit,
    GameSnapshot[] Snapshots, GilLedgerEvent[] GilEvents, string GilSessionId, Dictionary<string, string> PayloadHashes,
    Dictionary<string, string> InventoryHashes, bool RecordDiagnostics, uint[] EarnedAchievements);

[Newtonsoft.Json.JsonConverter(typeof(LegacyPlanConfigurationConverter))]
public sealed partial class PluginConfiguration : IPluginConfiguration {
    public Dictionary<string,AppearanceChoice> CharacterAppearanceChoices { get; set; } = new();
    public bool ShowHuntProgress { get; set; }
    // #1666: the version whose update notes were last shown or skipped; "" before #1666.
    public string LastNotesVersion { get; set; } = "";
    public bool LockHuntProgressPosition { get; set; }
    public bool OnboardingCompleted { get; set; }
    // 0.0.127 (design v9.1 section 3): the one-time 600×460 fit of the one Gillions window, and the last page used.
    public bool UiV2Sized { get; set; }
    public int LastPage { get; set; }
    public HuntBillRetention HuntBills { get; set; } = new();
    // Hunt sync hotfix: acked counts and the grant hash only (see HuntSyncOutbox).
    public HuntSyncOutbox HuntSyncOutbox { get; set; } = new();
    // Per-install random salt for the journal's 8-hex character hash; never exported.
    public string SyncJournalSalt { get; set; } = "";
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    public SubmarineVoyageRetention SubmarineVoyages { get; set; } = new();
#if GILLIONS_TEST_BUILD
    public DashboardRetention DashboardFacts { get; set; } = new();
#endif
    public PersonalSyncState PersonalSync { get; set; } = new();
    public bool SyncPersonalHunts { get; set; }
    public bool SyncPersonalSubmarines { get; set; }
    public bool ShareHuntRoutingLocation { get; set; }
    public bool ContributeObservedMarketData { get; set; } = true;
    // Enrollment stop only, never market payload or reporter identity.
    public string GillionsMarketBlockedGeneration { get; set; } = "";
#endif
    public int Version { get; set; } = 1;
    public PairedSession? ActiveSession { get; set; }
    public bool PairingRequired { get; set; }
    public Dictionary<string, OwnedCharacterState> OwnedCharacters { get; set; } = new(StringComparer.Ordinal);
    public EvidenceCoverageGap CoverageGap { get; set; } = new();
    public string ServerUrl { get; set; } = GillionsEndpoints.DefaultServerUrl;
    public string PairingDestinationVersion { get; set; } = "";
    public string PairingDestinationNotice { get; set; } = "";
    public string PairingCode { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public bool AutomaticSync { get; set; } = true;
    public bool EnableItemLinkRequests { get; set; } = true;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    public bool EnableMapFlagRequests { get; set; } = true;
    public bool EnablePartyFinderLinkRequests { get; set; }
    public bool AutomaticallyShowHuntMap { get; set; }
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    public bool TrackedFateAlerts { get; set; } = true;
    public bool TrackedFateAlertSound { get; set; } = true;
    public int TrackedFateChatTab { get; set; }
    public bool UseSonarChatMessages { get; set; }
    // #1479: leave hunt targets that only appear in a FATE out of the route; off by default.
    public bool SkipHuntFateTargets { get; set; }
    // 0.0.123 (design v3): no "Route planner" setting. A HuntRouteInGame value saved by 0.0.122 is not read, and the next
    // configuration save drops it, with no message.
#endif
    public bool EnablePartyFinderContributions { get; set; } = false;
    public bool EnableGillionsPartyFinderContributions { get; set; } = false;
    // Non-secret enrollment metadata only; no listing, response, or credential.
    public string GillionsPartyFinderBlockedGeneration { get; set; } = "";
    public bool EnableAutoRetainerVenturePlans { get; set; } = false;
    // Legacy records are inert JSON so unknown or malformed members survive
    // Dalamud's normal config load/save without retaining executable plan types.
    [Newtonsoft.Json.JsonConverter(typeof(LegacyPlanDataConverter))]
    public Newtonsoft.Json.Linq.JToken? AutoRetainerVenturePlanBackups { get; set; } = new Newtonsoft.Json.Linq.JObject();
    [Newtonsoft.Json.JsonConverter(typeof(LegacyPlanDataConverter))]
    public Newtonsoft.Json.Linq.JToken? AutoRetainerPlanOwnershipStates { get; set; } = new Newtonsoft.Json.Linq.JObject();
    public Dictionary<string, string> LastPayloadHashes { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> LastInventoryComponentHashes { get; set; } = new(StringComparer.Ordinal);
    public DateTime? LastSyncUtc { get; set; }
    public string SyncBlockedCode { get; set; } = "";
    public string SyncBlockedMessage { get; set; } = "";
    // Whether automatic sync was on when the account block turned it off; false for a block saved by an
    // older plugin, so automatic sync is never turned on without a record.
    public bool SyncBlockedAutomaticWasOn { get; set; }
    public string LastReadChangelogVersion { get; set; } = "";
    public string GilLedgerSessionId { get; set; } = Guid.NewGuid().ToString("N");
    public List<GilLedgerEvent> PendingGilLedgerEvents { get; set; } = [];
    public List<GilLedgerEvent> PendingRetainerGilReceipts { get; set; } = [];
    public List<GilLedgerEvent> PendingRetainerGilDeposits { get; set; } = [];
    public List<PendingRetainerSale> PendingRetainerSales { get; set; } = [];
    public Dictionary<string, long> RetainerGilBalances { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, RetainerVentureLocalState> RetainerVentureStates { get; set; } = new(StringComparer.Ordinal);
    // Retained only so upgrading from 1.0.25 never assigns an unscoped legacy
    // observation to the wrong character. Phase 3 reads only the partitioned map.
    public RetainerVentureLocalState RetainerVentureState { get; set; } = new();
    public bool UseCompiledDefaultServerUrl(string compiledDefault) {
        if (!PublicUrlConfiguration.TryUseCompiledDefault(ServerUrl, compiledDefault, out var serverUrl)) return false;
        ServerUrl = serverUrl;
        return true;
    }
    internal bool ApplyPairingDestinationForVersion(string version, bool testing, bool installedOrUpdated) {
        if (testing || !installedOrUpdated && PairingDestinationVersion == version) return false;
        PairingDestinationVersion = version;
        if (ServerUrl != PublicUrlConfiguration.StableDestination) {
            PairingDestinationNotice = PublicUrlConfiguration.DestinationLabel(ServerUrl);
            ServerUrl = PublicUrlConfiguration.StableDestination;
        }
        return true;
    }
    public void Save(IDalamudPluginInterface pluginInterface) => pluginInterface.SavePluginConfig(this);
}

public sealed record EnrollmentResponse(bool ok, string device_id, string token);
public sealed record GameSnapshot(string ResourceType, object Payload, string[]? AcknowledgedEventIds = null);
internal sealed record RetainerWithdrawalObservation(DateTime ObservedAtUtc, long Amount, string RetainerId, string RetainerName);
