# Game Sync UI v2 (Testing 0.0.127, design v9.1)

The 0.0.127 redesign (handoffs/plugin-ui/DESIGN-20261206.md v9.1, owner ruling B for the overlay height) replaces some
accepted baselines in docs/public-ui-polish.md. That file stays byte-identical (tests/public-candidate-contract-test.py
pins it), so the superseded rows are recorded here.

## Superseded baselines

| Baseline in docs/public-ui-polish.md | Was | Now (0.0.127) | Why |
| --- | --- | --- | --- |
| Line 97: "Remaining primary / ratio secondary / safe wrapping" | The count renderer showed what is left first and the ratio second | One `current/required` count per row, right-aligned; no "n left" text. Long names are cut with "…" and the full name is in the tooltip | Design v9.1 section 2: one line per row, the same row style on every surface |
| Line 108: "Independently keyed Aspis rows preserved; no priority/name dedup" | Every bill row was its own overlay row, even when two bills named the same mark | One row per target on the overlay and the route view: bill rows for the same (TargetId, MapId) merge (HuntProgressMerge). The row keeps the ordinal-first bill key, shows the bill with the most left, and is complete only when every bill is; its tooltip gives each bill's count. Rows the bill read does not name stay as they are, and names alone never merge rows | One kill counts toward every bill that lists the mark, so two rows were the same target twice |

## Also changed by design

- **Windows**: Main and Settings are one window (`Gillions Game Sync{badge}###GillionsGameSync{suffix}`, 600×460, minimum 520×340) with a page nav (`GillionsPage`: Status, Hunts, Settings, Support). The Pairing window is unchanged.
- **Overlay**: title `Hunts · {zone}###GillionsHuntProgress{suffix}` (the ID is unchanged, so saved position and width carry over). Height fits the rows, up to 8, then the body scrolls (owner ruling B); the width is the player's; minimum 220×60.
- **Overlay boundary**: a row click opens the map, through `QueueUiAction` only (ClickHuntRow); the draw itself never does. This reverses the earlier "the overlay never opens the map" contract on purpose (tests/public-ui-contract-test.py records it).
- **Hunt native fingerprint**: PluginHuntAwareness.cs is unchanged, so the hunt fingerprint reported to the Site is the same as 0.0.125. Its `DrawHuntAwarenessSettings` is no longer called; the alert settings are drawn by `DrawAlertSettings` (PluginPublicUi.cs).
- **Controlled renders**: tests/GillionsGameSync.PublicUiTests now selects pages through the enum (no tab clicks) and checks that the overlay keeps the chosen width and fits its rows (up to 8, then scrolls).
