#if GILLIONS_TEST_BUILD
using System;
using System.Reflection;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace GillionsGameSync;

// Testing 0.0.128.0 (PP 12-09): reads today's GC supply and provisioning missions when the officer's supply
// window or the Timers window's Supply & Provisioning detail opens, refreshes or closes, and once more two
// seconds after it closes. No game requests, hooks or callbacks: the agent's block is read as it is.
// Each read is reported (sync log and diagnostics) so the owner's in-game check answers the spike questions:
// which window fills the agent, and whether the rows survive after the window closes.
internal sealed class GcMissionsLocal : IDisposable {
    private const string SupplyWindow = "GrandCompanySupplyList";
    private const string TimersDetail = "ContentsInfoDetail";
    private static readonly string[] Addons = [SupplyWindow, TimersDetail];
    private static readonly AddonEvent[] OpenEvents = [AddonEvent.PostSetup, AddonEvent.PostRefresh, AddonEvent.PostRequestedUpdate];
    private static readonly TimeSpan AfterCloseDelay = TimeSpan.FromSeconds(2);
    private readonly IAddonLifecycle lifecycle;
    private readonly IFramework framework;
    private readonly IDataManager data;
    private readonly IClientState client;
    private readonly Action<GcMissionsWindow, GcMissionsMoment, GcMissionsRead, bool> report;
    private bool disposed;

    internal GcMissionsLocal(IAddonLifecycle lifecycle, IFramework framework, IDataManager data, IClientState client,
        Action<GcMissionsWindow, GcMissionsMoment, GcMissionsRead, bool> report) {
        this.lifecycle = lifecycle; this.framework = framework; this.data = data; this.client = client; this.report = report;
        foreach (var kind in OpenEvents) lifecycle.RegisterListener(kind, Addons, OnOpen);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, Addons, OnClose);
        client.Logout += OnLogout;
    }

    private static GcMissionsWindow WindowOf(string name) => name == TimersDetail ? GcMissionsWindow.Timers : GcMissionsWindow.Supply;

    private bool Compatible() => data.GameData.Repositories.TryGetValue("ffxiv", out var game)
        && GcMissionsCompatibility.SupportsRuntime(game.Version);

    private void OnOpen(AddonEvent _, AddonArgs args) {
        if (disposed || !framework.IsInFrameworkUpdateThread) return;
        Take(WindowOf(args.AddonName), GcMissionsMoment.Open);
    }

    // Read as it closes, then once more after it has gone, for the "do the rows survive" answer.
    private void OnClose(AddonEvent kind, AddonArgs args) {
        if (disposed || !framework.IsInFrameworkUpdateThread) return;
        var window = WindowOf(args.AddonName);
        Take(window, GcMissionsMoment.Open);
        _ = framework.RunOnTick(() => {
            if (!disposed) Take(window, GcMissionsMoment.AfterClose);
        }, AfterCloseDelay);
    }

    private void OnLogout(int _, int __) => GcMissionsStore.Clear();

    private void Take(GcMissionsWindow window, GcMissionsMoment moment) {
        try {
            if (!client.IsLoggedIn || !Compatible()) return;
            var contentId = ContentId();
            if (contentId == 0) return;
            var read = Read();
            var capture = GcMissionsPolicy.Build(read, DateTime.UtcNow);
            var kept = capture is not null && GcMissionsStore.Offer(contentId, capture);
            report(window, moment, read, kept);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            // A failed read keeps the last capture and is reported by type only.
            report(window, moment, GcMissionsRead.Failed(error), false);
        }
    }

    internal static unsafe ulong ContentId() {
        var player = PlayerState.Instance();
        return player != null && player->IsLoaded ? player->ContentId : 0;
    }

    private static unsafe GcMissionsRead Read() {
        var agent = AgentGrandCompanySupply.Instance();
        if (agent == null) return GcMissionsRead.NoAgent;
        var block = agent->SupplyProvisioningData;
        if (block == null) return GcMissionsRead.NoBlock;
        var supply = new GcMissionSlot[GcMissionsPolicy.SupplySlots];
        for (var i = 0; i < supply.Length; i++) supply[i] = new(block->SupplyData[i].ItemId, block->SupplyData[i].NumRequested);
        var provisioning = new GcMissionSlot[GcMissionsPolicy.ProvisioningSlots];
        for (var i = 0; i < provisioning.Length; i++) provisioning[i] = new(block->ProvisioningData[i].ItemId, block->ProvisioningData[i].NumRequested);
        return new(true, true, supply, provisioning);
    }

    public void Dispose() {
        if (disposed) return;
        disposed = true;
        foreach (var kind in OpenEvents) lifecycle.UnregisterListener(kind, Addons, OnOpen);
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, Addons, OnClose);
        client.Logout -= OnLogout;
        GcMissionsStore.Clear();
    }
}
// The read runs only on the exact December runtime (2026.11.25, Dalamud 15.0.4.2, ClientStructs 7.58.1.9524 with
// their revisions), whose layout the packaged test pins (block at 0x60, rows at 0x40 and 0x580, 0xA8 each). It is not a
// NativeFamily on purpose: that table lives in NativeCompatibility.cs, a core file of every fingerprint set the Site
// admits, and this local-only read must not move them.
internal static class GcMissionsCompatibility {
    internal static NativeBuild Qualified => NativeCompatibility.December;

    internal static bool Matches(string? game, string dalamud, string dalamudRevision, string clientStructs, string clientStructsRevision) =>
        game is not null && game == Qualified.GameBuild && dalamud == Qualified.DalamudVersion && dalamudRevision == Qualified.DalamudRevision
        && clientStructs == Qualified.ClientStructsVersion && clientStructsRevision == Qualified.ClientStructsRevision;

    internal static bool SupportsRuntime(string? game) =>
        Matches(game, VersionOf(typeof(IFramework).Assembly), RevisionOf(typeof(IFramework).Assembly),
            VersionOf(typeof(AgentGrandCompanySupply).Assembly), RevisionOf(typeof(AgentGrandCompanySupply).Assembly));

    private static string VersionOf(Assembly assembly) => assembly.GetName().Version?.ToString() ?? "";
    private static string RevisionOf(Assembly assembly) {
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var separator = version?.LastIndexOf('+') ?? -1;
        return separator >= 0 ? version![(separator + 1)..] : "";
    }
}
#endif
