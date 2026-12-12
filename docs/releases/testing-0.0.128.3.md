# Gillions Game Sync 0.0.128.3 (Testing)

## What's changed

- **The Hunts route goes from the cheapest teleport to the most expensive** (owner 12-11, "Cheapest from here"; Forgejo #1274). In 0.0.128.2 the route picked the zone order with the lowest overall travel cost, and each fare shown was from the zone before it, so the fares weren't in order. Now:
  - the zones are listed by their teleport fare from where you stand, cheapest first. That's the price the game's own Teleport list shows. A price you've seen in your Teleport list this session wins over the estimate (`~`), as before;
  - your own map's targets still come first, by air, and a free teleport counts as 0;
  - a zone with no known fare goes last;
  - equal fares go by zone name;
  - after each teleport, the remaining zones re-sort by fare from the zone you're in;
  - while you're heading to a target (kept or pinned), it stays first, and the rows after it are priced from where you stand too;
  - inside a zone, the targets keep the shortest flying order, and a zone's targets stay together;
  - regions no longer go in blocks. For example, from Thavnair the route now takes Yanxia (1,029 gil) before Garlemald (1,221 gil).
  - The "~N gil in teleports" total is the route as you'll travel it, re-sorting after each teleport.
- **Unchanged:** a target you're heading to is kept until it's done, you leave its zone after reaching it, you pin or skip, or a re-plan is clearly cheaper (as since 0.0.123). The flags still need your own action first (0.0.128.1). The Timers popup diagnostics are as in 0.0.128.2.

## Local-first

- Fares come only from the game's sheets, the game's teleport-fare formula and your Teleport list. The website is never needed, and nothing new is sent.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.128.2.
- No native-family, fingerprinted or sync-scope change. The Site's TEST server must admit this version (0.0.128.3) first.
- Proven offline (`tests/GillionsGameSync.HuntRouteTests`), O1-O7, H7 and H13 (a kept or pinned target first, then fares from where you stand, through the follower):
  - cheapest first across regions;
  - the re-sort from a new zone;
  - ties by zone name;
  - free first and no-fare last;
  - own map first;
  - the in-zone flying order;
  - ascending fares on real game data from three places.
- The old cases that pinned region blocks (P2, P7, R2, R3, Z1) are rewritten to the owner's rule.
- In-game TEST check, from the PP as a short chat checklist with no script:
  - Open Hunts: the zone fares read from cheapest to dearest.
  - Teleport to the top zone: the list re-sorts from there.
  - Then do the Timers check: open Timers, then the Supply & Provisioning Missions popup; leave it open 5 seconds, then close it.
  - Open Support, click Export sync log and send the zip to the PP.

## Rollback

- Rolling the Testing feed back to 0.0.128.2 brings back the old route order. Nothing was uploaded or stored, so nothing needs clearing.
