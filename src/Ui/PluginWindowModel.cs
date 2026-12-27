using System;

namespace GillionsGameSync;

public sealed class PluginUiRefreshPolicy {
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
    private DateTime nextRefresh;
    public bool ShouldRefresh(bool visible, DateTime now) {
        if (!visible) { nextRefresh = DateTime.MinValue; return false; }
        if (now < nextRefresh) return false;
        nextRefresh = now.Add(Interval);
        return true;
    }
    public void Reset() => nextRefresh = DateTime.MinValue;
}

// #1668 (owner 12-24): Settings holds only what concerns the player's privacy. FATE alerts is one choice of three over the
// two saved answers (off = Off; on without sound = On; both on = On with sound). The Hunts page shows the overlay as one of
// three states (PC review 12-26): off; on but closed by its X, which holds until the next zone and is said in a line, not
// only a tooltip; or on.
public static class SettingsChoices {
    public const int AlertsOff = 0, AlertsOn = 1, AlertsWithSound = 2;
    public static readonly string[] AlertLabels = ["Off", "On", "On with sound"];
    public static int FateAlerts(bool alerts, bool sound) => !alerts ? AlertsOff : sound ? AlertsWithSound : AlertsOn;
    // sound: the saved answer. Off leaves it as it is, for the day the alerts are switched on again.
    public static (bool Alerts, bool Sound) FateAlerts(int choice, bool sound) => choice switch {
        AlertsOn => (true, false),
        AlertsWithSound => (true, true),
        _ => (false, sound),
    };
    // Every FATE alert goes to Echo: the chat channel choice left Settings, and a saved other channel moves to Echo at start.
    public const int EchoChatTab = 0;
    public const string ShowOverlay = "Show overlay", HideOverlay = "Hide overlay", TurnOffOverlay = "Turn off";
    public const string OverlayClosedLine = "Closed until the next zone";
    public enum Overlay { Off, ClosedUntilNextZone, On }
    public static Overlay OverlayState(bool settingOn, bool closedByPlayer) =>
        !settingOn ? Overlay.Off : closedByPlayer ? Overlay.ClosedUntilNextZone : Overlay.On;
    // The line beside the buttons (null: none) and the buttons, left to right.
    public static string? OverlayLine(Overlay state) => state == Overlay.ClosedUntilNextZone ? OverlayClosedLine : null;
    public static string[] OverlayButtons(Overlay state) => state switch {
        Overlay.Off => [ShowOverlay],
        Overlay.ClosedUntilNextZone => [ShowOverlay, TurnOffOverlay],
        _ => [HideOverlay],
    };
}

public sealed record PluginWindowModel(string Connection, string Status, string? Warning, bool CanSync) {
    // PC review 12-24 finding 1: a sync in flight no longer turns Sync now off (pressing it then queues it); a press already
    // queued does. Busy and Queued pick the button's tooltip.
    public bool Busy { get; init; }
    public bool Queued { get; init; }
    // PC review 12-24 (r2): what to do once the account is active again (the block ends with an accepted sync). Gillions has no
    // paid plans (PP 12-24): the words never sound like paying.
    public const string ActiveAgainPressSync = "Account active again? Press Sync now.";
    // docs/privacy.md: with it off, recurring collection is off, so Gil changes and venture results aren't recorded; the line says so.
    public const string PairingInterrupted = "Pairing was interrupted. Create a new code and try again.";
    public const string AutomaticOff = "Automatic sync is off, so Gil changes and venture results aren't recorded. You can still sync manually, or turn it back on.";
    public static PluginWindowModel Create(bool paired, bool needsPairing, bool loggedIn, bool automatic, bool busy, bool storagePaused, bool hadGap, string blockedCode,
        bool queued = false) {
        var warnings = new System.Collections.Generic.List<string>();
        // PC review 12-24 (r2): the block ends with the first sync Gillions accepts, so the line says what to do once the account is active again.
        if (blockedCode == "TRIAL_EXPIRED") warnings.Add("Your Gillions trial has ended. Check your account on the website. " + ActiveAgainPressSync);
        if (blockedCode == "ACCOUNT_DISABLED") warnings.Add("This Gillions account is disabled. Check your account on the website. " + ActiveAgainPressSync);
        if (storagePaused) warnings.Add("Offline storage is full. Saved records are safe, but new event recording is paused. Recording resumes when acknowledged uploads make room; missed events cannot be recovered. Older pairings still count toward the limit.");
        if (needsPairing) warnings.Add("Pair this device to continue. Older local records with unverified ownership stay preserved and inactive. Your website history is unchanged.");
        // PC audit 12-24 finding 1: a saved "off" with no block code was the member's choice (a switch up to 1.0.30), or was left
        // by a block that ended when automatic sync was already off or by an older plugin's block with no record (PC review 12-24
        // finding 2); the switch is gone, so the window says so and offers to turn it on.
        if (paired && !automatic && string.IsNullOrEmpty(blockedCode)) warnings.Add(AutomaticOff);
        if (hadGap && !storagePaused) warnings.Add("Recording resumed after an offline-storage gap. Events missed during that gap cannot be recovered.");
        var warning = warnings.Count == 0 ? null : string.Join("\n\n", warnings);
        var status = !paired ? "Enter a one-time pairing code from Gillions." : !loggedIn ? "Log into a character to sync."
            : busy ? "Syncingâ€¦" : automatic ? "Automatic sync is on." : "Automatic sync is off. You can still sync manually.";
        return new(paired ? "Connected" : "Not connected", status, warning, SyncNowQueue.CanPress(paired, loggedIn, queued)) { Busy = busy, Queued = queued };
    }

    // The Sync now button's tooltip: why it is off, or what pressing it does while a sync runs; null when there is nothing to say.
    public string? SyncTooltip(bool paired) =>
        !paired ? "Connect to Gillions before syncing."
        : Status.StartsWith("Log into", StringComparison.Ordinal) ? "Log into a character before syncing."
        : Queued ? "Sync now is already queued: it sends when the current sync finishes."
        : Busy ? "A sync is running. Press to send again as soon as it finishes."
        : null;
}

public sealed record PluginUiSnapshot(PluginWindowModel Model, bool Paired, bool Pairing, bool Automatic, bool ItemLinks, bool PartyFinderContributions,
    string Origin, DateTime? LastSync, string Message, string ReadChangelogVersion, bool RetainerSupported,
    string Availability, EvidenceBudgetUsage? Budget, bool Recording, DateTime RecordingUntil, string[] Diagnostics) {
    public static readonly PluginUiSnapshot Empty = new(PluginWindowModel.Create(false, false, false, true, false, false, false, ""),
        false, false, true, true, false, "", null, "", "", false, "", null, false, default, []);
}
