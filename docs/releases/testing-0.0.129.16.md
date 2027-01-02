# Gillions Game Sync 0.0.129.16 (Testing)

Game Sync's own clock, and achievements that go out by themselves. Built on 0.0.129.15 and Stable 1.0.31.27.

## What's changed

- **One clock (Forgejo #1967, #1806).** The plugin no longer uses the PC's clock for anything it reads, sends or waits for. Each presence answer from Gillions names the time, and the plugin sets its own clock to the earliest time that answer allows, so it is never ahead. Between answers it runs on the PC's stopwatch.
- **The first answer.** Nothing with a time is sent before it. Times recorded earlier in the same session move by the measured difference, once. Times an earlier session kept never move; one that lies in the future becomes now. If the PC's clock was ahead, the session starts over once.
- **A clock that changes while playing.** After a change of more than two seconds, or after sleep, the next answer measures again.
- **What a wrong clock did before.** From two seconds ahead, hunt uploads waited and the amber dot showed. More than 30 seconds off either way, the plugin threw away Gillions' own answers, so every permission read as unavailable and sharing stopped.
- **No more notices about the PC's clock.** The amber dot, the notice under Hunts and the README's line are gone. The sync log and the self-check still name the difference, for support.
- **Achievements, the whole list (Forgejo #1968).** It goes out two seconds after the game has loaded it, which the game does when its Achievements window is opened.
- **Achievements, one by one (Forgejo #1968).** An achievement the game announces as earned is kept with its character and sent as `achievements_added`. It is taken off the list only when Gillions has confirmed it.
- **Open Achievements in the game.** A button under Testing diagnostics opens the game's own window, by the same entry its main menu uses. Only on a click, and only on the game and Dalamud versions listed below.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000 with the same Dalamud and ClientStructs versions as 0.0.129.15: 15.0.5.0, 15.0.4.3 and 15.0.4.2.
- New resource: `achievements_added` (contract `achievements_added_v1`): the character's name and world, the contract's name and the achievements' numbers. Sent only to a Gillions whose presence answer names the contract. No other new field; the corrected times are in the fields that were there.
- **The Site's TEST server must run its part of both changes and admit this version (0.0.129.16) first.**
- In-game checks: with the PC's clock a few minutes ahead and behind, a location, a hunt and a retainer arrive with the right time; the Achievements window sends the list; an achievement earned before that window was opened arrives; the button opens the window and does nothing else.

## Known limits

- That the game announces every earned achievement while its list was never loaded has not been seen yet. The sync log's "unlock" lines show it. The whole list brings what was missed.
- An achievement announced right after login, before the character is in the world, or while not connected, is not kept for sending on its own.
- Achievements still waiting to be sent on their own stay behind when the player pairs again. The whole list brings them.
- After a refusal, the Advanced tab keeps "New achievements: skipped" until the character changes, also when a later send was accepted.
- On a PC whose clock was ahead, Gillions still holds a hunt route numbered in the future for up to two minutes after the update. The plugin tries again after 5, 15, 30 and then 60 seconds, so the Hunts page can show the older route for about three minutes, once.
- If Gillions' answer names only whole seconds, a sent time is up to a second behind, plus the time the answer took.
- The other known limits are those of 0.0.129.15.

## Rollback

- 0.0.129.15 uses the PC's clock again and sends achievements only with "Sync now" or its regular turn. Achievements kept for sending are then ignored; the whole list brings them.
