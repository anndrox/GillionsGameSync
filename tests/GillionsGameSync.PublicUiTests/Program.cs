using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

// Offline actual candidate Draw methods; no plugin constructor/services,
// Windows input, browser, game or network. 0.0.127 (design v9.1 sections 3 and 7): one Gillions window whose page comes
// from the GillionsPage enum (no tabs to click), and the Hunt overlay fits its rows (up to 8, then scrolls; owner ruling B). C# is needed for the typed .NET
// ImGui API; Python rasterizes its actual triangles, not a second UI design.
if(args.Length is not (3 or 4) || (args.Length==4 && args[3] is not ("final" or "hunts" or "polish" or "fates"))) throw new ArgumentException("Exact DLL, Dalamud library directory, output directory, optional final, hunts, polish or fates subset required.");
string binary=Path.GetFullPath(args[0]),libs=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);
Directory.CreateDirectory(output);
AssemblyLoadContext.Default.Resolving+=(_,name)=>{var file=Path.Combine(libs,name.Name+".dll");return File.Exists(file)?AssemblyLoadContext.Default.LoadFromAssemblyPath(file):null;};
NativeLibrary.Load(Path.Combine(libs,"cimgui.dll"));
var assembly=AssemblyLoadContext.Default.LoadFromAssemblyPath(binary);
using(var asset=assembly.GetManifestResourceStream("GillionsGameSync.Branding.png") ?? throw new InvalidOperationException("Exact packaged approved icon missing.")) {
    using var destination=File.Create(Path.Combine(output,"branding.png"));asset.CopyTo(destination);
}
// #1666: the update window's three link icons, each its own texture, drawn from the packaged PNGs (PP 12-26: the real icons).
string[] linkIcons=["discord","github","patreon"];
foreach(var icon in linkIcons) {
    using var asset=assembly.GetManifestResourceStream("GillionsGameSync.Icons."+icon+".png") ?? throw new InvalidOperationException("Packaged link icon missing: "+icon);
    using var destination=File.Create(Path.Combine(output,"icon-"+icon+".png"));asset.CopyTo(destination);
}
object Proxy(Type type,Func<MethodInfo,object?[],object?> handler) {
    var proxy=DispatchProxy.Create(type,typeof(TextureFixtureProxy));((TextureFixtureProxy)proxy).Handler=handler;return proxy;
}
var textureWrapType=Assembly.Load("Dalamud").GetType("Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap",true)!;
// Texture 2 is Branding.png; 3, 4 and 5 are the Discord, GitHub and Patreon icons (64 px), as render-public-ui.py reads them.
object Shared(ulong id,int size) {
    var wrap=Proxy(textureWrapType,(m,a)=>m.Name switch { "get_Handle"=>new ImTextureID(id),"get_Width" or "get_Height"=>size,"get_Size"=>new Vector2(size),_=>null });
    return Proxy(Assembly.Load("Dalamud").GetType("Dalamud.Interface.Textures.ISharedImmediateTexture",true)!,(m,a)=> {
        if(m.Name=="TryGetWrap") { a[0]=wrap;a[1]=null;return true; }throw new InvalidOperationException("Unexpected texture fixture call: "+m.Name);
    });
}
var shared=Shared(2ul,128);
var iconTextures=linkIcons.Select((icon,i)=>("GillionsGameSync.Icons."+icon+".png",Shared(3ul+(ulong)i,64))).ToDictionary(p=>p.Item1,p=>p.Item2);
var provider=Proxy(Assembly.Load("Dalamud").GetType("Dalamud.Plugin.Services.ITextureProvider",true)!,(m,a)=> {
    if(m.Name=="GetFromManifestResource"&&Equals(a[1],"GillionsGameSync.Branding.png"))return shared;
    // #1666: the update window's three link icons.
    if(m.Name=="GetFromManifestResource"&&a[1] is string icon&&iconTextures.TryGetValue(icon,out var iconTexture))return iconTexture;
    throw new InvalidOperationException("Unexpected texture provider call: "+m.Name);
});
Type T(string n)=>assembly.GetType("GillionsGameSync."+n,true)!;
const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
object New(string n,params object?[] values)=>Activator.CreateInstance(T(n),values)!;
bool testing=assembly.GetName().Name=="GillionsGameSyncTest";
Action noop=()=>{};
var pageType=T("GillionsPage");
static void IgnorePage<P>(P page) { }
Delegate PageChosen()=>Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(pageType),
    ((Action<int>)IgnorePage).Method.GetGenericMethodDefinition().MakeGenericMethod(pageType));
object Windows(int page)=>Activator.CreateInstance(T("PublicGameSyncUi"),flags,null,
    [noop,noop,noop,Activator.CreateInstance(T("HuntProgressState"),true)!,(Func<bool>)(()=>false),noop,noop,PageChosen(),noop,
     Enum.ToObject(pageType,Math.Max(0,page)),false,false,testing],null)!;
// page: GillionsPage (0 Status, 1 Hunts, 2 Settings, 3 Support); -1 for the pairing window and the overlay.
var cases=new[]{
    ("01-pairing-welcome","DrawPairingPublic",false,460f,1f,-1),
    ("02-pairing-connected","DrawPairingPublic",true,460f,1f,-1),
    ("03-pairing-failure-recovery","DrawPairingPublic",false,460f,1f,-1),
    ("04-pairing-connecting","DrawPairingPublic",false,460f,1f,-1),
    ("05-pairing-next-different","DrawPairingPublic",true,460f,1f,-1),
    ("06-pairing-invalid-next","DrawPairingPublic",false,460f,1f,-1),
    ("07-pairing-welcome-150","DrawPairingPublic",false,460f,1.5f,-1),
    ("10-status-connected","DrawMainPublic",true,600f,1f,0),
    ("11-status-disconnected","DrawMainPublic",false,600f,1f,0),
    ("12-status-update-required","DrawMainPublic",true,600f,1f,0),
    ("13-status-site-unavailable","DrawMainPublic",true,600f,1f,0),
    ("14-status-independent-failure","DrawMainPublic",true,600f,1f,0),
    ("15-status-waiting","DrawMainPublic",true,600f,1f,0),
    ("16-status-shared-unavailable","DrawMainPublic",true,600f,1f,0),
    ("17-status-narrow","DrawMainPublic",true,520f,1f,0),
    ("18-status-125","DrawMainPublic",true,600f,1.25f,0),
    ("19-status-150","DrawMainPublic",true,600f,1.5f,0),
    ("20-hunts-bills","DrawMainPublic",true,600f,1f,1),
    ("21-hunts-narrow","DrawMainPublic",true,520f,1f,1),
    ("22-hunts-empty","DrawMainPublic",true,600f,1f,1),
    ("23-hunts-fates","DrawMainPublic",true,600f,1f,1),
    ("24-hunts-fates-unavailable","DrawMainPublic",true,600f,1f,1),
    ("25-hunts-150","DrawMainPublic",true,600f,1.5f,1),
    ("26-hunts-route","DrawMainPublic",true,600f,1f,1),
    ("27-hunts-overlay-closed","DrawMainPublic",true,600f,1f,1),
    ("28-hunts-overlay-off","DrawMainPublic",true,600f,1f,1),
    ("29-hunts-overlay-closed-narrow","DrawMainPublic",true,520f,1f,1),
    ("30-settings","DrawMainPublic",true,600f,1f,2),
    ("31-settings-150","DrawMainPublic",true,600f,1.5f,2),
    ("32-settings-disconnected","DrawMainPublic",false,600f,1f,2),
    ("40-support","DrawMainPublic",true,600f,1f,3),
    ("41-support-150","DrawMainPublic",true,600f,1.5f,3),
    ("50-overlay-multiple","DrawHuntProgress",true,300f,1f,-1),
    ("51-overlay-one-left","DrawHuntProgress",true,300f,1f,-1),
    ("52-overlay-complete","DrawHuntProgress",true,300f,1f,-1),
    ("53-overlay-updating","DrawHuntProgress",true,300f,1f,-1),
    ("54-overlay-all-complete","DrawHuntProgress",true,300f,1f,-1),
    ("55-overlay-long-name-150","DrawHuntProgress",true,300f,1.5f,-1),
    ("56-overlay-duplicate-names","DrawHuntProgress",true,300f,1f,-1),
    ("57-overlay-current-area-empty","DrawHuntProgress",true,300f,1f,-1),
    ("58-overlay-ten-rows","DrawHuntProgress",true,220f,1f,-1),
    ("59-overlay-wide","DrawHuntProgress",true,480f,1f,-1),
    ("60-overlay-125","DrawHuntProgress",true,300f,1.25f,-1),
    // #1666: the update window after an update over two versions, its Credits page, and at 150 %.
    ("70-update-notes","DrawUpdateNotes",true,560f,1f,-1),
    ("71-update-credits","DrawUpdateNotes",true,560f,1f,-1),
    ("72-update-notes-150","DrawUpdateNotes",true,560f,1.5f,-1),
    // #1666: the real embedded notes of this build, at the default size and the smallest, at the top and at the end.
    ("73-update-notes-final","DrawUpdateNotes",true,560f,1f,-1),
    ("74-update-notes-final-scroll-bottom","DrawUpdateNotes",true,560f,1f,-1),
    ("75-update-notes-final-min","DrawUpdateNotes",true,560f,1f,-1),
    ("76-update-notes-final-min-scroll-bottom","DrawUpdateNotes",true,560f,1f,-1),
};
if(args.Length==4 && args[3]=="final") {
    string[] selected=["01","03","10","12","17","19","20","21","23","30","40","50","54","58"];
    cases=cases.Where(c=>selected.Contains(c.Item1[..2])).ToArray();
}
if(args.Length==4 && args[3]=="hunts") cases=cases.Where(c=>c.Item1.Contains("-hunts-")||c.Item1.Contains("-overlay-")).ToArray();
if(args.Length==4 && args[3]=="fates") cases=cases.Where(c=>c.Item1.Contains("hunts-fates")).ToArray();
if(args.Length==4 && args[3]=="polish") cases=cases.Where(c=>c.Item1 is
    "01-pairing-welcome" or "10-status-connected" or "03-pairing-failure-recovery"
    or "20-hunts-bills" or "30-settings" or "40-support").ToArray();
foreach(var (name,method,paired,width,scale,page) in cases) {
    object plugin=RuntimeHelpers.GetUninitializedObject(T("Plugin"));
    void Set(string field,object? v)=>T("Plugin").GetField(field,flags)!.SetValue(plugin,v);
    // GetUninitializedObject skips field initializers: set the ones the drawn pages use.
    void SetNew(string field) { var f=T("Plugin").GetField(field,flags); if(f is not null && f.GetValue(plugin) is null) f.SetValue(plugin,NewField(f.FieldType)); }
    foreach(var f in T("Plugin").GetFields(flags).Where(f=>f.FieldType.IsGenericType&&f.FieldType.GetGenericTypeDefinition().Name.StartsWith("HuntRowHold")))
        f.SetValue(plugin,Activator.CreateInstance(f.FieldType,flags,null,[HoldKey(f.FieldType.GetGenericArguments()[0])],null));
    foreach(var field in new[]{"sectionOpen","characterNoticesShown","huntRouteClick","permissionAuthority","huntClock","siteClock"}) SetNew(field);
    Set("backgroundObservation",Activator.CreateInstance(T("BackgroundObservation"),[(Action<string,Exception>)((_,_)=>{}),null]));
    // TEST route state as its field initializers leave it: no plan, nothing followed or skipped (the bill view).
    foreach(var f in T("Plugin").GetFields(flags).Where(f=>f.Name.StartsWith("huntRoute",StringComparison.Ordinal)&&!f.FieldType.IsValueType&&f.GetValue(plugin) is null)) {
        var type=f.FieldType;
        object? value=type==typeof(string) ? null : type.IsArray ? Array.CreateInstance(type.GetElementType()!,0)
            : type.GetField("Empty",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(null)
            ?? (type.IsClass && !type.IsAbstract && type.GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,Type.EmptyTypes) is not null ? Activator.CreateInstance(type,true) : null);
        if(value is not null) f.SetValue(plugin,value);
    }
    var windows=Windows(page);
    Set("publicUi",windows);
    Set("textureProvider",provider);
    var config=Activator.CreateInstance(T("PluginConfiguration"))!;
    config.GetType().GetProperty("ShowHuntProgress")!.SetValue(config,!name.Contains("overlay-off"));
    if(paired) config.GetType().GetProperty("ActiveSession")!.SetValue(config,New("PairedSession",1,testing?"https://test.gillions.app":"https://gillions.app","synthetic-device","synthetic-generation","synthetic-fingerprint"));
    Set("configuration",config);Set("uiPairingCode","");Set("uiServerAddress",testing?"https://test.gillions.app":"https://gillions.app");
    if(name.Contains("next-different")) {
        config.GetType().GetProperty("ActiveSession")!.SetValue(config,New("PairedSession",1,"https://gillions.app","synthetic-device","synthetic-generation","synthetic-fingerprint"));
        Set("pairingRepair",true);Set("uiServerAddress","https://test.gillions.app");
    }
    if(name.Contains("invalid-next"))Set("uiServerAddress","http://invalid.example/synthetic-secret");
    var health=New("PublicHealth",paired?"Connected":"Not connected",paired?"Example Character · Example World":"Character unavailable",
        paired?"Ready":"Gillions unavailable",paired?"Ready":"Gillions unavailable",paired?"Ready":"Gillions unavailable",paired?"Ready":"Gillions unavailable",
        paired?new DateTime(2026,10,7,12,0,0,DateTimeKind.Utc):null,testing?"Testing":"Public",assembly.GetName().Version!.ToString(4),"2026.09.15.0000.0000",null);
    if(name.Contains("waiting")) foreach(string field in new[]{"Hunts","PartyFinder","Fates","Market"})
        health.GetType().GetProperty(field)!.SetValue(health,"Waiting for supported context");
    if(name.Contains("update-required"))health.GetType().GetProperty("Connection")!.SetValue(health,"Update required");
    if(name.Contains("site-unavailable"))health.GetType().GetProperty("Connection")!.SetValue(health,"Gillions unavailable");
    if(name.Contains("independent-failure"))health.GetType().GetProperty("Fates")!.SetValue(health,"Temporarily unavailable");
    if(name.Contains("shared-unavailable")) {
        health.GetType().GetProperty("Connection")!.SetValue(health,"Gillions unavailable");
        foreach(string field in new[]{"Hunts","PartyFinder","Fates","Market"})health.GetType().GetProperty(field)!.SetValue(health,"Gillions unavailable");
    }
    Set("publicHealth",health);
    var ui=T("PluginUiSnapshot").GetField("Empty",BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!;
    ui=ui.GetType().GetMethod("<Clone>$")!.Invoke(ui,[])!;
    ui.GetType().GetProperty("Paired")!.SetValue(ui,paired);Set("uiState",ui);
    Set("pairingFailureMessage", name.Contains("failure-recovery")
        ? "Pairing did not complete at https://test.gillions.app. Create a fresh one-time code there and try again."
        : "");
    if(name.Contains("pairing-connecting"))ui.GetType().GetProperty("Pairing")!.SetValue(ui,true);
    var model=Activator.CreateInstance(T("HuntProgressState"),true)!;
    var rows=Array.CreateInstance(T("HuntProgressRow"),name.Contains("ten-rows")?10:name.Contains("overlay-wide")?4:name.Contains("duplicate-names")?3:name.Contains("multiple")?2:name.Contains("updating")||name.Contains("all-complete")||name.Contains("current-area-empty")?0:1);
    for(int i=0;i<rows.Length;i++) rows.SetValue(New("HuntProgressRow","fixture-"+i,
        name.Contains("duplicate-names")?(i==1?"Horned lizard":"Aspis"):name.Contains("long-name")?"An exceptionally long localized-like Hunt target name that wraps on multiple lines":i==0?"Example hunt target":"Another example hunt target",
        name.Contains("complete")?3:name.Contains("one-left")?2:1,3),i);
    T("HuntProgressState").GetProperty("Display",flags)!.SetValue(model,New("HuntProgressDisplay","Example current area",
        name.Contains("updating")?"Hunt progress updating…":name.Contains("all-complete")?"All Hunt targets in this zone are done.":name.Contains("current-area-empty")?"None of your Hunt targets are in this zone.":"",rows));
    if(name.Contains("overlay-closed")) T("HuntProgressState").GetField("suppressed",flags)!.SetValue(model,true);
    Set("huntProgress",model);
    var billRows = Array.CreateInstance(T("HuntTabBillRow"), 0);
    var markRows = Array.CreateInstance(T("HuntTabMark"), 0);
    var fatesFixture = name.Contains("hunts-fates");
    var huntsFixture = name.Contains("-hunts-");
    var emptyBills = name.EndsWith("-empty");
    object? MapPoint(uint targetId, uint mapId) {
        if (!huntsFixture || emptyBills) return null;
        var now = DateTime.UtcNow;
        var clock = T("WebsiteResponseClock").GetMethod("Capture", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [null, now, TimeSpan.Zero])!;
        var mapLink = Assembly.Load("Dalamud").GetType("Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload", true)!;
        var link = Activator.CreateInstance(mapLink, [1u, mapId, 24000, 20000])!;
        return New("HuntTabMapPoint", targetId, mapId, 1u, 1u, mapId, 0u, link, clock, now.AddMinutes(1));
    }
    if (huntsFixture && !emptyBills) {
        billRows = Array.CreateInstance(T("HuntTabBillRow"), fatesFixture ? 2 : 3);
        billRows.SetValue(New("HuntTabBillRow", (byte)0, 10u, false, (byte)1,
            New("HuntProgressRow", "daily-1", "Aspis", 2, 3), "Azys Lla", 100u, 50u, 0u, null), 0);
        billRows.SetValue(New("HuntTabBillRow", (byte)0, 10u, false, (byte)1,
            New("HuntProgressRow", "daily-2", fatesFixture ? "Example FATE target" : "Horned lizard", 1, 3),
            fatesFixture ? "Azys Lla" : "The Fringes", 101u, 51u, fatesFixture ? 1050u : 0u,
            fatesFixture ? "A Wrench in the Works" : null), 1);
        if (!fatesFixture) billRows.SetValue(New("HuntTabBillRow", (byte)1, 11u, true, (byte)1,
            New("HuntProgressRow", "weekly-1", "Weekly hunt target", 0, 1), "The Lochs", 102u, 52u, 0u, null), 2);
        markRows = Array.CreateInstance(T("HuntTabMark"), fatesFixture ? 1 : 2);
        markRows.SetValue(New("HuntTabMark", 200u, "Squonk", "The Sea of Clouds", DateTime.UtcNow.AddMinutes(-4), MapPoint(200u, 53u)), 0);
        if (!fatesFixture) markRows.SetValue(New("HuntTabMark", 201u, "Gnath Cometdrone", "The Dravanian Forelands", null, null), 1);
    }
    var bills = New("HuntTabBills", billRows, emptyBills, huntsFixture ? long.MaxValue : 0L);
    Set("huntTab", New("HuntsTabView", emptyBills ? "Location: sharing off" : name.EndsWith("unavailable")
        ? "Location: not accepted by the site (game version)" : "Location: sent", bills, markRows, MapPoint(100u, 50u)));
    if (testing && name.Contains("hunts-route")) {
        // TEST routing: a current plan over the fixture bills (zone headings, numbers and fares; design v9.1 section 3.1).
        // 0.0.127 (PP 12-08): the planner's region groups are named unlike any zone, and the route comes back to Azys Lla
        // on another map, so the render shows zone headings (Azys Lla, The Fringes, Azys Lla), never the group labels.
        object Stop(string key, uint target, string stopName, string zone, uint map) => New("RouteStop", key, target, stopName, zone, map, map,
            MakePoints(map), false, null);
        Array MakePoints(uint map) { var points = Array.CreateInstance(T("RoutePoint"), 1); points.SetValue(New("RoutePoint", 20.0 + map % 3, 18.0), 0); return points; }
        object Fare(string fare) => Enum.Parse(T("RouteFare"), fare);
        var legs = Array.CreateInstance(T("RouteLeg"), 3);
        legs.SetValue(New("RouteLeg", Stop("1:10:0:100", 100u, "Aspis", "Azys Lla", 50u), 0, null, Fare("Here"), null, 40.0, null), 0);
        legs.SetValue(New("RouteLeg", Stop("1:10:1:101", 101u, "Horned lizard", "The Fringes", 51u), 1, null, Fare("Estimate"), 327, 90.0, null), 1);
        legs.SetValue(New("RouteLeg", Stop("1:11:0:102", 102u, "Weekly hunt target", "Azys Lla", 52u), 1, null, Fare("Quote"), 512, 90.0, null), 2);
        var groups = Array.CreateInstance(T("RouteGroup"), 2);
        groups.SetValue(New("RouteGroup", "Region A", 0, 1), 0);
        groups.SetValue(New("RouteGroup", "Region B · Region A", 839, 2), 1);
        Set("huntRoutePlan", New("HuntRoutePlan", legs, groups, Array.CreateInstance(T("RouteStop"), 0), 839, 0, 220.0, true, 0.0));
    }
    var local = RuntimeHelpers.GetUninitializedObject(T("FateLocalView"));
    var fateSnapshot = T("HuntsFates").GetField("Unavailable", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    if (fatesFixture && !name.EndsWith("unavailable")) {
        var fates = Array.CreateInstance(T("HuntsFateRow"), name.EndsWith("empty") ? 0 : 3);
        var tick = Environment.TickCount64;
        if (fates.Length != 0) {
            fates.SetValue(New("HuntsFateRow", (ushort)1050, "A Wrench in the Works", (byte)59, (byte)42,
                "running", tick + 458000, new Vector3(24, 0, 20)), 0);
            fates.SetValue(New("HuntsFateRow", (ushort)1051, "Metal Gears Solid", (byte)59, (byte)0,
                "preparing", null, new Vector3(24, 0, 20)), 1);
            fates.SetValue(New("HuntsFateRow", (ushort)1052, "The Gold Rush", (byte)59, (byte)100,
                "ending", tick + 19000, null), 2);
        }
        fateSnapshot = New("HuntsFates", New("FateContext", 123ul, 1u, 1u, 0u), 50u, long.MaxValue, true, fates, "Azys Lla");
    }
    T("FateLocalView").GetField("hunts", flags)!.SetValue(local, fateSnapshot);
    Set("fateLocal", local);
    if (T("Plugin").GetField("watchedFatePoll",flags) is not null) {
        var poll = Activator.CreateInstance(T("WatchedFatePoll"), true)!;
        if (fatesFixture && !name.EndsWith("empty") && !name.EndsWith("unavailable")) {
            var snapshot = New("WatchedFateSnapshot", new HashSet<uint> { 1050u }, Array.CreateInstance(T("WatchedFateOccurrence"), 0));
            var clock = T("WebsiteResponseClock").GetMethod("Capture", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [null, DateTime.UtcNow, TimeSpan.Zero])!;
            var response = New("WatchedFateReply", System.Net.HttpStatusCode.OK, snapshot, null, clock, null);
            T("WatchedFatePoll").GetMethod("Complete", flags)!.Invoke(poll, [response, Environment.TickCount64, 0]);
        }
        Set("watchedFatePoll", poll);
    }
    if(method=="DrawUpdateNotes") {
        // #1666: two synthetic versions through the real parser; the window as it opens after an update over both.
        T("PublicGameSyncUi").GetMethod("AddUpdateNotes",flags)!.Invoke(windows,[(Action)(()=>{}),testing]);
        var parse=T("UpdateNotes").GetMethod("Parse",BindingFlags.Public|BindingFlags.Static)!;
        string channel=testing?"Testing":"Stable";
        object Note(string version,string date,string summary,string body)=>parse.Invoke(null,[version,
            "# "+version+"\nChannel: "+channel+"\nDate: "+date+"\nSummary: "+summary+"\n\n"+body,new Version(version)])!;
        var notes=Array.CreateInstance(T("ReleaseNote"),2);
        notes.SetValue(Note("0.0.130.0","2026-12-27","Settings keeps only your privacy choices, and this window shows what's new after an update.",
            "## New\n- After an update, this window shows what's new, with the credits.\n## Improved\n- Settings keeps only your privacy choices: Skip FATE targets, Map flags from Gillions, FATE alerts in game and Use Sonar's chat messages, each with a line saying what it asks Gillions or reads.\n## Fixed\n- FATE alert chat lines now always go to Echo.\n"),0);
        notes.SetValue(Note("0.0.129.9","2026-12-26","A newly learned book, kit or mount reaches gillions.app within seconds.",
            "## New\n- A newly learned book, Framer's Kit or mount reaches gillions.app about 2 seconds later, instead of waiting its turn.\n"),1);
        if(name.Contains("-final")) {
            // This build's own embedded notes, through the plugin's own reader, newest only: the drawing builds as 0.0.0,
            // which would show none. A Stable build has no Stable notes yet and shows the empty window.
            var embedded=(Array)T("Plugin").GetMethod("ReadEmbeddedNotes",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[])!;
            notes=Array.CreateInstance(T("ReleaseNote"),Math.Min(embedded.Length,1));
            if(embedded.Length>0)notes.SetValue(embedded.GetValue(0),0);
        }
        Set("updateNotesShown",notes);
        Set("updateNotesBadgeCount",name.Contains("-final")?0:2);
        Set("updateNotesCreditsTab",name.Contains("-credits"));
    }
    Render(name,plugin,T("Plugin").GetMethod(method,flags)!,width,scale,windows,rows.Length);
}
File.WriteAllText(Path.Combine(output,"controlled-render.json"),JsonSerializer.Serialize(new{
    mode="CONTROLLED OFFLINE: actual compiled Draw methods and all actual Window defaults/constraints/flags; synthetic state, installed Dalamud Noto Sans font and default ImGui style. Geometry checks simulate resize and close/reopen in ImGui only, not OS input. Not FFXIV screenshots, runtime admission, installed-game focus, keyboard, WindowSystem placement or live performance proof.",
    product=assembly.GetName().Name,version=assembly.GetName().Version!.ToString(4),dllSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(binary))).ToLowerInvariant(),
    allComplete="Model-only fixture: runtime cannot prove exact current-order/reset coverage, so all-complete remains fail-closed.",cases=cases.Select(c=>c.Item1)
},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"Controlled UI evidence: {cases.Length} compiled states; no game/services/network/Windows input.");

unsafe void Render(string name,object plugin,MethodInfo draw,float width,float scale,object windows,int rowCount) {
    ImGui.CreateContext();
    try {
        var io=ImGui.GetIO();io.DisplaySize=new Vector2(1280,1400);io.DeltaTime=1f/60;
        io.IniFilename=null;io.LogFilename=null;io.FontGlobalScale=scale;
        string font=Path.GetFullPath(Path.Combine(libs,"../../../dalamudAssets/dev/UIRes/NotoSansCJKjp-Medium.otf"));
        if(!File.Exists(font))throw new FileNotFoundException("Installed Dalamud font required; do not substitute a missing-glyph preview.",font);
        ushort* ranges=stackalloc ushort[]{0x20,0xff,0x2000,0x206f,0x2190,0x21ff,0x2713,0x2715,0x25c6,0x25c6,0x26a0,0x26a0,0};
        io.Fonts.AddFontFromFileTTF(font,17f,null,ranges);io.Fonts.Build();
        byte* pixels=null;int w=0,h=0,bpp=0;
        io.Fonts.GetTexDataAsRGBA32(0,&pixels,&w,&h,&bpp);io.Fonts.SetTexID(0,new ImTextureID(1ul));
        var atlas=new byte[w*h*bpp];Marshal.Copy((IntPtr)pixels,atlas,0,atlas.Length);
        File.WriteAllBytes(Path.Combine(output,"font.rgba"),atlas);
        ImGui.StyleColorsDark();ImGui.GetStyle().ScaleAllSizes(scale);
        bool hunt=draw.Name=="DrawHuntProgress";
        string surface=hunt?"hunts":draw.Name=="DrawPairingPublic"?"pairing":draw.Name=="DrawUpdateNotes"?"notes":"main";
        var actualWindow=(Window)T("PublicGameSyncUi").GetField(surface,flags)!.GetValue(windows)!;
        var constraints=actualWindow.SizeConstraints!.Value;
        var chosenSize=new Vector2(width*scale,(hunt?180:actualWindow.Size!.Value.Y)*scale);
        if(name.Contains("-hunts-"))chosenSize.Y=(name.EndsWith("empty") ? 460 : 760)*scale;
        chosenSize=Vector2.Max(chosenSize,constraints.MinimumSize*scale);
        if(name.Contains("-min"))chosenSize=constraints.MinimumSize*scale;
        var progressModel=hunt?T("Plugin").GetField("huntProgress",flags)!.GetValue(plugin):null;
        var displayProperty=T("HuntProgressState").GetProperty("Display",flags)!;
        var originalDisplay=hunt?displayProperty.GetValue(progressModel):null;
        float scrollMax=0;
        // Two frames after the last change: the overlay takes its fitted height one frame after its rows change.
        for(int frame=0;frame<9;frame++) {
            ImGui.NewFrame();
            if(frame==3) { ImGui.Render();continue; } // closed for one frame
            if(hunt&&frame==4) displayProperty.SetValue(progressModel,New("HuntProgressDisplay","Example current area","Hunt progress updating…",Array.CreateInstance(T("HuntProgressRow"),0)));
            if(hunt&&frame==5) displayProperty.SetValue(progressModel,originalDisplay);
            ImGui.SetNextWindowPos(new Vector2(24,24),ImGuiCond.Always);
            ImGui.SetNextWindowSizeConstraints(constraints.MinimumSize*scale,constraints.MaximumSize);
            // One synthetic player resize, including the owner's 180px saved
            // width. Do not force size on subsequent frames or reopenings.
            ImGui.SetNextWindowSize(frame==2?chosenSize:actualWindow.Size!.Value*scale,
                frame==2?ImGuiCond.Always:actualWindow.SizeCondition);
            bool open=true;
            if(ImGui.Begin(actualWindow.WindowName,ref open,actualWindow.Flags)) {
                // The update window's body is its only child window: the next Begin after this is that child's.
                if(name.Contains("update-notes")&&name.Contains("scroll-bottom"))ImGuiP.SetNextWindowScroll(new Vector2(-1,100000));
                draw.Invoke(plugin,[]);
                if(name.Contains("scroll-bottom")&&frame>=4)ImGui.SetScrollY(ImGui.GetScrollMaxY());
            }
            if(frame>=5) {
                var size=ImGui.GetWindowSize();
                // The overlay keeps the player's width and fits its rows (owner ruling B); other windows keep the chosen size.
                if(hunt ? Math.Abs(size.X-chosenSize.X)>1 : Vector2.Distance(size,chosenSize)>1)
                    throw new InvalidOperationException("Content/reopen reset the constrained user's chosen size: "+name);
                if(hunt) {
                    var style=ImGui.GetStyle();
                    float title=ImGui.GetFontSize()+style.FramePadding.Y*2;
                    float most=title+Math.Min(Math.Max(rowCount,1),8)*(ImGui.GetFrameHeight()+style.ItemSpacing.Y)+style.WindowPadding.Y*2+ImGui.GetFrameHeight();
                    if(size.Y>most)throw new InvalidOperationException($"The overlay must fit its rows, up to 8 ({size.Y} > {most}): "+name);
                }
                scrollMax=ImGui.GetScrollMaxY();
            }
            ImGui.End();ImGui.Render();
        }
        if(hunt&&rowCount>8&&scrollMax<=0)throw new InvalidOperationException("The overlay fits the rows, up to 8, then scrolls: "+name);
        if(hunt&&rowCount is > 0 and <= 8&&scrollMax>1)throw new InvalidOperationException("The overlay must fit up to 8 rows without scrolling: "+name);
        var data=ImGui.GetDrawData();var triangles=new List<object>();
        for(int list=0;list<data.CmdListsCount;list++) {
            var commands=new ImDrawListPtr(data.CmdLists[list]);
            for(int i=0;i<commands.CmdBuffer.Size;i++) {
                var cmd=commands.CmdBuffer[i];
                if(cmd.UserCallback!=null)throw new InvalidOperationException("Custom callbacks cannot be certified by this controlled renderer.");
                if(cmd.TextureId.Handle is not (1ul or 2ul or 3ul or 4ul or 5ul))throw new InvalidOperationException("Unexpected texture: do not silently omit it.");
                for(int index=0;index<cmd.ElemCount;index+=3) {
                    var vertices=new List<float[]>();
                    for(int j=0;j<3;j++) {
                        var v=commands.VtxBuffer[(int)cmd.VtxOffset+commands.IdxBuffer[(int)cmd.IdxOffset+index+j]];
                        vertices.Add([v.Pos.X,v.Pos.Y,v.Uv.X,v.Uv.Y,v.Col&255,(v.Col>>8)&255,(v.Col>>16)&255,v.Col>>24]);
                    }
                    triangles.Add(new{texture=cmd.TextureId.Handle,clip=new[]{cmd.ClipRect.X,cmd.ClipRect.Y,cmd.ClipRect.Z,cmd.ClipRect.W},v=vertices});
                }
            }
        }
        File.WriteAllText(Path.Combine(output,name+".draw.json"),JsonSerializer.Serialize(new{width=1280,height=1400,atlasWidth=w,atlasHeight=h,triangles}));
    }finally{ImGui.DestroyContext();}
}

static object NewField(Type type)=>type==typeof(Dictionary<string,bool>) ? new Dictionary<string,bool>(StringComparer.Ordinal)
    : type==typeof(HashSet<string>) ? new HashSet<string>(StringComparer.Ordinal) : Activator.CreateInstance(type,true)!;
// The hold keys rows by HuntProgressRow.Key or HuntPageRow.Id, as the plugin does.
static Delegate HoldKey(Type row) {
    var property=row.GetProperty("Key",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)
        ?? row.GetProperty("Id",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)!;
    var item=System.Linq.Expressions.Expression.Parameter(row);
    return System.Linq.Expressions.Expression.Lambda(typeof(Func<,>).MakeGenericType(row,typeof(string)),
        System.Linq.Expressions.Expression.Property(item,property),item).Compile();
}

public class TextureFixtureProxy : DispatchProxy {
    internal Func<MethodInfo,object?[],object?> Handler=null!;
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>Handler(method!,args!);
}
