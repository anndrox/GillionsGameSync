# Gillions Game Sync 0.0.129.6 (Testing)

The Hunts flag now matches the website's spawn point, inventory syncs come sooner, and saddlebag read times survive closing the game. Built on 0.0.129.5. These are fixes and improvements; there is no new feature.

## What's changed

- **The Hunts flag and the website pick the same spawn point (Forgejo #1382).** Before, the in-game flag went to the single recorded spawn point nearest you, while the website showed the area with the most recorded points. So the two often disagreed. The owner saw this on Gelato, Syricta and Naked Yumemi.
  - Spawn points within 1.5 of each other now form one area, and each area's centre point is its anchor. This is the website's own rule, checked against the website's code for every hunt target.
  - On the target's map, the flag goes to the anchor of the area nearest you. From another map, it goes to the anchor the website shows.
  - The route report sends the website the point that was flagged, so My Hunts can show the same spot.
  - The spawn list now uses the map's own coordinate range (up to about 44 on Heavensward maps), instead of 1-42 everywhere.
- **Inventory syncs come sooner (Forgejo #1360).** The spacing between inventory syncs is now 3 seconds, down from 10, so a Crafting List shows bag changes sooner. The 1.5-second wait after a change stays.
- **Saddlebag read times survive closing the game (Forgejo #1349).** A change to a saddlebag's read time alone was saved at most every five minutes, so a read just before you quit could be lost. Now everything waiting to be saved is written when Game Sync closes.
- Nothing else changes from 0.0.129.5.

## Compatibility and acceptance

- The same runtimes as 0.0.129.5: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged. No new field is sent: the route report's map point is the same field, now the flagged point.
- **The Site's TEST server must admit this version (0.0.129.6) first**, as for every Testing version.

## Rollback

Rolling the Testing feed back to 0.0.129.5 restores the nearest-point flag, the 10-second inventory spacing and the five-minute rule for read times. Saved settings are read by both versions unchanged.
