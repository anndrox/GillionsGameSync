# Gillions Game Sync 0.0.129.12 (Testing)

Hunt route reports without a location when sharing is off, sharing that survives passing errors, and small faults. Built on 0.0.129.11.

## What's changed

- **Hunt route report (Forgejo #1382).** It names each stop's point and why: the spawn area, the FATE area or the zone's aetheryte the game would flag.
  - A position this PC read itself, such as a monster nearby, a FATE that is up or a chat message, is never in the report. The target's own area is named instead.
  - With location sharing off, every target names the area the website would pick, and one without known points has no point. There is no estimate, no reason that says the zone changed, and no word that a pin ended because the player left the zone. Switching sharing off sends the plan once more without the location.
- **Skip FATE targets (Forgejo #1479)** leaves out only the 95 targets in `data/hunt-fate-only-v1.json`, which public sources place in their FATE alone. A new target, or a list that can't be read, is never left out.
- **Hunts after a login (Forgejo #1668).** An overlay that opened by itself counts as a hunts page once it is clicked or the Hunts page is opened. A first click that only marks a row keeps its flag.
- **A refused location says why (Forgejo #1806)** on the Hunts page. A refusal for its time is tried again after 5 seconds, then after longer waits, up to 5 minutes.
- **Party Finder and Market sharing (Forgejo #1615).** A redirect, a 401, 403, 404 or 405 that isn't from Gillions, HTTP 408 and every 5xx no longer stop sharing. Three of Gillions' own refusals end by themselves and are tried again after 1, 2, 4, 8, 16 and at most 30 minutes: a wrong address in front of it, a plugin version it doesn't take yet, and an account that isn't active at the moment. Every other refusal of the key or the permission still ends sharing at once.
- **Desynthesis (Forgejo #1615).** Results wait in memory, 500 at most, while Gillions can't be reached. A refused upload is sent again in halves until the result Gillions can't take stands alone; that one is set aside and offered again later.
- **Gil history (Forgejo #1615).** Changes in one short burst get a row each when each has a log message of its own that confirms it. With any doubt they stay one row, and a number of pieces or an item that isn't certain is left out.
- **Pairing, ventures, submarines and windows (Forgejo #1615, #1746).** A pairing interrupted by a login, a logout or another character says so. An old venture start time no longer stays beside a new end time. A full submarine history says so. Five small display faults are fixed.
- **Checks only (Forgejo #1729):** a red check says what failed, and verify.ps1 draws every page and window from both built files.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with the same Dalamud and ClientStructs versions as 0.0.129.11: 15.0.5.0, 15.0.4.3 and 15.0.4.2.
- One new field in the hunt route report, `points`. No new resource or permission. The files behind the native fingerprints are those of 0.0.129.11.
- **The Site's TEST server must admit this version (0.0.129.12) first.** Until then its uploads are refused; Market and Party Finder try again by themselves.
- In-game check: the route with location sharing switched off, the overlay after a login, and one market board purchase in the Gil history.

## Known limits

- With location sharing off, the order of the targets stays the game's own and can show roughly which zone the player is in.
- In two rare cases the report sent when location sharing is switched off goes out twice. It holds no location either time.
- A row clicked before the first route plan after a login can still lose its flag to the first target's.
- While the website has a server error, Market tries again without growing waits (Forgejo #1867).
- The known limits of the currencies are those of 0.0.129.11.

## Rollback

- 0.0.129.11 sends the estimate and the zone reason again, also with location sharing off, and stops Party Finder and Market sharing after a passing error. Nothing new is saved on the PC.
