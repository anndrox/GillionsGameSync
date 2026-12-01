# Gillions Game Sync 0.0.118 (Testing)

<!-- DRAFT (Plugin lane, 2026-12-01): Dalamud has not shipped for game build
2026.11.25.0000.0000 yet. Every "PENDING" below is filled from the promoted
runtime and the per-family checks before this note is reviewed. -->

## What's new

- Game Sync works with the 2026.11.25 game update for the families that pass their checks on the new build: PENDING (Hunt, Travel, FATE, Submarine, Beastmaster, Appearance, Desynthesis, Dashboard; each listed only after its own check).

## Updating

- Use only one Game Sync channel at a time. This Testing update uses your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud PENDING (API PENDING).
- Site admission of this version on TEST, on the new game build, is required.
- In-game TEST check, through the PP, with the patched client and this Testing build, in one session:
  - **Hunts:** a kill updates the bill; Recalculate picks the nearest same-map target; the map flag lands on the target.
  - **Travel:** a location upload succeeds (no "invalid travel context").
  - **FATE:** `/gillionsfates` shows "Site policy ON" plus rows.
  - **Dashboard and Beastmaster:** they render, or show their expected hold.
  - **Appearance:** opt in; gear and dyes show from the visible look.
  - **Character switch:** says "Now showing".
  - **Glamour plates:** sync after the dresser is opened.
  - **Submarines:** no in-game check (owner waiver 11-23); data evidence only.
- Expected to fail: PENDING. Each family that does not qualify on 2026.11.25 is written here as "expected to fail: <feature>, because <reason>".
