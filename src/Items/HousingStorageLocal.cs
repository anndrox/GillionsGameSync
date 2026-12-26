#if GILLIONS_TEST_BUILD
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

// Testing 0.0.129.3 (Forgejo #1350 items 1-5): housing storage diagnostics, read-only and local only. Every few seconds,
// on the framework thread and only while the character is at a house, it reads what the client already holds:
// HousingManager's current territory and house id, and the Housing* inventory containers (loaded, slots, used, a sample
// of item ids). No game request, hook, callback, window action or furniture change. Each change is reported (sync log and
// diagnostics) so the owner's in-game check answers the feasibility note's four questions: when the containers fill, what
// a slot holds, whether each kind of house can be told apart, and what a visit to someone else's house looks like.
// Every Housing* window set up or closing is reported by name too, so the log shows which window filled what.
// Nothing is uploaded: there is no sync scope, snapshot section or Site route for housing.
internal sealed class HousingStorageLocal : IDisposable {
    private const string AddonPrefix = "Housing";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IDataManager data;
    private readonly IAddonLifecycle lifecycle;
    private readonly Action<HousingRead, HousingContainerRead[], bool> report;
    private readonly Action<string, string> reportWindow;
    private readonly HousingLogGate gate = new();
    private readonly byte[] sessionKey = HousingStoragePolicy.NewSessionKey();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private TimeSpan nextRead = TimeSpan.Zero;
    private bool disposed;

    internal HousingStorageLocal(IFramework framework, IClientState client, IDataManager data, IAddonLifecycle lifecycle,
        Action<HousingRead, HousingContainerRead[], bool> report, Action<string, string> reportWindow) {
        this.framework = framework; this.client = client; this.data = data; this.lifecycle = lifecycle;
        this.report = report; this.reportWindow = reportWindow;
        framework.Update += OnUpdate;
        lifecycle.RegisterListener(AddonEvent.PostSetup, OnAnySetup);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, OnAnyClose);
        client.Logout += OnLogout;
    }

    private bool Compatible() => data.GameData.Repositories.TryGetValue("ffxiv", out var game)
        && HousingStorageCompatibility.SupportsRuntime(game.Version);

    private void OnUpdate(IFramework _) {
        if (disposed || clock.Elapsed < nextRead) return;
        nextRead = clock.Elapsed + Interval;
        if (!client.IsLoggedIn || !Compatible()) return;
        HousingRead read;
        try {
            read = Read();
        } catch (Exception error) when (error is not OutOfMemoryException) {
            read = HousingRead.Failed(error);
        }
        try {
            var (house, containers) = gate.Changed(read);
            if (house || containers.Length > 0) report(read, containers, house);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            // Diagnostics never break the frame.
        }
    }

    private void OnAnySetup(AddonEvent _, AddonArgs args) => Window(args.AddonName, "setup");
    private void OnAnyClose(AddonEvent _, AddonArgs args) => Window(args.AddonName, "close");

    private void Window(string name, string when) {
        if (disposed || !framework.IsInFrameworkUpdateThread || !name.StartsWith(AddonPrefix, StringComparison.Ordinal)) return;
        try {
            reportWindow(name, when);
            nextRead = TimeSpan.Zero; // read on the next frame, so the log shows what this window loaded
        } catch (Exception error) when (error is not OutOfMemoryException) {
            // Diagnostics never break a window.
        }
    }

    private void OnLogout(int _, int __) => gate.Reset();

    private unsafe HousingRead Read() {
        var housing = HousingManager.Instance();
        if (housing == null) return HousingRead.Nowhere;
        var where = housing->GetCurrentHousingTerritoryType() switch {
            HousingTerritoryType.Outdoor => HousingWhere.Outside,
            HousingTerritoryType.Indoor => HousingWhere.Inside,
            HousingTerritoryType.Workshop => HousingWhere.Workshop,
            _ => HousingWhere.None,
        };
        if (where == HousingWhere.None) return HousingRead.Nowhere;
        var id = housing->GetCurrentHouseId();
        var permission = housing->HasHousePermissions();
        var own = HousingStoragePolicy.Own(id.Id, [
            ("chamber", HousingManager.GetOwnedHouseId(EstateType.PersonalChambers, 0).Id),
            ("apartment", HousingManager.GetOwnedHouseId(EstateType.ApartmentRoom, 0).Id),
            ("personal", HousingManager.GetOwnedHouseId(EstateType.PersonalEstate, 0).Id),
            ("fc", HousingManager.GetOwnedHouseId(EstateType.FreeCompanyEstate, 0).Id),
            ("shared", HousingManager.GetOwnedHouseId(EstateType.SharedEstate, 0).Id),
            ("shared", HousingManager.GetOwnedHouseId(EstateType.SharedEstate, 1).Id),
        ]);
        var hasHouse = HousingStoragePolicy.HasHouse(id.Id);
        var containers = new List<HousingContainerRead>();
        var inventory = InventoryManager.Instance();
        if (inventory != null) {
            var items = data.GetExcelSheet<Item>();
            foreach (var type in Enum.GetValues<InventoryType>().Distinct().Order()) {
                var name = type.ToString();
                if (!HousingStoragePolicy.ReadsContainer(where, permission, own, name)) continue;
                var container = inventory->GetInventoryContainer(type);
                if (container == null) { containers.Add(HousingStoragePolicy.Absent(name)); continue; }
                var loaded = container->IsLoaded && container->Items != null && container->Size > 0;
                var slots = new List<(uint, int)>(loaded ? container->Size : 0);
                if (loaded) for (var index = 0; index < container->Size; index++) {
                    var item = container->Items[index];
                    slots.Add((item.ItemId, item.Quantity));
                }
                containers.Add(HousingStoragePolicy.Container(name, loaded, loaded ? container->Size : 0, slots, itemId => items.HasRow(itemId)));
            }
        }
        return new HousingRead(where, own, permission, hasHouse && id.IsApartment, hasHouse && id.RoomNumber > 0,
            HousingStoragePolicy.HouseToken(sessionKey, id.Id), [.. containers]);
    }

    public void Dispose() {
        if (disposed) return;
        disposed = true;
        framework.Update -= OnUpdate;
        lifecycle.UnregisterListener(AddonEvent.PostSetup, OnAnySetup);
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, OnAnyClose);
        client.Logout -= OnLogout;
    }
}

// The read runs only on the exact December runtimes the GC missions read admits (2026.11.25 with Dalamud 15.0.4.2 /
// ClientStructs 7.58.1.9524, 15.0.4.3 / 7.58.1.9564 or 15.0.5.0 / 7.58.1.9653, with their revisions). HousingManager and
// AgentGrandCompanySupply are in the same ClientStructs assembly, so GC's gate checks the same runtimes; the packaged test pins what this reads. Not a
// NativeFamily, for the same reason as GC: NativeCompatibility.cs is a core file of every fingerprint set the Site admits.
internal static class HousingStorageCompatibility {
    internal static bool SupportsRuntime(string? game) => GcMissionsCompatibility.SupportsRuntime(game);
}
#endif
