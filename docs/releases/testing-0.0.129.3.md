# Gillions Game Sync 0.0.129.3 (Testing)

Housing storage diagnostics. Built on 0.0.129.2.

## What's changed

- **Housing storage diagnostics (Forgejo #1350, items 1-5).** This is a first step towards searching where your furniture and seasonal items are stowed. While you're at a house, Game Sync now notes in its sync log what the game has loaded for that house:
  - each storeroom, placed-items and fixtures container;
  - whether it's loaded, how many slots it has and how many are used;
  - a few item numbers from it.

  The point is to learn how the game loads house storage before building a search.
- **It stays on your PC.** Nothing about your house is sent to Gillions. Nothing reads or records the house's world, ward, plot, apartment number or room number, or its name. It records only whether the house is an apartment and whether it is a room, as yes/no flags. A house shows up only as a short code made fresh each time the plugin starts, so it can't be traced back to an address.
- **Read-only.** It never moves furniture, opens a window or touches the housing menus. At a house where you have no permission (someone else's), it notes only that you're there, not what's inside.
- Nothing else changes from 0.0.129.2.

## Compatibility and acceptance

- The same runtimes as 0.0.129.2: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524. The housing read runs only on those exact runtimes (the GC missions gate).
- The native fingerprint sets are unchanged. The housing reader is outside them, like GC missions.
- **The Site's TEST server must admit this version (0.0.129.3) first**, as for every Testing version.
- In-game check (owner):
  1. At your own house, go inside.
  2. Open the storeroom (Furnishings → Storeroom) and wait a few seconds.
  3. Step outside to the yard.
  4. Export the sync log from Support.

  The log answers the four questions in Forgejo #1350:
  - when the containers fill;
  - what a slot holds;
  - whether each kind of house can be told apart;
  - what a visit to someone else's house looks like.

## Rollback

- Rolling the Testing feed back to 0.0.129.2 removes the diagnostics. Nothing is stored: the log lines stay in the sync log until it rotates.
