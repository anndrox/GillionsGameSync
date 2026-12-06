# Gillions Game Sync 0.0.123 (Testing)

## What's new

- **No Route planner setting.** Game Sync always works out your Hunt route in game, and gillions.app follows it. The "Website / In game" choice from 0.0.122 is gone. A value saved by 0.0.122 is ignored without a message.
- **The website flags your route.** Each time the route changes, Game Sync tells gillions.app the new order. /hunts shows the same first target, and the website places its map flag, as Hunt maps always have. The game itself places only one flag: the spawn point nearest you on the target's map. It goes when you arrive, or, if you are already there, right after the website's flag for that target.
- **When Gillions can't be reached, the game flags its own route.** If the connection to Gillions drops, Game Sync flags each new target itself, as 0.0.122's In game mode did. When the connection comes back, Game Sync first sends its current route. Website flags wait until gillions.app has that route, so an older website choice never replaces the game's target.
- **Pins and skips both ways, as in 0.0.122.** A row's flag button pins that target; "Skip" leaves it out. Pins, skips and defers made on /hunts reach the game with the next sync. Whichever you set last holds.
- **Gillions can still switch routing back to the website** (its own picker, as before 0.0.122) without an update. The switch arrives only on a sync that reaches Gillions.
- **Location every 60 s while the route flows.** While gillions.app has the game's newest route, the location upload goes every 60 s instead of every 15 s. When the route is not flowing (no route, a dropped connection, the website's own picker), it is every 15 s, as before.
- **Sync log.** Each route report is written as a "huntroute" line with its revision and reason, and again when gillions.app acknowledges it. A website flag that belongs to an older route is written as "stale" and not shown.

## Privacy

- New: the route is sent to Gillions over your existing paired connection, only when it changes. It holds the target ids in route order, the skipped ids, whether the first target is pinned, the first target's zone, map and flag point, the total gil, time and region count, and the game build. It holds no character name, no position and no prices you saw.
- The route is sent only while Hunt bill sharing is on and given on gillions.app, the same consent as the bill upload. With it off, the route stays on your PC, nothing is sent, and the website chooses your Hunt targets as before. Website flags still need the automatic Hunt maps permission, as always.
- No teleport, movement or targeting. A flag is the same map flag the website's Hunt maps use.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.122.
- The Site's TEST server must admit this version, accept the route report (with the "contact" reason) and send planRevision to this version's Hunt map requests first.
- In-game TEST check, through the PP. Testing plugin, paired. Hunts on, Hunt bill sharing given on gillions.app, the automatic Hunt maps permission on, and location sharing (the Hunt routing location permission) on. Step 4's prices and step 11's location lines need location sharing. You need open Hunt bills in more than one zone, including two targets that each need only one kill (an elite mark, for example). Keep /hunts open in a browser beside the game for steps 3 to 10. **Two kills in total:** every step that needs no kill comes first.

**No kills**

1. **No setting.** Open Game Sync settings. There is no "Route planner" choice, and no message about the old one.
2. **Route shown.** Open the Hunts tab. "Suggested route" lists your open targets by region, each with its aetheryte and a price, and the total. Send the PP a screenshot.
3. **The website follows.** Within a few seconds, /hunts says it is following your game and shows the same first target. A map flag for that target appears in the game, placed by the website.
4. **Teleport prices.** Open the Teleport window for a moment and close it. The legs that use those aetherytes now show the listed price instead of an estimate (no ~).
5. **Flag next.** Press "Flag next" in the Hunts tab. The map opens with the flag on the first target's nearest spawn point.
6. **Pin and skip in game.** Pin the second target in the Hunts tab: /hunts follows, and the flag moves to it. Skip it: /hunts drops it, and the flag moves to the next target. Click "Restore skipped".
7. **Pin and skip on /hunts.** Pin a target on /hunts: the game's route starts with it. Skip it on /hunts: the game drops it. Clear both.
8. **Arrival and leaving.** Teleport to the first target's zone. When you arrive, the flag moves to the spawn point nearest you, once, and the target stays the same (no switch at the aetheryte). Then teleport out of that zone without killing it. The route moves on to the next target, and the website flags it.

**Kills (two, each a one-kill target)**

9. **Finished, in contact (kill 1).** Kill the first target. Within a few seconds the route moves on, /hunts shows the next target, and the website flags it once. If the next target is on the same map, the flag then moves once more, to the spawn point nearest you.
10. **Drop and hand-back (kill 2).** Turn on the `GillionsDropTest` firewall rule (limited to the game). Then:
    - Kill the next one-kill target. The game flags the following target itself, with a chat line.
    - Turn the rule off. Once contact is back, /hunts shows the game's current target. The website does not flag that same target a second time. The next target change is flagged by the website again.
    - Remove the rule.
11. **Export sync log.** Settings > Advanced > Export sync log, and send the zip to the PP. The PP checks for:
    - "huntroute" sent and acked lines with a revision and reason for each change, and a "contact" pair after step 10's drop;
    - "lost" and "back" lines around step 10;
    - no hunt map applied between "back" and the contact ack, and no "stale" result in steps 3 to 9;
    - the location upload every 60 s while the route flows;
    - no "paused" lines.

- The release stays on Testing until every step above has been done in game and the PP has read a clean sync log. Then comes the Stable go.

## Rollback

- Rolling the Testing feed back to 0.0.122 brings back the Route planner setting on Website. Gillions stops receiving routes, and the website's own picker chooses targets again. Nothing needs clearing.
