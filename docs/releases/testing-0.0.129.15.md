# Gillions Game Sync 0.0.129.15 (Testing)

Teleports, repairs and purchases in the gil history, and sends after a loading screen. Built on 0.0.129.14. The next Stable is made from this version.

## What's changed

- **Teleports (Forgejo #1615).** The game's message for a used action (533) holds only zeros for a teleport: three or four of them. Game Sync accepted exactly three, so a teleport with four was sent as not identified. Both are now a teleport.
- **Sanctuaries (Forgejo #1615).** The messages about entering and leaving a sanctuary (732, 733) are no longer kept as evidence. They say nothing about a payment, but they could name one a teleport, or hide the message of a repair or a market board purchase that came just before.
- **Loading screens (Forgejo #1946).** A section queued by a game event waits for the end of a loading screen. Before, each refused start in it used up one of the six tries, so a screen longer than about 15 seconds left the section to its regular turn.
- **Both builds (Forgejo #1847).** The scrips and the other currencies outside the Currency container are now also in the source of the Stable build. Nothing changes in Testing. The chat check stays in Testing only.
- **Privacy page (Forgejo #1479).** Skip FATE targets is in both versions, so it is now in the general part.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with the same Dalamud and ClientStructs versions as 0.0.129.14: 15.0.5.0, 15.0.4.3 and 15.0.4.2.
- No new field, resource, permission or value. A gil history row no longer names the game messages 732 and 733. The files behind the native fingerprints are those of 0.0.129.14.
- **The Site's TEST server must admit this version (0.0.129.15) first.** Until then its uploads are refused; Market and Party Finder try again by themselves.
- In-game check: one teleport, and one repair or market board purchase right after entering a sanctuary.

## Known limits

- Four zeros are known from one stored row. That a teleport then shows its name has not been seen in the game yet.
- Whether the game reports an aether current picked up in the field by itself isn't known. If it doesn't, the current goes out with the next regular turn.
- Rows already stored as not identified stay so. Pieces bought from a player's mannequin are still not identified.
- Whether one market board purchase writes one message or two isn't known; with two, its row shows no number of pieces.
- The other known limits are those of 0.0.129.14.

## Rollback

- 0.0.129.14 sends a teleport with four zeros as not identified again, can lose the name of a repair or purchase at the edge of a sanctuary, and gives up a queued send in a long loading screen. Nothing new is saved on the PC.
