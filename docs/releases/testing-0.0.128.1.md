# Gillions Game Sync 0.0.128.1 (Testing)

## What's fixed

- **No Hunt flag when the plugin loads or you log in.** The owner reported on 12-09: "When loading the plugin, it automatically showed my next hunt location without me being on the hunt page."
  - Cause: since 0.0.127.1 the game follows a route on its own, and the route is kept between sessions. After a load or login, the first plan picked the route's next target. The follower then counted it as a new target and flagged it on the map, with a "Next Hunt target … marked on your map." chat line. The sync log showed this about 20 seconds after each login.
  - Now the route's own flag needs you. Until your first action on the route since the plugin loaded or you logged in, a new target is noted silently: no map, no chat line, and no arrival flag for that target either.
  - Your actions on the route: a click on a Hunt row (on the Hunts page or the Hunt overlay), Skip, Mark only, Restore, a kill that moves the route on, or a pin, skip or defer on the website's Hunts page. The website's saved pin and skips arriving at login don't count; a change you make there afterwards does.
  - After your first action, the route flags as before: a new target after a kill, a pin, a skip or a defer, the next target when you change zone while hunting, and the arrival flag on its map. A target that changes only because the bills changed (a new bill read, a Teleport price, or no target left) is still noted silently.
  - Logging out, logging in or switching character starts again: no flag until your next action.
- A click on a Hunt row still flags at once, as before.
- **The Grand Company missions log no longer repeats itself.** In the owner's 0.0.128.0 check, the Timers window's Supply & Provisioning detail re-read about 4 times a second: 26 identical sync log lines in 6 seconds. Now a read is written to the sync log and diagnostics only when it differs from the last one logged (the window, whether the agent was there and active, the missions block, an error type, or any slot). A newly kept capture is always logged, and each time one of the two windows opens, its first read is logged again. What is read and kept is unchanged.
- **New local diagnostics for the Grand Company missions source** (PP 12-10). The owner's screenshot showed that the Timers Supply & Provisioning popup (`ContentsInfoDetail`) lists all 8 supply and 3 provisioning rows, while the supply agent stays inactive. Two new sync log lines (category `gc`) find out whether the rows can be read from that popup itself:
  - `gcvalues`: while the popup is open, its own values (AtkValues), written only when they change. Numbers stay numbers. A text becomes `i<item row id>` when it is exactly an item's name, else `s<length>`, and the text itself is never written. Other value types become `t<type>`. At most 160 values.
  - `gcaddon`: any window whose name starts with `GrandCompany` opening or closing, by its name only.
  - Nothing is sent, and nothing changes in game.

Everything else is as in 0.0.128.0 (docs/releases/testing-0.0.128.0.md). The Grand Company missions read itself is unchanged: local only, read only while the supply agent is active, and not uploaded. The owner's 0.0.128.0 log showed that the Timers window doesn't activate the supply agent; the officer's window is still to be checked.

## Privacy

- Nothing new is sent. The new sync log lines hold game numbers, item row ids, text lengths and window names only: no text, names or character details. There are fewer repeated Grand Company lines on this PC.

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
- Proven offline (`tests/GillionsGameSync.GcMissionsTests`, log gate): the same read logs once; any change to the window, moment, agent, activity, block, exception type or a slot logs; a kept capture always logs; and a window opening starts again. The popup dump: numbers, bools, item names as ids, any other text as its length, other types by type, and a cap of 160 values. The sync log lines (`tests/GillionsGameSync.SyncReliabilityTests`): fixed words and tokens only, with anything else written as `other` or `x`.
- In-game TEST check, from the PP as a short chat checklist with no script:
  - With a Hunt route kept from before, reload the plugin (or log out and in) and wait 30 seconds: no flag and no "Next Hunt target" line.
  - Click a Hunt row: it flags. Kill a target (or change zone while hunting): the next target flags.
  - The Grand Company missions check: open Timers, then the Supply & Provisioning Missions detail popup; leave it open for 5 seconds, then close it.
  - Then open Support, click Export sync log and send the zip to the PP.

## Rollback

- Rolling the Testing feed back to 0.0.128.0 brings back the flag on load and the repeated Grand Company log lines, and removes the popup diagnostics. Nothing was uploaded or stored, so nothing needs clearing.
