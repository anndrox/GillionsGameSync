# Gillions Game Sync 0.0.117 (Testing)

## What's new

- The Connected line in the Game Sync window now tells you whether Gillions is actually hearing from Game Sync. It says "Connected" only while Gillions has accepted a check-in in the last 30 seconds. Otherwise it says "Not in touch with Gillions since" a time, and that it's retrying, or "Paused: not logged in" while you're logged out.
- If Gillions asks Game Sync to wait before trying again, it now waits at most 5 minutes.
- When Game Sync loses touch with Gillions, it writes one line to the Dalamud log, and another when it's back.

## Updating

- Use only one Game Sync channel at a time. This Testing update uses your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.03.0000.0000, Dalamud 15.0.4.1 (API 15).
- Site admission of this version on TEST is required.
- In-game TEST check, through the PP: with your character logged in, the Connected line says "Connected"; at the character select screen it says "Paused: not logged in"; and after logging back in it returns to "Connected" within about 30 seconds.
