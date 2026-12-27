# Gillions Game Sync 0.0.129.10 (Testing)

The saddlebag no longer shows as empty on Gillions after a login. Built on 0.0.129.9.

## What's changed

- **Your saddlebag no longer shows as empty on Gillions after each login (Forgejo #1781).** After a login the game marks the saddlebag pages as loaded before their contents have arrived. Game Sync took that for an empty saddlebag, sent it, and replaced the contents it had kept from the last time you opened the bag.
  - A page with items is a read, as before. An empty page counts as empty only after it was loaded and empty for one second without a break, with the saddlebag window open all that time or since its last items left it while the window was open.
  - The contents kept for each character change only with such a read.
  - Empty copies kept by earlier versions are dropped once per character. **Open the saddlebag once on each character**, so that Gillions can show it again.
- **Retainers follow the same idea.** Empty bags, an empty selling list, no gear or no gil count only when the game's own retainer list says that the part is empty, or when the part was seen filled since the retainer was called. For the bags and crystals, "empty" also needs the retainer's worn gear to be there (a retainer without a class has none).
- **The player's own bags, armoury, crystals, currencies and gil** count as loaded only together with the worn gear, which is never empty.
- Nothing else changes from 0.0.129.9.

The rules are in [native-observation-availability.md](../native-observation-availability.md), "Loaded is not arrived".

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with the same Dalamud and ClientStructs versions as 0.0.129.9: 15.0.5.0, 15.0.4.3 and 15.0.4.2.
- No new field, resource or permission. The files behind the native fingerprints are those of 0.0.129.9.
- **The Site's TEST server must admit this version (0.0.129.10) first.** Until then its uploads are refused and tried again later.
- In-game check: open the saddlebag once and compare it with Gillions; log out and in without opening it, and the contents stay; take everything out of one page with the window open, and that page becomes empty on Gillions; then a retainer with empty bags.

## Known limits

- An item taken out of the saddlebag can show twice on Gillions for a few seconds; the next upload corrects it. With automatic sync off, that is the next Sync now. If you log out or change areas within a few seconds of taking it out, it shows twice until you open the saddlebag again.

## Rollback

- Going back to 0.0.129.9 brings the fault back: an unopened saddlebag shows as empty after a login. 0.0.129.10 saves one new mark per character, that the old empty copies were dropped; 0.0.129.9 ignores it and leaves it out when it saves, so they are dropped once more after a later update.
