# Gillions Game Sync 0.0.125 (Testing)

## What's fixed

- **The route finishes the zone you are in first.** In 0.0.124, after a kill the route could send you to another zone while Hunt targets were still open where you stood. In the owner's case, Lesser Apollyon was finished in Kozama'uka, but the route chose Brownie in Living Memory, ahead of Heavy Matamata and Turali Morbol in Kozama'uka. The route planned each teleport region as one block, and the zone you stand in was only "free" when its whole region came first. Now the targets on your own map always come first, from where you stand: by air, or by an aetheryte in the same zone when that is cheaper. The rest of the route is planned from there. The same holds after a pinned target, and /hunts shows the same order, because it follows the game's plan.
- **Hunt Progress rows can be clicked.** Click an open target in the Hunt Progress window to follow it next and flag it on your map, as the Hunts tab's flag button does. Rows light up on hover and show a tooltip. The choice is made when you release the click on the same row, and dragging by a row doesn't move the window. Finished rows stay plain. This works while the game routes your Hunts, which is always in this Testing build unless Gillions switches routing to the website.
- **Offline kills now show in the sync log.** In 0.0.124, a kill made more than 30 s into a lost connection wrote no "hunt" "queued" line, although the kill was kept and sent when contact came back. The line is now written while contact is lost, on the last permission the game received, when local Hunt bill retention is on (as it was for the owner); with retention off nothing is kept offline, so there is no line, as before. Only the local log changes: nothing is sent until Gillions answers again, as before. "Contact lost" here is any lost connection to Gillions (not only while the game flags its own route), and this change is not Testing-only: Stable gets it with its next build.

Everything else is as in 0.0.124 (docs/releases/testing-0.0.124.md).

## Privacy

- Unchanged from 0.0.124. The route's order and the row click work on your PC; the plan report sent to Gillions has the same shape as before. The sync log stays on your PC unless you export it.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.124.
- The Site's TEST server must admit this version (0.0.125.0) first. Nothing else on the Site changes.
- The order fix is proven offline. The replay harness ran the owner's 16 open targets at 10 Kozama'uka positions, and the same case is the R3 route test: every position now picks a Kozama'uka target, at a lower total cost than 0.0.124's plan. Evidence: build-evidence/hunt-route-finish-0124-20261206.
- In-game TEST check, through the PP, as a guided script (handoffs/plugin/test-0125-guide.ps1). Testing plugin, paired. Hunts on, Hunt bill sharing given on gillions.app, the automatic Hunt maps permission on. Stand in a zone where at least two of your open Hunt targets are, one of them needing only one kill, with other targets open in other zones. Keep the Hunt Progress window on. **One kill in total.** There is no drop test: the route's sync and retry code is unchanged, and the offline queued line is covered by the T6 route test.

1. **Row click.** In Hunt Progress, hover a one-kill target that isn't the one followed: the row lights up, with the tooltip "Follow this target next and flag it.". Click it. The map opens with that target flagged, and the Hunts tab and /hunts follow it.
2. **The kill.** Kill that target. The next target the game flags (and /hunts shows) is another target in this same zone, not one in another zone.
3. **Export sync log.** Settings > Advanced > Export sync log, and send the zip to the PP. The PP checks for:
   - version 0.0.125.0;
   - a "route" "target" line with the reason "pin" at the click;
   - the kill's "hunt" "queued" line;
   - then a "route" "target" line with the reason "finished" whose "terr" is the zone you stood in;
   - "huntroute" "sent" and "acked" pairs for both;
   - no "paused" lines.

- The release stays on Testing until every step above has been done in game and the PP has read a clean sync log. Then comes the Stable go.

## Rollback

- Rolling the Testing feed back to 0.0.124 brings back the old order: a far region could again come before the targets in your zone. Hunt Progress rows go back to plain text, and offline kills again write no queued line. Nothing needs clearing.
