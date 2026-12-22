# Gillions Game Sync 0.0.129.8 (Testing)

Collections portrait lists no longer go backwards. The rest works as in 0.0.129.7.

## What's changed

- **Portrait lists never shrink (Framer's Kit report, PP 12-22).** Game Sync keeps the six portrait lists the website last accepted for each character, for each game version. The six are Framer's Kits, backgrounds, frames, accents, poses and expressions.
  - A later read can lack an id that the website already has. If so, Game Sync leaves that list out of the send instead of sending the shorter list. The section status names it, so the website keeps the longer list it already has.
  - A shorter list is sent only after it is read the same way three times, at least 10 minutes apart, with every Collections list loaded, in one game session. Game Sync's log records when that happens.
  - A new game version starts fresh.
  - Nothing new is sent. The kept lists stay in Game Sync's settings on this PC.
- **Tests only:** a test now proves no test reaches a live server unless a reviewed line opts in. The route tests no longer depend on the speed of the machine running them.
- Nothing else changes from 0.0.129.7.

## Compatibility and acceptance

- The same runtimes as 0.0.129.7: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged. No new field is sent. A list that is left out uses the source name "PortraitShrunk" in the section status, which the website already accepts.
- **The Site's TEST server must admit this version (0.0.129.8) first**, as for every Testing version.

## Rollback

Rolling the Testing feed back to 0.0.129.7 sends whatever each read finds again, shorter portrait lists included. The kept lists are ignored by 0.0.129.7.
