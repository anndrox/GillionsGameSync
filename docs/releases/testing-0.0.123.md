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
- The in-game steps are fixed here after code review, from the PP's draft of 12-06. They need two kills.

## Rollback

- Rolling the Testing feed back to 0.0.122 brings back the Route planner setting on Website. Gillions stops receiving routes, and the website's own picker chooses targets again. Nothing needs clearing.
