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

public sealed record PluginWindowModel(string Connection, string Status, string? Warning, bool CanSync) {
    // PC review 12-24 finding 1: a sync in flight no longer turns Sync now off (pressing it then queues it); a press already
    // queued does. Busy and Queued pick the button's tooltip.
    public bool Busy { get; init; }
    public bool Queued { get; init; }
    // PC review 12-24 (r2): what to do once the account is active again (the block ends with an accepted sync). Gillions has no
    // paid plans (PP 12-24): the words never sound like paying.
    public const string ActiveAgainPressSync = "Account active again? Press Sync now.";
    // docs/privacy.md: with it off, recurring collection is off, so Gil changes and venture results aren't recorded; the line says so.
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
