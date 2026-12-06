# Gillions Game Sync 0.0.121 (Testing)

## What's new

- **Hunt uploads after an update.** Hunt bills that an older Game Sync recorded stay on your PC, but they are no longer uploaded. Gillions can't check them against this version's Hunt list, so it refused the whole upload. Bills the game shows again are recorded by this version and upload as usual. dalamud.log says once which bills were skipped.
- **Refused uploads say why.** When Gillions refuses an upload, dalamud.log has one line with the HTTP status, the Gillions code and Gillions' short reason. Text that could hold anything personal is withheld. FATE uploads are not covered yet; their logging is unchanged.
- **Presence costs less.** Presence still reads the game on the game's frame, then builds and sends its update on a background thread.
- **Smoother load.** Game Sync waits for its background preparation to finish (5 s at most) before its first frame, and it also loads the Hunt game data there. Then it starts in three steps, a frame apart. One "Game Sync warm-up" line says how long it waited.

## dalamud.log

Each collection writes one summary line at Information level. Per-tick timing lines appear only at Debug level, with diagnostics on. They are for troubleshooting, not noise.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.120.
- The Site's TEST server must admit this version on 2026.11.25 first.
- In-game TEST check, through the PP: one step per changed function. Testing plugin, paired, Hunts on.

**To cut Gillions off for a test drop** (this blocks only the game's traffic to Gillions; run in admin PowerShell):

- Block: `New-NetFirewallRule -DisplayName GillionsDropTest -Direction Outbound -Action Block -Program "C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe" -RemoteAddress (Resolve-DnsName test.gillions.app -Type A).IPAddress`
- Unblock: `Remove-NetFirewallRule -DisplayName GillionsDropTest`
- Why `-Program`: test.gillions.app is a shared proxy address that other Gillions services on this PC use too. A rule on the address alone cuts them all; this rule cuts only the game.
- Change the path if the game is installed somewhere else. Remove the rule when the test is done, and always before any publish or push.

1. **Hunt upload after the update.** Update from 0.0.120 and log in with Hunts on. Within a minute the Hunt upload is accepted: Settings shows "Hunt update received by Gillions." and dalamud.log has no "Gillions did not accept an upload" line. If old bills were kept, there is exactly one "Hunt upload skips bills kept from an older Game Sync" line. Send the PP these lines.
2. **Load and reload.** Restart the game and log in, then reload the plugin while logged in. Each time dalamud.log has one "Game Sync warm-up:" line ("0 failed" twice) and one "Game Sync first frame:" line, and no `[HITCH]` line names Gillions. Send the PP these lines.
3. **Frame time.** After a minute logged in, Settings > Advanced > Frame time (p95, last minute): Presence is under 512 µs, or not listed. Send the PP a screenshot.
4. **Nothing paused in normal play.** Play for 10 minutes with Hunts on. The health dot stays green, and dalamud.log has no "paused for this session" line and no "Gillions did not accept an upload" line.
5. **Short drop still recovers.** Block Gillions with the rule above, kill a mark, wait 30 s, then unblock. The kill reaches the site within about a minute, and nothing asks for consent again. Remove the rule.
6. **Export sync log.** Settings > Advanced > Export sync log, and send the zip to the PP. It should have no "paused" lines, and no "dropped" lines other than permission ones.

- The refused-upload line can't be triggered by hand. It is covered by the synthetic suite (SyncReliabilityTests and the packaged log test).
- A load that is still warming at 5 s starts anyway, with a "still warming at the 5 s cap" line. Send the PP that line if you see it.
- Version stamps in Gillions' upload receipts are not in this release; they wait for the Site change.
- The release stays on Testing until every step above has been done in game and the PP has read a clean journal. Then comes the Stable go.

## Rollback

- Rolling the Testing feed back to 0.0.120 brings back the refused Hunt uploads after an update: 0.0.120 sends bills kept from older versions again. Roll back only with Hunt uploads off, or accept that Hunt uploads are refused until those bills leave local retention.
