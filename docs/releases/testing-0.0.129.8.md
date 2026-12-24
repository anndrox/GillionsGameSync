# Gillions Game Sync 0.0.129.8 (Testing)

Collections portrait lists no longer go backwards, and a newly learned book, kit or mount reaches the website within seconds. This version also has every fix in Stable 1.0.31.25 (automatic sync, pairing, links from gillions.app, and the hunt spawn points with their license notices), and it checks what is sent after you switch characters. The rest works as in 0.0.129.7.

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
- **After you switch characters (Testing first; Stable later as 1.0.31.26):** glamour plates, each Shared FATE tab and each saddlebag are sent only once the game has loaded them for the character you are on. Open your glamour plates, the Shared FATE window with each of its tabs, and your saddlebag once after logging in. Until then Game Sync sends nothing new for them and Gillions keeps what it had: an older state, never another character's. A saddlebag the same as the one Gillions already has for this character is sent at once. With only one character, opening is enough even after a plugin update; with two or more, Game Sync waits for the game's answer when it can't tell whose data is in memory.
- **Diagnostics for a two-character check:** at each character's first frame, the sync log records which of the game's loaded flags are on, by fixed names only, never an id, an item or a name. It covers saddlebags, the first retainer page, retainers, the dresser, plates, the armoire, achievements, titles and Shared FATEs, and whether plates, each Shared FATE tab and each saddlebag still hold the previous character's data. At the first Shared FATE change of a login it also records which tabs changed together. Export the sync log to send it. The plate, Shared FATE and flag reads run only on the game and Dalamud versions Game Sync is checked against.
- **Tests only:** a test now proves no test reaches a live server unless a reviewed line opts in. The route tests no longer depend on the speed of the machine running them.
- Nothing else changes from 0.0.129.7.

## Compatibility and acceptance

- The release ZIP holds six files, as Stable 1.0.31.25's: the plugin's three, THIRD-PARTY-NOTICES.txt, and the wiki points with HUNT-POINTS-WIKI-LICENSE.txt.
- The same runtimes as 0.0.129.7: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524.
- The native fingerprint sets are unchanged. No new field is sent. A list that is left out uses the source name "PortraitShrunk" in the section status, which the website already accepts. Plates and Shared FATEs that wait for this login are sent as "not opened", as before; a saddlebag that waits is sent as its stored copy, as before.
- **The Site's TEST server must admit this version (0.0.129.8) first**, as for every Testing version.

## Rollback

Rolling the Testing feed back to 0.0.129.7 sends whatever each read finds again, shorter portrait lists included. The kept lists are ignored by 0.0.129.7. Unlocks then wait for their turn in the rotation again, and the fixes above are gone.
