# Gillions Game Sync 0.0.120 (Testing)

## What's new

- The plugin installer shows an **Open** button beside Settings for Game Sync.
- Less stutter when the plugin loads: its code is prepared on a background thread. One "Game Sync first frame" line in dalamud.log says how long the first frame took and what took the time.
- dalamud.log no longer gets one "Native collection" line per frame while a scan waits. Each collection writes one summary line.
- If one feature keeps failing, only that feature pauses for the session, and everything else keeps syncing. dalamud.log and the health dot say which one, and a plugin reload or update tries again. The same happens when Gillions says this version can't send one kind of upload.
- Features that run often are timed. If they get slow, the less urgent ones run every other frame until they are fast again. Settings > Advanced > Frame time shows the slowest ones.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.119.
- The Site's TEST server must admit this version on 2026.11.25 first.
- In-game TEST check, through the PP: one step per changed function. Testing plugin, paired, Hunts on.

**To cut Gillions off for a test drop** (this blocks only the game's traffic to Gillions; run in admin PowerShell):

- Block: `New-NetFirewallRule -DisplayName GillionsDropTest -Direction Outbound -Action Block -Program "C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe" -RemoteAddress (Resolve-DnsName test.gillions.app -Type A).IPAddress`
- Unblock: `Remove-NetFirewallRule -DisplayName GillionsDropTest`
- Why `-Program`: test.gillions.app is a shared proxy address that other Gillions services on this PC use too. A rule on the address alone cuts them all; this rule cuts only the game.
- Change the path if the game is installed somewhere else. Remove the rule when the test is done, and always before any publish or push.

1. **Open button.** Open the plugin installer (`/xlplugins`), Installed plugins, Gillions Game Sync Testing. An "Open" button sits beside "Settings". Click it: the Game Sync main window opens (not Settings).
2. **First frame.** Load the plugin (or restart the game) and log in. dalamud.log has one "Game Sync pre-JIT:" line ("0 failed"), one "Game Sync first frame:" line and, after login, one "Game Sync first character frame:" line. Send the PP those lines and any `[HITCH]` line that names Gillions.
3. **One collection line.** After login, dalamud.log has "Native collection [character]: N ticks, ... ms total, max ... ms on framework thread." once per collection, not one line per frame.
4. **Frame time.** After a minute logged in, Settings > Advanced > Frame time (p95, last minute) lists up to 8 features and "All features (per frame)". Send the PP a screenshot.
5. **Nothing paused in normal play.** Play for 10 minutes with Hunts on. The health dot stays green, and dalamud.log has no "paused for this session" line.
6. **Short drop still recovers.** Block Gillions with the rule above, kill a mark, wait 30 s, then unblock. The kill reaches the site within about a minute, and nothing asks for consent again. Remove the rule.
7. **Export sync log.** Settings > Advanced > Export sync log, and send the zip to the PP. It should have no "paused" lines, and no "dropped" lines other than permission ones.

- A feature pausing after repeated errors, and the Gillions "can't send it" refusal, cannot be triggered by hand. They are covered by the synthetic suite (FeatureIsolationTests F1-F7, X1-X2, R1-R6, A1, J1-J2) and its mutation check.
- Version stamps in Gillions' upload receipts (design point 2) are not in this release; they wait for the Site change.
- The release stays on Testing until every step above has been done in game and the PP has read a clean journal. Then comes the Stable go.
