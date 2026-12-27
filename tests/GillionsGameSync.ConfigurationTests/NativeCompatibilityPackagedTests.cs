using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Plugin.Services;

// Actual installed managed ABI/API inspection. Never invoke native getters,
// constructors, hooks or HTTP. This cannot establish physical game correctness.
internal static class NativeCompatibilityPackagedTests {
    // The exact ClientStructs members each family reads. A fingerprint covers
    // declared struct sizes, field offsets/types/attributes, compiled enum
    // values, property and method signatures, native signature/address
    // attributes and agent identities. It does not hash accessor bodies (IL
    // metadata tokens differ between unrelated builds), so qualification also
    // requires the pinned source comparison in docs/native-compatibility.md.
    private static readonly (string Family, (string Type, string[] Members)[] Uses)[] Families = [
        ("Desynthesis", [
            ("FFXIV.Client.UI.Agent.AgentId", ["Salvage"]),
            ("FFXIV.Client.UI.Agent.AgentSalvage", ["DesynthItemId", "_desynthResults", "DesynthResults"]),
            ("FFXIV.Client.UI.Agent.SalvageResult", ["ItemId", "Quantity"]),
            ("FFXIV.Client.UI.AddonSalvageResult", []),
            ("FFXIV.Client.UI.AddonSalvageAutoDialog", ["AtkUnitBase", "IsDesynthesizing"]),
            ("FFXIV.Component.GUI.AtkUnitBase", ["IsVisible"]),
        ]),
        ("Appearance", [
            ("FFXIV.Client.Game.InventoryManager", ["Instance", "GetInventoryContainer"]),
            ("FFXIV.Client.Game.InventoryContainer", ["Items", "Size", "Type", "IsLoaded"]),
            ("FFXIV.Client.Game.InventoryItem", ["Container", "Slot", "IsSymbolic", "ItemId", "GlamourId", "Stains"]),
            ("FFXIV.Client.Game.InventoryType", ["EquippedItems"]),
            ("FFXIV.Client.Game.Character.Character", ["DrawData"]),
            ("FFXIV.Client.Game.Object.GameObject", ["DrawObject"]),
            ("FFXIV.Client.Game.Character.DrawDataContainer", ["WeaponData", "Weapon"]),
            ("FFXIV.Client.Game.Character.DrawDataContainer+WeaponSlot", ["MainHand", "OffHand"]),
            ("FFXIV.Client.Game.Character.DrawDataContainer+EquipmentSlot", ["Head", "Body", "Hands", "Legs", "Feet", "Ears", "Neck", "Wrists", "RFinger", "LFinger"]),
            ("FFXIV.Client.Game.Character.DrawObjectData", ["DrawData"]),
            ("FFXIV.Client.Game.Character.DrawData", ["DrawObject"]),
            ("FFXIV.Client.Game.Character.EquipmentModelId", ["Id", "Value", "Stain0", "Stain1"]),
            ("FFXIV.Client.Graphics.Scene.DrawObject", ["Object"]),
            ("FFXIV.Client.Graphics.Scene.Object", ["VirtualTable", "GetObjectType"]),
            ("FFXIV.Client.Graphics.Scene.ObjectType", ["CharacterBase"]),
            ("FFXIV.Client.Graphics.Scene.CharacterBase", ["GetModelType"]),
            ("FFXIV.Client.Graphics.Scene.CharacterBase+ModelType", ["Human", "Weapon"]),
            ("FFXIV.Client.Graphics.Scene.Human", ["EquipmentModels"]),
            ("FFXIV.Client.Graphics.Scene.Weapon", ["ModelSetId", "SecondaryId", "Variant", "Stain0", "Stain1"]),
            ("FFXIV.Client.UI.Misc.RaptureGearsetModule+GearsetItemIndex", ["MainHand", "OffHand", "Head", "Body", "Hands", "Legs", "Feet", "Ears", "Neck", "Wrists", "RingRight", "RingLeft"]),
            ("FFXIV.Client.Game.Character.CustomizeData", ["Data"]),
        ]),
        ("Hunt", [
            ("FFXIV.Client.Game.UI.MobHunt", ["Instance", "ObtainedFlags", "CurrentKills", "GetKillCount", "GetObtainedHuntOrderRowId", "GetAvailableHuntOrderRowId"]),
            ("FFXIV.Client.Game.InventoryManager", ["Instance", "GetInventoryContainer"]),
            ("FFXIV.Client.Game.InventoryContainer", ["Items", "Size", "Type", "IsLoaded", "GetSize"]),
            ("FFXIV.Client.Game.InventoryItem", ["VirtualTable", "Container", "Slot", "IsSymbolic", "ItemId", "Quantity", "IsEmpty", "GetBaseItemId", "GetQuantity"]),
            ("FFXIV.Client.Game.InventoryType", ["KeyItems"]),
            ("FFXIV.Client.Game.UI.PlayerState", ["Instance", "IsLoaded", "ContentId"]),
        ]),
        ("Submarine", [
            ("FFXIV.Client.Game.HousingManager", ["Instance", "WorkshopTerritory", "CurrentTerritory", "IsSubmarineExplorationUnlocked", "IsSubmarineExplorationExplored"]),
            ("FFXIV.Client.Game.WorkshopTerritory", ["Submersible", "HouseId", "IsLoaded"]),
            ("FFXIV.Client.Game.HousingWorkshopSubmersibleData", ["Data", "DataPointers"]),
            ("FFXIV.Client.Game.HousingWorkshopSubmersibleSubData", ["Parent", "RankId", "RegisterTime", "ReturnTime", "CurrentExp", "NextLevelExp",
                "HullId", "SternId", "BowId", "BridgeId", "Name", "CurrentExplorationPoints", "SurveillanceBase", "RetrievalBase", "SpeedBase", "RangeBase",
                "FavorBase", "SurveillanceBonus", "RetrievalBonus", "SpeedBonus", "RangeBonus", "FavorBonus", "LogSpeed", "GatheredData"]),
            ("FFXIV.Client.Game.HousingWorkshopSubmarineGathered", ["Point", "UnlockedPoint", "ItemIdPrimary", "ItemCountPrimary", "ItemHQPrimary",
                "ItemIdAdditional", "ItemCountAdditional", "ItemHQAdditional", "ExpGained", "FirstExploration", "AdditionalSubmarineUnlocked", "DoubleDip"]),
            ("FFXIV.Client.UI.Agent.AgentSubmersibleExploration", ["Instance", "SelectedPoints", "SelectedPointsCount"]),
            ("FFXIV.Client.UI.Agent.AgentSubmersibleExplorationResult", ["Instance", "Data"]),
            ("FFXIV.Client.UI.Agent.ExplorationResultData", ["ItemReturnListCount", "ItemReturn"]),
            ("FFXIV.Client.UI.Agent.ExplorationResultDataItemReturn", ["ItemId", "Quantity"]),
            ("FFXIV.Client.UI.Agent.AgentInterface", ["IsAgentActive", "AddonId"]),
            ("FFXIV.Client.Game.UI.PlayerState", ["Instance", "IsLoaded", "ContentId"]),
        ]),
        ("Travel", [
            ("FFXIV.Client.UI.Agent.AgentTeleport", ["Instance", "AetheryteList", "AetheryteCount"]),
            ("FFXIV.Client.Game.UI.Telepo", ["Instance", "TeleportList"]),
            ("FFXIV.Client.Game.UI.TeleportInfo", ["AetheryteId", "TerritoryId", "GilCost", "IsFavourite", "IsFreeAetheryte", "IsSharedHouse", "IsApartment", "SubIndex", "Ward", "Plot"]),
            ("FFXIV.Client.Game.UI.UIState", ["Instance", "UnlockedAetherytes", "IsAetheryteUnlocked"]),
            ("FFXIV.Component.GUI.AtkUnitBase", ["IsVisible", "Id"]),
            ("FFXIV.Client.UI.Agent.AgentInterface", ["IsAgentActive", "AddonId"]),
        ]),
        ("Beastmaster", [
            ("FFXIV.Client.Game.XBMManager", ["Instance", "State", "NumUnlockedPets", "IsPetUnlocked"]),
            ("FFXIV.Client.Game.XBMManager+DataState", ["None", "Requested", "Received"]),
            ("FFXIV.Client.Game.UI.PlayerState", ["Instance", "IsLoaded", "ContentId"]),
        ]),
        ("Dashboard", [
            ("FFXIV.Client.Game.UI.PlayerState", ["Instance", "IsLoaded", "ContentId", "HasWeeklyBingoJournal",
                "GetWeeklyBingoExpireUnixTimestamp", "WeeklyBingoNumPlacedStickers", "WeeklyBingoNumSecondChancePoints",
                "WeeklyBingoOrderData", "GetWeeklyBingoTaskStatus", "SquadronMissionCompletionTimestamp", "SquadronTrainingCompletionTimestamp"]),
            ("FFXIV.Client.UI.Agent.AgentContentsFinder", ["Instance"]),
            ("FFXIV.Client.UI.Agent.AgentSatisfactionSupply", ["Instance", "NpcInfo", "NpcData"]),
            ("FFXIV.Client.UI.Agent.AgentSatisfactionSupply+SatisfactionSupplyNpcInfo", ["Valid", "Initialized", "AddonUpdated"]),
            ("FFXIV.Client.Game.SatisfactionSupplyManager", ["Instance", "CurrentNpcInitInProgress", "CurrentNpcInitDone",
                "GetResetDateTime", "GetUsedAllowances", "UsedAllowances", "SatisfactionRanks", "Satisfaction"]),
            ("FFXIV.Client.Game.SatisfactionSupplyManager+NpcInfo", ["NpcId", "MaxAllowances", "RankMax", "UsedAllowances",
                "RankCur", "SatisfactionCur", "SatisfactionMax"]),
            ("FFXIV.Client.UI.Agent.AgentContentsTimer", ["Instance"]),
            ("FFXIV.Client.UI.Agent.AgentInterface", ["IsAgentActive", "AddonId"]),
            ("FFXIV.Component.GUI.AtkUnitBase", ["IsVisible", "Id"]),
            ("FFXIV.Client.Game.UI.InstanceContent", ["Instance", "IsRouletteComplete"]),
            ("FFXIV.Client.Game.UI.ContentsNote", ["Instance", "State", "IsContentNoteComplete"]),
            ("FFXIV.Client.Game.UI.ContentsNote+ContentsNoteState", ["Loaded"]),
            ("FFXIV.Client.Game.UI.UIState", ["Instance", "NextChallengeLogResetTimestamp", "NextMapAllowanceTimestamp"]),
            ("FFXIV.Client.Game.InventoryManager", ["Instance", "GetInventoryContainer", "GetLimitedTomestoneWeeklyLimit", "GetWeeklyAcquiredTomestoneCount"]),
            ("FFXIV.Client.Game.InventoryType", ["Currency"]),
            ("FFXIV.Client.Game.InventoryContainer", ["IsLoaded", "Items", "Size"]),
            ("FFXIV.Client.Game.QuestManager", ["Instance", "GetNextLeveAllowancesUnixTimestamp", "NumLeveAllowances", "GetBeastTribeAllowance"]),
            ("FFXIV.Client.Game.UI.PvPProfile", ["Instance", "IsLoaded", "RivalWingsWeeklyMatches", "RivalWingsWeeklyMatchesWon",
                "FrontlineWeeklyMatches", "FrontlineWeeklyFirstPlace", "FrontlineWeeklySecondPlace"]),
            ("FFXIV.Client.Game.DomanEnclaveManager", ["Instance", "IsLoaded", "State"]),
            ("FFXIV.Client.Game.DomanEnclaveManager+DomanEnclaveState", ["Donated", "Allowance", "IsAcceptingDonations"]),
        ]),
        ("Fate", [
            ("FFXIV.Client.Game.Fate.FateContext", ["FateId", "StartTimeEpoch", "Duration", "State", "Progress", "IsBonus", "Level", "MaxLevel", "Location", "Radius"]),
        ]),
    ];
    // Measured with --native-layout-report against the official Dalamud
    // 15.0.3.6/15.0.3.7/15.0.3.9 release archives (15.0.3.8 also matched but is
    // not qualified). Equality across a family's qualified versions is the
    // reference evidence for its admission; CI rechecks every recorded archive
    // with --native-layout-check.
    private const string HuntLayout = "2312d897d65b4177", SubmarineLayout = "8c4e37e328c571a9",
        TravelLayout = "22c25911f7cc88bf", FateLayout = "6923c1e09b662322";
    private static readonly Dictionary<(string Family, string ClientStructs), string> Expected = new() {
        // Hotfix measured locally; identical pinned source at earlier tuples, rechecked on CI archives.
        [("Appearance", "7.56.2.9136")] = "555794b7a8157af9", [("Appearance", "7.57.0.9378")] = "555794b7a8157af9", [("Appearance", "7.57.0.9414")] = "555794b7a8157af9",
        [("Hunt", "7.56.2.9136")] = HuntLayout, [("Hunt", "7.57.0.9378")] = HuntLayout, [("Hunt", "7.57.0.9414")] = HuntLayout,
        [("Submarine", "7.56.2.9136")] = SubmarineLayout, [("Submarine", "7.57.0.9414")] = SubmarineLayout,
        [("Travel", "7.56.2.9136")] = TravelLayout, [("Travel", "7.57.0.9414")] = TravelLayout,
        [("Fate", "7.56.2.9136")] = FateLayout, [("Fate", "7.57.0.9378")] = FateLayout, [("Fate", "7.57.0.9414")] = FateLayout,
        [("Hunt", "7.57.0.9480")] = HuntLayout,
        [("Submarine", "7.57.0.9480")] = SubmarineLayout,
        [("Travel", "7.57.0.9480")] = TravelLayout,
        [("Fate", "7.57.0.9480")] = FateLayout,
        [("Appearance", "7.57.0.9480")] = "555794b7a8157af9",
        [("Desynthesis", "7.57.0.9480")] = "e25c169d60f8290b",
        [("Beastmaster", "7.56.2.9136")] = "7984e5ebc96f48c5", [("Beastmaster", "7.57.0.9480")] = "7984e5ebc96f48c5",
        // Recorded for comparison only; Dashboard is not admitted on 15.0.4.0.
        [("Dashboard", "7.56.2.9136")] = "72e3d331203627af", [("Dashboard", "7.57.0.9480")] = "72e3d331203627af",
        // 2026.11.25 (7.58 hotfix), measured on the 2026-12-01 Dalamud archive. Dashboard is
        // recorded for comparison only; it is not listed for December.
        [("Hunt", "7.58.1.9524")] = HuntLayout, [("Submarine", "7.58.1.9524")] = SubmarineLayout,
        [("Travel", "7.58.1.9524")] = TravelLayout, [("Fate", "7.58.1.9524")] = FateLayout,
        [("Appearance", "7.58.1.9524")] = "555794b7a8157af9", [("Desynthesis", "7.58.1.9524")] = "e25c169d60f8290b",
        [("Beastmaster", "7.58.1.9524")] = "7984e5ebc96f48c5", [("Dashboard", "7.58.1.9524")] = "72e3d331203627af",
        // Dalamud 15.0.4.3 on the same game (ClientStructs 7.58.1.9564), measured on the 2026-12-12 release archive:
        // every family equals December. Dashboard is recorded for comparison only.
        [("Hunt", "7.58.1.9564")] = HuntLayout, [("Submarine", "7.58.1.9564")] = SubmarineLayout,
        [("Travel", "7.58.1.9564")] = TravelLayout, [("Fate", "7.58.1.9564")] = FateLayout,
        [("Appearance", "7.58.1.9564")] = "555794b7a8157af9", [("Desynthesis", "7.58.1.9564")] = "e25c169d60f8290b",
        [("Beastmaster", "7.58.1.9564")] = "7984e5ebc96f48c5", [("Dashboard", "7.58.1.9564")] = "72e3d331203627af",
        // Dalamud 15.0.5.0 on the same game (ClientStructs 7.58.1.9653), measured on the 2026-12-25 release archive:
        // every family equals December. Dashboard is recorded for comparison only.
        [("Hunt", "7.58.1.9653")] = HuntLayout, [("Submarine", "7.58.1.9653")] = SubmarineLayout,
        [("Travel", "7.58.1.9653")] = TravelLayout, [("Fate", "7.58.1.9653")] = FateLayout,
        [("Appearance", "7.58.1.9653")] = "555794b7a8157af9", [("Desynthesis", "7.58.1.9653")] = "e25c169d60f8290b",
        [("Beastmaster", "7.58.1.9653")] = "7984e5ebc96f48c5", [("Dashboard", "7.58.1.9653")] = "72e3d331203627af",
    };

    internal static void Run(Assembly plugin,string libraries) {
        var checks=0;
        void Check(bool value,string why){checks++;if(!value)throw new Exception("Native compatibility: "+why);}
        var native=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(libraries,"FFXIVClientStructs.dll"));
        var installed=native.GetName().Version!.ToString();
        var dalamud=typeof(IFramework).Assembly.GetName().Version!.ToString();
        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        var table=plugin.GetType("GillionsGameSync.NativeCompatibility",true)!;
        var familyType=plugin.GetType("GillionsGameSync.NativeFamily",true)!;
        var qualified=table.GetMethod("Qualified",flags)!;
        var supports=table.GetMethod("Supports",flags)!;
        object Family(string name)=>Enum.Parse(familyType,name);
        string P(object build,string name)=>(string)build.GetType().GetProperty(name)!.GetValue(build)!;
        object[] Builds(string family)=>((Array)qualified.Invoke(null,[Family(family)])!).Cast<object>().ToArray();
        bool Supports(string family,string game,string sdk)=>(bool)supports.Invoke(null,[Family(family),game,sdk])!;
        // The pinned runtime must be a reviewed, exactly matching table entry.
        var runtime=Enum.GetNames(familyType).SelectMany(Builds).FirstOrDefault(b=>
            P(b,"ClientStructsVersion")==installed && P(b,"ClientStructsRevision")==Revision(native)
            && P(b,"DalamudVersion")==dalamud && P(b,"DalamudRevision")==Revision(typeof(IFramework).Assembly));
        Check(runtime is not null,$"uninspected Dalamud {dalamud} / ClientStructs {installed} (docs/native-compatibility.md)");
        var fingerprints=Fingerprints(native);
        foreach(var (family,_) in Families) {
            var listed=Builds(family).Any(b=>P(b,"ClientStructsVersion")==installed);
            var measured=Expected.TryGetValue((family,installed),out var expected);
            Check(!listed || measured,family+" has no recorded layout for "+installed);
            if(!measured) continue;
            Check(fingerprints[family].Hash==expected,family+" layout "+fingerprints[family].Hash+" differs from qualified "+expected+":\n"+string.Join("\n",fingerprints[family].Lines));
            Check(!fingerprints[family].Lines.Any(l=>l.Contains("MISSING",StringComparison.Ordinal)),family+" member missing");
        }
        Check(!Builds("Dashboard").Any(b=>P(b,"ClientStructsVersion")!="7.56.2.9136"),"Dashboard readers were never requalified after September");

        // Explicit, human-readable offsets kept from the October qualification.
        Type N(string name)=>native.GetType("FFXIVClientStructs.FFXIV.Client.Game."+name,true)!;
        void Offset(Type t,string f,int at)=>Check(t.GetField(f,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)!
            .GetCustomAttribute<FieldOffsetAttribute>()?.Value==at,t.Name+"."+f+" offset");
        var hunt=N("UI.MobHunt");Check(hunt.StructLayoutAttribute!.Size==0x1f0,"MobHunt size");
        Check(Builds("Desynthesis").Select(b=>P(b,"GameBuild")+"/"+P(b,"ClientStructsVersion"))
            .SequenceEqual(["2026.11.03.0000.0000/7.57.0.9480","2026.11.25.0000.0000/7.58.1.9524","2026.11.25.0000.0000/7.58.1.9564","2026.11.25.0000.0000/7.58.1.9653"]), "Desynthesis lists only November and the three December runtimes");
        // Testing 0.0.128.0 (PP 12-09): the GC missions read is not a NativeFamily (that would move every fingerprint
        // set the Site admits). Its own gate admits only the three exact December tuples (Dalamud 15.0.4.2, 15.0.4.3 and
        // 15.0.5.0), and
        // the layout it reads is pinned here.
        if (plugin.GetType("GillionsGameSync.GcMissionsCompatibility") is { } gcGate) {
            var matches=gcGate.GetMethod("Matches",flags)!;
            bool Gc(string? g,string d,string dr,string c,string cr)=>(bool)matches.Invoke(null,[g,d,dr,c,cr])!;
            const string G="2026.11.25.0000.0000",D="15.0.4.2",DR="2a7b31cb7bd09fc1c9ac87b5052043c1539b2f41",C="7.58.1.9524",CR="7a01d7b1af981801f11367ee0c7e939bb9d9dc1a";
            const string D3="15.0.4.3",DR3="ccac3bfac84ca2538148ede23ff390c1bf1197e9",C3="7.58.1.9564",CR3="8de5337fa4288a68ff049247619d52a4c92fbaaa";
            const string D5="15.0.5.0",DR5="c8eef8d3a1ce7a854cec9182040ca6125fdbc69f",C5="7.58.1.9653",CR5="1f97c64bc2a89ffae4b64cb3eb19551c1b2a708e";
            Check(Gc(G,D,DR,C,CR),"GC missions gate admits the December tuple");
            Check(Gc(G,D3,DR3,C3,CR3),"GC missions gate admits the Dalamud 15.0.4.3 December tuple");
            Check(Gc(G,D5,DR5,C5,CR5),"GC missions gate admits the Dalamud 15.0.5.0 December tuple");
            Check(!Gc(null,D,DR,C,CR)&&!Gc("2026.11.03.0000.0000",D,DR,C,CR)&&!Gc(G,"15.0.4.1",DR,C,CR)&&!Gc(G,D,"other",C,CR)
                &&!Gc(G,D,DR,"7.57.0.9480",CR)&&!Gc(G,D,DR,C,"other"),"GC missions gate blocks every other tuple");
            // No mixing: each Dalamud release only with its own ClientStructs, both with their revisions.
            Check(!Gc(G,D3,DR3,C,CR)&&!Gc(G,D,DR,C3,CR3)&&!Gc(G,D3,DR,C3,CR3)&&!Gc(G,D3,DR3,C3,CR)&&!Gc(G,D3,"other",C3,CR3)
                &&!Gc(G,D3,DR3,C3,"other")&&!Gc(null,D3,DR3,C3,CR3)&&!Gc("2026.11.03.0000.0000",D3,DR3,C3,CR3),"GC missions gate blocks mixed December tuples");
            Check(!Gc(G,D5,DR5,C,CR)&&!Gc(G,D5,DR5,C3,CR3)&&!Gc(G,D,DR,C5,CR5)&&!Gc(G,D3,DR3,C5,CR5)&&!Gc(G,D5,DR3,C5,CR5)&&!Gc(G,D5,DR5,C5,CR3)
                &&!Gc(G,D5,"other",C5,CR5)&&!Gc(G,D5,DR5,C5,"other")&&!Gc(null,D5,DR5,C5,CR5)&&!Gc("2026.11.03.0000.0000",D5,DR5,C5,CR5),"GC missions gate blocks mixed Dalamud 15.0.5.0 tuples");
            Check((bool)gcGate.GetMethod("SupportsRuntime",flags)!.Invoke(null,[P(runtime!,"GameBuild")])! == Gc(P(runtime!,"GameBuild"),P(runtime!,"DalamudVersion"),P(runtime!,"DalamudRevision"),P(runtime!,"ClientStructsVersion"),P(runtime!,"ClientStructsRevision")),"GC missions gate follows the loaded runtime");
        }
        if (installed is "7.58.1.9524" or "7.58.1.9564" or "7.58.1.9653") {
            // The GC missions block as read: 8 supply rows at 0x40 and 3 provisioning rows at 0x580, 0xA8 bytes each.
            Type A(string name)=>native.GetType("FFXIVClientStructs.FFXIV.Client.UI.Agent."+name,true)!;
            Offset(A("AgentGrandCompanySupply"),"SupplyProvisioningData",0x60);
            Offset(A("SupplyProvisioningData"),"_supplyData",0x40);Offset(A("SupplyProvisioningData"),"_provisioningData",0x580);
            Offset(A("SupplyProvisioningItem"),"ItemId",0x0);Offset(A("SupplyProvisioningItem"),"NumRequested",0x1a);
            Check(A("SupplyProvisioningItem").StructLayoutAttribute!.Size==0xa8,"SupplyProvisioningItem size");
        }
        // Testing 0.0.129.3 (Forgejo #1350): the housing storage diagnostics use GC's gate (same three December tuples; HousingManager is in the
        // same ClientStructs assembly) and read only what is pinned here: HousingManager's territory pointers, HouseId's 8-byte id, the
        // housing territory and estate kinds, the Housing* container kinds and InventoryContainer's items, size and loaded flag.
        if (plugin.GetType("GillionsGameSync.HousingStorageCompatibility") is { } housingGate && plugin.GetType("GillionsGameSync.GcMissionsCompatibility") is { } gcGateForHousing)
            Check((bool)housingGate.GetMethod("SupportsRuntime",flags)!.Invoke(null,[P(runtime!,"GameBuild")])!
                == (bool)gcGateForHousing.GetMethod("SupportsRuntime",flags)!.Invoke(null,[P(runtime!,"GameBuild")])!,"housing storage gate is GC's gate");
        if (installed is "7.58.1.9524" or "7.58.1.9564" or "7.58.1.9653") {
            var housing=N("HousingManager");Check(housing.StructLayoutAttribute!.Size==0xe8,"HousingManager size");
            Offset(housing,"CurrentTerritory",0x0);Offset(housing,"OutdoorTerritory",0x8);Offset(housing,"IndoorTerritory",0x10);Offset(housing,"WorkshopTerritory",0x18);
            foreach(var name in new[]{"GetCurrentHousingTerritoryType","GetCurrentHouseId","HasHousePermissions"})
                Check(housing.GetMethod(name,BindingFlags.Instance|BindingFlags.Public)!.GetParameters().Length==0,"HousingManager."+name+" takes no arguments");
            Check(housing.GetMethod("GetOwnedHouseId",BindingFlags.Static|BindingFlags.Public)!.GetParameters().Select(p=>p.ParameterType.Name).SequenceEqual(["EstateType","Int32"]),"HousingManager.GetOwnedHouseId(EstateType, int)");
            var house=N("HouseId");Check(house.StructLayoutAttribute!.Size==0x8,"HouseId size");Offset(house,"Id",0x0);
            string Kinds(string type)=>string.Join(",",Enum.GetNames(N(type)).Select(n=>n+"="+Convert.ToInt64(Enum.Parse(N(type),n))));
            Check(Kinds("HousingTerritoryType")=="None=0,Outdoor=1,Indoor=2,Workshop=3","housing territory kinds");
            Check(Kinds("EstateType")=="FreeCompanyEstate=0,PersonalChambers=1,PersonalEstate=2,Unknown3=3,SharedEstate=4,ApartmentBuilding=5,ApartmentRoom=6","estate kinds");
            var inventoryType=N("InventoryType");
            Check(string.Join(",",Enum.GetNames(inventoryType).Where(n=>n.StartsWith("Housing",StringComparison.Ordinal)).Select(n=>n+"="+Convert.ToInt64(Enum.Parse(inventoryType,n))))
                =="HousingExteriorAppearanceEdit=2011,HousingInteriorAppearanceEdit=2012,HousingExteriorAppearance=25000,HousingExteriorPlacedItems=25001,HousingInteriorAppearance=25002,"
                +string.Join(",",Enumerable.Range(1,12).Select(i=>$"HousingInteriorPlacedItems{i}={25002+i}"))+",HousingExteriorPlacedItems2=25200,HousingExteriorStoreroom=27000,"
                +string.Join(",",Enumerable.Range(1,11).Select(i=>$"HousingInteriorStoreroom{i}={27000+i}"))+",HousingExteriorStoreroom2=27200","Housing container kinds");
            var container=N("InventoryContainer");Check(container.StructLayoutAttribute!.Size==0x20,"InventoryContainer size");
            Offset(container,"Items",0x8);Offset(container,"Size",0x14);Offset(container,"IsLoaded",0x18);
        }
        // Forgejo #1847: the currencies outside the Currency container use GC's gate and read only what is pinned here: CurrencyManager's
        // three lists and the amount, limit and no-limit fields of their entries.
        if (plugin.GetType("GillionsGameSync.SpecialCurrencyCompatibility") is { } specialGate && plugin.GetType("GillionsGameSync.GcMissionsCompatibility") is { } gcGateForSpecial)
            Check((bool)specialGate.GetMethod("SupportsRuntime",flags)!.Invoke(null,[P(runtime!,"GameBuild")])!
                == (bool)gcGateForSpecial.GetMethod("SupportsRuntime",flags)!.Invoke(null,[P(runtime!,"GameBuild")])!,"special currency gate is GC's gate");
        if (installed is "7.58.1.9524" or "7.58.1.9564" or "7.58.1.9653") {
            var special=N("CurrencyManager");Check(special.StructLayoutAttribute!.Size==0x30,"CurrencyManager size");
            Check(special.GetMethod("Instance",BindingFlags.Static|BindingFlags.Public)!.GetParameters().Length==0,"CurrencyManager.Instance takes no arguments");
            foreach(var (list,at,entry) in new[]{("SpecialItemBucket",0x0,"SpecialCurrencyItem"),("ItemBucket",0x10,"CurrencyItem"),("ContentItemBucket",0x20,"ContentCurrencyItem")}){
                Offset(special,list,at);
                var arguments=special.GetField(list)!.FieldType.GetGenericArguments();
                Check(arguments[0]==typeof(uint)&&arguments[1]==special.GetNestedType(entry),"CurrencyManager."+list+" holds "+entry+" by item id");
                Check(special.GetNestedType(entry)!.StructLayoutAttribute!.Size==0x20,entry+" size");
            }
            void Entry(string type,string field,int at,Type kind){Offset(special.GetNestedType(type)!,field,at);Check(special.GetNestedType(type)!.GetField(field)!.FieldType==kind,type+"."+field+" type");}
            Entry("SpecialCurrencyItem","MaxCount",0x4,typeof(uint));Entry("SpecialCurrencyItem","Count",0x8,typeof(uint));
            Entry("CurrencyItem","MaxCount",0x0,typeof(ushort));Entry("CurrencyItem","Count",0x2,typeof(ushort));Entry("CurrencyItem","IsUnlimited",0x4,typeof(bool));
            Entry("ContentCurrencyItem","MaxCount",0x0,typeof(ushort));Entry("ContentCurrencyItem","Count",0x4,typeof(ushort));Entry("ContentCurrencyItem","IsUnlimited",0x8,typeof(bool));
        }
        if (installed is "7.57.0.9480" or "7.58.1.9524" or "7.58.1.9564" or "7.58.1.9653") {
            Type Ui(string name)=>native.GetType("FFXIVClientStructs.FFXIV."+name,true)!;
            Offset(Ui("Component.GUI.AtkUnitBase"),"Flags198",0x198);
            Check(Convert.ToByte(Enum.Parse(Ui("Component.GUI.AtkUnitBaseVisibilityState"),"Show"))==2,
                "Desynthesis addon visibility uses the Show bit");
        }
        Offset(hunt,"_availableMarkId",0x08);Offset(hunt,"_obtainedMarkId",0x1e);Offset(hunt,"_currentKills",0x34);Offset(hunt,"ObtainedFlags",0x1ec);
        Check(hunt.GetMethod("GetKillCount")!.ReturnType==typeof(int)
            && hunt.GetMethod("GetKillCount")!.GetParameters().Select(p=>p.ParameterType).SequenceEqual(new[]{typeof(byte),typeof(byte)}),"kill accessor ABI");
        foreach(var name in new[]{"GetObtainedHuntOrderRowId","GetAvailableHuntOrderRowId"})
            Check(hunt.GetMethod(name)!.ReturnType==typeof(int)&&hunt.GetMethod(name)!.GetParameters().Single().ParameterType==typeof(byte),"order accessor ABI");
        var item=N("InventoryItem");Check(item.StructLayoutAttribute!.Size==0x48,"InventoryItem size");
        Offset(item,"Container",0x08);Offset(item,"Slot",0x0c);Offset(item,"IsSymbolic",0x0e);Offset(item,"ItemId",0x10);Offset(item,"Quantity",0x14);
        Check(item.GetMethod("IsEmpty")!.ReturnType==typeof(bool)&&item.GetMethod("GetBaseItemId")!.ReturnType==typeof(uint)
            &&item.GetMethod("GetQuantity")!.ReturnType==typeof(uint),"read-only key-item virtual accessor ABI");
        var fate=N("Fate.FateContext");Check(fate.StructLayoutAttribute!.Size==0x29d0,"FateContext size");
        foreach(var pair in new[]{("FateId",0x18),("StartTimeEpoch",0x20),("Duration",0x28),("State",0x3ac),
            ("Progress",0x3b7),("IsBonus",0x3c1),("Level",0x7f3),("MaxLevel",0x7f4),("Location",0x850),("Radius",0x864)})Offset(fate,pair.Item1,pair.Item2);
        var api=typeof(IFateTable).Assembly;
        var wrapped=api.GetType("Dalamud.Game.ClientState.Fates.IFate",true)!;
        foreach(var pair in new[]{("FateId",typeof(ushort)),("Progress",typeof(byte)),("HasBonus",typeof(bool)),("Level",typeof(byte)),
            ("MaxLevel",typeof(byte)),("StartTimeEpoch",typeof(int)),("Duration",typeof(short)),("Position",typeof(System.Numerics.Vector3)),("Radius",typeof(float))})
            Check(wrapped.GetProperty(pair.Item1)!.PropertyType==pair.Item2,"maintained IFate property "+pair.Item1);
        Check(typeof(IClientState).GetProperty("Instance")!.PropertyType==typeof(uint),"public instance ordinal");
        foreach(var name in new[]{"Login","Logout","ZoneInit","TerritoryChanged","InstanceChanged","MapIdChanged"})Check(typeof(IClientState).GetEvent(name)!=null,"existing lifecycle event "+name);

        // Exact fences: each family follows only its own list.
        var game=P(runtime!,"GameBuild");
        var supportsRuntime=table.GetMethod("SupportsRuntime",flags)!;
        var supportsExact=table.GetMethod("SupportsExact",flags)!;
        var buildType=runtime!.GetType();
        object MakeRuntime(string? gameOverride=null, string? sdkRevision=null, string? dalamudRevision=null,
            string? dalamudOverride=null, string? luminaOverride=null, string? excelOverride=null) =>
            Activator.CreateInstance(buildType,gameOverride??game,dalamudOverride??dalamud,
                dalamudRevision??P(runtime,"DalamudRevision"),installed,sdkRevision??P(runtime,"ClientStructsRevision"),
                luminaOverride??P(runtime,"LuminaVersion"),excelOverride??P(runtime,"ExcelVersion"))!;
        var mismatch=new[]{MakeRuntime(gameOverride:"2099.01.01.0000.0000"),MakeRuntime(sdkRevision:"other"),
            MakeRuntime(dalamudRevision:"other"),MakeRuntime(dalamudOverride:"99.0.0.0"),
            MakeRuntime(luminaOverride:"99.0.0"),MakeRuntime(excelOverride:"99.0.0")};
        var next=installed[..(installed.LastIndexOf('.')+1)]+(int.Parse(installed[(installed.LastIndexOf('.')+1)..])+1);
        foreach(var family in Enum.GetNames(familyType)) {
            var listed=Builds(family).Any(b=>P(b,"GameBuild")==game&&P(b,"ClientStructsVersion")==installed);
            var exact=Builds(family).Contains(runtime);
            Check((bool)supportsRuntime.Invoke(null,[Family(family),game])! == exact,"loaded runtime differs from "+family+" qualification");
            if(P(runtime!,"DalamudRevision")=="d0e93484f99fdb7d58b3a2f22152cf108f3486ff")Check(exact==(family is "Hunt" or "Travel" or "Fate"),"15.0.4.1 qualification changed for "+family);
            if(game=="2026.11.25.0000.0000")Check(exact==(family is "Hunt" or "Travel" or "Fate" or "Submarine" or "Appearance" or "Desynthesis" or "Beastmaster"),"December qualification changed for "+family);
            foreach(var wrong in mismatch)
                Check(!(bool)supportsExact.Invoke(null,[Family(family),wrong])!,"mismatched runtime must block "+family);
            Check(Supports(family,game,installed)==listed,"packaged "+family+" gate differs from its own qualification list");
            Check(!Supports(family,game,next),"packaged future SDK fence: "+family);
            Check(!Supports(family,"2099.01.01.0000.0000",installed),"packaged future game fence: "+family);
        }
        var source=plugin.GetType("GillionsGameSync.FateSource",true)!;
        object Source(string? g=null,string? reference=null,string? revision=null)=>
            Activator.CreateInstance(source,new object[]{"dalamud-fate-table",plugin.GetName().Version!.ToString(4),g??game,15,dalamud,
                revision??P(runtime!,"DalamudRevision"),installed,P(runtime!,"ClientStructsRevision"),"7.7.0","7.5.1",reference??game})!;
        var compatible=plugin.GetType("GillionsGameSync.FatePolicy",true)!.GetMethod("Compatible",flags)!;
        Check((bool)compatible.Invoke(null,new[]{Source()})! == Builds("Fate").Contains(runtime),"packaged FATE matrix for the pinned runtime");
        Check(!(bool)compatible.Invoke(null,new[]{Source(reference:game=="2026.09.15.0000.0000"?"2026.10.06.0000.0000":"2026.09.15.0000.0000")})!,"actual reference build cannot be spoofed");
        Check(!(bool)compatible.Invoke(null,new[]{Source(revision:"unknown")})!,"exact revision fence");
        Check(!(bool)compatible.Invoke(null,new[]{Source(g:"2099.01.01.0000.0000",reference:"2099.01.01.0000.0000")})!,"future FATE game fence");
        Console.WriteLine($"Native compatibility for game {game} / Dalamud {dalamud} / ClientStructs {installed} PASS: {checks}; managed metadata only, no native getter, game or HTTP invocation; physical acceptance pending.");
    }

    // Evidence modes: print each family's fingerprint for any Dalamud directory,
    // or (check) fail unless every recorded family matches for that runtime.
    internal static void Report(string libraries, bool check = false) {
        // An isolated context, so the inspected directory never resolves to the
        // ClientStructs copy this test was compiled against.
        var context=new AssemblyLoadContext("native-layout-report");
        context.Resolving += (_, name) => {
            var path = Path.Combine(libraries, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        var native=context.LoadFromAssemblyPath(Path.Combine(libraries,"FFXIVClientStructs.dll"));
        Console.WriteLine($"ClientStructs {native.GetName().Version} {Revision(native)}");
        var version=native.GetName().Version!.ToString();
        var compared=0;
        foreach(var (family,(hash,lines)) in Fingerprints(native)) {
            if(check) {
                if(!Expected.TryGetValue((family,version),out var expected)) continue;
                compared++;
                if(hash!=expected) throw new Exception($"Native layout: {family} {hash} differs from recorded {expected} for ClientStructs {version}:\n"+string.Join("\n",lines));
                Console.WriteLine($"{family} {hash} matches recorded layout");
                continue;
            }
            Console.WriteLine($"{family} {hash}");
            foreach(var line in lines) Console.WriteLine("  "+line);
        }
        if(check && compared==0) throw new Exception("Native layout: no recorded layout for ClientStructs "+version);
    }

    internal static string Revision(Assembly assembly) {
        var version=assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        return version.Contains('+') ? version[(version.LastIndexOf('+')+1)..] : "unavailable";
    }

    private static Dictionary<string,(string Hash,string[] Lines)> Fingerprints(Assembly native) {
        var result=new Dictionary<string,(string,string[])>();
        foreach(var (family,uses) in Families) {
            var lines=new List<string>();
            foreach(var (typeName,members) in uses) {
                var type=native.GetType("FFXIVClientStructs."+typeName);
                if(type is null) { lines.Add(typeName+" MISSING type"); continue; }
                lines.Add($"{typeName} size {type.StructLayoutAttribute?.Size}");
                // Agent/addon identities select which native object Instance() returns.
                foreach(var attribute in type.CustomAttributes.Where(a=>a.AttributeType.Name is "AgentAttribute" or "AddonAttribute" or "InheritsAttribute`1" or "InheritsAttribute")
                    .Select(Attribute).Order(StringComparer.Ordinal))
                    lines.Add($"{typeName} attribute {attribute}");
                foreach(var member in members) lines.AddRange(Describe(type,member).Select(l=>typeName+" "+l));
            }
            lines.Sort(StringComparer.Ordinal);
            var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",lines))))[..16].ToLowerInvariant();
            result[family]=(hash,lines.ToArray());
        }
        return result;
    }

    private static IEnumerable<string> Describe(Type type,string member) {
        const BindingFlags all=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
        var found=false;
        // Generated accessors and inherited members (e.g. AgentInterface) are
        // resolved on the declaring chain, never by unrelated name matches.
        for(var current=type;current is not null && current!=typeof(object) && current!=typeof(ValueType);current=current.BaseType) {
            if(current.GetField(member,all) is { } field) { found=true; yield return Field(field); }
            if(current.GetProperty(member,all) is { } property) {
                found=true; yield return $"P {member} {Format(property.PropertyType)}";
                var backing="_"+char.ToLowerInvariant(member[0])+member[1..];
                if(current.GetField(backing,all) is { } storage) yield return Field(storage);
            }
            foreach(var method in current.GetMethods(all).Where(m=>m.Name==member).OrderBy(m=>m.ToString(),StringComparer.Ordinal)) {
                found=true;
                var signature=string.Join(",",method.GetParameters().Select(p=>Format(p.ParameterType)));
                var attributes=string.Join(";",method.CustomAttributes.Where(a=>a.AttributeType.Name is "MemberFunctionAttribute" or "VirtualFunctionAttribute" or "StaticAddressAttribute")
                    .Select(Attribute).Order(StringComparer.Ordinal));
                yield return $"M {(method.IsStatic?"static ":"")}{member}({signature}) {Format(method.ReturnType)} {attributes}";
            }
            if(found) yield break;
        }
        yield return member+" MISSING";
    }

    private static string Field(FieldInfo field) =>
        $"F {field.Name} @{field.GetCustomAttribute<FieldOffsetAttribute>()?.Value.ToString() ?? "-"} {Format(field.FieldType)}"
        + (field.IsLiteral ? " = "+Convert.ToString(field.GetRawConstantValue(),System.Globalization.CultureInfo.InvariantCulture) : "")
        + string.Concat(field.CustomAttributes.Where(a=>a.AttributeType.Name is "FixedBufferAttribute" or "FixedSizeArrayAttribute" or "MarshalAsAttribute")
            .Select(a=>" "+Attribute(a)).Order(StringComparer.Ordinal));

    // Expands array and named arguments, so different contents never print alike.
    private static string Attribute(CustomAttributeData attribute) {
        static string Value(CustomAttributeTypedArgument argument) => argument.Value is IEnumerable<CustomAttributeTypedArgument> items
            ? "["+string.Join(",",items.Select(Value))+"]"
            : argument.Value is Type type ? Format(type) : Convert.ToString(argument.Value,System.Globalization.CultureInfo.InvariantCulture) ?? "null";
        var generic=attribute.AttributeType.IsGenericType ? "<"+string.Join(",",attribute.AttributeType.GetGenericArguments().Select(Format))+">" : "";
        return attribute.AttributeType.Name+generic+"("+string.Join(",",attribute.ConstructorArguments.Select(Value)
            .Concat(attribute.NamedArguments.Select(n=>n.MemberName+"="+Value(n.TypedValue))))+")";
    }

    // Stable across builds: never includes assembly-qualified version strings.
    private static string Format(Type type) {
        if(type.IsPointer) return Format(type.GetElementType()!)+"*";
        if(type.IsByRef) return Format(type.GetElementType()!)+"&";
        if(type.IsArray) return Format(type.GetElementType()!)+"[]";
        if(type.IsGenericType) {
            var definition=type.GetGenericTypeDefinition();
            return (definition.FullName ?? definition.Name)+"["+string.Join(",",type.GetGenericArguments().Select(Format))+"]";
        }
        return type.FullName ?? type.Name;
    }
}
