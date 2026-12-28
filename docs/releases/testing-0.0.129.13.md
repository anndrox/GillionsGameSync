# Gillions Game Sync 0.0.129.13 (Testing)

Scrips right after a login, "Skip FATE targets" for the website too, and small points. Built on 0.0.129.12.

## What's changed

- **Skip FATE targets for My Hunts (Forgejo #1479).** Every hunt route report says whether the setting was on when the route was planned.
  - The field `skipFateTargets` is sent only while the website names it in its presence answer. The first answer that names it gets a report at once, and so does a changed setting.
  - If the website refuses the field although it names it, the same report goes out once more without it. It stays out until the website stops naming it and names it again, or until contact was lost and has come back.
- **Currencies after a login (Forgejo #1847, #1884).** They go out once as soon as the 15 seconds after a login or a character change are over. Until then an automatic sync leaves them out, and Sync now sends the rest without the scrips, as before. Unchanged amounts are not sent.
- **Sync log (Forgejo #1884).** One line for each FATE upload and each location upload the website accepted: kind, count and time. Never which FATE, the place or the character.
- **Windows (Forgejo #1884).** The main window and the welcome window keep their title bar on the screen when no place is saved and the window is taller than the screen. A saved place stays as it is. The update window no longer jumps back once when it was moved while collapsed.
- **Source only (Forgejo #1884).** Notes for ourselves are out of comments, tests, the credits file and the wiki hunt points file. The points are the same. The page for 0.0.129.8 names what it had left out.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with the same Dalamud and ClientStructs versions as 0.0.129.12: 15.0.5.0, 15.0.4.3 and 15.0.4.2.
- One new field in the hunt route report. No new resource or permission. The files behind the native fingerprints are those of 0.0.129.12. The privacy page names the field and the new lines of the sync log.
- **The Site's TEST server must admit this version (0.0.129.13) first.** Until then its uploads are refused; Market and Party Finder try again by themselves.
- In-game check: the scrips on the website soon after a login, the two new lines in an exported sync log, and My Hunts with "Skip FATE targets" on and off.

## Known limits

- Desynthesis results that wait are kept in memory only. They are lost when the game closes, the plugin reloads, the player logs out or changes character, or the permission or the pairing changes.
- If an older version stopped Party Finder or Market sharing, it starts again after switching it off and on, or after pairing again.
- With location sharing off, the order of the targets stays the game's own and can show roughly which zone the player is in.
- In two rare cases the report sent when location sharing is switched off goes out twice. It holds no location either time.
- A row clicked before the first route plan after a login can still lose its flag to the first target's.
- While the website has a server error, Market tries again without growing waits (Forgejo #1867).
- The known limits of the currencies are those of 0.0.129.11. The first of them now only concerns Sync now.

## Rollback

- 0.0.129.12 sends the currencies up to about five minutes after a login again and no longer names the setting. Nothing new is saved on the PC.
