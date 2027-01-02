#if GILLIONS_TEST_BUILD
using FFXIVClientStructs.FFXIV.Client.UI;

namespace GillionsGameSync;

public sealed partial class Plugin {
    // The game's own main menu entry "Achievements" (sheet MainCommand, row 6).
    private const uint AchievementsMainCommand = 6;

    // #1968, tried on Testing first: the player's click opens the game's own Achievements window, exactly as its menu does. The game
    // then loads the list, and it goes out like any loaded list. Never called without a click. Only on the exact runtimes of the GC
    // missions read (see GcMissionsCompatibility): the two calls are entries in the game's own function table.
    private unsafe void OpenAchievementsWindow() {
        if (disposed || !clientState.IsLoggedIn || BetweenAreas()) { RecordDiagnostic("Achievements window: not now (logged out or a loading screen)."); return; }
        if (!GcMissionsCompatibility.SupportsRuntime(GameBuildVersion)) { RecordDiagnostic("Achievements window: this game or Dalamud version isn't checked yet."); return; }
        var ui = UIModule.Instance();
        if (ui == null || !ui->IsMainCommandUnlocked(AchievementsMainCommand)) { RecordDiagnostic("Achievements window: the game doesn't offer it now."); return; }
        var loaded = unlockState.IsAchievementListLoaded;
        ui->ExecuteMainCommand(AchievementsMainCommand);
        RecordDiagnostic($"Achievements window: asked the game to open it; list loaded before: {(loaded ? "yes" : "no")}.");
    }
}
#endif
