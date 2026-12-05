# Gillions Game Sync 0.0.119 (Testing)

## What's new

- Hunt kills reach Gillions straight after login, and catch up on their own after a connection drop. Short drops retry at 5, 15, 30 and 60 s, and Sync now skips the wait.
- When Gillions is briefly busy, uploads wait a few seconds and try again instead of pausing for minutes.
- When contact comes back, everything waiting is sent within a few seconds, Hunts first.
- A dot in the window header shows sync health. Hover over it for details.
- One "Game Sync self-check" line in dalamud.log after login says what is supported, paired and switched on.
- Settings > Advanced > Export sync log saves a small zip of the sync journal (no names, tokens or addresses) to send to the PP.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.118.
- The Site's TEST server must admit this version on 2026.11.25 first.
- In-game TEST check, through the PP: one step per changed function. Testing plugin, paired, Hunts on.

**To cut Gillions off for a test drop** (this blocks only Gillions, not the game; run in admin PowerShell):

- Block: `New-NetFirewallRule -DisplayName GillionsDropTest -Direction Outbound -Action Block -RemoteAddress (Resolve-DnsName test.gillions.app -Type A).IPAddress`
- Unblock: `Remove-NetFirewallRule -DisplayName GillionsDropTest`

1. **Self-check line.** Log in. Within a few seconds, dalamud.log has one "Game Sync self-check:" line that says "paired" and "contact OK".
2. **Hunts start at once.** Right after login, kill one hunt mark. Within about 15 s, dalamud.log shows "Hunt kills sent" and "received by Gillions", and the site shows the kill.
3. **Health dot.** The main window header has a green dot. Hover over it: it says "In contact with Gillions. Nothing is waiting to sync."
4. **Short drop.** Block Gillions, kill a mark, wait 30 s, then unblock. The kill reaches the site within about a minute of unblocking, and nothing asks for consent again. The dot turns amber while blocked and green again after.
5. **Long drop.** Block for 3 minutes while killing marks, then unblock. The dot turns red after 2 minutes, and "Behind: Hunts ..." shows under Last sync. Everything arrives within about 70 s of unblocking, and the behind line clears.
6. **Sync now.** While blocked, press Sync now. Nothing asks for consent again. After unblocking, Sync now sends straight away.
7. **Other sections recover too.** After step 5, Advanced shows a recent Last sync for submarines, retainers, gil and FATEs. Nothing needs pressing.
8. **Relog during a drop.** Block, kill a mark, log out and back in, then unblock. The kill still arrives.
9. **Export sync log.** Settings > Advanced > Export sync log. A zip appears on the Desktop, and "Open folder" opens it. Send the zip to the PP: it is the journal the PP reads before the Stable go. It should have no "dropped" lines other than permission ones.

- A briefly busy Gillions (503 with a short Retry-After) cannot be triggered by hand; it is covered by the synthetic outage suite (T5b, T23, O8b).
- The release stays on Testing until every step above has been done in game and the PP has read a clean journal. Then comes the Stable go (owner ruling 12-05).
