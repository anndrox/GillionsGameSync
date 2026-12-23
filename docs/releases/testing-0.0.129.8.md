# Gillions Game Sync 0.0.129.8 (Testing)

Collections portrait lists no longer go backwards, and a newly learned book, kit or mount reaches the website within seconds. The rest works as in 0.0.129.7.

## What's changed

- **Portrait lists never shrink (Framer's Kit report, PP 12-22).** Game Sync keeps the six portrait lists the website last accepted for each character, for each game version. The six are Framer's Kits, backgrounds, frames, accents, poses and expressions.
  - A later read can lack an id that the website already has. If so, Game Sync leaves that list out of the send instead of sending the shorter list. The section status names it, so the website keeps the longer list it already has.
  - A shorter list is sent only after it is read the same way three times, at least 10 minutes apart, with every Collections list loaded, in one game session. Game Sync's log records when that happens.
  - A new game version starts fresh.
  - Nothing new is sent. The kept lists stay in Game Sync's settings on this PC.
- **A change is sent within seconds (learned-book report, PP 12-22).** When the game reports something newly unlocked, such as a book, a Framer's Kit or a mount, Game Sync sends Collections about 2 seconds later instead of waiting for its turn in the rotation. Each section is sent at most once every 10 seconds.
  - The same happens for quests and reputation when a quest unlocks, for the character on a level or job change, and for currencies when a currency changes. Achievements, shared FATEs and glamour plates have no game event and stay on the rotation.
  - Logging in is not a burst. What changes while the lists load counts as one send per section, 15 seconds after login. The portrait lists still never shrink.
  - **Sync now** during a sync is queued. The settings line reads "Sync now is queued: sending when the current sync finishes.", then the result with the time it was sent or checked.
  - The sync log has a line for each section that is read, sent or skipped, and an "unlock" line naming the kind of thing unlocked, never an id. Repeated lines are folded, so a day of history still fits in the log.
- **Tests only:** a test now proves no test reaches a live server unless a reviewed line opts in. The route tests no longer depend on the speed of the machine running them.
- Nothing else changes from 0.0.129.7.

## Compatibility and acceptance

- The same runtimes as 0.0.129.7: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged. No new field is sent. A list that is left out uses the source name "PortraitShrunk" in the section status, which the website already accepts.
- **The Site's TEST server must admit this version (0.0.129.8) first**, as for every Testing version.

## Rollback

Rolling the Testing feed back to 0.0.129.7 sends whatever each read finds again, shorter portrait lists included. The kept lists are ignored by 0.0.129.7. Unlocks then wait for their turn in the rotation again.
