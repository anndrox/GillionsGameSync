# Gillions Game Sync 0.0.122 (Testing)

## What's new

- **Suggested route in the Hunts tab.** Under your Hunt bill targets, Game Sync now suggests an order for every unfinished target. Targets are grouped by region, and each region is finished before the route moves on. Each row shows how you get there: "Fly" inside a zone, or the teleport price. The heading gives the total gil and an estimated time.
- **Flag next.** One button puts a map flag on the first target of the route. If you are already on that map, the flag goes to the spawn point nearest you. Each row also has its own flag button. Nothing happens on its own: there is no automatic flag, teleport or upload.
- **Spawn points ship inside the plugin.** The route uses the community spawn points Gillions already has (722 targets, 17,768 points, 96 hunt FATE areas). There is no new download and no new call. A target with no known points is routed by zone, and its flag goes to the zone's aetheryte.
- **Teleport prices.** Prices marked ~ are estimates from the game's own teleport formula. When the Teleport window is open and the location permission is on, Game Sync already reads its prices. The route now uses those prices instead, for the rest of the session. A free destination is 0 gil, and a favourite is half price.
- **Price check in the sync log.** Each new price seen in the Teleport list is written once to the sync log, beside the formula's estimate. The line has only the zone and aetheryte numbers and the gil amounts. It is how the PP checks the formula.

## Privacy

- The route is worked out on your PC and kept in memory only. Nothing about it is sent to Gillions.
- Teleport prices are read only with the location permission on, as before. Without it, the route uses estimates only and the sync log gets no price lines.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.121.
- The Site's TEST server must admit this version on 2026.11.25 first.
- In-game TEST check, through the PP. Testing plugin, paired, Hunts on, with several open Hunt bills.

1. **Route shown.** Open Settings > Hunts. Under "Hunt bill targets" there is a "Suggested route" section with every unfinished target once. It finishes one region before it moves to the next, and the order looks sensible. Send the PP a screenshot.
2. **Flag next.** Click "Flag next". The map opens with a flag on the first target, in the right zone. Fly to that zone and click it again: the flag moves to the spawn point nearest you. Send the PP a screenshot.
3. **Prices from the Teleport list.** Turn the location permission on. Open the Teleport window in 3 or 4 different zones, and keep it open for about 15 s each time. Afterwards the route's prices for those zones show without ~.
4. **Export sync log.** Settings > Advanced > Export sync log, and send the zip to the PP. It should have "fare" lines for the zones in step 3, and no "paused" lines.

- The route never moves on its own while you play. It is recalculated only when a target, a bill, your zone or a price changes, and only while the Hunts tab is open.
- The release stays on Testing until every step above has been done in game and the PP has read a clean journal. Then comes the Stable go.

## Rollback

- Rolling the Testing feed back to 0.0.121 removes the route section and the price lines. Nothing is stored, so nothing needs clearing.
