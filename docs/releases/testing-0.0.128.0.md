# Gillions Game Sync 0.0.128.0 (Testing)

## What's new

- **Game Sync reads today's Grand Company supply and provisioning missions.** The owner expects Crafting Lists' Grand Company list to fill from the plugin (PP, 12-09). Until now Game Sync didn't read them at all.
  - The missions sit in the Grand Company supply agent: today's 8 supply items (one per crafting class) and 3 provisioning items (miner, botanist, fisher), each with the item and the number requested. One read covers both tabs.
  - Game Sync reads them when the officer's Supply/Provisioning window or the Timers window's "Supply & Provisioning Missions" opens, refreshes or closes. It doesn't open anything, send a game request or hook anything: it reads what the game already holds, and only while the supply agent is active (its window is using the missions block). When the agent isn't active, the block isn't read at all, because its pointer may be stale; there is no read after the window has gone (PP 12-09, so the read can't touch freed memory).
  - It keeps the item and quantity of each valid row (an item, and 1 to 999 requested), in slot order, for the logged-in character. A re-read with the same rows on the same missions day (the missions change at 20:00 UTC) changes nothing.
  - **Not uploaded yet.** This build sends nothing about the missions. The `gc_missions` category agreed with Crafting Lists is built and tested, but it is held back until the Site registers it.
- **Every read is written to the sync log**, so the in-game check answers the Site's waiting-screen question: which window makes the agent active and fills it (the officer's window, the Timers window or both). Whether the rows outlast the window is not tested in this build. Each read logs the window, whether the agent was there and active, whether its missions block was there, and the 11 slots (item row id and quantity). A failed read logs the exception type only.

Everything else is as in 0.0.127.1 (docs/releases/testing-0.0.127.1.md).

## The agreed payload (held back)

One `gc_missions` snapshot per character, replacing the last, sent only when it changes:

```json
{"character":{"name":"…","world":"…"},"schemaVersion":1,"capturedAt":"2026-12-09T18:30:00Z","complete":true,
 "supply":[{"itemId":5061,"quantity":2,"classJobId":null,"hqBonus":null,"turnedIn":null}],
 "provisioning":[{"itemId":5111,"quantity":10,"classJobId":null,"hqBonus":null,"turnedIn":null}]}
```

- Item row ids only, never names. No seals, experience or rewards, and nothing about other players.
- `complete` is true only when all 8 supply and all 3 provisioning rows were valid in the same read.
- `classJobId` stays null until the in-game check proves the slot order (supply slots 0–7 as classes 8–15, provisioning 0–2 as 16–18). The game holds no turned-in or HQ mark in this block, so `turnedIn` and `hqBonus` stay null.
- No missions day is sent. The Site derives it from `capturedAt`, with the 20:00 UTC reset.

## Privacy

- New read, local only: the Grand Company supply agent's missions block, while one of the two windows is open and the agent is active. Item row ids and quantities go to the sync log on this PC. Nothing new is sent to Gillions.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.127.1.
- The new read runs only on that exact runtime (its own gate, GcMissionsCompatibility). It is not a native family, so the native fingerprint sets the Site admits are unchanged.
- The Site's TEST server must admit this version (0.0.128.0) first. Nothing else on the Site changes.
- Proven offline:
  - The capture policy (`tests/GillionsGameSync.GcMissionsTests`): valid rows, slot counts, the empty, inactive and failed reads, completeness, the 20:00 UTC missions day, the change rule, one capture per character, and the exact payload.
  - The packaged layout and gate check: only the December tuple is admitted; the agent's block pointer at 0x60, 8 supply rows at 0x40 and 3 provisioning rows at 0x580, 0xA8 bytes each, ItemId at 0x0 and the requested count at 0x1A.
  - The sync log line: fixed words, 11 item ids and quantities (capped at 999), "active": false only for an inactive agent, and the exception type only.
- In-game TEST check: the PP sends the owner a short checklist in chat, with no script:
  - Open Timers, then "Supply & Provisioning Missions", look at it, then close it.
  - Talk to your Grand Company's personnel officer, open Supply/Provisioning Missions, then close it.
  - Then open Support, click Export sync log and send the zip to the PP.

## Rollback

- Rolling the Testing feed back to 0.0.127.1 removes the missions read and its sync log lines. Nothing was uploaded, so nothing needs clearing.
