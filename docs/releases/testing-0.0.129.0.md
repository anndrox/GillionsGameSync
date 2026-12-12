# Gillions Game Sync 0.0.129.0 (Testing)

Draft (PP 12-10, reader PP 12-12): today's Grand Company missions, read from the Timers Supply & Provisioning popup and sent to Gillions for Crafting Lists.

## What's changed

- **Today's missions are read from the Timers popup** (Timers > Supply & Provisioning Missions), so you don't need to visit the officer:
  - the rows come from the popup's own values, in the layout every full dump in your 0.0.128.2 sync logs showed (12-10 and 12-12, two characters): the row counts, then for each row its item id, its job (from the job icon) and the requested count;
  - anything that doesn't match that layout exactly refuses the whole read rather than guess. The sync log says "popup layout not recognised" and the last capture is kept;
  - each row's job is now sent (`classJobId`: 8-15 for supply, 16-18 for provisioning). HQ, bonus and turned in stay null until your screenshot of the popup shows which marks the popup's two flag columns are (PP 12-12);
  - the officer's Supply window read (0.0.128.0) stays. Its rows carry no job, and they never replace the popup's jobs for the same rows.
- **Today's Grand Company missions are sent to Gillions** as the new Game Sync category `gc_missions`, in the shape agreed with Crafting Lists (`handoffs/crafting-lists/GC-MISSIONS-SYNC-PLAN-20261209.md` §1) and accepted by the Site's intake (FFXIV-Gillions #1268, `gc-missions-intake.mjs`):
  - `schemaVersion` 1, `capturedAt` (UTC, to the second), `complete`, up to 8 `supply` and 3 `provisioning` rows, plus `character`;
  - each row is exactly `itemId`, `quantity`, `classJobId`, `hqBonus` and `turnedIn`. `classJobId` is null only for an officer-window read; the last two are null for now;
  - a row the Site would refuse (item id 0 or past 2147483647, quantity outside 1-999) is left out, and the capture is then not complete.
- **On change only.** A capture is sent when its rows or its missions day (reset 20:00 UTC) differ from the last one kept, right away rather than on its turn in the sync rotation. An unchanged re-read keeps its time and its payload hash, so nothing is sent again.
- **No retry of a refused shape.** If the Site answers HTTP 400 `INVALID_GC_MISSIONS`, that payload is held for the rest of the session and never sent again. The next different capture is sent as usual. Any other failure keeps the ordinary retry rules.
- **Testing only.** `gc_missions` is added to the Testing build's sync scopes. The Stable and Public scope lists are unchanged.
- **Sync status.** The section shows locally as "Grand Company missions" (in the log, the Advanced tab and the Sync now message), and its window not being open does not cost "Sync completed.". The Site's `sync_status_v1` list doesn't include it yet, and the Site refuses a report naming an unknown section, so it is left out of the status sent to the Site. A sync that covers only GC missions sends no status.
- The GC missions dump test also covers Reviewer 1's 0.0.128.2 note: a 64-bit value with its top bit set is still masked.

## Privacy

- Sent: item row ids, requested quantities and each row's job id, the capture time and whether all 11 rows were read, with the paired character as for every category. Never names, seals, experience, rewards or anything about other players.
- The popup's item names are never read for the upload: the rows use the popup's numeric item id column.
- The Timers popup dump (0.0.128.2) is unchanged and stays in the local sync log only. A popup read's sync-log line adds `src: popup` and the rows' job ids.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.128.3, which this build includes (the Hunts route from the cheapest teleport).
- No native-family or fingerprinted file changes. One sync-scope change: `gc_missions`, Testing only. The Site's TEST server must admit this version (0.0.129.0) first, and must carry the `gc_missions` intake (#1268).
- Proven offline:
  - `tests/GillionsGameSync.GcMissionsTests`: the popup reader on both of your logged layouts (8 + 3 and 8 + 2 rows), each refusal (value count, sections, row counts, a column's type or range, a used slot past the count, a job twice, a shifted section), the flag columns ignored, and the agent's rows never replacing the popup's jobs; every payload the plugin can build passes a mirror of the Site's intake rules; rows past the Site's bounds are left out; only 400 `INVALID_GC_MISSIONS` is the shape refusal; a refused revision stays held while another goes.
  - `tests/GillionsGameSync.ItemLinkTests` (section report): the local name and reason, the refusal line and message, and that the Site's status gets only its 11 sections.
  - `tests/gc-missions-upload-contract-test.py`: the popup read inside the dump (after the login and runtime check, inside its catch), kept through the store and reported through its own gate; the Testing-only scope, the on-change queue after the character-refusal gate, the gate before any request, and no retry after a shape refusal.
- In-game TEST check: open Timers, then the Supply & Provisioning Missions popup; leave it open 5 s, then close it. Export the sync log: it should show one popup line with all your rows and jobs, kept, and TEST should then hold today's `gc_missions` capture.

## Rollback

- Rolling the Testing feed back to 0.0.128.3 stops the upload. A `gc_missions` snapshot already on TEST stays until the next upload replaces it; Crafting Lists treats it like any other stored capture.
