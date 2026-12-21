# Gillions Game Sync 0.0.129.6 (Testing)

Hunt bills reach the website again on a PC whose clock runs a few seconds fast, and Game Sync says when the clock delays them. The Hunts flag now matches the website's spawn point and is placed only in the target's zone or with a Hunts page open, the cheapest target from where you are goes first, inventory syncs come sooner, and saddlebag read times survive closing the game. Built on 0.0.129.5. These are fixes and improvements; there is no new feature.

## What's changed

- **Hunt uploads no longer stop when the PC clock is fast (owner report 12-16).** Game Sync waits until the website's clock has passed each Hunt reading, so the website never sees one from its future. Before, it waited on the newest reading, and a new one replaced it every 3 seconds. On a PC about 2.5 seconds or more fast, the wait never ended, and Hunt bills stopped reaching the website with no message. This is also in Stable.
  - Game Sync now holds the reading it prepared and sends it once the wait is over: a few seconds late, never stale, never twice. The wait itself is unchanged.
  - When the PC clock is 2 seconds or more fast, the Hunts page, Status and the status dot say so: "Hunt uploads delayed", or "Hunt uploads held" when none has gone for 15 seconds. "Held" also shows at once when the clock is more than 5 seconds fast, because the website then refuses every Hunt upload until the clock is corrected. The tooltip says how to correct the Windows clock, and the Hunts page links the PC clock help page (gillions.app/help/pc-clock). Bills already held upload by themselves; you don't need to take bills again.
  - The sync log records when uploads start and stop waiting for the clock.
- **The Hunts flag and the website pick the same spawn point (Forgejo #1382).** Before, the in-game flag went to the single recorded spawn point nearest you, while the website showed the area with the most recorded points. So the two often disagreed. The owner saw this on Gelato, Syricta and Naked Yumemi.
  - Spawn points within 1.5 of each other now form one area, and each area's centre point is its anchor. This is the website's own rule, checked against the website's code for every hunt target.
  - On the target's map, the flag goes to the anchor of the area nearest you. From another map, it goes to the anchor the website shows.
  - The route report sends the website the point that was flagged, so My Hunts can show the same spot.
  - The spawn list now uses the map's own coordinate range (up to about 44 on Heavensward maps), instead of 1-42 everywhere.
  - 13 stray spawn records at the centre of The Dravanian Forelands map (X 22.6) are gone, as on the website, so Syricta and 9 other targets there no longer show a map-centre placeholder as a spawn point. The spawn list is the website's file at commit fe9ea3cd2.
- **Hunt flags are placed only where they help (owner 12-16).** Game Sync now places a Hunt flag by itself only when you are on the target's map, or when a Hunts page is open: the Game Sync Hunts page, the Hunt overlay you opened, or Hunts on the website. Before, it could flag a target in another zone while you were busy elsewhere.
  - Loading Game Sync or logging in places no flag. Arriving in the target's zone does, once.
  - Clicking a target flags it anywhere, as before.
  - Flags the website asks for without a click follow the same rule.
  - When a target is skipped automatically, the next one is flagged once you're in its zone or open a Hunts page, if it is still current.
  - A live sighting you didn't click on the website is flagged only when automatic Hunt maps are on. A sighting you clicked is always flagged.
- **The cheapest target from where you are goes first (owner 12-16, Forgejo #1274).** Game Sync kept following a target it had chosen earlier unless the whole route got at least 20% cheaper. On a long route, a 1,300 gil teleport could stay first above a 199 gil one. Now, while you are not in the followed target's zone, a target that is cheaper to reach from where you are takes its place.
  - In the target's zone, and for another target in the same zone, nothing changes.
  - A target you pinned always stays first.
  - Each time, Game Sync picks the cheapest teleport from where you are. Over a whole trip, that is not always the lowest total: now and then another order would cost a little less in all.
- **Inventory syncs come sooner (Forgejo #1360).** The spacing between inventory syncs is now 3 seconds, down from 10, so a Crafting List shows bag changes sooner. The 1.5-second wait after a change stays.
- **Saddlebag read times survive closing the game (Forgejo #1349).** A change to a saddlebag's read time alone was saved at most every five minutes, so a read just before you quit could be lost. Now everything waiting to be saved is written when Game Sync closes.
- Nothing else changes from 0.0.129.5.

## Compatibility and acceptance

- The same runtimes as 0.0.129.5: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged. No new field is sent: the route report's map point is the same field, now the flagged point.
- **The Site's TEST server must admit this version (0.0.129.6) first**, as for every Testing version.

## Rollback

Rolling the Testing feed back to 0.0.129.5 brings back the clock stall above (Hunt uploads stop with no message on a PC about 2.5 seconds or more fast), the nearest-point flag, automatic Hunt flags while you are in another zone, a dearer followed target kept above a cheaper one, the 10-second inventory spacing and the five-minute rule for read times. Saved settings are read by both versions unchanged.
