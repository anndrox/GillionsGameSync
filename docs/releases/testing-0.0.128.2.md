# Gillions Game Sync 0.0.128.2 (Testing)

## What's changed

- **The Timers popup diagnostics now log the whole popup.** In the owner's 0.0.128.1 check (12-10), the Timers Supply & Provisioning popup (`ContentsInfoDetail`) held 313 values. The diagnostic stopped at 160, so the log showed only the row counts (8 supply, 3 provisioning) and not the rows themselves. Now:
  - up to 400 values are logged, so the whole popup fits;
  - a text value's token names its type: `s` (string), `w` (wide string) or `c` (const string), followed by its length. An item name is still `i<item row id>`, and the text itself is still never written;
  - a 64-bit value outside the 32-bit range is logged by its type only (`t4` or `t6`), because it could be a character's content id (Reviewer 1's note on 0.0.128.1).
- Nothing else changes. The Grand Company missions read, the log-on-change gate and the Hunt route are as in 0.0.128.1 (docs/releases/testing-0.0.128.1.md).

## Privacy

- Nothing new is sent. The `gcvalues` sync log line holds game numbers, item row ids, text lengths and types only: no text, names or character details. Large 64-bit values are no longer written.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.128.1.
- No native-family, fingerprinted or sync-scope change. The Site's TEST server must admit this version (0.0.128.2) first.
- Proven offline (`tests/GillionsGameSync.GcMissionsTests`): the 400 cap; 64-bit values inside the 32-bit range stay numbers and those outside become their type; text tokens carry their type, with the managed flag ignored; an item name is an id whatever its text type. The sync log line (`tests/GillionsGameSync.SyncReliabilityTests`): `w` and `c` tokens pass, any other letter is `x`, and at most 400 values are written.
- In-game TEST check, from the PP as a short chat checklist with no script:
  - Open Timers, then the Supply & Provisioning Missions popup; leave it open for 5 seconds, then close it.
  - Then open Support, click Export sync log and send the zip to the PP.

## Rollback

- Rolling the Testing feed back to 0.0.128.1 brings back the 160-value dump. Nothing was uploaded or stored, so nothing needs clearing.
