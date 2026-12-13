# Gillions Game Sync 0.0.129.2 (Testing)

Draft (PP 12-13): Dalamud 15.0.4.3 support. Built on 0.0.129.1.

## What's changed

- **Hunts, FATEs, Travel, Submarines and the Grand Company missions read work again on Dalamud 15.0.4.3.** Dalamud 15.0.4.3 came out on 2026-12-12 with no game patch: the game is still 2026.11.25.0000.0000, but Dalamud brings a newer ClientStructs (7.58.1.9564). Game Sync reads game memory only on versions it has checked, so since the update it showed "Game version not supported yet" for Hunts and FATEs and read nothing. This build adds 15.0.4.3 after checking it: every game structure Game Sync reads is unchanged.
- Nothing else changes. 0.0.129.1's Grand Company star bonus and turned-in rows are in this build, as before.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with either:
  - Dalamud 15.0.4.3 (`ccac3bfa`, API 15) and ClientStructs 7.58.1.9564 (`8de5337f`), new; or
  - Dalamud 15.0.4.2 (`2a7b31cb`) and ClientStructs 7.58.1.9524 (`7a01d7b1`), kept.
  A mix of the two is refused.
- Families: Hunt, FATE, Travel, Submarine, Appearance, Desynthesis and Beastmaster. Dashboard stays September-only.
- Evidence (docs/native-compatibility.md, "Dalamud 15.0.4.3 on 2026.11.25 qualification"):
  - the layout report on the 15.0.4.3 release archive gives the same fingerprint as December for every family;
  - the ClientStructs and Dalamud source comparisons were reviewed;
  - the GC missions block and rows are unchanged.
- **The Site's TEST server must admit this version (0.0.129.2) first.** NativeCompatibility.cs is a core file of every native fingerprint set, so every family fingerprint changes. The Site checks some runtime tuples itself (FATE source, Hunt item coverage, travel context); it must also admit the 15.0.4.3 tuple, or those uploads are refused and backed off. Local reads work either way.
- In-game TEST check: the full check from 0.0.128.3 and 0.0.129.1, on Dalamud 15.0.4.3.
  - Hunts: fares from cheapest, re-sort after a teleport, and Recalculate.
  - The Supply & Provisioning popup: star, one delivery, turned in.
  - The sync log, whose self-check should list Hunt, Travel, FATE and Submarine as supported.

## Rollback

- Rolling the Testing feed back to 0.0.129.1 returns players on 15.0.4.3 to "Game version not supported yet". Nothing is stored differently.
