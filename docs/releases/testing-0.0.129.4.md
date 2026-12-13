# Gillions Game Sync 0.0.129.4 (Testing)

Saddlebag diagnostics and a self-check fix. Built on 0.0.129.3.

## What's changed

- **Which bags were read, in the sync log (Forgejo #1349, saddlebags).** Each time Gillions accepts an inventory sync, the sync log now notes the bag names in three lists: read just now, kept from an earlier read, and not read. Only names such as "SaddleBag1" are recorded, never items or counts. Nothing new is sent to Gillions: the same lists already go with each inventory sync. Your next sync log will show whether your saddlebags are read at login or only after you open them.
- **Self-check fix.** The sync log's self-check line used to say "private: Hunts off, Submarines off" even when they were on. It was written a moment before the plugin read your settings from Gillions. It now comes after, so it shows your real settings. Sharing itself was never affected.
- **Appearance sync names the right build.** A character appearance upload now names the build that made it. Before, both builds named the Testing build. Nothing changes for a Testing install.
- Nothing else changes from 0.0.129.3.

## Compatibility and acceptance

- The same runtimes as 0.0.129.3: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged.
- **The Site's TEST server must admit this version (0.0.129.4) first**, as for every Testing version.
