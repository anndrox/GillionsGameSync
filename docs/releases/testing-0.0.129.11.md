# Gillions Game Sync 0.0.129.11 (Testing)

Scrips, Bicolor Gemstones, society currencies and more reach Gillions. Built on 0.0.129.10.

## What's changed

- **Gillions gets the currencies the game keeps outside its Currency container (Forgejo #1847).** Until now Game Sync read only that container: gil, company seals, Wolf Marks, Allied Seals, MGP and tomestones. The game's Currency category has 46 others. The game keeps the ones in use in lists of its own: scrips, Skybuilders' Scrips, Centurio Seals, Sacks of Nuts, Bicolor Gemstones, Ventures, Trophy Crystals, society currencies and more.
  - They go up in the same upload as the other currencies. It now also says whether these lists were read, so that Gillions can tell "you have 0" from "not known".
  - They are read from 15 seconds after the character is in the world, because the game fills its lists after a login. A sync in those seconds sends the other currencies as before, and one more currencies sync follows. With automatic sync off, the wait is the same; press Sync now after it.
  - A currency that can't be read is left out and never sent as 0. If one of the lists is missing, or an amount is above the game's own limit, none of them is sent in that upload.
- **`/gillionssynctest currencies`** says in chat what was read: how many have an amount, which are at 0 and which the game has no entry for. It sends nothing.
- Nothing else changes from 0.0.129.10.

The rules are in [native-observation-availability.md](../native-observation-availability.md), "currencies".

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with the same Dalamud and ClientStructs versions as 0.0.129.10: 15.0.5.0, 15.0.4.3 and 15.0.4.2. On any other version the new lists are not read, and everything else is sent as before.
- One new field in the currencies upload, `specialCurrencies` ("read" or "not_read"), and the new source "native_currency_manager" on the new rows. No new resource or permission. The files behind the native fingerprints are those of 0.0.129.10.
- **The Site's TEST server must admit this version (0.0.129.11) first.** Until then its uploads are refused and tried again later.
- In-game check: compare the numbers on Gillions with the Currency window, run the chat command twice a minute apart, then switch to a second character without closing the game, and look at that character again after a restart of the game.

## Known limits

- Until the Site keeps the stored amounts, an upload in the first seconds after a login removes these currencies on Gillions, and the next complete one brings them back.
- With automatic sync off, a Sync now in the first 15 seconds after a login leaves them out and doesn't say so.
- A changed amount goes up on the currencies' turn, about every 4.5 minutes, because the game reports no change for them.
- Currencies that count in one area only (Bozjan Clusters, Island Sanctuary, Felicitous Tokens) are not sent.
- Some newer shop currencies (Cosmocredits and others) are not in the game's Currency category. Where the game keeps them is not known yet, so they are not sent as currencies.
- A character without any amount in these lists stays "not known".

## Rollback

- 0.0.129.10 sends the other currencies as before. Until the Site keeps the stored amounts, its next upload removes the new ones on Gillions. Nothing new is saved on the PC.
