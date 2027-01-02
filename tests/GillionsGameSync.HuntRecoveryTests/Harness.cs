using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace GillionsGameSync;

// All I/O is in-process synthetic data. No sockets, native SDK or live settings.
internal sealed class FakeHandler : HttpMessageHandler {
    internal int Status=400;
    internal int Calls;
    internal Action? BeforeResponse;
    internal string RejectionBody = "synthetic terminal";
    internal Exception? Throw;
    internal TimeSpan? RetryAfter;
    internal Func<string,(int Status,string Json)>? Answer; // reads the request; otherwise Status and the usual text answer
    internal readonly List<string> Bodies=[];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
        token.ThrowIfCancellationRequested();Calls++;
        if(Throw is {} thrown) throw thrown;
        Bodies.Add(await request.Content!.ReadAsStringAsync(token));
        BeforeResponse?.Invoke();BeforeResponse=null;
        if(Answer?.Invoke(Bodies[^1]) is {} own) return new((HttpStatusCode)own.Status){RequestMessage=request,Content=new StringContent(own.Json)};
        var response=new HttpResponseMessage((HttpStatusCode)Status) { RequestMessage=request,Content=new StringContent(Status is >=200 and <=299
            ? JsonSerializer.Serialize(new {ok=true,snapshotId=Guid.NewGuid(),unchanged=false,receivedAt=DateTime.UtcNow}) : RejectionBody) };
        if(Status is not (>=200 and <=299)&&RetryAfter is {} after)response.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(after);
        return response;
    }
}
internal sealed class ImmediateFramework { internal Task RunOnFrameworkThread(Action action) {action();return Task.CompletedTask;} }
internal sealed class Noop {internal void SetEnabled(bool b){} internal void InvalidateItemLinks(){} internal void RefreshSession(object? o){} internal void ClearSession(){} internal void Clear(){} internal bool Supported=>false; internal void Apply(params object[] a){} internal void Debug(string s,params object[] a){} internal void Information(string s, params object[] a){} internal void Wake(long c){} }
internal static class MarketContributor {internal static bool Compatible(string s)=>false;}
internal static class MapFlagPolicy {internal const string PermissionKey="mapFlags";}
internal static class FateIdleDiscovery {internal static bool PresenceAuthorized(string s)=>false;}
internal static class TravelSyncPolicy {internal const string Capability="travel_context_v1";internal static bool Compatible(string s,string o)=>false;}
// Stable 1.0.31.23: the presence path's capability headers and hooks compile in Stable too; inert stubs.
internal static class AppearancePolicy {internal const string Capability="appearance_v1";}
internal sealed class DesynthesisResultSource; // reads the game's result windows; the cases call the capture themselves
internal sealed class FixtureClient {internal bool IsLoggedIn=true;}
internal sealed class FixturePlayer {internal bool IsLoaded=true;internal ulong ContentId=123;}
internal static class HuntRoutePresence {internal const string Header="x-gillions-hunt-route-capability";internal const string Capabilities="follow,report";internal const string RevisionHeader="x-gillions-hunt-route-revision";}
internal static class HuntFocusState {internal const string Header="X-Synthetic-Focus",Contract="none";}
internal static class HuntMapTransport { internal static CancellationTokenSource Deadline(CancellationToken a,CancellationToken b)=>CancellationTokenSource.CreateLinkedTokenSource(a,b); }
internal sealed class WebsiteResponseClock {internal DateTime UtcNow=>DateTime.UtcNow;}
internal sealed record RetainerPresenceDocument();
public sealed record RetainerClientProfile(string ProductName,bool RequiresExplicitServerProductAcceptance);
internal static class RetainerClientPolicy {internal const int ContractVersion=1;}
internal static class RetainerPresencePolicy {internal static TimeSpan NextSuccessDelay(int n)=>TimeSpan.FromSeconds(15);internal static TimeSpan NextFailureDelay(int n,int j)=>TimeSpan.FromSeconds(30);internal static TimeSpan FailureDelay(int n,int j,TimeSpan? s)=>TimeSpan.FromSeconds(30);internal static string LostLine(string t,int? s)=>"";internal static string RecoveredLine(int n)=>"";}
// 0.0.126.1 A: SyncPersonalHunts is false, as pairing leaves it in Testing (no local switch is shown). It was
// true here, which hid that the 0.0.126.0 hold required it. Legacy-decision cases turn it on themselves.
internal sealed class FixtureConfiguration {
    internal PairedSession? ActiveSession;
    internal bool EnableItemLinkRequests,EnablePartyFinderLinkRequests,AutomaticallyShowHuntMap,ContributeObservedMarketData,ShareHuntRoutingLocation,SyncPersonalHunts,SyncPersonalSubmarines,
        EnableMapFlagRequests,EnableGillionsPartyFinderContributions;
    internal HuntBillRetention HuntBills=new(){LocalRetentionEnabled=false};
    internal SubmarineRetention SubmarineVoyages=new();
    internal PersonalSyncState PersonalSync=new();
    internal HuntSyncOutbox HuntSyncOutbox=new();
    internal int Repairs;
    internal void RepairTimes(ClockChange change,DateTime now)=>Repairs++; // the real one: ConfigurationClockPackagedTests
}
internal static class NativeInventoryCollector;
internal static class GcMissionsStore { internal static void Repair(ClockChange change,DateTime now){} } // as RepairTimes
internal sealed class SubmarineRetention {internal bool LocalRetentionEnabled;}
internal sealed class LocalCoverage {
    internal HuntBillItemCoverage Coverage=new(); internal HuntBillRetentionPolicy History;
    internal LocalCoverage(HuntBillRetentionPolicy history)=>History=history;
    internal long CoverageEpoch=>Coverage.Epoch;
    internal DateTime RestampBelowUtc;
    internal string? CoveragePayload(string key,DateTime now)=>Coverage.Payload(History,key,now,Stopwatch.GetTimestamp());
    internal void DropHeldIfEnded()=>History.DropHeldIfEnded();
    internal bool HoldAdmitted=>History.HoldAdmitted;
}
public sealed partial class Plugin : IDisposable {
    private FixtureConfiguration configuration=new();
    private readonly SyncRequestLifetime lifetime=new();
    private readonly ImmediateFramework framework=new();
    private readonly BackgroundObservation backgroundObservation=new((name, error)=>throw new Exception(name, error));
    private bool Observe(string component, DateTime now, Action<Plugin, DateTime> tick) => backgroundObservation.Run(component, this, now, tick);
    private readonly Dictionary<string, ResourceRetry> privateRetries=new();
    private readonly Noop marketContributor=new(),partyFinderContributor=new(),travelLocal=new(),travelRetries=new(),huntFocus=new(),fateSender=new(),log=new();
    private bool PartyFinderContributionEnabled=>false;
    private bool MapFlagsEnabled=>false;
    private DateTime? lastPresenceSuccessUtc;
    private static readonly TimeSpan SitePresenceInterval=TimeSpan.FromSeconds(15);
    private readonly Noop requestLifetime=new();
    private readonly HashSet<DateTime> timesAtStart=[];
    private void ClearTravelPending(){}
    private void RequestConfigurationSave(){}
    private void RecordDiagnostic(string s){}
    private bool HasPairedSession=>configuration.ActiveSession is not null;
    private object? activeOwnedState=new();
    private ulong activeRetainerCharacterContentId=123;
    private HuntBillItemSync huntCoverageSync=new();
    private LocalCoverage huntLocal;
    private bool huntCoverageAccepted,disposed,personalInFlight,retainerUploadServerSupported,presenceInFlight,travelAccepted,syncStatusServerSupported,achievementsAddedServerSupported;
    // #1968: the contract is parsed and tested in the ItemLink fixtures, as the section report's.
    private static class EarnedAchievementsPolicy{internal static bool SiteAccepts(string presenceJson)=>presenceJson.Contains("achievements_added_v1",StringComparison.Ordinal);}
    // The section report contract is parsed and tested in the ItemLink fixtures; presence here only needs the call.
    private void ObserveSyncStatusContract(string presenceJson) => syncStatusServerSupported = presenceJson.Contains("sync_status_v1", StringComparison.Ordinal);
    private string marketAcceptedGeneration="",personalStatus="";
    private readonly HashSet<string> personalAccepted=[];
    private readonly Dictionary<string,CancellationTokenSource> personalCancellation=[];
    private int presenceFailureCount;
    private DateTime personalRetryUtc=DateTime.MinValue,nextPersonalUtc=DateTime.MinValue,nextRetainerPresenceUtc,nextHuntFocusPresenceUtc;
    private readonly HttpClient personalHttp;
    internal readonly FakeHandler Handler=new();
    private readonly RetainerClientProfile RetainerClient=new(NativeProduct.Name,true);
    private const string HuntDeferHeader="x-gillions-hunt-defer-capability",TrackedFatesHeader="x-gillions-tracked-fates-capability";
    // Forgejo #1615: the real desynthesis queue and sender (PluginDesynthesis.cs), as the game's result windows and the framework use them.
    private readonly FixtureClient clientState=new();
    private readonly FixturePlayer playerState=new();
    private SyncRequestPermit CapturePermit(SyncRequestMode mode)=>Permit();
    internal bool Desynth(uint item)=>AuthorizeDesynthesisCapture()&&desynthesisQueue.Capture(item,null,SiteClock.UtcNow,[new(2,1)]);
    // The clock can't be moved in a test, so the time of the results set aside is.
    internal int DesynthAside=>((System.Collections.ICollection)DesynthField("aside").GetValue(desynthesisQueue)!).Count;
    internal long DesynthAsideWait=>(long)DesynthField("asideUntil").GetValue(desynthesisQueue)!-Environment.TickCount64;
    internal void DesynthAsideDue()=>DesynthField("asideUntil").SetValue(desynthesisQueue,0L);
    private static System.Reflection.FieldInfo DesynthField(string name)=>typeof(DesynthesisQueue).GetField(name,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
    internal int DesynthWaiting=>((System.Collections.ICollection)typeof(DesynthesisQueue).GetField("pending",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(desynthesisQueue)!).Count;
    internal async Task DesynthTick() {
        nextDesynthesisSend=0;TickDesynthesis();
        for(var i=0;i<500&&desynthesisFlight is {IsCancellationRequested:false};i++)await Task.Delay(10);
        if(desynthesisFlight is {IsCancellationRequested:false})throw new Exception("the desynthesis send did not end");
    }
    internal void DesynthRetryNow()=>desynthesisRetry.Clear();
    internal void Logout() {clientState.IsLoggedIn=false;TickDesynthesis();clientState.IsLoggedIn=true;}
    private long? HuntRoutePresenceRevision=>null;
    private void ApplySharingStatus(string json,SyncRequestPermit permit){}
    private void PauseAppearance(){}
    private void ApplyHuntAwareness(string json,uint world){}
    private void SuspendHuntAwareness(){}
    private void ApplyHuntRoutePresence(string json){}
    private void ResetHuntSplit(){}
    private string nextPresence="";
    private string responseOrigin="https://gillions.app";
    private bool HuntFocusEligible()=>false;
    // 0.0.121 item 2: the refused-upload line gate ReadPersonalUploadFailureAsync writes through.
    private readonly RefusalLineGate refusalLines=new();
    // Hunt sync hotfix boundary: journal/contact hooks are recorded, not written.
    private readonly TransportBackoff presenceBackoff=new();
    private bool huntInFlight,huntRetryIsTransport,huntRetryLogged;
    private int huntFailures,huntNotCurrentTries,huntAttempts;
    private DateTime huntRetryUtc,nextHuntUtc;
    internal readonly List<string> Reliability=[];
    internal DateTime HuntRetryUtc=>huntRetryUtc;
    internal bool HuntInFlight=>huntInFlight;
    private SyncFailureKind SyncFailed(SyncCategory c,Exception? e,TimeSpan w){Reliability.Add($"failed:{c}:{TransportRetryPolicy.Reason(e)}:{Math.Round(w.TotalSeconds)}");return TransportRetryPolicy.Classify(e);}
    private void SyncSucceeded(SyncCategory c){Reliability.Add($"ok:{c}");contact.Lost=false;}
    private void ForgetSyncCategory(SyncCategory c)=>Reliability.Add($"forget:{c}");
    private void ReportSelfCheck(bool? ok,Exception? e,int? ms)=>Reliability.Add($"selfcheck:{ok}:{(e is null ? JournalReason.None : TransportRetryPolicy.Reason(e))}");
    private void HuntSent(string id,string payload)=>Reliability.Add("sent:"+id);
    private void HuntAcknowledged(string id,string payload,string? receipt,int status,long started){Reliability.Add("acked:"+id);huntRetryLogged=false;huntAttempts=0;SyncSucceeded(SyncCategory.Hunt);}
    private string huntGrantHash="";
    private bool huntReadForced,huntStartedLogged;
    private readonly HuntKillLedger huntKills=new();
    private bool HuntFocusActive(DateTime now)=>false;
    private WebsiteResponseClock CommandResponseClock(HttpResponseMessage r,SyncRequestPermit p,TimeSpan t)=>new();
    private void ClearConnectionFailure(bool presence){}
    // 0.0.126 B1: contact is lost only after a transport failure is seen (ContactMonitor.Fail), as in the plugin.
    private void ObserveConnectionFailure(Exception e){if(TransportRetryPolicy.IsNetwork(e))contact.Lost=true;}
    private sealed class HarnessContact{internal bool Lost;}
    private readonly HarnessContact contact=new();
    internal bool ContactLost=>contact.Lost;
    private Task EnsureSuccessfulResponse(HttpResponseMessage r,CancellationToken t) {r.EnsureSuccessStatusCode();return Task.CompletedTask;}
    internal Exception? PresenceError;
    // #1967: how far Gillions' clock is ahead of this PC's; null: an answer without Date, as in every other case.
    internal HttpStatusCode PresenceStatus=HttpStatusCode.OK;
    internal bool OwnTime; // X-Gillions-Time as well
    internal double? ServerAhead; internal int Resets; internal int Repairs=>configuration.Repairs;
    private string activeGeneration="g";
    private void JournalAdd(JournalEntry entry)=>Reliability.Add($"journal:{entry.Event}");
    private void ResetSessionContext(ulong content,bool samePairing) {if(!samePairing||content!=activeRetainerCharacterContentId)throw new Exception("the wrong session started over");Resets++;activeGeneration="";syncNowQueue.Queued=false;signedIn=content;activeRetainerCharacterContentId=0;}
    // As the plugin's: after a reset the character is found again, which drops a queued Sync now once more. The real pair runs in
    // AppearanceBackgroundPackagedTests.
    private ulong signedIn;
    private void RefreshSessionContext() {if(activeRetainerCharacterContentId!=0)return;activeRetainerCharacterContentId=signedIn;syncNowQueue.Queued=false;}
    internal void NextFrame()=>RefreshSessionContext();
    internal string Generation=>activeGeneration;
    private sealed class PressedQueue{internal bool Queued;internal void Press()=>Queued=true;}
    private readonly PressedQueue syncNowQueue=new();
    internal bool Pressed{get=>syncNowQueue.Queued;set=>syncNowQueue.Queued=value;}
    private Task<HttpResponseMessage> SendPresenceAsync(HttpRequestMessage r,SyncRequestPermit p,CancellationToken t) {
        t.ThrowIfCancellationRequested();if(PresenceError is {} presenceError) return Task.FromException<HttpResponseMessage>(presenceError);var answer=new HttpResponseMessage(PresenceStatus){
            RequestMessage=new HttpRequestMessage(HttpMethod.Post,responseOrigin+"/api/game-sync/presence"),Content=new StringContent(nextPresence)};
        if(ServerAhead is {} ahead)answer.Headers.Date=DateTimeOffset.UtcNow.AddSeconds(ahead); // whole seconds on the wire
        if(OwnTime&&ServerAhead is {} own)answer.Headers.Add(SiteTime.Header,DateTime.UtcNow.AddSeconds(own).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",System.Globalization.CultureInfo.InvariantCulture));
        return Task.FromResult(answer);
    }
    private HttpRequestMessage Request(string path,SyncRequestPermit p,object body)=>new(HttpMethod.Post,p.Origin+path){Content=new StringContent("{}")};
    private HttpRequestMessage SnapshotRequest(string path,SyncRequestPermit p,string resource,string nonce,byte[] payload)=>new(HttpMethod.Post,p.Origin+path){Content=new StringContent(JsonSerializer.Serialize(new{resourceType=resource,nonce,payload=JsonNode.Parse(payload)}),Encoding.UTF8,"application/json")};
    private bool PermitIsCurrent(SyncRequestPermit p)=>lifetime.Accepts(p,activeRetainerCharacterContentId,configuration.ActiveSession,"fixture-token-at-least-twenty-four",true,true);
    private void RequirePermit(SyncRequestPermit p) {if(!PermitIsCurrent(p))throw new OperationCanceledException();}
    private Task CommitAsync(SyncRequestPermit p,Action<object> change) {RequirePermit(p);change(activeOwnedState!);return Task.CompletedTask;}
    internal Plugin() {
        desynthesisSource=new();
        configuration.ActiveSession=PairedSession.Create("https://gillions.app","11111111-1111-4111-8111-111111111111","fixture-token-at-least-twenty-four");
        personalHttp=new(Handler);huntLocal=new(new HuntBillRetentionPolicy(configuration.HuntBills){SiteRetentionAuthorized=()=>ExplicitPermission("personalHunts"),SiteRetentionCustody=HuntHeldCustody,Flushed=()=>Flushes++});
    }
    internal string Owner=>PersonalSyncPolicy.Owner(configuration.ActiveSession!.Generation,HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId));
    internal string Character=>HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId);
    internal SyncRequestPermit Permit()=>lifetime.Capture(SyncRequestMode.Personal,activeRetainerCharacterContentId,configuration.ActiveSession,configuration.ActiveSession!.Origin,"fixture-token-at-least-twenty-four");
    // A renewal as SendCurrentRetainerPresence now sends it: acceptance is cleared only when the lease is not fresh.
    internal async Task Renew(string json) {nextPresence=json;if(!permissionAuthority.Fresh(Environment.TickCount64))ClearRetainerServerAcceptance();await SendRetainerPresenceAsync(Permit(),new(),default);}
    internal DateTime HuntFresh=>FreshFrom("personalHunts");
    internal HuntSyncOutbox Outbox=>configuration.HuntSyncOutbox;
    internal string GrantHash=>huntGrantHash;
    internal void ClearOutbox()=>ClearHuntOutbox();
    internal DateTime Floor=>HuntFloor();
    internal void LoadOutbox(HuntSyncOutbox outbox)=>configuration.HuntSyncOutbox=outbox;
    internal PairedSession Session {get=>configuration.ActiveSession!;set=>configuration.ActiveSession=value;}
    internal async Task Presence(string json,string origin="https://gillions.app") {nextPresence=json;responseOrigin=origin;ClearRetainerServerAcceptance();await SendRetainerPresenceAsync(Permit(),new(),default);}
    internal PersonalPreparedSnapshot? Prepare(string payload) {
        // Same published freshness/permission filter and preparation call as TickPersonalSync.
        if(!PersonalEnabled("hunt_bills")||!huntCoverageAccepted||!personalAccepted.Contains("hunt_bills"))return null;
        var value=PermissionObservationFilter.FreshPersonal("hunt_bills",payload,FreshFrom("personalHunts"));
        return value is null?null:huntCoverageSync.Prepare(Owner,value,huntLocal.CoverageEpoch,SiteClock.UtcNow,Stopwatch.GetTimestamp());
    }
    internal bool Enabled=>PersonalEnabled("hunt_bills");
    internal DateTime LatestIssued=>(DateTime)typeof(PermissionAuthority).GetField("latestIssued",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(permissionAuthority)!;
    internal string AuthorityState=>JsonSerializer.Serialize(new {
        issued=LatestIssued, identity=permissionAuthority.Identity("personalHunts",Environment.TickCount64), enrollment=permissionAuthority.Enrollment,
        expires=typeof(PermissionAuthority).GetField("expiresClock",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(permissionAuthority)});
    internal string? SupportState=>((JsonElement?)typeof(HuntBillItemSync).GetField("support",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(huntCoverageSync))?.GetRawText();
    internal bool RecoverySpent=>(bool)typeof(HuntBillItemSync).GetField("supportRecoveryUsed",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(huntCoverageSync)!;
    internal void SetLive(HuntBillItemCoverage coverage,HuntBillRetentionPolicy history) {huntLocal.Coverage=coverage;huntLocal.History=history;}
    internal void Block(PersonalPreparedSnapshot p)=>huntCoverageSync.Block(p);
    internal async Task Send(PersonalPreparedSnapshot p,bool cancel=false) {using var c=new CancellationTokenSource();if(cancel)c.Cancel();await SendPersonalAsync(Permit(),p,c.Token,true);}
    internal void Revoke() {permissionAuthority.Invalidate();ReconcilePermissions(force:true);}
    // 0.0.126 lost kills: the retention the plugin reads through, what it would save to disk, and a plain lease lapse:
    // the 30 s lease runs out with no answer from Gillions (valid stays; a presence request may still hang).
    internal HuntBillRetentionPolicy History=>huntLocal.History;
    internal int Flushes;
    internal string Disk=>JsonSerializer.Serialize(configuration.HuntBills);
    internal void Lapse() {typeof(PermissionAuthority).GetField("expiresClock",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.SetValue(permissionAuthority,0L);ReconcilePermissions(force:true);}
    internal void LocalHunts(bool on) {configuration.SyncPersonalHunts=on;ReconcilePermissions(force:true);}
    internal bool LocalHuntsFlag=>configuration.SyncPersonalHunts;
    // The real journal gate for the queued line (PluginSyncReliability.cs HuntJournalEnabled).
    internal bool JournalEnabled=>HuntJournalEnabled;
    internal void LocalRetention(bool on)=>configuration.HuntBills.LocalRetentionEnabled=on;
    internal void LocalSubmarines(bool on) {configuration.SyncPersonalSubmarines=on;ReconcilePermissions(force:true);}
    internal void LocalSubmarineRetention(bool on)=>configuration.SubmarineVoyages.LocalRetentionEnabled=on;
    internal DateTime SubmarineFresh=>FreshFrom("personalSubmarines");
    internal bool SubmarinesEnabled=>PersonalEnabled("submarine_personal");
    // One framework tick of permission maintenance (the 250 ms gate may skip the rest).
    internal void Tick()=>ReconcilePermissions();
    internal void ChangeCharacter(ulong id) {lifetime.Invalidate();permissionAuthority.Bind("","");permissionTransitions.Clear();permissionFreshFrom.Clear();permissionGranted.Clear();huntCoverageSync.Clear();huntLocal.Coverage.Clear();activeRetainerCharacterContentId=id;}
    internal void ChangeSession() {ChangeCharacter(activeRetainerCharacterContentId);configuration.ActiveSession=PairedSession.Create("https://gillions.app","11111111-1111-4111-8111-111111111111","fixture-token-at-least-twenty-four");}
    internal bool Current(PersonalPreparedSnapshot p)=>CoveragePreparedCurrent(p,Permit());
    public void Dispose() {disposed=true;lifetime.Dispose();personalHttp.Dispose();}
}
