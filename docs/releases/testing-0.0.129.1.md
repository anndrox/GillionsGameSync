# Gillions Game Sync 0.0.129.1 (Testing)

Draft (PP 12-12): the Grand Company missions' star bonus and turned-in rows, mapped from your 0.0.128.3 checks (screenshots and sync logs, 12-12 07:20Z and 07:53Z). Built on 0.0.129.0.

## What's changed

- **The star bonus is sent as `hqBonus`.** The gold star left of a mission row in the Timers Supply & Provisioning popup marks the day's bonus turn-in (extra experience), not HQ. Usually 2 rows a day carry it; that isn't enforced, and a read with more is still sent. The wire field keeps the Site contract's name `hqBonus` (FFXIV-Gillions #1268), so nothing changes on the wire; in the plugin it is the star bonus. It is the popup's first flag column: in your screenshot it is on exactly the two rows the log marks, Cobalt Barbut and Spinel Earrings. A starred supply row is sent with `hqBonus: true`, an unstarred one with `false`; a value that isn't one of those two is sent as null and the row is still read. Provisioning rows keep `hqBonus: null` until a screenshot shows a starred provisioning row (PP 12-12: refuse rather than guess). The officer's Supply window read still sends null. The popup's second flag column is the same on every row of a section (a column-type marker) and is not read.
- **Turned-in rows stay, with `turnedIn: true`.** A delivered row leaves the popup. Provisioning: 2 rows at 02:04Z, none at 07:20Z, and the popup read "No more deliveries are being accepted today". Supply: 8 rows at 07:20Z, 7 at 07:53Z after you delivered Cobalt Barbut, the others closing up. So the plugin keeps the day's supply and provisioning rows for each character:
  - a row an earlier popup read listed the same missions day, and this read doesn't, is sent with `turnedIn: true` and the star it had when last seen (Cobalt Barbut stays `hqBonus: true`);
  - a row this read lists is sent with `turnedIn: false`;
  - rows are matched by job, one per job and section; a job whose item changes is a new row, not a turn-in;
  - a new missions day (20:00 UTC) starts clean, and another character never sees them.
- **The rows are kept on disk**, since the reads can be in different logins: `gc-missions-today.json` in the plugin's config folder. It holds one entry per character for the current missions day only: a hash of the character's content id, the day, and each row's item id, quantity, job and star (supply only). Nothing else, and it is never sent. It is written to a temporary file and renamed, so a crash mid-write leaves a file that is ignored as a whole; any entry of another day is deleted when it is read; at most 16 characters. If the file can't be read or written, the rows are kept for the session only.
- **Behaviour change: an officer-window read no longer replaces the popup's capture of the same day.** It has no jobs, stars or turned-in rows, and it keeps listing delivered rows (your 07:53:29Z read, after the delivery, still listed all 8 supply rows and both delivered provisioning rows), so its rows would undo what the popup proved. The next popup read updates the capture; a new missions day replaces it as before.
- `complete` is true when 8 supply and 3 provisioning rows are accounted for, turned-in rows included.
- The sync log's popup line marks starred rows with `*`; a kept capture with turned-in rows adds "Turned in today: supply N, provisioning M.". The sync-log entry adds `bonus` (each slot's star bonus, 1, 0 or -1), `bonus_rows` when more than 2 rows are starred (the line then says "Star bonus on N rows (usually 2); sent as read."), and `done` (the turned-in item ids, supply then provisioning, at most 11).
- **Each answered gc_missions send is in the sync log** (`"e":"gcupload"`), so a check proves acceptance from the log alone: `"result":"accepted"` with the rows sent per section and how many were turned in (`"supply":7,"provisioning":0,"turnedin":3`), or `"result":"refused"` with the Site's HTTP status and code and the same counts. A payload held after a shape refusal sends nothing and writes nothing. Counts only: no item ids, names or anything else.

## Privacy

- Sent, in addition to 0.0.129.0: each supply row's star (`hqBonus`) and, for every row, whether it was turned in today (`turnedIn`).
- The day file stays on this PC. It holds no names and no content id, only a one-way hash of it.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.129.0, which this build includes.
- No native-family, fingerprinted file or sync-scope change. The Site's intake already accepts `hqBonus` and `turnedIn` as true, false or null, and an empty provisioning list (FFXIV-Gillions main cc38793e). The Site's TEST server must admit this version (0.0.129.1) first. Publish gate (PP 12-12): Crafting Lists today reads `hqBonus` as HQ; this is the first build that sends it true or false, so it publishes only once the Crafting Lists fix (the star shown at view time as ★ Bonus, `hqBonus` no longer HQ) is live on TEST, the only site this Testing build sends to.
- Proven offline:
  - `tests/GillionsGameSync.GcMissionsTests`: the supply star from the first flag column (your 07:20Z layout and the 12-10 and 12-12 00:54Z ones), provisioning stars not read, the second column ignored, an odd star value read as null; the 02:04Z → 07:20Z pair across two logins giving the 2 provisioning rows with `turnedIn: true`; the 07:20Z → 07:53Z pair giving Cobalt Barbut `turnedIn: true` with its star kept; one of three provisioning rows delivered; 7 supply rows listed and 1 turned in counting as complete; a job's row changing item (not a turn-in); the 20:00 UTC rollover; another character; the exact file contents (hashed key, day, item id, quantity, job, star); 25 malformed files each ignored and replaced; another day's entry dropped; the 16-character cap; a file that can't be written; the 07:53Z popup then the officer window the same day (still listing the delivered rows) keeping the popup's capture, and the next day's officer read replacing it.
  - `tests/GillionsGameSync.SyncReliabilityTests`: the sync-log `bonus`, `bonus_rows` (not at 2, yes at 3) and `done` fields; the `gcupload` accepted and refused lines, counts clamped and an unsafe code dropped.
  - `tests/GillionsGameSync.GcMissionsTests` also: the send line's counts read from the exact payload sent (8 supply, 2 provisioning, 3 turned in for the 07:53Z read).
  - `tests/gc-missions-upload-contract-test.py`: the popup capture goes through the day rows, the file is in the plugin's config folder and written by rename; the payload sends the star bonus as `hqBonus`; the send is journaled once accepted (after the commit) and once refused (with the section's status and code), and nowhere else.
- In-game TEST check: open Timers, then the Supply & Provisioning Missions popup, leave it open 5 s and close it; deliver one supply mission at the officer; open the popup again for 5 s; export the sync log. The second popup line should end "Turned in today: supply 1, provisioning N.", and a `gcupload` line after each kept read should say `"result":"accepted"`. If the popup has provisioning rows, screenshot them too: a starred one proves the provisioning star.

## Rollback

- Rolling the Testing feed back to 0.0.129.0 stops the star and turned-in values: its next upload sends them as null again. The day file is left in the config folder unused; deleting it is safe.
