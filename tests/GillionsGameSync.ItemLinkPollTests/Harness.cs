using System.Net;
using System.Net.Http;
using System.Text.Json;
namespace GillionsGameSync;

// 0.0.126.1 item 1: the real item-link poll (Plugin.PollItemLinkRequestsAsync) and the real sync-reliability
// glue (SyncFailed, SyncSucceeded, ContactProven, ClearTransportWaits) with the real ContactMonitor, BehindTracker and
// SyncHealth. All I/O is in-process synthetic data: no sockets, Dalamud, game or live settings.
internal sealed class PollHandler : HttpMessageHandler {
    internal Exception? Throw;
    internal HttpStatusCode Status = HttpStatusCode.OK;
    internal string Body = """{"ok":true,"request":null}""";
    internal int Calls;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        token.ThrowIfCancellationRequested(); Calls++;
        if (Throw is { } thrown) return Task.FromException<HttpResponseMessage>(thrown);
        return Task.FromResult(new HttpResponseMessage(Status) { RequestMessage = request, Content = new StringContent(Body) });
    }
}
internal sealed class ImmediateFramework {
    internal Task RunOnFrameworkThread(Action action) { action(); return Task.CompletedTask; }
    internal Task<T> RunOnFrameworkThread<T>(Func<T> func) => Task.FromResult(func());
}
internal enum SyncRequestMode { ItemLink }
internal sealed class SyncRequestPermit { internal CancellationToken Cancellation; internal string Origin = "https://test.gillions.app"; }
internal sealed class StubLog { internal void Debug(string s, params object[] a) { } internal void Information(string s, params object[] a) { } }
internal sealed class StubChat { internal void Print(object message, string name) { } }
internal sealed class StubRetry { internal bool ClearTransportWait() => false; internal bool ClearTransportWait(long now) => false; }
internal sealed class StubInventory { internal void Requeue(DateTime now, TimeSpan wait) { } }
internal sealed class StubEarned { internal void At(DateTime due) { } }
internal sealed class StubRetainerState { internal List<int> PendingResultEvents = []; }
internal sealed class StubOwned { internal List<int> PendingGilLedgerEvents = []; internal StubRetainerState RetainerState = new(); }
internal sealed class StubClock { internal DateTime UtcNow => DateTime.UtcNow; }
internal static class MapFlagPolicy { internal const string RequestType = "map_flag"; internal static object PollBody(string v, bool i, bool p, bool m) => new { }; }
internal static class PartyFinderLinkPolicy {
    internal const string RequestType = "party_finder";
    internal static object Parse(JsonElement e) => new();
    internal static bool Valid(object r, DateTime now) => false;
}
internal static class NativePartyFinderLinkFactory { internal static object Create(object r) => new(); }
internal sealed class StubPartyFinderProcessor {
    internal Task<string> ProcessAsync(object r, Func<DateTime> now, Func<bool> live, Func<object, Task<bool>> consume, Func<object, Task> print) => Task.FromResult("none");
}
internal sealed class ItemLinkRequestProcessor {
    internal int Calls;
    internal Task<ItemLinkDeliveryResult> ProcessAsync(ItemLinkRequest? request, DateTime now, Func<long, Task<string?>> resolve,
        Func<ItemLinkRequest, Task<bool>> consume, Func<string, Task> print) { Calls++; return Task.FromResult(ItemLinkDeliveryResult.InvalidRequest); }
}
internal sealed class StubConfiguration { internal bool EnablePartyFinderLinkRequests; }

public sealed partial class Plugin : IDisposable {
    private readonly ImmediateFramework framework = new();
    private readonly StubEarned earnedAchievements = new(); // #1968: its own rules are tested in the ItemLink fixtures
    private bool EarnedAchievementsWaiting => false;
    private readonly StubConfiguration configuration = new();
    private readonly StubLog log = new();
    private readonly StubChat chatGui = new();
    private bool disposed, itemLinkPollInFlight;
    private readonly ItemLinkRequestProcessor itemLinkRequestProcessor = new();
    private readonly StubPartyFinderProcessor partyFinderLinkProcessor = new();
    private string partyFinderLinkStatus = "";
    private readonly HttpClient http;
    internal readonly PollHandler Handler = new();
    private static readonly string PluginVersion = "0.0.0.0";
    private bool itemLinkRefusalPause;
    private readonly SyncRequestPermit currentPermit = new();
    private SyncRequestPermit CapturePermit(SyncRequestMode mode) => currentPermit;
    private bool PermitIsCurrent(SyncRequestPermit p) => !disposed;
    private void RequirePermit(SyncRequestPermit p) { if (!PermitIsCurrent(p)) throw new OperationCanceledException(); }
    private Task CommitAsync(SyncRequestPermit p, Action<object> change) { RequirePermit(p); change(this); return Task.CompletedTask; }
    private bool PartyFinderLinksPermitted(SyncRequestPermit p) => false;
    private bool MapFlagPermitted(SyncRequestPermit p) => false;
    private bool ItemLinksEnabled => true;
    private HttpRequestMessage Request(string path, SyncRequestPermit p, object body) => new(HttpMethod.Post, p.Origin + path) { Content = new StringContent("{}") };
    private Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, SyncRequestPermit permit) => http.SendAsync(request, permit.Cancellation);
    private Task<HttpResponseMessage> SendNativePartyFinderAsync(HttpRequestMessage request, SyncRequestPermit permit, bool sharedPoll = false) => SendAsync(request, permit);
    private static StubClock CommandResponseClock(HttpResponseMessage r, SyncRequestPermit p, TimeSpan t) => new();
    private Task EnsureSuccessfulResponse(HttpResponseMessage r, CancellationToken t) { r.EnsureSuccessStatusCode(); return Task.CompletedTask; }
    private Task ProcessMapFlagAsync(SyncRequestPermit p, JsonElement e, StubClock c) => Task.CompletedTask;
    private Task<bool> ConsumePartyFinderLinkAsync(SyncRequestPermit p, object r, StubClock c) => Task.FromResult(false);
    private Task<string?> ResolveItemNameAsync(long id, SyncRequestPermit p) => Task.FromResult<string?>(null);
    private Task<bool> ConsumeItemLinkRequestAsync(SyncRequestPermit p, ItemLinkRequest r, StubClock c) => Task.FromResult(false);
    private void RecordDiagnostic(string s) { }

    // The sync-reliability state the real glue reads (PluginSyncReliability.cs fields).
    private readonly ContactMonitor contact = new();
    private readonly BehindTracker behind = new();
    private readonly SyncHealth health = new();
    private readonly TransportBackoff presenceBackoff = new(), ordinaryBackoff = new(), huntMapBackoff = new(), itemLinkBackoff = new();
    private readonly WebsiteCommandPollClock websiteItemPoll = new(), huntMapPoll = new();
    private readonly RefusalLineGate refusalLines = new();
    private readonly FeatureIsolation Isolation = new();
    private readonly Dictionary<string, StubRetry> privateRetries = new(StringComparer.Ordinal);
    private readonly StubRetry travelRetries = new(), fateSender = new(), huntSplitRetry = new();
    private readonly StubInventory inventoryUploads = new();
    private readonly StubOwned? activeOwnedState = new();
    private int presenceFailureCount, huntFailures;
    private bool huntRetryIsTransport, ordinaryTransportWait, ordinaryInventoryWait;
    private DateTime nextRetainerPresenceUtc, huntRetryUtc, nextHuntUtc, nextPersonalUtc, nextGilLedgerUploadUtc, nextRetainerUploadUtc, nextAutomaticSyncUtc;
    private bool ClearOrdinaryTransportWaits() => false;
    internal readonly List<JournalEntry> Entries = [];
    private void JournalAdd(in JournalEntry entry) => Entries.Add(entry);

    internal Plugin() => http = new HttpClient(Handler);
    internal Task Poll() => PollItemLinkRequestsAsync();
    internal void Failed(SyncCategory category, Exception error) => SyncFailed(category, error, TimeSpan.FromSeconds(5));
    internal void Succeeded(SyncCategory category) => SyncSucceeded(category);
    internal bool ContactLost => contact.Lost;
    internal int ItemLinkFailures => itemLinkBackoff.Failures;
    // Whether the link poll may go at now + after, read without taking a turn.
    internal bool PollDueAt(TimeSpan after) {
        var field = typeof(WebsiteCommandPollClock).GetField("nextUtc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return DateTime.UtcNow.Add(after) >= (DateTime)field.GetValue(websiteItemPoll)!;
    }
    internal SyncCategory[] ClearWaits() => ClearTransportWaits();
    internal bool RefusalPause => itemLinkRefusalPause;
    internal int ProcessorCalls => itemLinkRequestProcessor.Calls;
    // The once-a-second reliability tick (TickReliability) at a later clock: the 60 s behind threshold without waiting.
    internal string? BehindLine(long ahead) => behind.Line(Environment.TickCount64 + ahead, _ => null);
    internal void Reported(long ahead) { foreach (var _ in behind.NewlyBehind(Environment.TickCount64 + ahead).ToArray()) { } }
    internal SyncHealthLevel Level(long ahead) => health.Level(contact, behind, Environment.TickCount64 + ahead);
    public void Dispose() { disposed = true; http.Dispose(); }
}
