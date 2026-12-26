#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

namespace GillionsGameSync;

// Testing 0.0.128.0 (PP 12-09): reads today's GC supply and provisioning missions when the officer's supply
// window or the Timers window's Supply & Provisioning detail opens, refreshes or closes. No game requests, hooks or
// callbacks: the agent's block is read as it is, and only while the agent is active (its window is using the block).
// An inactive agent's block pointer may be stale, so it is never followed, and there is no read after the window has
// gone (PP 12-09, Reviewer 1 note 3). Each read is reported (sync log and diagnostics) so the owner's in-game check
// answers the spike question: which window makes the agent active and fills it.
internal sealed class GcMissionsLocal : IDisposable {
    private const string SupplyWindow = "GrandCompanySupplyList";
    private const string TimersDetail = "ContentsInfoDetail";
    private static readonly string[] Addons = [SupplyWindow, TimersDetail];
    private static readonly AddonEvent[] OpenEvents = [AddonEvent.PostSetup, AddonEvent.PostRefresh, AddonEvent.PostRequestedUpdate];
    private readonly IAddonLifecycle lifecycle;
    private readonly IFramework framework;
    private readonly IDataManager data;
    private readonly IClientState client;
    private readonly Action<GcMissionsWindow, GcMissionsMoment, GcMissionsRead, bool> report;
    private readonly GcMissionsLogGate logGate = new(); // 0.0.128.1: log a read only when it changed
    private readonly GcMissionsLogGate popupGate = new(); // 0.0.129.0: the popup reads' own gate (it alternates with the agent's)
    // 0.0.128.1 (PP 12-10): local diagnostics only. Every GrandCompany* window set up or closing (its name), and the
    // Timers popup's values as fixed tokens (GcTimersDump), logged only when they change.
    private const string GrandCompanyPrefix = "GrandCompany";
    private readonly Action<string, string> reportAddon;
    private readonly Action<int, string[]> reportValues;
    private readonly GcChangeGate valuesGate = new();
    private readonly GcMissionsDay day; // 0.0.129.1: the day's supply and provisioning rows, for turned in
    private volatile Dictionary<string, uint>? itemNames;
    private int itemNamesStarted;
    private bool disposed;

    internal GcMissionsLocal(IAddonLifecycle lifecycle, IFramework framework, IDataManager data, IClientState client,
        Action<GcMissionsWindow, GcMissionsMoment, GcMissionsRead, bool> report, Action<string, string> reportAddon, Action<int, string[]> reportValues,
        string? configDirectory) {
        this.lifecycle = lifecycle; this.framework = framework; this.data = data; this.client = client; this.report = report;
        this.reportAddon = reportAddon; this.reportValues = reportValues;
        day = new GcMissionsDay(string.IsNullOrEmpty(configDirectory) ? null : Path.Combine(configDirectory, GcMissionsDay.FileName));
        foreach (var kind in OpenEvents) lifecycle.RegisterListener(kind, Addons, OnOpen);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, Addons, OnClose);
        lifecycle.RegisterListener(AddonEvent.PostSetup, OnAnySetup);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, OnAnyClose);
        client.Logout += OnLogout;
    }

    private static GcMissionsWindow WindowOf(string name) => name == TimersDetail ? GcMissionsWindow.Timers : GcMissionsWindow.Supply;

    private bool Compatible() => data.GameData.Repositories.TryGetValue("ffxiv", out var game)
        && GcMissionsCompatibility.SupportsRuntime(game.Version);

    private void OnOpen(AddonEvent kind, AddonArgs args) {
        if (disposed || !framework.IsInFrameworkUpdateThread) return;
        if (kind == AddonEvent.PostSetup) { logGate.Reset(); valuesGate.Reset(); popupGate.Reset(); } // each visit logs its first read
        var window = WindowOf(args.AddonName);
        Take(window, GcMissionsMoment.Open);
        if (window == GcMissionsWindow.Timers) Dump(args);
    }

    private void OnAnySetup(AddonEvent _, AddonArgs args) => Opened(args.AddonName, "setup");
    private void OnAnyClose(AddonEvent _, AddonArgs args) => Opened(args.AddonName, "close");

    private void Opened(string name, string when) {
        if (disposed || !framework.IsInFrameworkUpdateThread || !name.StartsWith(GrandCompanyPrefix, StringComparison.Ordinal)) return;
        try {
            reportAddon(name, when);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            // Diagnostics never break a window.
        }
    }

    // The Timers popup's own values, read while it is set up or refreshing (framework thread, the addon is live).
    private unsafe void Dump(AddonArgs args) {
        try {
            if (!client.IsLoggedIn || !Compatible()) return;
            var unit = (AtkUnitBase*)args.Addon.Address;
            if (unit == null || unit->AtkValues == null) return;
            int count = unit->AtkValuesCount;
            var values = new GcAtkValue[Math.Min(count, GcTimersDump.MaxValues)];
            for (var i = 0; i < values.Length; i++) values[i] = ValueOf(unit->AtkValues + i);
            var names = ItemNames();
            var tokens = GcTimersDump.Tokens(values, name => names is not null && names.TryGetValue(name, out var id) ? id : null);
            if (valuesGate.Changed(count + ":" + string.Join(',', tokens))) reportValues(count, tokens);
            TakePopup(count, values);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            // Diagnostics never break a window.
        }
    }

    // 0.0.129.0 (PP 12-12): today's rows from the popup's own values (GcTimersPopup), kept and reported like an agent read.
    // A layout that isn't recognised keeps the last capture and is reported once until something changes.
    // 0.0.129.1 (PP 12-12): a recognised read carries the day's turned-in rows (GcMissionsDay).
    private void TakePopup(int count, GcAtkValue[] values) {
        var contentId = ContentId();
        if (contentId == 0) return;
        GcMissionsRead read;
        try {
            read = GcTimersPopup.Read(count, values);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            read = GcMissionsRead.Failed(error) with { Popup = true };
        }
        var capture = day.Take(contentId, read, DateTime.UtcNow);
        var kept = capture is not null && GcMissionsStore.Offer(contentId, capture);
        if (popupGate.Logs(GcMissionsWindow.Timers, GcMissionsMoment.Open, read, kept)) report(GcMissionsWindow.Timers, GcMissionsMoment.Open, read, kept);
    }

    private static unsafe GcAtkValue ValueOf(AtkValue* value) {
        var type = (int)value->Type;
        return (type & 0xF) switch {
            2 => new(type, value->Bool ? 1 : 0, null),
            3 => new(type, value->Int, null),
            4 => new(type, value->Int64, null),
            5 => new(type, value->UInt, null),
            6 => new(type, unchecked((long)value->UInt64), null),
            8 or 10 => new(type, 0, value->String.HasValue ? new ReadOnlySeStringSpan(value->String.AsSpan()).ExtractText() : ""),
            9 => new(type, 0, value->WideString != null ? new string(value->WideString) : ""),
            _ => new(type, 0, null),
        };
    }

    // Item names to row ids, built once off the framework thread the first time the popup opens. Until it is ready a
    // name is logged by length; the next refresh then logs the ids, since the tokens changed.
    private Dictionary<string, uint>? ItemNames() {
        if (itemNames is { } ready) return ready;
        if (Interlocked.Exchange(ref itemNamesStarted, 1) == 0)
            Task.Run(() => {
                try {
                    var map = new Dictionary<string, uint>(StringComparer.Ordinal);
                    foreach (var row in data.GetExcelSheet<Item>()) {
                        var name = row.Name.ExtractText();
                        if (name.Length > 0) map.TryAdd(name, row.RowId);
                    }
                    itemNames = map;
                } catch (Exception error) when (error is not OutOfMemoryException) {
                    // No names: texts stay as lengths.
                }
            });
        return null;
    }

    // Read once more as it closes, while the addon still exists; only an active agent's block is followed.
    private void OnClose(AddonEvent kind, AddonArgs args) {
        if (disposed || !framework.IsInFrameworkUpdateThread) return;
        Take(WindowOf(args.AddonName), GcMissionsMoment.Open);
    }

    private void OnLogout(int _, int __) {
        GcMissionsStore.Clear();
        logGate.Reset();
        popupGate.Reset();
    }

    private void Take(GcMissionsWindow window, GcMissionsMoment moment) {
        try {
            if (!client.IsLoggedIn || !Compatible()) return;
            var contentId = ContentId();
            if (contentId == 0) return;
            var read = Read();
            var capture = GcMissionsPolicy.Build(read, DateTime.UtcNow);
            var kept = capture is not null && GcMissionsStore.Offer(contentId, capture);
            if (logGate.Logs(window, moment, read, kept)) report(window, moment, read, kept);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            // A failed read keeps the last capture and is reported by type only (once until something changes).
            var failed = GcMissionsRead.Failed(error);
            if (logGate.Logs(window, moment, failed, false)) report(window, moment, failed, false);
        }
    }

    internal static unsafe ulong ContentId() {
        var player = PlayerState.Instance();
        return player != null && player->IsLoaded ? player->ContentId : 0;
    }

    private static unsafe GcMissionsRead Read() {
        var agent = AgentGrandCompanySupply.Instance();
        if (agent == null) return GcMissionsRead.NoAgent;
        if (!agent->IsAgentActive()) return GcMissionsRead.Inactive;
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
        lifecycle.UnregisterListener(AddonEvent.PostSetup, OnAnySetup);
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, OnAnyClose);
        client.Logout -= OnLogout;
        GcMissionsStore.Clear();
    }
}
// The read runs only on the exact December runtimes (2026.11.25 with Dalamud 15.0.4.2 / ClientStructs 7.58.1.9524,
// 15.0.4.3 / 7.58.1.9564 or 15.0.5.0 / 7.58.1.9653, with their revisions), whose layout the packaged test pins (block at
// 0x60, rows at 0x40 and 0x580, 0xA8 each; unchanged between the three). It is not a
// NativeFamily on purpose: that table lives in NativeCompatibility.cs, a core file of every fingerprint set the Site
// admits, and this local-only read must not move them.
internal static class GcMissionsCompatibility {
    internal static NativeBuild[] Qualified => [NativeCompatibility.December, NativeCompatibility.DecemberDalamudUpdate, NativeCompatibility.LateDecemberDalamudUpdate];

    internal static bool Matches(string? game, string dalamud, string dalamudRevision, string clientStructs, string clientStructsRevision) =>
        game is not null && Qualified.Any(build => game == build.GameBuild && dalamud == build.DalamudVersion
            && dalamudRevision == build.DalamudRevision && clientStructs == build.ClientStructsVersion
            && clientStructsRevision == build.ClientStructsRevision);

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
