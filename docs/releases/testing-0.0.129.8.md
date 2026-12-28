# Gillions Game Sync 0.0.129.8 (Testing)

Collections portrait lists no longer go backwards, and a newly learned book, kit or mount reaches the website within seconds. This version also has every fix in Stable 1.0.31.25 (automatic sync, pairing, links from gillions.app, and the hunt spawn points with their license notices), and it measures, for a check with two characters, what the game keeps in memory after you switch characters. What else changed is in the last point of the list.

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
- **Sync now and event sends, after review.**
  - Pressing **Sync now** during a sync queues it, and the button stays on. A queued press waits for a loading screen to end, and the line says so. A press that can never start, because you logged out, unpaired or the game is closing, is dropped.
  - A section an event queued is tried again when nothing went out, for example during a loading screen, or when the sync failed. This covers every event section, not only Collections.
  - A recipe, trait, action, quest or duty unlock no longer starts a Collections send: Collections doesn't hold those.
  - A portrait list held back because it read shorter has its own line: "Gillions keeps your longer list of …: this read was shorter." It no longer asks you to try again soon.
  - The Acquired Titles window no longer has to be opened before a shorter portrait list can be accepted.
- **`/gillionssync sync` answers in chat** with the same line the window shows, or says the sync didn't finish.
- **From Stable 1.0.31.25:**
  - If the Gillions window says "Automatic sync is off", a "Turn on automatic sync" button now sits beside it. Press it once and Gil changes and venture results are recorded again.
  - **Account active again? Press Sync now.** If your trial ended or your account was disabled, the window says so and adds that line. Your first sync that Gillions accepts after that ends the message, and so does pairing again. Automatic sync comes back on with it only if it was on when the block began; if it was already off, it stays off, and the window offers the button.
  - A mistyped, used or expired pairing code, or a failed connection while pairing, now leaves your working pairing as it was.
  - Only a refusal from Gillions itself pauses item links, Party Finder links and map flags. A proxy, captive portal or login page doesn't, and Sync now, or your connection coming back, asks again straight away.
  - Hunt spawn points come in two files, each with its license: FFXIV Teamcraft's points with THIRD-PARTY-NOTICES.txt, and the Console Games Wiki's location tables with HUNT-POINTS-WIKI-LICENSE.txt. 25 hunt targets in Central Shroud and East Shroud now take their spots from the wiki (53 in place of 146), and Coquecigrue and Mindmaker gain one spot each. Every other target is unchanged.
- **Diagnostics for a two-character check:** nothing is held back and nothing is saved differently. Glamour plates and Shared FATEs are read and sent exactly as in Stable 1.0.31.25. Saddlebags are read as in 0.0.129.7: as in Stable, plus the slot of each item and the time each page was read, and one more read when the saddlebag window opens. Game Sync only measures, for the sync log export, whether the game still holds the previous character's data after a switch, from exactly the data a sync would send at that moment. At each character's first frame it records how the login started (a switch, a relog, the first login or a plugin load) and which of the game's loaded flags are on: saddlebags, the first retainer page, retainers, the dresser, plates, the armoire, achievements, titles and Shared FATEs. For plates, each Shared FATE tab and each saddlebag page it records whether the previous login left data there, and whether a sync would send nothing, data equal to what the previous login left, different data, or data it can't compare (no previous login seen). For a saddlebag page, nothing to send is split in two: a page that isn't loaded (the copy saved on this PC is sent) and a page that is loaded and empty (it is sent as empty). For Shared FATEs it also records whether the whole set of three tabs would be sent. At each of a part's first three changes in a login it records which parts changed together, whether that was before any opening of their window or after the first or a later one, and their state then. Fixed names only, never content, an id, an item or a name. Export the sync log to send it. These reads run only on the game and Dalamud versions Game Sync is checked against; on any other, the log says once per login that nothing was measured.
- **Tests only:** a test now proves no test reaches a live server unless a reviewed line opts in. The route tests no longer depend on the speed of the machine running them.
- **Added later.** This page first said "Nothing else changes from 0.0.129.7." That was wrong: these changes are in this version too, as its own update notes say.
  - After an update, a window shows what's new, with the credits (#1666). It opens once per update, and Support has a "What's new" button.
  - Settings is down to four choices: Skip FATE targets, Map flags from Gillions, FATE alerts in game and Use Sonar's chat messages. The Hunt overlay is turned on and off on the Hunts page (#1668).
  - FATE alert chat lines always go to Echo. A saved choice of System messages or Notices is moved to Echo once.

## Compatibility and acceptance

- The release ZIP holds six files, as Stable 1.0.31.25's: the plugin's three, THIRD-PARTY-NOTICES.txt, and the wiki points with HUNT-POINTS-WIKI-LICENSE.txt.
- The same runtimes as 0.0.129.7: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged. No new field is sent. A list that is left out uses the source name "PortraitShrunk" in the section status, which the website already accepts. Plates and Shared FATEs are read and sent as in Stable 1.0.31.25, saddlebags as in 0.0.129.7.
- **The Site's TEST server must admit this version (0.0.129.8) first**, as for every Testing version.

## Rollback

Rolling the Testing feed back to 0.0.129.7 sends whatever each read finds again, shorter portrait lists included. The kept lists are ignored by 0.0.129.7. Unlocks then wait for their turn in the rotation again, and the fixes above are gone.
