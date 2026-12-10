# Gillions Game Sync 0.0.128.1 (Testing)

## What's fixed

- **No Hunt flag when the plugin loads or you log in.** The owner reported on 12-09: "When loading the plugin, it automatically showed my next hunt location without me being on the hunt page."
  - Cause: since 0.0.127.1 the game follows a route on its own, and the route is kept between sessions. After a load or login, the first plan picked the route's next target. The follower then counted it as a new target and flagged it on the map, with a "Next Hunt target … marked on your map." chat line. The sync log showed this about 20 seconds after each login.
  - Now the route's own flag needs you. Until your first action on the route since the plugin loaded or you logged in, a new target is noted silently: no map, no chat line, and no arrival flag for that target either.
  - Your actions on the route: a click on a Hunt row (on the Hunts page or the Hunt overlay), Skip, Mark only, Restore, a kill that moves the route on, or a pin, skip or defer on the website's Hunts page. The website's saved pin and skips arriving at login don't count; a change you make there afterwards does.
  - After your first action, the route flags as before: a new target after a kill, a pin, a skip or a defer, the next target when you change zone while hunting, and the arrival flag on its map. A target that changes only because the bills changed (a new bill read, a Teleport price, or no target left) is still noted silently.
  - Logging out, logging in or switching character starts again: no flag until your next action.
- A click on a Hunt row still flags at once, as before.

Everything else is as in 0.0.128.0 (docs/releases/testing-0.0.128.0.md). The Grand Company missions read is unchanged: local only, read only while the supply agent is active, and not uploaded.

## Privacy

- No new data. Nothing new is read or sent.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.128.0.
- No native, fingerprinted or sync-scope change. The Site's TEST server must admit this version (0.0.128.1) first.
- Proven offline (`tests/GillionsGameSync.HuntRouteTests`, W4 to W7):
  - before any owner action, every kind of target change is silent, with no arrival flag;
  - the Site's saved preferences at the first presence are not an owner action, and a later Site change is;
  - after an owner action, Pin, Skip, Defer, a kill advance and Zone flag, while Start, Bill, Quote and Cleared do not;
  - a kill advance counts as an action by itself, and logout, login or another character starts again.
- In-game TEST check, from the PP as a short chat checklist with no script:
  - With a Hunt route kept from before, reload the plugin (or log out and in) and wait 30 seconds: no flag and no "Next Hunt target" line.
  - Click a Hunt row: it flags. Kill a target (or change zone while hunting): the next target flags.
  - The Grand Company missions check from 0.0.128.0, if not done yet: open Timers, then Supply & Provisioning Missions, close it; open the Grand Company personnel officer's Supply/Provisioning window, close it.
  - Then open Support, click Export sync log and send the zip to the PP.

## Rollback

- Rolling the Testing feed back to 0.0.128.0 brings back the flag on load. Nothing was uploaded or stored, so nothing needs clearing.
