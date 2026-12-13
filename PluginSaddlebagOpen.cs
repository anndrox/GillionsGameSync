#if GILLIONS_TEST_BUILD
using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;

namespace GillionsGameSync;

// Testing 0.0.129.5 (PP 12-13, Forgejo #1349): opening the saddlebag window asks for one ordinary inventory capture after
// the usual inventory debounce, so a re-opened saddlebag whose contents the client already holds still gets a true read
// time (carriedObservedAt). Before this, a read was recorded only when some inventory change happened while it was loaded.
// A UI event only: nothing native is read here; the capture is the ordinary inventory upload (InventoryUploadSchedule
// keeps its 10 s spacing). Framework thread (addon lifecycle events run there, as InventoryChanged does).
public sealed partial class Plugin {
    internal const string SaddlebagAddon = "InventoryBuddy";
    private IAddonLifecycle? saddlebagLifecycle;

    private void WatchSaddlebagOpen(IAddonLifecycle lifecycle) {
        saddlebagLifecycle = lifecycle;
        lifecycle.RegisterListener(AddonEvent.PostSetup, SaddlebagAddon, OnSaddlebagOpened);
        lifecycle.RegisterListener(AddonEvent.PostShow, SaddlebagAddon, OnSaddlebagOpened);
    }

    private void UnwatchSaddlebagOpen() {
        var lifecycle = saddlebagLifecycle;
        saddlebagLifecycle = null;
        if (lifecycle is null) return;
        lifecycle.UnregisterListener(AddonEvent.PostSetup, SaddlebagAddon, OnSaddlebagOpened);
        lifecycle.UnregisterListener(AddonEvent.PostShow, SaddlebagAddon, OnSaddlebagOpened);
    }

    private void OnSaddlebagOpened(AddonEvent type, AddonArgs args) {
        if (disposing || !configuration.AutomaticSync || string.IsNullOrWhiteSpace(configuration.DeviceToken)) return;
        inventoryUploads.Changed(DateTime.UtcNow, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));
    }
}
#endif
