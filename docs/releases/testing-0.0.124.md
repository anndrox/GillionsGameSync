# Gillions Game Sync 0.0.124 (Testing)

## What's fixed

- **The game flags its own route through a long drop.** In 0.0.123, when Gillions could not be reached, the game flagged the next Hunt target itself only for about the first 30 s. After that, the automatic Hunt maps permission counted as expired, so a kill later in the drop moved the route on with no flag and no chat line (the 0.0.123 TEST check, step 10). The game now keeps the last permission it received while Gillions can't be reached, and until the website takes over again. An answer from Gillions that withdraws it, or pairing again, still ends it at once.
- **Automatic Hunt maps off means no flags from the route.** In 0.0.123 the game's own route flags (the nearest spawn point on arrival, and the flags during a drop) were still placed when automatic Hunt maps had been turned off on gillions.app. They now follow that setting, like the website's flags. "Show in FFXIV" on /hunts and the Hunts tab's "Flag next" button work as before.

Everything else is as in 0.0.123 (docs/releases/testing-0.0.123.md).

## Privacy

- Unchanged from 0.0.123. The kept permission only decides whether the game may put a flag on your own map. Nothing is sent because of it, and nothing is stored: it lives in memory and ends when the game closes.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.123.
- The Site's TEST server must admit this version (0.0.124.0) first. Nothing else on the Site changes.
- In-game TEST check, through the PP. Testing plugin, paired. Hunts on, Hunt bill sharing given on gillions.app, the automatic Hunt maps permission on, and location sharing on. You need open Hunt bills with at least two targets that each need only one kill, the first two in the route on the same map is easiest. Keep /hunts open in a browser beside the game. **One kill in total.**

1. **Version.** Game Sync's window shows 0.0.124.0 (Testing).
2. **In contact, as before.** The Hunts tab follows a target, /hunts shows the same first target, and the website flags it. Teleport to that target's zone: on arrival the flag moves once to the spawn point nearest you.
3. **Automatic Hunt maps off.** On gillions.app, turn off the automatic Hunt maps permission, and wait 20 s. In the Hunts tab, skip the followed target, so the route moves to the next target on your map. Wait 20 s more: no flag appears, not from the website and not from the game (0.0.123 placed the nearest spawn point after 15 s). Turn the permission back on, wait 20 s, then click "Restore skipped".
4. **Drop and hand-back (the kill).** Turn on the `GillionsDropTest` firewall rule (limited to the game). Then:
   - Wait until Game Sync is out of contact: the sync status turns amber and its tooltip reads "Out of contact with Gillions for …". The rule can take several seconds to cut the connection. **Then wait until it reads at least 45 s**, so the drop is past the old 30 s limit.
   - Kill the followed one-kill target. Within a second or two the route moves on, and the game flags the next target itself, with a chat line ("Next Hunt target … marked on your map", or "…: nearest spawn point marked on your map" when it is on your map).
   - Turn the rule off. Once contact is back, /hunts shows the game's current target. The website does not flag that same target a second time. The next target change is flagged by the website again.
   - Remove the rule.
5. **Export sync log.** Settings > Advanced > Export sync log, and send the zip to the PP. The PP checks for:
   - a "contact" "lost" line, then the kill's "hunt" "queued" line and a "route" "target" line at least 45 s later, with no "huntroute" "sent" line until contact is back;
   - "contact" "back", then a "huntroute" "sent" and "acked" pair with the reason "contact";
   - no hunt map applied between "back" and the contact ack;
   - no "paused" lines.

- The release stays on Testing until every step above has been done in game and the PP has read a clean sync log. Then comes the Stable go.

## Rollback

- Rolling the Testing feed back to 0.0.123 brings back the 30 s limit on the game's own flags during a drop. Nothing needs clearing.
