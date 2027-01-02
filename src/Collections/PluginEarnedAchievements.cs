using System;

namespace GillionsGameSync;

public sealed partial class Plugin {
    private bool achievementsAddedServerSupported;
    private readonly EarnedAchievementSchedule earnedAchievements = new();

    private bool EarnedAchievementsWaiting => achievementsAddedServerSupported && activeOwnedState?.PendingEarnedAchievements.Count > 0;

    // Dalamud's Unlock event, on the game's own thread, once per earned achievement.
    private void KeepEarnedAchievement(uint id) {
        if (disposed || !framework.IsInFrameworkUpdateThread || !clientState.IsLoggedIn || !HasPairedSession) return;
        RefreshSessionContext(); // the character signed in now, as for an inventory event
        if (activeOwnedState is not { } state || !EarnedAchievementsPolicy.Keep(state.PendingEarnedAchievements, id)) return;
        RequestConfigurationSave();
        earnedAchievements.Earned(SiteClock.UtcNow);
    }
}
