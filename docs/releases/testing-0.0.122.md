# Gillions Game Sync 0.0.122 (Testing)

## What's new

- **Suggested route in the Hunts tab.** Under your Hunt bill targets, Game Sync now suggests an order for every unfinished target. Targets are grouped by region, and each region is finished before the route moves on. Each row shows how you get there: "Fly" inside a zone, or the teleport price. The heading gives the total gil and an estimated time.
- **Flag next.** One button puts a map flag on the first target of the route. If you are already on that map, the flag goes to the spawn point nearest you. Each row also has its own flag button.
- **New setting: Route planner (Settings > Hunts).** "Website" is the default and works as before: gillions.app chooses your next Hunt target, and nothing in the route happens on its own. "In game" lets Game Sync choose instead:
  - It follows one target at a time. It keeps that target until you finish it or leave its zone after reaching it. It only switches early when a new route is clearly cheaper: at least 20% and at least 300 gil (time counts as gil).
  - It puts a flag on your map when the target changes, and once more when you arrive on the target's map, at the spawn point nearest you. A chat line says which target. These flags need the automatic Hunt maps permission on, as the website's flags do.
  - A row's flag button makes that target the one you follow. "Skip" leaves a target out until you click "Restore skipped" or nothing else is left.
  - Pins, skips and defers you make on gillions.app /hunts reach the game with the next sync (about every 15 s). Whichever you set last, in game or on the website, holds.
  - Gillions can switch everyone back to website routing without an update. That happens only on a sync that reaches Gillions, so a dropped connection never changes it.
  - The website's Hunt map requests stop while In game is on. Switching back to Website starts them again.
  - If the route ever fails this session, Game Sync stops routing and the website's Hunt map requests start again on their own until the next game start.
- **Spawn points ship inside the plugin.** The route uses the community spawn points Gillions already has (722 targets, 17,768 points, 96 hunt FATE areas). There is no new download and no new call. A target with no known points is routed by zone, and its flag goes to the zone's aetheryte. If that map has no aetheryte, a chat line says to search the zone.
- **Teleport prices.** Prices marked ~ are estimates from the game's own teleport formula. When the Teleport window is open and the location permission is on, Game Sync already reads its prices. The route now uses those prices instead, for the rest of the session. A free destination is 0 gil, and a favourite is half price.
- **Route lines in the sync log.** Each new price seen in the Teleport list is written once to the sync log, beside the formula's estimate. With In game on, each change of target is written too, with the reason (start, finished, zone, bill, pin, skip, quote or cleared). The lines have only game numbers, gil amounts and the reason. They are how the PP checks the formula and the switching.

## Privacy

- The route is worked out on your PC and kept in memory only. Nothing about it is sent to Gillions.
- Teleport prices are read only with the location permission on, as before. Without it, the route uses estimates only and the sync log gets no price lines.
- No teleport, movement or targeting. A flag is the same map flag the website's Hunt maps use.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings. Route planner starts on Website.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.121.
- The Site's TEST server must admit this version on 2026.11.25 first. Step 8 also needs the Site's presence change for Hunt routing (REQUEST-SHAPE-v2) on TEST.
- In-game TEST check, through the PP. Testing plugin, paired, Hunts on, the automatic Hunt maps permission on, with several open Hunt bills in more than one zone.

1. **Route shown.** Open Settings > Hunts with Route planner on Website. Under "Hunt bill targets" there is a "Suggested route" section with every unfinished target once. It finishes one region before it moves to the next, and the order looks sensible. Nothing is flagged on its own. Send the PP a screenshot.
2. **Flag next.** Click "Flag next". The map opens with a flag on the first target, in the right zone. Fly to that zone and click it again: the flag moves to the spawn point nearest you. Send the PP a screenshot.
3. **Prices from the Teleport list.** Turn the location permission on. Open the Teleport window in 3 or 4 different zones, and keep it open for about 15 s each time. Afterwards the route's prices for those zones show without ~.
4. **In game on.** Set Route planner to In game and close Settings. Within a few seconds the map opens with a flag on your first target, and a chat line names it. Settings > Hunts shows "Following <target>".
5. **Arrival and keeping the target.** Teleport to the target's zone. When you arrive, the flag moves to the spawn point nearest you, once. Fly around that zone, and open the Teleport window there: the target does not change and no new flag appears.
6. **Finished or left.** Kill the target, or leave its zone without killing it. A new target is flagged, once.
7. **Pin and skip.** In Settings > Hunts, click another row's flag: that target is flagged and followed ("as you chose"). Click "Skip" on it: it moves to "Skipped" and another target is followed. Click "Restore skipped".
8. **Pins from the website.** With In game on, pin a different target on gillions.app /hunts. Within about 15 s the game follows it, and its flag appears. Skip it on /hunts: the game moves on.
9. **Drop test.** With In game on, block the game's connection to Gillions (the firewall rule limited to the game) and finish a target. The next target is still flagged. Remove the rule.
10. **No website flags while In game is on.** Ask gillions.app for a Hunt map while In game is on: no website flag appears. Set Route planner back to Website: website flags work again, and the route stops flagging on its own.
11. **Export sync log.** Settings > Advanced > Export sync log, and send the zip to the PP. It should have "fare" lines for the zones in step 3, "target" lines for steps 4 to 9, and no "paused" lines.

- On Website, the route never moves on its own while you play. It is recalculated only when a target, a bill, your zone or a price changes, and only while the Hunts tab is open.
- The release stays on Testing until every step above has been done in game and the PP has read a clean journal. Then comes the Stable go.

## Rollback

- Rolling the Testing feed back to 0.0.121 removes the route section, the Route planner setting and the route lines. The website's Hunt maps work as before. The saved setting is ignored by 0.0.121, so nothing needs clearing.
