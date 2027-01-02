using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using GillionsGameSync;
var dir=Path.GetFullPath(args[0]);
var input=JsonNode.Parse(File.ReadAllText(Path.Combine(dir,"hunt-input.json")))!;
var ids=input["items"]!.Deserialize<uint[]>()!;
var targets=input["targets"]!.Deserialize<HuntBillTarget[]>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
var current=JsonNode.Parse(File.ReadAllText(Path.Combine(dir,"support-contracts.json")))!["production"]!.DeepClone();
var legacy=JsonNode.Parse("""{"revision":"hunt-reference:legacy-20260915","nativeBuilds":[{"gameVersion":"2026.09.15.0000.0000","sdkVersion":"7.56.2.9136"}],"referenceBuilds":["2026.09.15.0000.0000"]}""")!;
const string generation="22222222-2222-4222-8222-222222222222";
var results=new List<object>();int assertions=0,passed=0,failed=0;
void Check(bool value,string message){assertions++;if(!value)throw new Exception(message);}
async Task Case(string name,Func<Task> run){try{await run();results.Add(new{name,result="PASS"});passed++;}catch(Exception e){results.Add(new{name,result="FAIL",error=e.Message});failed++;}}
string Presence(JsonNode? support,bool enabled=true,string gen=generation,Action<JsonObject>? mutate=null) {
    var now=SiteClock.UtcNow;
    var permissions=new JsonObject();
    foreach(var key in new[]{"marketContribution","partyFinderContribution","personalHunts","personalSubmarines","huntRoutingLocation","itemLinks","partyFinderLinks","automaticHuntMaps"})
        permissions[key]=new JsonObject{["scope"]=key=="marketContribution"?"account":"device",["state"]="explicit",["enabled"]=key=="personalHunts"&&enabled,["generation"]=gen,["decidedAt"]=now.AddMinutes(-1)};
    var resource=new JsonObject{["resourceType"]="hunt_bills",["schemaVersion"]=2,["collectorSchema"]="hunt-bills-v2",["capability"]="hunt_bills_v2",["maxPayloadBytes"]=65536};
    if(support is not null)resource["support"]=support.DeepClone();
    var root=new JsonObject{["ok"]=true,["schemaVersion"]=1,["recommendedHeartbeatSeconds"]=15,["onlineWindowSeconds"]=60,["maximumBackoffSeconds"]=900,
        ["featureCompatibility"]=new JsonObject{["observations"]="supported",["results"]="supported"},["acceptedClientProduct"]="GillionsGameSync",["acceptedContractVersion"]=1,
        ["personalObservations"]=new JsonObject{["contractVersion"]=1,["endpoint"]="https://gillions.app/api/game-sync/sync",["resources"]=new JsonArray(resource)},
        ["permissionAuthority"]=new JsonObject{["revision"]=1,["deviceBinding"]=new JsonObject{["deviceId"]="11111111-1111-4111-8111-111111111111",["pairedAt"]=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc),["characterId"]=100},["issuedAt"]=now,["expiresAt"]=now.AddSeconds(30),["permissions"]=permissions}};
    mutate?.Invoke(root);return root.ToJsonString();
}
HuntBillItemCoverage coverage=new();
string Sample(Plugin plugin,int counter=0) {
    var now=SiteClock.UtcNow;var mono=Stopwatch.GetTimestamp();var key=plugin.Character;
    var history=new HuntBillRetention{LocalRetentionEnabled=false};
    var policy=new HuntBillRetentionPolicy(history){SiteRetentionAuthorized=()=>plugin.Enabled};
    var rows=targets.Select(t=>t with{ObservedKills=counter}).ToArray();
    Check(policy.Observe(key,[new((byte)input["billTypeId"]!.GetValue<int>(),"daily",1,input["orderId"]!.GetValue<uint>(),ids[18],rows,now,NativeCompatibility.November.GameBuild,HuntBillRetentionPolicy.RunningCollectorVersion){SourceEvidence=HuntObservationAdmission.KeyItemEvidence}]),"actual retention refused permitted fixture");
    coverage=new();coverage.SetCatalog(ids.Select((id,i)=>new HuntBillItemDomain((byte)i,id,1,1,1000)).ToArray());
    HuntKeyItemSlot[] slots=[new(0,2004,false,ids[18],1),new(1,2004,false,0,0)];
    coverage.Observe(key,key,true,true,2004,slots.Length,slots,true,now,mono,NativeCompatibility.November.GameBuild,"1.0.31.7",NativeCompatibility.November.ClientStructsVersion);
    plugin.SetLive(coverage,policy);
    var payload=coverage.Payload(policy,key,now,mono)!;
    Check(PersonalSyncPolicy.HuntCoveragePayloadValid(payload),"actual serializer invalid");return payload;
}
async Task<PersonalPreparedSnapshot> Rejected(Plugin p,JsonNode? support=null) {
    await p.Presence(Presence(support));var body=Sample(p);var prep=p.Prepare(body)!;
    Check(prep is not null,"missing first preparation");await p.Send(prep!);
    Check(p.Handler.Calls==1&&prep!.Blocked,"actual HTTP400 sender did not terminally block");return prep!;
}
await Case("published HTTP400 classification and fresh timestamps remain blocked",async()=>{
    using var p=new Plugin();var old=await Rejected(p);
    var body=Sample(p);Check(HuntBillItemCoverage.SameStates(old.Payload,body),"fixture semantics changed");
    Check(!p.Current(old)&&ReferenceEquals(old,p.Prepare(body)),"unchanged blocked input escaped");
});
await Case("confirmed Site age refusal retires the nonce without parking the unchanged Hunt state",async()=>{
    using var p = new Plugin();
    await p.Presence(Presence(current));
    var prior = p.Prepare(Sample(p))!;
    p.Handler.RejectionBody = """{"ok":false,"code":"INVALID_HUNT_COVERAGE","error":"Hunt coverage is not current."}""";
    await p.Send(prior);
    var fresh = p.Prepare(Sample(p))!;
    Check(p.Handler.Calls == 1 && !p.Current(prior) && !prior.Blocked && fresh.Nonce != prior.Nonce
        && HuntBillItemCoverage.SameStates(prior.Payload, fresh.Payload),
        "Time refusal suppressed a fresh observation with unchanged item states.");
});
await Case("ordinary healthy same-authority presence renewals do not retry unchanged legacy support",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);
    for(int i=0;i<5;i++){await p.Presence(Presence(legacy));Check(ReferenceEquals(old,p.Prepare(Sample(p))),"unchanged contract cleared terminal stop");}
    Check(p.Handler.Calls==1,"renewal dispatched");
});
await Case("changed genuine authenticated support permits fresh immutable preparation and actual synthetic receipt",async()=>{
    using var p=new Plugin();var old=await Rejected(p);
    await p.Presence(Presence(current));var next=p.Prepare(Sample(p))!;
    Check(next is not null&&!ReferenceEquals(old,next)&&!next.Blocked&&next.Nonce!=old.Nonce,"changed supported contract did not recover published terminal preparation");
    Check(p.Current(next!),"recovery not dispatch-current");p.Handler.Status=201;await p.Send(next!);
    Check(next!.Acknowledged&&p.Handler.Calls==2,"actual sender/receipt did not acknowledge recovery");
    Check(old.Blocked&&HuntBillItemCoverage.SameStates(old.Payload,next.Payload),"old input edited/relabelled");
});
await Case("legacy-to-current exact build support recovers once and resists contract alternation",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);
    await p.Presence(Presence(current));var next=p.Prepare(Sample(p))!;
    Check(!ReferenceEquals(next,old)&&!next.Blocked,"known legacy-to-current contract did not recover");
    await p.Send(next);Check(next.Blocked&&p.Handler.Calls==2,"second actual400 not preserved");
    for(int i=0;i<4;i++){
        var alternative=current.DeepClone();alternative["revision"]="hunt-reference:"+new string(i%2==0?'a':'b',64);
        await p.Presence(Presence(alternative));Check(ReferenceEquals(next,p.Prepare(Sample(p))),"changed/alternating revisions created repeated unchanged-invalid send");
    }
});
await Case("already supported unchanged contract never grants a retry",async()=>{
    using var p=new Plugin();var old=await Rejected(p,current);await p.Presence(Presence(current));
    Check(ReferenceEquals(old,p.Prepare(Sample(p))),"same supported contract retried");
});
foreach(var status in new[]{401,403,404,409,413,415})await Case("HTTP"+status+" terminal stop cannot recover from support metadata",async()=>{
    using var p=new Plugin();p.Handler.Status=status;var old=await Rejected(p,legacy);await p.Presence(Presence(current));
    Check(ReferenceEquals(old,p.Prepare(Sample(p))),"non400 terminal stop reopened");
});
await Case("late old terminal response cannot block recovered preparation",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence(Presence(current));var next=p.Prepare(Sample(p))!;
    Check(!ReferenceEquals(old,next),"support recovery required before late-response check");
    p.Block(old);Check(!next.Blocked&&p.Current(next),"late old response poisoned new preparation");
});
var invalids=new Dictionary<string,Func<JsonNode?>>{
    ["missing support"]=()=>null,["null support"]=()=>JsonValue.Create((string?)null),
    ["revision only"]=()=>JsonNode.Parse("""{"revision":"hunt-reference:new"}"""),
    ["wrong native pair"]=()=>{var n=current.DeepClone();n["nativeBuilds"]![1]!["sdkVersion"]="7.57.0.9999";return n;},
    ["missing coverage reference"]=()=>{var n=current.DeepClone();n["referenceBuilds"]=new JsonArray("2026.09.15.0000.0000");return n;},
    ["unknown support field"]=()=>{var n=current.DeepClone();n["extra"]=true;return n;},
    ["duplicate native pair"]=()=>{var n=current.DeepClone();n["nativeBuilds"]!.AsArray().Add(n["nativeBuilds"]![0]!.DeepClone());return n;},
    ["unknown revision shape"]=()=>{var n=current.DeepClone();n["revision"]="unrelated";return n;},
};
foreach(var (name,make) in invalids)await Case(name+" cannot recover",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence(Presence(make()));
    Check(ReferenceEquals(old,p.Prepare(Sample(p))),"unsupported/malformed metadata cleared terminal stop");
});
await Case("support list/member ordering cannot manufacture changed contract",async()=>{
    using var p=new Plugin();var old=await Rejected(p,current);var n=current.DeepClone();
    n["nativeBuilds"]=new JsonArray(n["nativeBuilds"]!.AsArray().Reverse().Select(b=>b!.DeepClone()).ToArray());
    n["referenceBuilds"]=new JsonArray(n["referenceBuilds"]!.AsArray().Reverse().Select(b=>b!.DeepClone()).ToArray());
    await p.Presence(Presence(n));Check(ReferenceEquals(old,p.Prepare(Sample(p))),"array order manufactured recovery");
});
await Case("bill reference not advertised cannot use recovery",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence(Presence(current));var body=JsonNode.Parse(Sample(p))!;
    body["bills"]![0]!["gameVersion"]="2026.12.01.0000.0000";
    // Establish this distinct unsupported semantic input under legacy first.
    using var q=new Plugin();await q.Presence(Presence(legacy));var qbody=JsonNode.Parse(Sample(q))!;qbody["bills"]![0]!["gameVersion"]="2026.12.01.0000.0000";
    var blocked=q.Prepare(qbody.ToJsonString())!;q.Block(blocked);await q.Presence(Presence(current));
    Check(ReferenceEquals(blocked,q.Prepare(qbody.ToJsonString())),"unadvertised retained reference recovered");
});
await Case("explicit Off refuses preparation and queued sender despite changed support",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence(Presence(current,false));
    Check(!p.Enabled&&p.Prepare(old.Payload) is null,"Off authority bypassed");await p.Send(old);Check(p.Handler.Calls==1,"Off dispatched old queue");
});
await Case("revoked/invalidated authority refuses queued sender",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);p.Revoke();
    Check(!p.Enabled&&p.Prepare(old.Payload) is null,"revoked authority bypassed");await p.Send(old);Check(p.Handler.Calls==1,"revoked dispatched");
});
await Case("wrong authenticated response origin invalidates permission and never dispatches",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence(Presence(current),"https://example.invalid");
    Check(!p.Enabled&&p.Prepare(old.Payload) is null,"redirected origin granted recovery");await p.Send(old);Check(p.Handler.Calls==1,"wrong-origin dispatched");
});
await Case("permission decision transition already recovers published sender independently of support",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence(Presence(legacy,true,"33333333-3333-4333-8333-333333333333"));
    var next=p.Prepare(Sample(p))!;Check(next is not null&&!ReferenceEquals(old,next)&&!next.Blocked,"genuine new authority did not clear old cache");
});
await Case("failed presence then restored permission already clears published cache",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence("{}");
    // Release A defect 1: a body that isn't Gillions' schema is not an answer from Gillions, so it is
    // a blip (P3): the 30 s lease stands until it lapses; it never grants anything new.
    Check(p.Enabled,"a non-Gillions body revoked the lease like a refusal");p.Revoke();Check(!p.Enabled,"lapsed lease retained grant");
    await p.Presence(Presence(current));var next=p.Prepare(Sample(p))!;
    Check(next is not null&&!ReferenceEquals(old,next)&&!next.Blocked,"restored authority not refreshed");
});
await Case("character isolation rejects old source and old permit",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);p.ChangeCharacter(456);Check(!p.Current(old),"old character preparation current");
    await p.Send(old);Check(p.Handler.Calls==1,"old character queued body dispatched");await p.Presence(Presence(current));
    var next=p.Prepare(Sample(p))!;Check(next.OwnerKey!=old.OwnerKey&&next.Nonce!=old.Nonce,"character identity/nonce reused");
});
await Case("session isolation rejects old source and old permit",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);p.ChangeSession();Check(!p.Current(old),"old session current");
    await p.Send(old);Check(p.Handler.Calls==1,"old session queued body dispatched");await p.Presence(Presence(current));
    var next=p.Prepare(Sample(p))!;Check(next.OwnerKey!=old.OwnerKey&&next.Nonce!=old.Nonce,"session identity/nonce reused");
});
await Case("Off during response cancels terminal commit",async()=>{
    using var p=new Plugin();await p.Presence(Presence(legacy));var prepared=p.Prepare(Sample(p))!;
    p.Handler.BeforeResponse=p.Revoke;await p.Send(prepared);Check(!prepared.Blocked&&!prepared.Acknowledged,"revoked in-flight response committed");
});
await Case("canceled worker never dispatches",async()=>{
    using var p=new Plugin();await p.Presence(Presence(current));var prepared=p.Prepare(Sample(p))!;await p.Send(prepared,true);
    Check(p.Handler.Calls==0&&!prepared.Blocked,"canceled queue dispatched/committed");
});
await Case("changed semantics have existing ordinary new preparation path",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);var next=p.Prepare(Sample(p,1))!;
    Check(!ReferenceEquals(old,next)&&!next.Blocked&&next.Nonce!=old.Nonce,"real progress cannot replace terminal input");
});
await Case("ignored older authority preserves newer lease and legacy support, then accepted support recovers once",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);
    var accepted=p.LatestIssued;var authority=p.AuthorityState;var support=p.SupportState;
    Check(!p.RecoverySpent,"budget spent before stale response");
    await p.Presence(Presence(current,mutate:r=>{
        r["permissionAuthority"]!["issuedAt"]=accepted.AddSeconds(-2);
        r["permissionAuthority"]!["expiresAt"]=accepted.AddSeconds(28);
    }));
    Check(p.Enabled&&p.AuthorityState==authority,"ignored response revoked/replaced newer On lease");
    Check(ReferenceEquals(old,p.Prepare(Sample(p)))&&!p.RecoverySpent,"ignored older authority response reopened terminal input or consumed budget");
    Check(p.SupportState==support,"ignored older authority response replaced current legacy support");
    await p.Presence(Presence(current));var next=p.Prepare(Sample(p))!;
    Check(!ReferenceEquals(old,next)&&!next.Blocked&&p.RecoverySpent,"accepted later support did not permit bounded recovery");
    p.Handler.Status=201;await p.Send(next);Check(next.Acknowledged&&p.Handler.Calls==2,"later genuine recovery did not receive fixture receipt");
});
await Case("stale support after accepted current support neither replaces it nor manufactures a later change",async()=>{
    using var p=new Plugin();var old=await Rejected(p,current);
    var accepted=p.LatestIssued;var authority=p.AuthorityState;var support=p.SupportState;
    await p.Presence(Presence(legacy,mutate:r=>{
        r["permissionAuthority"]!["issuedAt"]=accepted.AddSeconds(-2);
        r["permissionAuthority"]!["expiresAt"]=accepted.AddSeconds(28);
    }));
    Check(p.Enabled&&p.AuthorityState==authority&&p.SupportState==support,"stale legacy response overwrote accepted current authority/support");
    Check(!p.RecoverySpent&&ReferenceEquals(old,p.Prepare(Sample(p))),"stale response spent recovery budget");
    await p.Presence(Presence(current));Check(ReferenceEquals(old,p.Prepare(Sample(p)))&&!p.RecoverySpent,"same accepted current support manufactured recovery");
});
await Case("stale revisions and late old response preserve second terminal stop and spent budget",async()=>{
    using var p=new Plugin();var old=await Rejected(p,legacy);await p.Presence(Presence(current));
    var next=p.Prepare(Sample(p))!;await p.Send(next);Check(next.Blocked&&p.RecoverySpent,"second terminal stop missing");
    var accepted=p.LatestIssued;var authority=p.AuthorityState;var support=p.SupportState;
    for(int i=0;i<3;i++){
        var alt=current.DeepClone();alt["revision"]="hunt-reference:"+new string(i%2==0?'a':'b',64);
        await p.Presence(Presence(alt,mutate:r=>{
            r["permissionAuthority"]!["issuedAt"]=accepted.AddSeconds(-2);
            r["permissionAuthority"]!["expiresAt"]=accepted.AddSeconds(28);
        }));
        Check(p.AuthorityState==authority&&p.SupportState==support,"stale alternating support replaced accepted state");
        p.Block(old);Check(ReferenceEquals(next,p.Prepare(Sample(p)))&&p.RecoverySpent,"late old response/stale revision changed terminal budget");
    }
    var later=current.DeepClone();later["revision"]="hunt-reference:"+new string('c',64);
    await p.Presence(Presence(later));Check(ReferenceEquals(next,p.Prepare(Sample(p)))&&p.Handler.Calls==2,"accepted alternating revision granted second recovery");
});
// ---- Hunt sync hotfix: actual production methods, synthetic I/O ----
double Wait(Plugin p)=>(p.HuntRetryUtc-SiteClock.UtcNow).TotalSeconds;
await Case("T1 hunt upload timeout retries at 5/15/30/60 s, then the existing schedule, never 120 s first",async()=>{
    using var p=new Plugin();await p.Presence(Presence(current));
    double[] low={5,15,30,60,120},high={6.1,18.1,36.1,72.1,151}; // +0-20% spread
    for(int i=0;i<low.Length;i++){
        var prep=p.Prepare(Sample(p));Check(prep is not null,"no preparation "+i);
        p.Handler.Throw=new TaskCanceledException("synthetic stall");await p.Send(prep!);
        var w=Wait(p);Check(w>=low[i]-0.5&&w<=high[i],$"step {i}: waited {w:F1}s");
    }
    Check(p.Reliability.Contains("failed:Hunt:Timeout:5")||p.Reliability.Any(r=>r.StartsWith("failed:Hunt:Timeout:")),"journal hook missing retry");
    p.Handler.Throw=null;p.Handler.Status=201;var ok=p.Prepare(Sample(p))!;await p.Send(ok);
    Check(ok.Acknowledged&&p.HuntRetryUtc==DateTime.MinValue&&p.Reliability.Last()=="ok:Hunt","kill not acked on first success");
});
await Case("T5 not current re-samples after 1 s up to three times, then 5/15/30/60 s capped at 60 s (slow uplink)",async()=>{
    using var p=new Plugin();await p.Presence(Presence(current));
    p.Handler.Status=400;p.Handler.RejectionBody="""{"ok":false,"code":"INVALID_HUNT_COVERAGE","error":"Hunt coverage is not current."}""";
    // A slow uplink can make every sample arrive late for minutes: after the three
    // quick re-samples the wait follows 5, 15, 30, 60 s and stays at 60 s, never the 120-900 s schedule.
    int[] steps=[5,15,30,60,60,60,60,60,60];
    for(int i=0;i<3+steps.Length;i++){
        var prep=p.Prepare(Sample(p))!;await p.Send(prep);
        Check(!prep.Blocked,"not current blocked the lane");
        var w=Wait(p);
        if(i<3)Check(w>0.5&&w<=1.05,$"try {i}: {w:F2}s, expected 1 s");
        else Check(w>=steps[i-3]-0.5&&w<=steps[i-3]*1.2+0.1,$"not current {i+1}: {w:F2}s, expected {steps[i-3]} s (+0-20%), never the long schedule");
    }
});
await Case("T5b a Gillions busy 503 or 429 with Retry-After <= 60 s waits the short steps, never 120 s+ (SITE_BUSY)",async()=>{
    // Site SITE_BUSY: a deadlock retried out answers 503 with Retry-After 2-5 s. Stable Hunts wait
    // max(Retry-After, the 5/15/30/60 s step +0-20%), the step capped at 60 s; contact holds; success resets the count.
    foreach(var (status,code,after) in new[]{(503,"SITE_BUSY",3),(503,"SITE_BUSY",20),(429,"RATE_LIMITED",2)}){
        using var p=new Plugin();await p.Presence(Presence(current));
        p.Handler.Status=status;p.Handler.RetryAfter=TimeSpan.FromSeconds(after);
        p.Handler.RejectionBody=$$"""{"ok":false,"code":"{{code}}","error":"Try again shortly."}""";
        int[] steps=[5,15,30,60,60,60];
        for(int i=0;i<steps.Length;i++){
            var prep=p.Prepare(Sample(p))!;await p.Send(prep);
            Check(!prep.Blocked,$"{status} {code}: busy blocked the lane");
            var w=Wait(p);
            Check(w>=Math.Max(after,steps[i])-0.5&&w<=Math.Max(after,steps[i]*1.2)+0.1,$"{status} {code} try {i+1}: {w:F2}s, expected max({after}, {steps[i]} s +0-20%), never 120 s+");
        }
        var reason=status==429?"RateLimited":"ServerWait";
        Check(p.Reliability.Count(r=>r.StartsWith($"failed:Hunt:{reason}:"))==steps.Length&&p.Reliability.All(r=>!r.StartsWith("failed:Hunt:Connection")),
            $"{status} {code}: not journalled as a server wait (contact): "+string.Join(",",p.Reliability.Where(r=>r.StartsWith("failed"))));
        p.Handler.Status=200;p.Handler.RetryAfter=null;await p.Send(p.Prepare(Sample(p))!);
        p.Handler.Status=status;p.Handler.RetryAfter=TimeSpan.FromSeconds(after);await p.Send(p.Prepare(Sample(p))!);
        var again=Wait(p);
        Check(again>=Math.Max(after,5)-0.5&&again<=Math.Max(after,6)+0.1,$"{status} {code}: success did not reset the count ({again:F2}s)");
    }
    // A Retry-After over 60 s keeps the existing schedule and the server's wait.
    {
        using var p=new Plugin();await p.Presence(Presence(current));
        p.Handler.Status=503;p.Handler.RetryAfter=TimeSpan.FromSeconds(90);
        p.Handler.RejectionBody="""{"ok":false,"code":"SITE_BUSY","error":"x"}""";
        await p.Send(p.Prepare(Sample(p))!);
        Check(Wait(p)>=119.5,$"a 90 s Retry-After took the short steps ({Wait(p):F2}s)");
    }
});
await Case("T6 presence blip inside the lease keeps permission, acceptance and fresh-from",async()=>{
    using var p=new Plugin();await p.Presence(Presence(current));
    var fresh=p.HuntFresh;var prep=p.Prepare(Sample(p));Check(prep is not null,"no first preparation");
    foreach(var blip in new Exception[]{new HttpRequestException("reset",null,null){},new TaskCanceledException(),new IOException("x")}){
        p.PresenceError=blip;await p.Renew(Presence(current));
        Check(p.Enabled&&p.HuntFresh==fresh,"blip "+blip.GetType().Name+" reset permission");
        Check(p.Prepare(Sample(p)) is not null,"blip cleared Hunt acceptance");
    }
    p.PresenceError=null;await p.Renew(Presence(current));Check(p.Enabled&&p.HuntFresh==fresh,"renewal moved fresh-from");
    p.PresenceError=new GillionsHttpException("DEVICE_INVALID","refused",403,null);await p.Renew(Presence(current));
    Check(!p.Enabled,"a refusal from Gillions did not revoke");
    // Release A point 7: the real presence path reports the self-check on success and on failure.
    Check(p.Reliability.Contains("selfcheck:True:None")&&p.Reliability.Contains("selfcheck:False:Connection")&&p.Reliability.Contains("selfcheck:False:Timeout"),
        "presence did not report the self-check: "+string.Join(",",p.Reliability.Where(r=>r.StartsWith("selfcheck"))));
});
await Case("T7 lapse and same re-grant keep fresh-from and outbox; off/on or a new grant start over",async()=>{
    using var p=new Plugin();await p.Presence(Presence(current));
    var fresh=p.HuntFresh;var hash=p.GrantHash;
    Check(hash.Length==64&&p.Outbox.Characters.Single().GrantHash==hash&&p.Outbox.Characters[0].GrantFromUtc==fresh,"grant not recorded");
    HuntSyncOutboxPolicy.Acknowledge(p.Outbox,p.Character,hash,[new(5,1234,0,3,5)]);
    p.Revoke();Check(!p.Enabled&&p.Outbox.Characters.Single().Acked.Count==1,"lease lapse cleared the outbox");
    await Task.Delay(20);await p.Presence(Presence(current));
    Check(p.Enabled&&p.HuntFresh==fresh&&p.GrantHash==hash&&p.Outbox.Characters.Single().Acked.Count==1,"same re-grant lost fresh-from/outbox");
    await p.Presence(Presence(current,enabled:false));
    Check(!p.Enabled&&p.Outbox.Characters.Count==0,"consent revoked did not clear the outbox");
    await Task.Delay(20);await p.Presence(Presence(current));
    Check(p.Enabled&&p.HuntFresh>fresh&&p.Outbox.Characters.Single().Acked.Count==0,"off then on reused the old floor");
    var hash2=p.GrantHash;HuntSyncOutboxPolicy.Acknowledge(p.Outbox,p.Character,hash2,[new(5,1234,0,4,5)]);
    await p.Presence(Presence(current,gen:"33333333-3333-4333-8333-333333333333"));
    Check(p.GrantHash!=hash2&&p.Outbox.Characters.Single().Acked.Count==0,"grant change did not clear the outbox");
    p.ClearOutbox();Check(p.Outbox.Characters.Count==0&&p.GrantHash=="","ClearHuntOutbox left state");
    // A legacy decision runs on the local toggle and its identity is the constant
    // "legacy"; switching the toggle off must still drop the pending counts, and on must start over.
    using var l=new Plugin();l.LocalHunts(true);l.LocalRetention(true); // a legacy decision needs local Hunts and retention
    void Legacy(JsonObject root){var h=root["permissionAuthority"]!["permissions"]!["personalHunts"]!.AsObject();h["state"]="legacy";h["enabled"]=null;h["generation"]=null;h["decidedAt"]=null;}
    await l.Presence(Presence(current,mutate:Legacy));
    Check(l.Enabled&&l.Outbox.Characters.Count==1,"legacy grant not recorded");
    var legacyFresh=l.HuntFresh;HuntSyncOutboxPolicy.Acknowledge(l.Outbox,l.Character,l.GrantHash,[new(5,1234,0,3,5)]);
    l.LocalHunts(false);
    Check(!l.Enabled&&l.Outbox.Characters.Count==0&&l.Reliability.Contains("forget:Hunt"),"legacy local off kept pending counts or stayed behind");
    await Task.Delay(20);l.LocalHunts(true);await l.Presence(Presence(current,mutate:Legacy));
    Check(l.Enabled&&l.HuntFresh>legacyFresh&&l.Floor>legacyFresh&&l.Outbox.Characters.Single().Acked.Count==0,"legacy off-then-on reused the old floor");
    l.Revoke();Check(l.Outbox.Characters.Count==1,"a lease lapse dropped the outbox");
});
await Case("T7b local off-then-on while the lease has lapsed never reuses the old floor (Hunts and Submarines)",async()=>{
    // During a lapse the identity is "unavailable" whatever the local toggle, so OFF -> ON makes no
    // transition; the re-grant must still start over, or rows observed while OFF would pass the old floor.
    void Legacy(JsonObject root){foreach(var key in new[]{"personalHunts","personalSubmarines"}){var h=root["permissionAuthority"]!["permissions"]![key]!.AsObject();h["state"]="legacy";h["enabled"]=null;h["generation"]=null;h["decidedAt"]=null;}}
    foreach(var how in new[]{"sync toggles","retention toggles"}){
        using var l=new Plugin();l.LocalHunts(true);l.LocalRetention(true);l.LocalSubmarineRetention(true);l.LocalSubmarines(true);
        await l.Presence(Presence(current,mutate:Legacy));
        Check(l.Enabled&&l.SubmarinesEnabled,how+": legacy grants not recorded");
        var hunts=l.HuntFresh;var subs=l.SubmarineFresh;var floor=l.Floor;
        HuntSyncOutboxPolicy.Acknowledge(l.Outbox,l.Character,l.GrantHash,[new(5,1234,0,3,5)]);
        l.Revoke();Check(!l.Enabled&&!l.SubmarinesEnabled,how+": the lease did not lapse");
        if(how=="sync toggles"){l.LocalHunts(false);l.LocalSubmarines(false);await Task.Delay(20);l.LocalHunts(true);l.LocalSubmarines(true);}
        else{l.LocalRetention(false);l.LocalSubmarineRetention(false);l.Tick();await Task.Delay(20);l.LocalRetention(true);l.LocalSubmarineRetention(true);l.Tick();}
        await l.Presence(Presence(current,mutate:Legacy));
        Check(l.Enabled&&l.HuntFresh>hunts&&l.Floor>floor,$"{how}: Hunts reused the old floor (before {hunts:O}, after {l.HuntFresh:O}, floor {l.Floor:O})");
        Check(l.Outbox.Characters.All(c=>c.Acked.Count==0),how+": counts from before the OFF survived");
        Check(l.SubmarinesEnabled&&l.SubmarineFresh>subs,$"{how}: Submarines reused the old floor");
        // P3 still holds: a lapse with no local change keeps the floor.
        var kept=l.HuntFresh;var keptSubs=l.SubmarineFresh;l.Revoke();await l.Presence(Presence(current,mutate:Legacy));
        Check(l.HuntFresh==kept&&l.SubmarineFresh==keptSubs,how+": a plain lapse moved the floor (P3)");
    }
});
await Case("T8/T9 relog or restart mid-queue: the same grant keeps its floor, so a pending kill is sent on the first presence",async()=>{
    using var p=new Plugin();await p.Presence(Presence(current));
    var grantFrom=p.Outbox.Characters.Single().GrantFromUtc;var stamped=grantFrom.AddMilliseconds(5);
    var row=$$"""{"bills":[{"observedAtUtc":"{{stamped:O}}"}]}""";
    await Task.Delay(20);
    p.ChangeCharacter(123);Check(p.Outbox.Characters.Count==1,"relog cleared the outbox");
    await p.Presence(Presence(current));
    Check(p.HuntFresh>stamped&&p.Floor==grantFrom,"relog moved the floor past the pending row");
    Check(PermissionObservationFilter.FreshPersonal("hunt_bills",row,p.Floor) is not null&&PermissionObservationFilter.FreshPersonal("hunt_bills",row,p.HuntFresh) is null,"pending row filtered");
    var saved=JsonSerializer.Serialize(p.Outbox);
    using var q=new Plugin();q.Session=p.Session;q.LoadOutbox(JsonSerializer.Deserialize<HuntSyncOutbox>(saved)!);await q.Presence(Presence(current));
    Check(q.Floor==grantFrom&&q.Outbox.Characters.Single().GrantFromUtc==grantFrom,"restart lost the grant floor");
    using var r=new Plugin();r.Session=p.Session;r.LoadOutbox(JsonSerializer.Deserialize<HuntSyncOutbox>(saved)!);await r.Presence(Presence(current,gen:"33333333-3333-4333-8333-333333333333"));
    Check(r.Floor==r.HuntFresh&&r.Floor>stamped,"a different grant reused the old floor");
});
await Case("T10 login reads before the first presence are re-stamped at the floor, not held for a minute",async()=>{
    var history=new HuntBillRetention{LocalRetentionEnabled=true};var policy=new HuntBillRetentionPolicy(history);var key=new string('c',64);
    var t0=SiteClock.UtcNow;var rows=targets.Select(t=>t with{ObservedKills=1}).ToArray();
    HuntBillObservation Obs(DateTime at)=>new((byte)input["billTypeId"]!.GetValue<int>(),"daily",1,input["orderId"]!.GetValue<uint>(),ids[18],rows,at,NativeCompatibility.November.GameBuild,"1.0.31.7"){SourceEvidence=HuntObservationAdmission.KeyItemEvidence};
    Check(policy.Observe(key,[Obs(t0)]),"first read");
    Check(!policy.Observe(key,[Obs(t0.AddSeconds(3))]),"unchanged row re-stamped without a floor");
    policy.RestampBelowUtc=t0.AddSeconds(2);
    Check(policy.Observe(key,[Obs(t0.AddSeconds(4))])&&!policy.LastSemanticChange,"row below the floor not re-stamped");
    Check(!policy.Observe(key,[Obs(t0.AddSeconds(7))]),"row re-stamped again above the floor");
});
// 0.0.126 lost kills: with local retention off, kills read while the lease has
// lapsed are held in memory under the last explicit ON decision, written only once it is confirmed, dropped unwritten when
// it ends. The bill's first target needs RequiredKills; the game cache shows them done during the outage.
HuntBillObservation LkBill(int kills,DateTime at)=>new((byte)input["billTypeId"]!.GetValue<int>(),"daily",1,input["orderId"]!.GetValue<uint>(),ids[18],
    targets.Select((t,i)=>t with{ObservedKills=i==0?Math.Min(kills,t.RequiredKills):0}).ToArray(),at,NativeCompatibility.November.GameBuild,HuntBillRetentionPolicy.RunningCollectorVersion){SourceEvidence=HuntObservationAdmission.KeyItemEvidence};
int LkKept(Plugin p)=>p.History.PrivateBills(p.Character,p.Floor).SingleOrDefault()?.Targets[0].ObservedKills??-1;
async Task<(Plugin P,string Disk)> LkOutage(int kills){
    var p=new Plugin();await p.Presence(Presence(current));
    Check(p.Enabled&&p.History.RetentionEnabled&&p.History.Observe(p.Character,[LkBill(0,SiteClock.UtcNow)]),"before the outage: the bill is kept");
    var disk=p.Disk;p.Lapse();
    // The lease has lapsed while a presence request still hangs, so contact is not yet lost.
    Check(!p.Enabled&&!p.ContactLost&&p.History.HoldAdmitted,"the lapse before contact is lost does not admit held reads");
    await Task.Delay(5);
    Check(!p.History.Observe(p.Character,[LkBill(kills,SiteClock.UtcNow)])&&p.History.LastSemanticChange,"a held read asked to be persisted or was not a change");
    Check(p.History.Holding&&p.Disk==disk&&p.Flushes==0,"offline: the read is not held, or something was written");
    return (p,disk);
}
var lkRequired=targets[0].RequiredKills;Check(lkRequired>=2,"fixture: the first target needs 2+ kills");
await Case("LK1 an outage past the lease with local retention off: a bill that ends before contact returns keeps its kills (the gap first)",async()=>{
    foreach(var endsOffline in new[]{true,false}){
        var name=endsOffline?"bill ended offline":"bill still held on return";
        var (p,disk)=await LkOutage(lkRequired);using var _=p;
        // Then contact is lost (a network failure, the held decision kept), then contact returns with the same decision.
        p.PresenceError=new HttpRequestException("reset");await p.Renew(Presence(current));
        Check(p.ContactLost&&!p.Enabled&&p.History.Holding&&p.Disk==disk,name+": the network failure dropped the held read or wrote it");
        p.PresenceError=null;await Task.Delay(5);await p.Presence(Presence(current));
        Check(p.Enabled&&!p.ContactLost,name+": contact did not return");
        if(!endsOffline) Check(p.History.Observe(p.Character,[LkBill(lkRequired,SiteClock.UtcNow)])||p.Flushes==1,name+": the read after return");
        // The upload reads PrivateBills: the held read joins the store first, with its original time, and is saved.
        var kept=LkKept(p);
        Check(kept==lkRequired,$"{name}: the upload carries {kept} of {lkRequired}");
        Check(p.Flushes==1&&!p.History.Holding&&p.Disk!=disk,name+": the held read was not saved once on return");
        Check(HuntSyncOutboxPolicy.Counts(p.History.PreparePrivateExport(p.Character)).Single(c=>c.Target==0).Kills==lkRequired,name+": the export lost the kills");
    }
    // Local retention on: unchanged, the offline read goes to the store at once.
    using var on=new Plugin();on.LocalRetention(true);await on.Presence(Presence(current));on.History.Observe(on.Character,[LkBill(0,SiteClock.UtcNow)]);
    on.Lapse();await Task.Delay(5);
    Check(!on.History.HoldAdmitted&&on.History.Observe(on.Character,[LkBill(lkRequired,SiteClock.UtcNow)])&&!on.History.Holding,"retention on: the offline read is not kept as before");
    await on.Presence(Presence(current));Check(LkKept(on)==lkRequired&&on.Flushes==0,"retention on: the upload changed");
});
await Case("LK2 held kills are dropped, never written, when the decision ends; an ignored older answer keeps them",async()=>{
    var events=new (string Name,Func<Plugin,Task> Act)[]{
        ("a refusal from Gillions",async p=>{p.PresenceError=new GillionsHttpException("DEVICE_INVALID","refused",403,null);await p.Renew(Presence(current));p.PresenceError=null;}),
        ("an answer with Hunts OFF",p=>p.Presence(Presence(current,enabled:false))),
        ("a new grant",p=>p.Presence(Presence(current,gen:"33333333-3333-4333-8333-333333333333"))),
        ("a new character",p=>{p.ChangeCharacter(123);return Task.CompletedTask;}),
    };
    foreach(var (name,act) in events){
        var (p,disk)=await LkOutage(lkRequired);using var _=p;
        await act(p);
        Check(!p.History.Holding&&p.History.HeldExport(p.Character) is null,name+": the held read survived");
        if(name=="an answer with Hunts OFF"){p.Lapse();Check(!p.History.HoldAdmitted,"explicit OFF: a lapse admits held reads");}
        if(name=="a new character") p.ChangeCharacter(100);
        await Task.Delay(5);await p.Presence(Presence(current));
        var kept=LkKept(p);
        Check(p.Flushes==0&&kept<lkRequired,$"{name}: the dropped read reached the store ({kept} of {lkRequired}, {p.Flushes} saves)");
    }
    // An older answer (issued before the last one) is ignored by Apply: it is not an answer that ends the decision.
    {
        var (p,disk)=await LkOutage(lkRequired);using var _=p;
        void Older(JsonObject root){var a=root["permissionAuthority"]!.AsObject();var at=SiteClock.UtcNow.AddSeconds(-20);a["issuedAt"]=at;a["expiresAt"]=at.AddSeconds(30);}
        await p.Presence(Presence(current,mutate:Older));
        Check(!p.Enabled&&p.History.Holding&&p.Disk==disk,"an ignored older answer dropped or wrote the held read");
        await Task.Delay(5);await p.Presence(Presence(current));
        Check(LkKept(p)==lkRequired&&p.Flushes==1,"after an ignored older answer the held read was lost");
    }
    // Local retention turned on during the outage: the user chose the disk, so the held read joins the store.
    {
        var (p,disk)=await LkOutage(lkRequired);using var _=p;
        p.LocalRetention(true);
        // An export (the coverage payload and the queued line read it) is the first store read here: it flushes first.
        Check(HuntSyncOutboxPolicy.Counts(p.History.PreparePrivateExport(p.Character)).Single(c=>c.Target==0).Kills==lkRequired,"the first export after local retention on lost the held kills");
        Check(LkKept(p)==lkRequired&&p.Flushes==1&&!p.History.Holding,"local retention on during the outage did not keep the held read");
    }
});
await Case("LK3 a restart while offline loses held kills (memory only, by design); held reads keep the store's bounds",async()=>{
    {
        var (p,disk)=await LkOutage(lkRequired);using var _=p;
        var restarted=new HuntBillRetentionPolicy(JsonSerializer.Deserialize<HuntBillRetention>(disk)!){SiteRetentionAuthorized=()=>true};
        Check(restarted.PrivateBills(p.Character,DateTime.MinValue).Single().Targets[0].ObservedKills==0,"the restart found held kills on disk");
    }
    // Bounds: 16 characters kept; while holding, a 17th is refused without touching the store or its capacity flag.
    using var q=new Plugin();await q.Presence(Presence(current));
    string Key(int i)=>i.ToString("x2")+new string('0',62);
    for(int i=0;i<16;i++) Check(q.History.Observe(Key(i),[LkBill(0,SiteClock.UtcNow)]),"kept character "+i);
    var before=q.Disk;q.Lapse();await Task.Delay(5);
    Check(!q.History.Observe(Key(16),[LkBill(1,SiteClock.UtcNow)])&&!q.History.Holding&&q.Disk==before,"a 17th character was held or set the capacity flag");
    Check(!q.History.Observe(Key(3),[LkBill(lkRequired,SiteClock.UtcNow)])&&q.History.Holding&&q.Disk==before,"a kept character's read was not held");
    var held=HuntSyncOutboxPolicy.Counts(q.History.HeldExport(Key(3)));
    Check(held.Single(c=>c.Target==0).Kills==lkRequired,"the journal's held export lost the kills");
});
// 0.0.126.1 A: the 0.0.126.0 field check, 08:26-08:36Z. Pairing left the local Hunts flag false (Testing shows no
// switch) and the 0.0.126.0 custody required it, so nothing was held and bill 18's outage kills were lost. Now the Site's
// explicit ON decision alone holds them; the retention box only decides what persists across restarts. Replayed: the box
// ticked, then unticked, then the block; the lease lapses, two bills progress, one completes and is turned in (its key item
// confirmed absent, the bill gone from the game cache), contact is lost and returns. The upload carries the final counts.
HuntBillObservation LkBillOf(int bill,int[] kills,DateTime at)=>new((byte)bill,"daily",1,(uint)(268+bill),ids[bill],
    targets.Select((t,i)=>t with{ObservedKills=Math.Min(i<kills.Length?kills[i]:0,t.RequiredKills)}).ToArray(),at,NativeCompatibility.November.GameBuild,HuntBillRetentionPolicy.RunningCollectorVersion){SourceEvidence=HuntObservationAdmission.KeyItemEvidence};
int[] LkKills(HuntBillObservation? bill)=>bill?.Targets.OrderBy(t=>t.TargetIndex).Select(t=>(int)t.ObservedKills).ToArray()??[];
await Case("LK4 the 0.0.126.0 field sequence: local Hunts flag false, retention ticked then unticked, a bill completed and turned in mid-outage keeps its kills",async()=>{
    const int done=18,open=19;var all=targets.Select(t=>(int)t.RequiredKills).ToArray();
    using var p=new Plugin();
    Check(!p.LocalHuntsFlag,"fixture: the local Hunts flag is false, as after pairing");
    await p.Presence(Presence(current));
    Check(p.Enabled,"explicit ON with the local flag false: uploads were allowed in the field");
    // Each box change is seen within the 250 ms maintenance gate, with the lease fresh, as in the field (seconds apart).
    p.LocalRetention(true);p.Tick();await Task.Delay(300);p.Tick();p.LocalRetention(false);p.Tick();await Task.Delay(300);p.Tick();
    Check(p.Enabled&&p.History.Observe(p.Character,[LkBillOf(done,[0,1],SiteClock.UtcNow),LkBillOf(open,[0],SiteClock.UtcNow)]),"before the block: both bills kept");
    var disk=p.Disk;
    p.Lapse();
    Check(!p.Enabled&&p.History.HoldAdmitted,"the lapsed lease under the Site's explicit ON did not admit held reads (0.0.126.0: the local Hunts flag)");
    Check(p.JournalEnabled,"the journal's queued gate was shut during the outage (no queued lines in the field)");
    await Task.Delay(5);
    Check(!p.History.Observe(p.Character,[LkBillOf(done,[1,1,1],SiteClock.UtcNow),LkBillOf(open,[1],SiteClock.UtcNow)])&&p.History.LastSemanticChange,"an outage read asked to be persisted or was not a change");
    await Task.Delay(5);
    Check(!p.History.Observe(p.Character,[LkBillOf(done,all,SiteClock.UtcNow),LkBillOf(open,[1,1],SiteClock.UtcNow)]),"the completing read asked to be persisted");
    Check(p.History.Holding&&p.Disk==disk&&p.Flushes==0,"offline: the reads are not held, or something was written");
    Check(HuntSyncOutboxPolicy.Counts(p.History.HeldExport(p.Character)).Where(c=>c.Bill==done).Sum(c=>c.Kills)==all.Sum(),"the queued line's held export lost the completed bill");
    // Turned in: the key item is confirmed absent, then the game cache lists only the open bill.
    var turnedIn=new HuntBillItemSnapshot(Guid.NewGuid().ToString("N"),SiteClock.UtcNow,NativeCompatibility.November.GameBuild,HuntBillRetentionPolicy.RunningCollectorVersion,"sdk",
        [new((byte)done,ids[done],"absent_confirmed")]);
    Check(!p.History.MarkEnded(p.Character,turnedIn),"a held end mark asked to be persisted");
    await Task.Delay(5);
    p.History.Observe(p.Character,[LkBillOf(open,[2,1],SiteClock.UtcNow)]);
    // Contact is lost (a network failure keeps the decision), then returns with the same decision.
    p.PresenceError=new HttpRequestException("blocked");await p.Renew(Presence(current));
    Check(p.ContactLost&&p.History.Holding&&p.Disk==disk,"the network failure dropped or wrote the held reads");
    p.PresenceError=null;await Task.Delay(5);await p.Presence(Presence(current));
    Check(p.Enabled&&!p.ContactLost,"contact did not return");
    var sent=p.History.PrivateBills(p.Character,p.Floor);
    var completed=LkKills(sent.SingleOrDefault(b=>b.BillTypeId==done));
    Check(completed.SequenceEqual(all),$"the upload carries the turned-in bill at [{string.Join(",",completed)}], expected [{string.Join(",",all)}]");
    var progressed=LkKills(sent.SingleOrDefault(b=>b.BillTypeId==open));
    Check(progressed.Length>1&&progressed[0]==Math.Min(2,(int)targets[0].RequiredKills)&&progressed[1]==1,$"the open bill uploads [{string.Join(",",progressed)}]");
    Check(p.Flushes==1&&!p.History.Holding&&p.Disk!=disk,"the held reads were not saved once on return");
    Check(HuntSyncOutboxPolicy.Counts(p.History.PreparePrivateExport(p.Character)).Where(c=>c.Bill==done).Sum(c=>c.Kills)==all.Sum(),"the export lost the turned-in bill's kills");
});
// 0.0.126.1 consent: under an explicit Site decision the retention box and the local Hunts flag are not consent, so
// changing them keeps the grant floor. Before, a change during an outage restarted the floor at the return, past every kill
// held or kept meanwhile, so a bill turned in during the outage still lost its kills. The Site's decisions still move it.
async Task LkBoxTicks(Plugin p,bool on){p.LocalRetention(on);p.Tick();await Task.Delay(300);p.Tick();}
async Task LkReturn(Plugin p){p.PresenceError=new HttpRequestException("blocked");await p.Renew(Presence(current));p.PresenceError=null;await Task.Delay(5);await p.Presence(Presence(current));}
HuntBillItemSnapshot LkTurnedIn(int bill)=>new(Guid.NewGuid().ToString("N"),SiteClock.UtcNow,NativeCompatibility.November.GameBuild,HuntBillRetentionPolicy.RunningCollectorVersion,"sdk",
    [new((byte)bill,ids[bill],"absent_confirmed")]);
await Case("LK5 the retention box or the local Hunts flag changed mid-outage keeps the floor: a bill turned in meanwhile uploads every kill",async()=>{
    const int done=18;var all=targets.Select(t=>(int)t.RequiredKills).ToArray();
    foreach(var how in new[]{"box ticked","box ticked then unticked","local Hunts flag on then off"}){
        using var p=new Plugin();await p.Presence(Presence(current));
        Check(p.History.Observe(p.Character,[LkBillOf(done,[0,1],SiteClock.UtcNow)]),how+": before the outage");
        var floor=p.Floor;var fresh=p.HuntFresh;
        p.Lapse();await Task.Delay(5);
        p.History.Observe(p.Character,[LkBillOf(done,[1,1,1],SiteClock.UtcNow)]);
        if(how=="box ticked") await LkBoxTicks(p,true);
        else if(how=="box ticked then unticked"){await LkBoxTicks(p,true);await LkBoxTicks(p,false);}
        else{p.LocalHunts(true);p.LocalHunts(false);await Task.Delay(300);p.Tick();}
        await Task.Delay(5);
        p.History.Observe(p.Character,[LkBillOf(done,all,SiteClock.UtcNow)]);
        p.History.MarkEnded(p.Character,LkTurnedIn(done));
        await LkReturn(p);
        Check(p.Enabled&&!p.ContactLost,how+": contact did not return");
        Check(p.HuntFresh==fresh&&p.Floor==floor,$"{how}: the floor moved ({floor:O} -> {p.Floor:O})");
        var sent=LkKills(p.History.PrivateBills(p.Character,p.Floor).SingleOrDefault(b=>b.BillTypeId==done));
        Check(sent.SequenceEqual(all),$"{how}: the upload carries the turned-in bill at [{string.Join(",",sent)}], expected [{string.Join(",",all)}]");
    }
});
await Case("LK6 the Site turns Hunts OFF during the outage (the box changed too): nothing read in the lapse is uploaded, and Hunts ON again starts a new floor",async()=>{
    const int done=18;var all=targets.Select(t=>(int)t.RequiredKills).ToArray();
    using var p=new Plugin();await p.Presence(Presence(current));
    Check(p.History.Observe(p.Character,[LkBillOf(done,[0,1],SiteClock.UtcNow)]),"before the outage");
    var floor=p.Floor;var fresh=p.HuntFresh;
    p.Lapse();await Task.Delay(5);
    p.History.Observe(p.Character,[LkBillOf(done,[1,1,1],SiteClock.UtcNow)]);
    await LkBoxTicks(p,true);await LkBoxTicks(p,false);
    await Task.Delay(5);p.History.Observe(p.Character,[LkBillOf(done,all,SiteClock.UtcNow)]);
    var last=SiteClock.UtcNow;
    await p.Presence(Presence(current,enabled:false));
    Check(!p.Enabled&&!p.History.Holding&&p.History.HeldExport(p.Character) is null,"Hunts OFF: the outage reads are still held or the uploads still allowed");
    await Task.Delay(20);await p.Presence(Presence(current));
    Check(p.Enabled&&p.HuntFresh>fresh&&p.Floor>last,$"Hunts ON again kept the old floor ({floor:O} -> {p.Floor:O})");
    Check(p.History.PrivateBills(p.Character,p.Floor).Length==0,"something read during the lapse is uploadable after the Site's OFF");
});
// 0.0.121 item 1: an upload never carries a bill another build observed; the Site checks a bill's
// catalog only when its version is the device's (personal-intake-routes.mjs:73-83), so one kept 0.0.119 bill refused it all.
await Case("0.0.121 item 1: a kept bill from another build is left out of every upload, listed for the skip line, never deleted, and re-stamped when seen again",async()=>{
    using var p=new Plugin();var key=p.Character;var now=SiteClock.UtcNow;var floor=now.AddMinutes(-5);
    var history=new HuntBillRetention{LocalRetentionEnabled=true};
    var policy=new HuntBillRetentionPolicy(history){SiteRetentionAuthorized=()=>true};
    var billType=(byte)input["billTypeId"]!.GetValue<int>();
    HuntBillObservation Bill(string version,DateTime at)=>new(billType,"daily",1,input["orderId"]!.GetValue<uint>(),ids[18],targets,at,NativeCompatibility.November.GameBuild,version){SourceEvidence=HuntObservationAdmission.KeyItemEvidence};
    Check(HuntBillRetentionPolicy.RunningCollectorVersion!="0.0.119.0"&&HuntBillRetentionPolicy.RunningCollectorVersion!="unavailable","fixture needs a real running version");
    Check(policy.Observe(key,[Bill("0.0.119.0",now)]),"retention refused the older build's bill");
    Check(policy.PrivateBills(key,floor).Length==0,"an older build's bill reached the split upload");
    var skipped=policy.SkippedForVersion(key,floor);
    Check(skipped.Length==1&&skipped[0].BillTypeId==billType&&skipped[0].CollectorVersion=="0.0.119.0","skip list: "+string.Join(",",skipped));
    Check(policy.SkippedForVersion(key,now.AddMinutes(1)).Length==0,"a bill below the floor is listed as skipped (it would not be sent anyway)");
    var threw=false;try{policy.PreparePrivateExport(key);}catch(InvalidOperationException){threw=true;}
    Check(threw,"the legacy export sent an older build's bill");
    Check(!policy.PreparePrivateExport(key,allowEmpty:true).Contains("0.0.119.0",StringComparison.Ordinal),"the allow-empty export carried an older build's bill");
    Check(history.Characters.Single(c=>c.LocalCharacterKey==key).Bills.Count==1,"the older build's bill was deleted, not kept");
    // The game shows the bill again: this build re-stamps it, it uploads, and nothing is skipped.
    Check(policy.Observe(key,[Bill(HuntBillRetentionPolicy.RunningCollectorVersion,now.AddSeconds(1))]),"a re-observed bill was not re-stamped");
    var sent=policy.PrivateBills(key,floor);
    Check(sent.Length==1&&sent[0].CollectorVersion==HuntBillRetentionPolicy.RunningCollectorVersion,"the re-stamped bill did not upload");
    Check(policy.SkippedForVersion(key,floor).Length==0&&policy.PreparePrivateExport(key).Contains(HuntBillRetentionPolicy.RunningCollectorVersion,StringComparison.Ordinal),"a re-stamped bill still skipped");
    await Task.CompletedTask;
});
// Forgejo #1615, desynthesis results while Gillions is away. The real presence, permission, queue and send code.
const string otherChoice="44444444-4444-4444-8444-444444444444";
string Desynthesis(bool enabled=true,string gen=generation,bool decided=true)=>Presence(null,mutate:root=>{
    if(decided)root["permissionAuthority"]!["permissions"]!["desynthesisResults"]=new JsonObject{["scope"]="device",["state"]="explicit",["enabled"]=enabled,["generation"]=gen,["decidedAt"]=SiteClock.UtcNow.AddMinutes(-1)};
    ((JsonArray)root["personalObservations"]!["resources"]!).Add(new JsonObject{["resourceType"]="desynthesis_results",["schemaVersion"]=1,
        ["collectorSchema"]="desynthesis-results-v1",["capability"]="desynthesis_results_v1",["maxPayloadBytes"]=65536});
});
async Task<Plugin> Desynthing() {
    var p=new Plugin();p.Handler.Status=201;await p.Presence(Desynthesis());
    Check(p.Desynth(5001)&&p.DesynthWaiting==1&&p.Handler.Calls==0,"a result was not taken while sharing is on");return p;
}
uint[] SentItems(Plugin p)=>p.Handler.Bodies.SelectMany(body=>JsonNode.Parse(body)!["payload"]!["observations"]!.AsArray()).Select(row=>row!["sourceItemId"]!.GetValue<uint>()).ToArray();
Exception Answer(int status)=>new GillionsHttpException("SYNTHETIC","synthetic",status,null);
var away=new (string Name,Func<Plugin,Task> Leave)[] {
    ("the 30 s permission runs out",p=>{p.Lapse();return Task.CompletedTask;}),
    ("the connection is lost",async p=>{p.PresenceError=new HttpRequestException("synthetic");await p.Presence("");p.Lapse();}),
    ("Gillions answers with HTTP 500",async p=>{p.PresenceError=Answer(500);await p.Presence("");}),
    ("Gillions answers with HTTP 503, twice",async p=>{p.PresenceError=Answer(503);await p.Presence("");await p.Presence("");}),
    ("Gillions answers with HTTP 429, and the 30 s run out",async p=>{p.PresenceError=Answer(429);await p.Presence("");p.Lapse();}),
};
foreach(var (name,leave) in away) await Case("desynthesis results wait while "+name,async()=>{
    using var p=await Desynthing();await leave(p);
    Check(p.DesynthWaiting==1,"the waiting result was dropped");
    Check(p.Desynth(5002)&&p.DesynthWaiting==2,"a result made meanwhile was not taken");
    await p.DesynthTick();Check(p.Handler.Calls==0,"something was sent without a fresh permission");
    p.PresenceError=null;await p.Presence(Desynthesis());await p.DesynthTick();
    Check(p.Handler.Calls==1&&SentItems(p).SequenceEqual([5001u,5002u])&&p.DesynthWaiting==0,"the results did not go out once, in order, after contact came back");
    await p.DesynthTick();Check(p.Handler.Calls==1,"the results went out twice");
});
var ended=new (string Name,Func<Plugin,Task> End)[] {
    ("sharing is switched off meanwhile",p=>p.Presence(Desynthesis(false))),
    ("sharing is switched off and on again meanwhile",p=>p.Presence(Desynthesis(true,otherChoice))),
    ("Gillions no longer names the choice",p=>p.Presence(Desynthesis(decided:false))),
    ("Gillions refuses this PC (HTTP 401)",async p=>{p.PresenceError=Answer(401);await p.Presence("");}),
    ("Gillions refuses this PC (HTTP 403)",async p=>{p.PresenceError=Answer(403);await p.Presence("");}),
    ("the answer has no usable permissions",p=>p.Presence(Presence(null,mutate:root=>root["permissionAuthority"]!["revision"]=2))),
    ("the character logs out",p=>{p.Logout();return Task.CompletedTask;}),
    ("another character is played",p=>{p.ChangeCharacter(456);return Task.CompletedTask;}),
    ("this PC is paired again",p=>{p.ChangeSession();return Task.CompletedTask;}),
};
foreach(var (name,end) in ended) foreach(var afterError in new[]{false,true})
    await Case($"waiting desynthesis results are dropped when {name}{(afterError?", after an HTTP 500":", after a lapse")}",async()=>{
        using var p=await Desynthing();
        if(afterError){p.PresenceError=Answer(500);await p.Presence("");p.PresenceError=null;}else p.Lapse();
        Check(p.DesynthWaiting==1,"the result did not wait before the case begins");
        await end(p);await p.DesynthTick();
        Check(p.DesynthWaiting==0&&p.Handler.Calls==0,"the results stayed or went out");
        p.PresenceError=null;await p.Presence(Desynthesis());await p.DesynthTick();
        Check(p.DesynthWaiting==0&&p.Handler.Calls==0,"dropped results came back");
    });
await Case("nothing is taken before Gillions has said On once, whatever goes wrong",async()=>{
    using var p=new Plugin();Check(!p.Desynth(5001),"taken before the first contact");
    p.PresenceError=Answer(500);await p.Presence("");Check(!p.Desynth(5001),"taken after an error as the first answer");
    p.PresenceError=null;await p.Presence(Desynthesis(false));Check(!p.Desynth(5001),"taken while Off");
    p.Lapse();Check(!p.Desynth(5001),"taken after an Off ran out");
    p.PresenceError=Answer(500);await p.Presence("");Check(!p.Desynth(5001)&&p.DesynthWaiting==0,"taken while Off, after an error");
});
await Case("a batch whose answer never came keeps its number and its events",async()=>{
    using var p=await Desynthing();p.Handler.Throw=new HttpRequestException("synthetic");await p.DesynthTick();
    Check(p.Handler.Calls==1&&p.DesynthWaiting==1,"a failed send dropped the result");p.Handler.Throw=null;p.Handler.Status=500;p.DesynthRetryNow();await p.DesynthTick();
    var first=JsonNode.Parse(p.Handler.Bodies.Single())!;Check(p.DesynthWaiting==1,"an HTTP 500 to the upload dropped the result");
    p.PresenceError=Answer(502);await p.Presence("");p.Lapse();p.PresenceError=null;p.Handler.Status=201;await p.Presence(Desynthesis());p.DesynthRetryNow();await p.DesynthTick();
    Check(p.DesynthWaiting==0&&p.Handler.Bodies.Count==2&&JsonNode.DeepEquals(first,JsonNode.Parse(p.Handler.Bodies[1])),"the same results went out under another number");
});
foreach(var (name,status,after) in new (string,int,TimeSpan?)[]{("Gillions asked for a wait of 10 minutes",429,TimeSpan.FromMinutes(10)),("Gillions refused the batch",400,null)})
    await Case($"kept desynthesis results keep their wait after a presence error when {name}",async()=>{
        using var p=await Desynthing();p.Handler.Status=status;p.Handler.RejectionBody="{\"ok\":false,\"code\":\"SYNTHETIC\",\"error\":\"synthetic\"}";p.Handler.RetryAfter=after;await p.DesynthTick();
        Check(p.Handler.Calls==1&&p.DesynthWaiting==1,"the answer dropped the result");p.Handler.Status=201;
        p.PresenceError=Answer(503);await p.Presence("");p.Lapse();p.PresenceError=null;await p.Presence(Desynthesis());await p.DesynthTick();
        Check(p.Handler.Calls==1&&p.DesynthWaiting==1,"the results went out before the time");
        p.DesynthRetryNow();await p.DesynthTick();Check(p.Handler.Calls==2&&p.DesynthWaiting==0,"the results did not go out after the wait");
        await p.Presence(Desynthesis(false));await p.Presence(Desynthesis(true,otherChoice));p.Handler.Status=status;Check(p.Desynth(5003),"not taken after a new choice");await p.DesynthTick();
        await p.Presence(Desynthesis(false));await p.Presence(Desynthesis());p.Handler.Status=201;Check(p.Desynth(5004),"not taken after a new choice");await p.DesynthTick();
        Check(p.Handler.Calls==4&&p.DesynthWaiting==0,"an old wait held up the results of a new choice");
    });
await Case("a wait after a lost connection ends when contact comes back",async()=>{
    using var p=await Desynthing();p.Handler.Throw=new HttpRequestException("synthetic");await p.DesynthTick();p.Handler.Throw=null;
    p.PresenceError=new HttpRequestException("synthetic");await p.Presence("");p.Lapse();p.PresenceError=null;await p.Presence(Desynthesis());await p.DesynthTick();
    Check(p.Handler.Calls==2&&p.DesynthWaiting==0,"the results still waited");
});
// Forgejo #1615: one result Gillions can't take must not hold up the others. 90xx are items it doesn't know.
string Receipt(object? skipped=null)=>skipped is null?JsonSerializer.Serialize(new{ok=true,snapshotId=Guid.NewGuid(),unchanged=false,receivedAt=SiteClock.UtcNow})
    :JsonSerializer.Serialize(new{ok=true,snapshotId=Guid.NewGuid(),unchanged=false,receivedAt=SiteClock.UtcNow,skipped});
(string Id,uint Item)[] Rows(string body)=>JsonNode.Parse(body)!["payload"]!["observations"]!.AsArray().Select(row=>(row!["eventId"]!.GetValue<string>(),row["sourceItemId"]!.GetValue<uint>())).ToArray();
bool Unknown(uint item)=>item is >=9000 and <9100;
var stored=new List<uint>();
(int,string) RefusesAll(string body) {var rows=Rows(body);if(rows.Any(row=>Unknown(row.Item)))return(400,"{\"ok\":false,\"code\":\"INVALID_DESYNTHESIS_RESULTS\",\"error\":\"synthetic\"}");stored.AddRange(rows.Select(row=>row.Item));return(201,Receipt());}
(int,string) LeavesOut(string body) {var rows=Rows(body);stored.AddRange(rows.Where(row=>!Unknown(row.Item)).Select(row=>row.Item));return(201,Receipt(rows.Where(row=>Unknown(row.Item)).Select(row=>new{eventId=row.Id,reason="UNKNOWN_ITEM"}).ToArray()));}
await Case("one unknown item in 200 results: the others go out, and it is set aside",async()=>{
    using var p=await Desynthing();stored.Clear();p.Handler.Answer=RefusesAll;for(uint i=5002;i<=5200;i++)Check(p.Desynth(i==5130?9001u:i),"not taken");
    for(var i=0;i<40&&p.DesynthWaiting>0;i++)await p.DesynthTick();
    Check(stored.SequenceEqual(Enumerable.Range(5001,200).Where(item=>item!=5130).Select(item=>(uint)item))&&p.DesynthAside==1,"the others did not all go out once, in order");
    Check(p.Handler.Calls<=24,"too many requests: "+p.Handler.Calls); // two for each of the 8 halvings, then full batches again
    Check(p.DesynthAsideWait is >590_000 and <=600_000,"the first wait is not 10 minutes");
    var calls=p.Handler.Calls;await p.DesynthTick();Check(p.Handler.Calls==calls,"the result set aside went out before its time");
    Check(p.Desynth(5201),"not taken");await p.DesynthTick();Check(stored[^1]==5201&&p.DesynthWaiting==0,"a newer result waited");
});
await Case("a hundred results Gillions can't take: after three refused one by one all of them wait",async()=>{
    using var p=new Plugin();p.Handler.Status=201;await p.Presence(Desynthesis());stored.Clear();p.Handler.Answer=RefusesAll;for(uint i=0;i<100;i++)Check(p.Desynth(9000+i),"not taken");
    for(var i=0;i<200&&p.DesynthWaiting>0;i++)await p.DesynthTick();
    Check(p.Handler.Calls==9&&p.DesynthAside==100,"not 100, 50, 25, 12, 6, 3 and three single ones, but "+p.Handler.Calls); // it was one upload for each result
    Check(p.DesynthAsideWait is >590_000 and <=600_000,"the first wait is not 10 minutes");
    p.DesynthAsideDue();await p.DesynthTick();for(var i=0;i<200&&p.DesynthWaiting>0;i++)await p.DesynthTick();
    Check(p.Handler.Calls==12&&Rows(p.Handler.Bodies[9]).Single().Item==9003&&p.DesynthAsideWait is >1_190_000 and <=1_200_000,"not three others, then 20 minutes");
    Check(p.Desynth(9050),"not taken");await p.DesynthTick();Check(p.Handler.Calls==13&&p.DesynthAside==101&&p.DesynthWaiting==0,"a new one was not tried once");
    p.Handler.Answer=body=>{stored.AddRange(Rows(body).Select(row=>row.Item));return(201,Receipt());};p.DesynthAsideDue();for(var i=0;i<200&&p.DesynthWaiting+p.DesynthAside>0;i++)await p.DesynthTick();
    Check(stored.Count==101&&stored.Distinct().Count()==100,"they did not all go out once Gillions knows the items");
});
await Case("three results Gillions can't take in front of others: the others go first the next time",async()=>{
    using var p=new Plugin();p.Handler.Status=201;await p.Presence(Desynthesis());stored.Clear();p.Handler.Answer=RefusesAll;foreach(var i in new uint[]{9001,9002,9003,5001,5002,5003,5004,5005})Check(p.Desynth(i),"not taken");
    for(var i=0;i<40&&p.DesynthWaiting>0;i++)await p.DesynthTick();Check(stored.Count==0&&p.DesynthAside==8,"not all set aside");
    p.DesynthAsideDue();await p.DesynthTick();for(var i=0;i<40&&p.DesynthWaiting>0;i++)await p.DesynthTick();
    Check(stored.SequenceEqual([5001u,5002u,5003u,5004u,5005u])&&p.DesynthAside==3,"the others were held up again");
});
await Case("a success between them starts the count again",async()=>{
    using var p=new Plugin();p.Handler.Status=201;await p.Presence(Desynthesis());stored.Clear();p.Handler.Answer=RefusesAll;foreach(var i in new uint[]{9001,9002,5001,9003,9004,5002})Check(p.Desynth(i),"not taken");
    for(var i=0;i<40&&p.DesynthWaiting>0;i++)await p.DesynthTick();Check(stored.SequenceEqual([5001u,5002u])&&p.DesynthAside==4,"results were set aside untried");
});
await Case("a success names left-out results: they are set aside and offered again, later each time",async()=>{
    using var p=await Desynthing();stored.Clear();p.Handler.Answer=LeavesOut;Check(p.Desynth(9001)&&p.Desynth(5003)&&p.Desynth(9002),"not taken");await p.DesynthTick();
    Check(p.Handler.Calls==1&&stored.SequenceEqual([5001u,5003u])&&p.DesynthWaiting==0&&p.DesynthAside==2,"the left-out results were dropped, or held up the rest");
    var ids=Rows(p.Handler.Bodies[0]).Where(row=>Unknown(row.Item)).ToArray();
    foreach(var minutes in new[]{20,40,80}) {p.DesynthAsideDue();await p.DesynthTick();
        Check(Rows(p.Handler.Bodies[^1]).SequenceEqual(ids)&&p.DesynthAside==2&&p.DesynthAsideWait>(minutes*60-10)*1000L&&p.DesynthAsideWait<=minutes*60_000L,"not the same results again, or not "+minutes+" minutes");}
    p.DesynthAsideDue();p.Handler.Answer=_=>(201,Receipt());await p.DesynthTick();Check(p.DesynthAside==0&&p.DesynthWaiting==0&&p.Handler.Calls==5,"not done once Gillions knows the items");
});
await Case("an answer with an odd list of left-out results is still a success",async()=>{
    foreach(var odd in new object[]{"text",7,new object[]{1,"x",new{reason="UNKNOWN_ITEM"},new{eventId=5},new{eventId="someoneelse12345"}}}) {
        using var p=await Desynthing();p.Handler.Answer=_=>(200,Receipt(odd));await p.DesynthTick();Check(p.DesynthWaiting==0&&p.DesynthAside==0&&p.Handler.Calls==1,"not accepted");}
});
await Case("another refusal of the upload neither splits the batch nor sets anything aside",async()=>{
    foreach(var body in new[]{"{\"ok\":false,\"code\":\"INVALID_NONCE\",\"error\":\"synthetic\"}","<html>INVALID_DESYNTHESIS_RESULTS</html>"}) {
        using var p=await Desynthing();p.Desynth(5002);p.Handler.Answer=_=>(400,body);await p.DesynthTick();p.DesynthRetryNow();await p.DesynthTick();
        Check(p.DesynthWaiting==2&&p.DesynthAside==0&&p.Handler.Calls==2&&Rows(p.Handler.Bodies[1]).Length==2,"split or set aside");}
});
await Case("results set aside end with a logout or a new choice, and count in the 500 kept",async()=>{
    foreach(var end in new Func<Plugin,Task>[]{p=>{p.Logout();return Task.CompletedTask;},p=>p.Presence(Desynthesis(false))}) {
        using var p=await Desynthing();p.Handler.Answer=LeavesOut;p.Desynth(9001);await p.DesynthTick();Check(p.DesynthAside==1,"not set aside");await end(p);await p.DesynthTick();Check(p.DesynthAside==0,"kept");}
    using var full=await Desynthing();full.Handler.Answer=LeavesOut;full.Desynth(9001);full.Desynth(9002);await full.DesynthTick();
    for(uint i=0;i<499;i++)full.Desynth(6000+i);Check(full.DesynthWaiting==499&&full.DesynthAside==1,"the oldest result set aside did not go first");
    full.Desynth(6600);full.Desynth(6601);Check(full.DesynthWaiting==500&&full.DesynthAside==0,"more than 500 kept");
});
// #1967: the real presence path against a server whose clock differs from this PC's. An answer counts on a PC that is off by any
// amount; a PC that was ahead starts its session over first and its next presence counts.
foreach(var own in new[]{false,true})foreach(var ahead in new double[]{2,-2,5,-5,60,-60,600,-600,9*3600,-9*3600,0})await Case($"presence sets the clock: Gillions' clock {ahead} s from this PC's, own time {own}",async()=>{
    using var p=new Plugin();p.ServerAhead=ahead;p.OwnTime=own;
    void OnServerTime(JsonObject r){var a=r["permissionAuthority"]!.AsObject();var at=DateTime.UtcNow.AddSeconds(ahead);a["issuedAt"]=at;a["expiresAt"]=at.AddSeconds(30);
        foreach(var permission in a["permissions"]!.AsObject())permission.Value!["decidedAt"]=at.AddMinutes(-1);}
    var was=SiteClock.UtcNow-DateTime.UtcNow;var back=was.TotalSeconds>ahead+1.5;
    p.Pressed=true;await p.Presence(Presence(current,mutate:OnServerTime));p.NextFrame();Check(p.Pressed,"a Sync now that waited for the answer was dropped");
    Check(p.Resets==(back?1:0)&&p.Generation=="g",$"from {was.TotalSeconds:F1} s: {p.Resets} sessions started over");
    Check(p.Enabled!=back,back?"an answer measured on the wrong clock was used":"the answer was refused");
    Check(p.Repairs==p.Reliability.Count(line=>line=="journal:ClockSet")&&(!back||p.Repairs==1),"kept times and the sync log follow the clock");
    if(back){await p.Presence(Presence(current,mutate:OnServerTime));Check(p.Enabled&&p.Resets==1,"the next answer was refused, or started over again");}
    // The plugin's clock is read first: a pause between the two reads must not make it look ahead.
    double Behind(double by){var ours=SiteClock.UtcNow;return (DateTime.UtcNow.AddSeconds(by)-ours).TotalSeconds;}
    var off=Behind(ahead);
    Check(SiteClock.Shared.Settled&&off is >=0 and <1.5,$"the clock is {off:F2} s behind Gillions");
    // A refusal names the time as well; one without Date proves nothing.
    p.PresenceStatus=System.Net.HttpStatusCode.Forbidden;p.ServerAhead=ahead+90;await p.Presence("{}");
    Check(Behind(ahead+90) is >=0 and <1.5,"a refusal did not set the clock");
    p.ServerAhead=ahead;await p.Presence("{}");p.PresenceStatus=System.Net.HttpStatusCode.OK;
    // Another address says something about its own clock only.
    var before=SiteClock.UtcNow-DateTime.UtcNow;p.ServerAhead=ahead+7200;
    await p.Presence(Presence(current,mutate:OnServerTime),"https://example.invalid");
    Check((SiteClock.UtcNow-DateTime.UtcNow-before).Duration()<TimeSpan.FromSeconds(.5),"another address moved the clock");
});
Console.WriteLine(JsonSerializer.Serialize(new {fixtureOnly=true,sourceVariant="maintained-source",passed,failed,assertions,results},new JsonSerializerOptions{WriteIndented=true}));
return failed==0?0:1;
