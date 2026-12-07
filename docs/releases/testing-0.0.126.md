# Gillions Game Sync 0.0.126 (Testing)

## What's fixed

- **Kills made during a short outage are no longer lost when local Hunt bill retention is off.** Retention is off by default, and with it off, Game Sync kept your Hunt bills only while the 30-second permission from Gillions was fresh. During a lost connection longer than that, nothing was kept, and your counts were read again only once contact came back. If you turned in a bill, abandoned it or let it expire before then, its last kills never reached Gillions. For example, you kill a bill's last target and turn it in at the board within a minute or two.
  - Now those reads are held in memory while the outage lasts, under the last permission the game received.
  - They are sent as soon as Gillions confirms that permission again, each with the time it was read.
  - This also covers the first seconds of a drop, while the game is still waiting for an answer and before it has seen the connection fail.
- **Nothing more is saved on your PC because of this.** Held kills are saved only after Gillions confirms the permission, as any Hunt bill read is then. They are dropped, never saved or sent, if any of these happens first:
  - Gillions answers with anything else: Hunt bill sharing turned off, a refusal or a new grant.
  - The pairing or the character changes.
  - You switch Hunts off.

  A restart of the game or the plugin while offline also loses them. To keep kills across a restart while offline, turn on local Hunt bill retention.
- **The sync log covers these kills.** A kill held this way writes its "hunt" "queued" line. That line is now also written from the moment the 30-second permission lapses, not only once the game has seen the connection fail.
- This change is not Testing-only: Stable gets it with its next build.

Everything else is as in 0.0.125 (docs/releases/testing-0.0.125.md).

## Privacy

- What is sent, and when, is unchanged: nothing is sent while contact is lost, and the Hunt upload has the same shape as before. Held kills stay in memory on your PC until Gillions confirms the permission, and are dropped otherwise.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.125.
- The Site's TEST server must admit this version (0.0.126.0) first. Nothing else on the Site changes.
- Proven offline: hunt recovery cases LK1-LK3 (including the Reviewer's B1 case: the permission lapses while a request still hangs, the bill ends in that gap, then contact is lost and returns, and the upload carries every kill), the custody checks in the route tests, the contract test and behavioural mutants. Evidence: build-evidence/plugin-lost-kills-0126-20261207.
- The in-game TEST check comes as a guided script through the PP.

## Rollback

- Rolling the Testing feed back to 0.0.125 brings the old behaviour back: with local retention off, a bill that ends during an outage longer than 30 s loses its last kills again. Nothing needs clearing.
