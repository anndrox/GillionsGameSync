# Gillions Game Sync 0.0.129.5 (Testing)

Yard storage at your own house, saddlebag read times, and where each stack sits in your bags. Built on 0.0.129.4.

## What's changed

- **Yard storage at your own house (Forgejo #1350, item 5).** In the 0.0.129.4 check the game reported no house permission in your own yard, so the yard's storage was never looked at. Outside a house that is one of your own (personal, free company, apartment, private chamber or shared), Game Sync now notes what the game has loaded for the yard. That covers the outdoor furnishings and the yard storeroom, as for the rooms inside.
  - It stays on your PC, as before: nothing about your house is sent to Gillions.
  - It's still read-only.
  - At someone else's house, it still only notes that you're there.
  - Inside, it still needs your house permission.
- **Storage the game doesn't hold is now named.** The sync log now lists housing storage the game doesn't hold at that moment as "absent", instead of leaving it out. So the log shows the difference between "there is none here" and "not loaded yet".
- **When your saddlebags were last read (Forgejo #1349).** Saddlebags are read only after you open them in a session; until then Gillions keeps the last read. Each inventory sync now sends Gillions the time each kept bag was last read, so the Site can say how old those counts are.
  - It's the time of the last real read. Before, the only stored time changed only when a bag's contents changed.
  - Opening the saddlebag window starts a read by itself, about 1.5 seconds later (or when the 10-second spacing between inventory syncs allows), even if nothing in your bags changes. This trigger is in Testing only.
  - The sync log shows the same times on its inventory line, under "carriedAt".
  - Only the bag name and a time are added. No items or counts are added to what was already sent.
  - The time is saved with your settings at most every five minutes. After a restart, a bag's time can be up to five minutes older than its real last read, never newer.
- **Where each stack sits in your bags (Forgejo #1321, item 1).** The game keeps its own display order for your bags: Sort and moving items change it. With each inventory sync, Game Sync now sends, for each stack, the tab and slot the game shows it in. That covers your bags, the saddlebags you've opened this session and the retainer bag you have open. Gillions can then point to the exact square in a bag grid.
  - Only the position is added, beside items that were already sent. Crystals and the armoury get no positions.
  - It only reads the order; it never sorts or moves anything.
  - It runs only on the exact game and Dalamud versions below. On any other version no positions are sent, and nothing else changes.
  - If the order can't be read cleanly (for example, a list of the wrong size), that bag gets no positions rather than wrong ones.
- **For the owner check: `/gillionssynctest where <item name>`.** Prints in chat where the game shows each stack of that item, as tab, row and column. The sync log keeps the same answer as item numbers and positions, never the name you typed.
- Nothing else changes from 0.0.129.4.

## Compatibility and acceptance

- The same runtimes as 0.0.129.4: game 2026.11.25.0000.0000 with Dalamud 15.0.4.3 / ClientStructs 7.58.1.9564, or 15.0.4.2 / 7.58.1.9524. The housing read runs only on those exact runtimes (the GC missions gate).
- The native fingerprint sets are unchanged. The housing and item order readers are outside them, like GC missions, and the inventory changes are in files outside them.
- The Site keeps the new row fields (`slot`, `displayTab`, `displaySlot`) and `displayGrids` in the stored payload until its #1321 part uses them, as agreed with Crafting Lists.
- The Site ignores the new `carriedObservedAt` field until its matching intake change. Until then it dates kept saddlebags by the upload, as today.
- **The Site's TEST server must admit this version (0.0.129.5) first**, as for every Testing version.

## Rollback

- Rolling the Testing feed back to 0.0.129.4 removes the yard reading, the "absent" lines, the read times and the bag positions.
- A read time saved in settings is ignored by 0.0.129.4 and earlier.
