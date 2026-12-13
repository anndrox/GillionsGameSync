# Gillions Game Sync 0.0.129.4 (Testing)

Housing storage diagnostics, saddlebag diagnostics and a self-check fix. Built on 0.0.129.2. It includes 0.0.129.3, which was never published on its own.

## What's changed

- **Housing storage diagnostics (Forgejo #1350, items 1-5).** This is a first step towards searching where your furniture and seasonal items are stowed. While you're at a house, Game Sync now notes in its sync log what the game has loaded for that house:
  - each storeroom, placed-items and fixtures container;
  - whether it's loaded, how many slots it has and how many are used;
  - a few item numbers from it.

  It stays on your PC: nothing about your house is sent to Gillions. Nothing reads or records the house's world, ward, plot, apartment number or room number, or its name. It records only whether the house is an apartment and whether it is a room, as yes/no flags. A house shows up only as a short code made fresh each time the plugin starts, so it can't be traced back to an address. It's read-only: it never moves furniture, opens a window or touches the housing menus. At a house where you have no permission, it notes only that you're there.
- **Which bags were read, in the sync log (Forgejo #1349, saddlebags).** Each time Gillions accepts an inventory sync, the sync log now notes the bag names in three lists: read just now, kept from an earlier read, and not read. Only names such as "SaddleBag1" are recorded, never items or counts. Nothing new is sent to Gillions: the same lists already go with each inventory sync. Your next sync log will show whether your saddlebags are read at login or only after you open them.
- **Self-check fix.** The sync log's self-check line used to say "private: Hunts off, Submarines off" even when they were on. It was written a moment before the plugin read your settings from Gillions. It now comes after, so it shows your real settings. Sharing itself was never affected.
- **Appearance sync names the right build.** A character appearance upload now names the build that made it. Before, both builds named the Testing build. Nothing changes for a Testing install.
- Nothing else changes from 0.0.129.2.

## Compatibility and acceptance

- The same runtimes as 0.0.129.2: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524. The housing read runs only on those exact runtimes (the GC missions gate).
- The native fingerprint sets are unchanged. The housing reader is outside them, like GC missions.
- **The Site's TEST server must admit this version (0.0.129.4) first**, as for every Testing version.

## Rollback

- Rolling the Testing feed back to 0.0.129.2 removes both diagnostics and the self-check fix. Nothing is stored: the log lines stay in the sync log until it rotates.
