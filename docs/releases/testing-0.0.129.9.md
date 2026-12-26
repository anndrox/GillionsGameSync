# Gillions Game Sync 0.0.129.9 (Testing)

Dalamud 15.0.5.0 support, and windows that open in the middle of the screen. Built on 0.0.129.8.

## What's changed

- **Hunts, FATEs, Travel, Submarines, character appearance, desynthesis results and the Grand Company missions, housing storage and item order reads work again on Dalamud 15.0.5.0.** Dalamud 15.0.5.0 became the release version on 2026-12-25 with no game patch: the game is still 2026.11.25.0000.0000, but Dalamud brings a newer ClientStructs (7.58.1.9653). Game Sync reads game memory only on versions it has checked, so since that update it showed "Game version not supported yet" and those parts read nothing. This version adds 15.0.5.0 after checking it: every game structure Game Sync reads is unchanged.
- **The update window opens in the middle of the game screen every time it opens.** In 0.0.129.8 no Game Sync window set a place, so it opened in the top left corner. After it has opened, the player can move it.
- **The Game Sync window and the welcome window open in the middle when no place is saved for them.** A saved place stays. The Hunt overlay is unchanged. All of this also holds when the game runs on a second monitor.
- Nothing else changes from 0.0.129.8.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with one of these; a mix of them is refused:
  - Dalamud 15.0.5.0 (`c8eef8d3`, API 15) and ClientStructs 7.58.1.9653 (`1f97c64b`), new;
  - Dalamud 15.0.4.3 (`ccac3bfa`) and ClientStructs 7.58.1.9564 (`8de5337f`), kept;
  - Dalamud 15.0.4.2 (`2a7b31cb`) and ClientStructs 7.58.1.9524 (`7a01d7b1`), kept.
- Families: Hunt, FATE, Travel, Submarine, Appearance, Desynthesis and Beastmaster. Dashboard stays September-only.
- Evidence: [native-compatibility.md](../native-compatibility.md), "Dalamud 15.0.5.0 on 2026.11.25 qualification".
- **The Site's TEST server must admit this version (0.0.129.9) and the 15.0.5.0 runtime first.** NativeCompatibility.cs is a core file of every native fingerprint set, so every family fingerprint changes. Until then those uploads are refused and tried again later. Reads on this PC work either way.
- In-game check: the update window opens in the middle once after the update and stays closed after a restart; the sync log's self-check lists Hunt, Travel, FATE and Submarine as supported; then the two-character check of 0.0.129.8.

## Rollback

- Going back to 0.0.129.8 returns players on Dalamud 15.0.5.0 to "Game version not supported yet". Nothing is stored differently.
