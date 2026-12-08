# Gillions Game Sync 0.0.127.1 (Testing)

## What's fixed

- **A Hunt bill row's flag now puts a flag on your map.** In the in-game check of 0.0.126.1, the flag button on the Hunt bill rows showed its "Flag on map" tooltip, but clicking it did nothing: no map, no flag, no chat line. The button only worked when the website had just flagged that exact target in your zone, or the target's FATE was up where you stood. Otherwise it was disabled, but it didn't look disabled, and its tooltip still showed.
  - Now, when Gillions has no other point for the target, the row flags the target's own spawn point from the spawn data shipped with the plugin: the same points the route and its flags use. That's the spawn point nearest you when you're on the target's map, otherwise the middle of its spawn points. For a Hunt FATE target, it's the FATE's area.
  - A point the website or the game holds still comes first: the website's point for the target, then the target's FATE while it's up, then the route's own point. The spawn point is only used when none of these exist.
  - This works on the Hunts page (bill order) and on the Hunt overlay, whether or not Gillions is following a route.
  - A row only shows a flag, the hand cursor and "Click: mark it on your map" when it has a point to flag. A row with no known point shows "No map point yet". If the point has gone by the time the click runs, a chat line says "{name}: no map point right now. Search the zone." A click never does nothing silently.
  - No control shows a live-looking tooltip while it's disabled. The only disabled control with a tooltip is "Sync now", and that tooltip says why it's disabled.
- The spawn data ships in the Testing build only, so this is Testing-only for now. In Stable, a bill row is only clickable when the website or a live FATE gives it a point.
- **The route moves on to the next spawn point without the website.** In the in-game check of 0.0.126.1, after a kill while the website was blocked, the route didn't move on to the next map spot. When the website had turned the route report off (or couldn't be reached), the plugin also stopped following the route itself. By the owner's 12-08 rule, flags, "Flag next" and moving on to the next spot never depend on the website.
  - The game now always follows the route from its own data: it flags the next target as soon as the route moves on, and flags the target's spawn point again the moment you arrive on its map, with no 15-second wait for the website.
  - When the website turns the route report off, only the report stops. Following and flagging carry on unchanged. The notice says "Route reports paused by Gillions." and, when offline, "Offline: route report waits."
  - While the game is flagging a route stop for you ("Automatically show Hunt map" on and a stop to follow), the plugin owns the map flag, and there's only ever one. Flags from the website are ignored while following: its route-plan flags and its own automatic picks. With automatic Hunt maps off, or no stop to follow (no plan yet, or all done), website flags and clicks show as before. An exact sighting from the website still shows, as the better point. The Dalamud log gets one line each time: "website flag ignored while following".
  - For now this includes a "Show in FFXIV" click on the website, because on the wire it looks the same as the website's automatic pick. To see a website pick, stop following or use Skip. Once the website marks its clicks (`"source":"click"`), they show again while following, with no plugin update needed.
  - Your "Automatically show Hunt map" consent is still needed, and is held through a website outage, as before.
  - This supersedes the 0.0.123 agreement that the website flags the next target.

Everything else is as in 0.0.127 (docs/releases/testing-0.0.127.md).

## Privacy

- Unchanged. The spawn point comes from data inside the plugin. Nothing new is read from the game or sent anywhere; the flag is the same map call as before. With the route report off, nothing about the route is sent.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.127.
- The Site's TEST server must admit this version (0.0.127.1) first. Nothing else on the Site changes.
- Proven offline:
  - B1–B2: which spawn points a bill target has, and which one is flagged (nearest you on its map, otherwise the middle; a FATE target's area).
  - B3: for every target (722) and Hunt FATE (96) in the shipped spawn file, the bill row flags the same point that "Flag next" picks without an entry aetheryte.
  - B4: which source a click uses, over every combination. The spawn point is used only when nothing else exists, and the order of the other sources is unchanged from 0.0.127. The owner's case (bill order, no website point, no FATE up) flags the spawn point.
  - W1: the followed stop's own flags: one flag for a new target, one on arrival, none repeated, and no wait.
  - W2: website unreachable, route report off, and the consent lease lapsed: the route still moves on after a kill and flags the next spawn point, with consent held.
  - W3: while following, website flags are dropped (plan flags and the website's automatic picks), and exact sightings and flags marked `"source":"click"` are kept. "Following" means automatic flags are on and there's a pinned or current stop. With automatic Hunt maps off, or with no stop, a website click shows as before.
  - The Hunt map parser reads the optional `"source"` field: `"click"` or `"automatic"`. Any other value refuses the request. Without the field, it's not a click.
  - The route contract test now also covers the new code: Testing-only spawn points, one map call, no silent click, a flag drawn only when a point exists, and no live tooltip on a disabled control.
  - Behavioural mutants of the new code are caught by the tests.
- In-game TEST check: the PP sends the owner a short checklist in chat, with no script and no firewall block (the fix doesn't depend on the website):
  - With the route report off, or away from the target's zone, click a Hunt bill row's flag on the Hunts page and on the overlay. Each click opens the map with a flag on the target's spawn area and prints one chat line.
  - Follow a route and kill its target. The map flag moves to the next target's spawn point, and moves again when you arrive on that map. No second flag from the website appears.
  - Then open Support, click Export sync log and send the zip to the PP.

## Rollback

- Rolling the Testing feed back to 0.0.127 brings back bill rows that can't be clicked unless the website or a live FATE gives them a point, and a route that stops following when the website turns the report off. Nothing needs clearing.
