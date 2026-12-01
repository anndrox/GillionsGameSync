# Gillions Game Sync 0.0.118 (Testing)

<!-- WIP (Plugin lane, 2026-12-01): prepared on the Dalamud staging build for
game build 2026.11.25.0000.0000. The runtime values move to the release-channel
promotion before review. Beastmaster waits for a reviewed call on XBMManager. -->

## What's new

- Game Sync works with the 2026.11.25 game update. Hunts, Travel, FATEs, submarines, Appearance and Desynthesis read the game again on the new build.
- Beastmaster and the Dashboard stay off on 2026.11.25 for now.

## Updating

- Use only one Game Sync channel at a time. This Testing update uses your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.1 (`d3eb66ba`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`).
- The Site's TEST server must admit this version on the new game build first.
- In-game TEST check, through the PP, with the patched client and this Testing build, in one session:
  - **Hunts:** a kill updates the bill; Recalculate picks the nearest same-map target; the map flag lands on the target.
  - **Travel:** a location upload succeeds (no "invalid travel context").
  - **FATE:** `/gillionsfates` shows "Site policy ON" plus rows.
  - **Dashboard and Beastmaster:** they show their expected hold.
  - **Appearance:** opt in; gear and dyes show from the visible look.
  - **Character switch:** says "Now showing".
  - **Glamour plates:** sync after the dresser is opened.
  - **Submarines:** no in-game check (owner waiver 11-23); data evidence only.
- Expected to fail: Beastmaster, because its game-structure source changed in a way that still needs review (the pet-list signature), so it stays closed on 2026.11.25.
- Expected to fail: the Dashboard, because its readers have not been requalified since September.
