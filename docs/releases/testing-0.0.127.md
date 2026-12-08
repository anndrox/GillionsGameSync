# Gillions Game Sync 0.0.127 (Testing)

## What's new

- **One Gillions window.** The main window and the Settings window are now one window with four pages on the left: Hunts, Status, Settings and Support. Every page has the same header: the page name, then three pills for the connection, your character and the last sync. Click the connection pill or the last-sync pill to open Status. If the connection dot is amber or red while the word says something better (for example "Connected" with a paused feature), a ⚠ shows beside it and the reason is in its tooltip. The Dalamud cog opens Settings; "Open" and /gillionssync open the page you used last (Status the first time). The first time you open it after this update it shows at 600×460 once; after that your own size is kept.
- **Hunts page.** One list of your Hunt targets, in place of "Hunt bill targets" and "Suggested route" (which listed the same targets twice). While the game routes your Hunts, the list is in route order with one dim zone heading each time the zone changes (a zone the route returns to is headed again; hover a heading for how you get there), a number, the count and the fare; click a row to hunt it next (it turns gold and is marked on your map), and use ✕ or right-click to skip it. Otherwise the list is grouped by bill, and a row can be clicked when Gillions has a point for it. B-rank marks and FATEs here can be clicked anywhere on the row to mark them. Done targets are under "Done", closed by default. The rows hold still while the mouse is on the list.
- **Status page.** A warning strip when something needs you, leading with the fix and its one button. Features, with a dot and a short word each (the full sentence on hover). Sync now, Open Gillions and Privacy. Connection and Sharing are collapsed sections.
- **Settings page.** The Hunt overlay, Map and alert settings, each with one line saying what it does. "Reopen" is now "Show overlay now".
- **Support page.** Shows the Game Sync version and channel, and the game build it runs on. Copy support summary and Export sync log ("Open folder" after an export), then the sync details, frame time and Testing diagnostics, collapsed.
- **Hunt overlay (was "Hunt Progress").** The title is "Hunts · {zone}". One row per target: two bills for the same mark are one row that shows the bill with the most left, and its tooltip gives each bill's count. The followed target is gold with a flag. Click a row to mark it on your map, once; a second click within 1 s is ignored. Right-click for Skip, Restore, Open Hunts page and Hide until next zone. The rows hold still while the mouse is on the overlay and for 1 s after a click, so a kill never moves a different row under the cursor. The overlay's height fits its rows (up to 8, then it scrolls) and keeps your width. The lock is the only Gillions button in its title bar.
- **Chat lines.** A map flag now prints "{name} marked on your map." A character that isn't linked prints one sentence saying what to do.

This build is based on 0.0.126.1 (plugin main 79920906). Everything else is as in 0.0.126.1 (docs/releases/testing-0.0.126.1.md).

## Privacy

- Unchanged. Nothing new is sent to Gillions: the redesign reads the same local data as 0.0.125. The overlay asks for the local FATE table while it shows a FATE-linked row, the same local read the Hunts tab used. The window's last page and the one-time 600×460 flag are saved in your plugin settings on this PC.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your Testing pairing, sharing settings, saved window positions and overlay size.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.125.
- The Site's TEST server must admit this version (0.0.127.0) first. Nothing else on the Site changes.
- Proven offline: the contract tests, the route tests (K1-K4: one map per click, the click latch, skipped rows, offline), the overlay merge and freeze tests, and controlled renders of every page and overlay state from the compiled Draw methods (not game screenshots).
- In-game TEST check: the PP sends the owner a short checklist in chat (handoffs/plugin/test-0127-checklist.md): a look at each page and the route headings, plus these four overlay actions (design v9.1 section 8):

1. In contact, click a non-gold overlay row without ◆, then click it again at once. It turns gold at once; exactly one map opens with one chat line, and no second map opens while you stay on that target (watch 30 s). The rows do not move while the mouse is on the overlay.
2. Hover a row: the tint, hand cursor and tooltip show.
3. Right-click → Skip: the row dims and reads "skipped". Click it: only that target comes back, gold, with one map and one chat line.
4. Close the menu, then press W right after a click: your character moves. Drag the overlay by a row: it doesn't move and nothing is marked.

- Then Export sync log from the Support page and send the zip to the PP, with screenshots of each page and the overlay. The release stays on Testing until every step has been done in game and the PP has read a clean sync log.

## Rollback

- Rolling the Testing feed back to 0.0.126.1 brings back the two windows and the Hunt Progress window. Saved window positions and settings are kept; the new LastPage and UiV2Sized settings are ignored by 0.0.126.1. Nothing needs clearing.
