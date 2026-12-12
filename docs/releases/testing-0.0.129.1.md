# Gillions Game Sync 0.0.129.1 (Testing)

Draft (PP 12-12): the Grand Company missions' star and turned-in rows, mapped from your 0.0.128.3 check (screenshot and sync log, 12-12 07:20Z). Built on 0.0.129.0.

## What's changed

- **The star is sent as `hqBonus`.** The gold star left of a mission row in the Timers Supply & Provisioning popup is the popup's first flag column: in your screenshot it is on exactly the two rows the log marks, Cobalt Barbut and Spinel Earrings. A starred supply row is sent with `hqBonus: true`, an unstarred one with `false`; a value that isn't one of those two is sent as null and the row is still read. Provisioning rows keep `hqBonus: null` until a screenshot shows a starred provisioning row (PP 12-12: refuse rather than guess). The officer's Supply window read still sends null. The popup's second flag column is the same on every row of a section (a column-type marker) and is not read.
- **Turned-in provisioning rows stay, with `turnedIn: true`.** A delivered provisioning row leaves the popup (your log: 2 rows at 02:04Z, none at 07:20Z, and the popup read "No more deliveries are being accepted today"). So the plugin keeps the day's provisioning rows for each character:
  - a row an earlier popup read listed the same missions day, and this read doesn't, is sent with `turnedIn: true`;
  - a row this read lists is sent with `turnedIn: false`;
  - a new missions day (20:00 UTC) starts clean, and another character never sees them.
  - Supply rows keep `turnedIn: null` until a one-delivery check shows supply rows leave the popup too.
- **The rows are kept on disk**, since the reads can be in different logins: `gc-missions-today.json` in the plugin's config folder. It holds one entry per character for the current missions day only: a hash of the character's content id, the day, and each provisioning row's item id, quantity and job. Nothing else, and it is never sent. It is written to a temporary file and renamed, so a crash mid-write leaves a file that is ignored as a whole; any entry of another day is deleted when it is read; at most 16 characters. If the file can't be read or written, the rows are kept for the session only.
- **Behaviour change: an officer-window read no longer replaces the popup's capture of the same day.** It has no jobs, stars or turned-in rows, so its rows would drop what the popup proved. The next popup read updates the capture; a new missions day replaces it as before.
- `complete` is true when 8 supply and 3 provisioning rows are accounted for, turned-in rows included.
- The sync log's popup line marks starred rows with `*`; a kept capture with turned-in rows adds "Turned in today: provisioning N.". The sync-log entry adds `hq` (each slot's star, 1, 0 or -1) and `done` (the turned-in item ids).

## Privacy

- Sent, in addition to 0.0.129.0: each supply row's star (`hqBonus`) and, for provisioning, whether it was turned in (`turnedIn`).
- The day file stays on this PC. It holds no names and no content id, only a one-way hash of it.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.129.0, which this build includes.
- No native-family, fingerprinted file or sync-scope change. The Site's intake already accepts `hqBonus` and `turnedIn` as true, false or null, and an empty provisioning list (FFXIV-Gillions main cc38793e). The Site's TEST server must admit this version (0.0.129.1) first.
- Proven offline:
  - `tests/GillionsGameSync.GcMissionsTests`: the supply star from the first flag column (your 07:20Z layout and the 12-10 and 12-12 00:54Z ones), provisioning stars not read, the second column ignored, an odd star value read as null; the 02:04Z → 07:20Z pair across two logins giving the 2 provisioning rows with `turnedIn: true`; one of three delivered; a job's row changing item (not a turn-in); a supply row leaving (not carried); the 20:00 UTC rollover; another character; the exact file contents (hashed key, day, item id, quantity, job); 19 malformed files each ignored and removed; another day's entry dropped; the 16-character cap; a file that can't be written; popup first then the officer window the same day keeping the popup's capture (and the next day's officer read replacing it).
  - `tests/GillionsGameSync.SyncReliabilityTests`: the sync-log `hq` and `done` fields.
  - `tests/gc-missions-upload-contract-test.py`: the popup capture goes through the day rows, the file is in the plugin's config folder and written by rename.
- In-game TEST check, after delivering one supply mission at the officer: open Timers, then the Supply & Provisioning Missions popup; leave it open 5 s; screenshot it; export the sync log. It should show the supply stars as `*`, and whether the delivered supply row left the popup. If the popup has provisioning rows, screenshot them too: a starred one proves the provisioning star.

## Rollback

- Rolling the Testing feed back to 0.0.129.0 stops the star and turned-in values: its next upload sends them as null again. The day file is left in the config folder unused; deleting it is safe.
