# Gillions Game Sync 0.0.129.0 (Testing)

Draft (PP 12-10): the upload half of 0.0.129.0. The reader that fills it from the Timers Supply & Provisioning popup comes once the owner's 0.0.128.2 sync log shows where the rows are; this note is finished with it.

## What's changed

- **Today's Grand Company missions are sent to Gillions** as the new Game Sync category `gc_missions`, in the shape agreed with Crafting Lists (`handoffs/crafting-lists/GC-MISSIONS-SYNC-PLAN-20261209.md` §1) and accepted by the Site's intake (FFXIV-Gillions #1268, `gc-missions-intake.mjs`):
  - `schemaVersion` 1, `capturedAt` (UTC, to the second), `complete`, up to 8 `supply` and 3 `provisioning` rows, plus `character`;
  - each row is exactly `itemId`, `quantity`, `classJobId`, `hqBonus` and `turnedIn`. The last three are null until the game shows where they come from;
  - a row the Site would refuse (item id 0 or past 2147483647, quantity outside 1-999) is left out, and the capture is then not complete.
- **On change only.** A capture is sent when its rows or its missions day (reset 20:00 UTC) differ from the last one kept, right away rather than on its turn in the sync rotation. An unchanged re-read keeps its time and its payload hash, so nothing is sent again.
- **No retry of a refused shape.** If the Site answers HTTP 400 `INVALID_GC_MISSIONS`, that payload is held for the rest of the session and never sent again. The next different capture is sent as usual. Any other failure keeps the ordinary retry rules.
- **Testing only.** `gc_missions` is added to the Testing build's sync scopes. The Stable and Public scope lists are unchanged.
- **Sync status.** The section shows locally as "Grand Company missions" (in the log, the Advanced tab and the Sync now message), and its window not being open does not cost "Sync completed.". The Site's `sync_status_v1` list doesn't include it yet, and the Site refuses a report naming an unknown section, so it is left out of the status sent to the Site. A sync that covers only GC missions sends no status.
- The GC missions dump test also covers Reviewer 1's 0.0.128.2 note: a 64-bit value with its top bit set is still masked.

## Not yet in this draft

- The popup row reader. Today a capture comes only from the existing supply-agent read while the officer's Supply window is open (0.0.128.0), which is not yet proven in game. Until the reader lands, expect few or no uploads.

## Privacy

- Sent: item row ids and requested quantities, the capture time and whether all 11 rows were read, with the paired character as for every category. Never names, seals, experience, rewards or anything about other players.
- The Timers popup dump (0.0.128.2) is unchanged and stays in the local sync log only.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.128.2.
- No native-family or fingerprinted file changes. One sync-scope change: `gc_missions`, Testing only. The Site's TEST server must admit this version (0.0.129.0) first, and must carry the `gc_missions` intake (#1268).
- Proven offline:
  - `tests/GillionsGameSync.GcMissionsTests`: every payload the plugin can build passes a mirror of the Site's intake rules; rows past the Site's bounds are left out; only 400 `INVALID_GC_MISSIONS` is the shape refusal; a refused revision stays held while another goes.
  - `tests/GillionsGameSync.ItemLinkTests` (section report): the local name and reason, the refusal line and message, and that the Site's status gets only its 11 sections.
  - `tests/gc-missions-upload-contract-test.py`: the Testing-only scope, the on-change queue after the character-refusal gate, the gate before any request, and no retry after a shape refusal.
- In-game TEST check: to follow with the reader.

## Rollback

- Rolling the Testing feed back to 0.0.128.2 stops the upload. A `gc_missions` snapshot already on TEST stays until the next upload replaces it; Crafting Lists treats it like any other stored capture.
