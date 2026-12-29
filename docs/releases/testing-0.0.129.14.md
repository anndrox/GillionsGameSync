# Gillions Game Sync 0.0.129.14 (Testing)

Single pieces from the market board in the gil history, and scrips after a Sync now. Built on 0.0.129.13.

## What's changed

- **A single piece from the market board (Forgejo #1615).** The game has two messages for such a purchase: 734 names the item and the number of pieces, 735 only the item, for a single piece. Game Sync knew only the first, so a single piece was sent as not identified. It is now a market purchase with the item and one piece. The amount was right before too.
- **Sync now with automatic sync off (Forgejo #1847).** In the first 15 seconds after a login or a character change, Sync now still sends the rest without the scrips and other currencies. When those seconds are over, they now follow by themselves, once, also after a refused first try. Automatic sync stays off.
- **Sync log (Forgejo #1615).** One line for a gil change that came with a teleport or market board message: how many changes, and how many of each message. Never the place, the item or the amount.
- **Tests (Forgejo #1729).** The live-host check no longer starts on a Windows PC, only on Linux and on GitHub's own Windows machines. `verify.ps1` says so at its end.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with the same Dalamud and ClientStructs versions as 0.0.129.13: 15.0.5.0, 15.0.4.3 and 15.0.4.2.
- No new field, resource or permission. One new value: a gil history row can name the game message 735. The files behind the native fingerprints are those of 0.0.129.13. The privacy page names the new line of the sync log.
- **The Site's TEST server must admit this version (0.0.129.14) first.** Until then its uploads are refused; Market and Party Finder try again by themselves.
- In-game check: one single piece and one purchase of two or more pieces on the market board, and one teleport. Sync now with automatic sync off is covered by the tests: the plugin window has no switch for automatic sync.

## Known limits

- Message 735 is known from the game's own text, not yet seen in a log. Whether one purchase writes one message or two isn't known either; with two, its row shows no number of pieces.
- Rows already stored as not identified stay so. Pieces bought from a player's mannequin are still not identified.
- Desynthesis results that wait are kept in memory only. They are lost when the game closes, the plugin reloads, the player logs out or changes character, or the permission or the pairing changes.
- If an older version stopped Party Finder or Market sharing, it starts again after switching it off and on, or after pairing again.
- With location sharing off, the order of the targets stays the game's own and can show roughly which zone the player is in.
- In two rare cases the report sent when location sharing is switched off goes out twice. It holds no location either time.
- A row clicked before the first route plan after a login can still lose its flag to the first target's.
- While the website has a server error, Market tries again without growing waits (Forgejo #1867).
- The known limits of the currencies are those of 0.0.129.11, without the first two.

## Rollback

- 0.0.129.13 sends a single piece as not identified again and leaves the scrips out of a Sync now right after a login when automatic sync is off. Nothing new is saved on the PC.
