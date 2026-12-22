# Gillions Game Sync 0.0.129.7 (Testing)

A Hunts setting to skip targets that only spawn in a FATE, off by default. The rest of Hunts works as in 0.0.129.6.

## What's changed

- **Skip FATE targets (owner 12-21, Forgejo #1479).** Settings has a new "Hunt route" group with a "Skip FATE targets" checkbox. It is off by default.
  - With it on, the route leaves out every hunt target that the game links to a FATE. The Hunts page's lists and its "N left" count leave them out too, and one dim line names the targets left out.
  - Skip works on the targets that are left.
  - Turning it on or off plans the route again at once.
  - The setting stays on this PC. Nothing new is sent to the website.
  - Not changed: the Hunt overlay still shows the game's own zone progress, and clicking a FATE target still flags it.
- **Spawn-point upkeep (Forgejo #1382).** The tool that builds Game Sync's spawn list now applies the website's own check for map-centre placeholder points, on X and on Y and for each map's own centre. The spawn list shipped in this version is byte for byte the one in 0.0.129.6.
- Nothing else changes from 0.0.129.6.

## Compatibility and acceptance

- The same runtimes as 0.0.129.6: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged. No new field is sent.
- **The Site's TEST server must admit this version (0.0.129.7) first**, as for every Testing version.

## Rollback

Rolling the Testing feed back to 0.0.129.6 removes the Skip FATE targets setting. A saved choice is ignored by 0.0.129.6, and FATE targets show in the route again.
