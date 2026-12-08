# Gillions Game Sync 0.0.126.1 (Testing)

## What's fixed

- **Kills made during an outage are now kept, as 0.0.126 meant them to be.** In 0.0.126 the hold never started. It waited for a local Hunts setting that pairing leaves off, and that the Testing build doesn't show. So during the in-game check, a bill finished and turned in while Gillions was blocked lost its 7 kills.
  - Now the hold depends only on your Hunts sharing at gillions.app being on for this pairing, the same permission that lets the kills upload.
  - The retention box ("Retain naturally loaded Hunt Bill observations locally") doesn't change this. It only decides whether your Hunt bill reads are also saved on your PC across restarts.
  - **Consent change:** when Gillions has a Hunts sharing decision for this pairing (on or off), that decision alone is your consent. Ticking or unticking the retention box, or the older local Hunts setting that Testing doesn't show, no longer restarts it. Before, changing the box during an outage restarted your sharing from the moment contact came back, so kills held or kept during the outage were left out of the upload. Turning Hunts sharing off or on at gillions.app still restarts it: nothing read before you turn it back on is sent. Pairings without such a decision keep the old local rule.
  - Held kills are still dropped, never saved or sent, if Gillions answers with anything else first (sharing off, a refusal or a new grant), or if the pairing or character changes. A restart while offline also loses them.
  - The sync log's "hunt" "queued" lines are written during the outage again.
- **"Behind: Item links" no longer stays after an outage.** Once a connection drop had caught an item-link check, the Game Sync window kept showing "Behind: Item links", with an amber dot, until you restarted or unpaired. Item links were working the whole time; only the marker was stuck. Now the first answer Gillions gives to an item-link check clears it, and the sync log writes its "caught up" line. This has been the case since Testing 0.0.118 and Stable 1.0.31.19.
- **Hunt route flags no longer jump to the middle of the map for some targets.** The community spawn data has some points whose position was unknown; they sit at the map's centre line (X 21.5). The arrival flag uses the spawn point nearest to you, so it could land there, far from where the target lives (for example Fly Agaric and Turali Morbol). Those points are now left out: 183 points across 108 targets, the same rule and the same points as the website's Hunt maps. Every target keeps its other points.
- The first two fixes are not Testing-only: Stable gets them with its next build. The route data is Testing-only.

Everything else is as in 0.0.126 (docs/releases/testing-0.0.126.md).

## Privacy

- Unchanged: nothing is sent while contact is lost, and the Hunt upload has the same shape. Held kills stay in memory on your PC until Gillions confirms the permission.

## Updating

- Use only one Game Sync channel at a time. This Testing update keeps your existing Testing pairing and sharing settings.

## Compatibility and acceptance

- Game build 2026.11.25.0000.0000, Dalamud 15.0.4.2 (`2a7b31cb`, API 15), ClientStructs 7.58.1.9524 (`7a01d7b1`). Unchanged from 0.0.126.
- The Site's TEST server must admit this version (0.0.126.1) first. Nothing else on the Site changes.
- Proven offline:
  - LK4 replays the 0.0.126 in-game check: local Hunts setting off as after pairing, the retention box ticked then unticked, two bills in progress during the outage, one finished and turned in, then contact returns. The upload carries the finished bill's final counts. LK4 fails on 0.0.126.0's code.
  - The recovery harness now starts with the local Hunts setting off, as after pairing; it had it on, which hid the problem.
  - IL1-IL4 replay the item-link marker on the real item-link check and sync code. IL1 and IL3 fail on 0.0.126.0's code.
  - LK5: the box or the hidden setting changed mid-outage, a bill turned in meanwhile: every kill is uploaded at return. LK6: the Site turns Hunts off during the outage: nothing read in the lapse is uploaded, and sharing on again starts afresh. T7b: legacy decisions are unchanged. LK5 fails on 0.0.126.0's code.
  - Route data test S3: no stray map-centre point is left.
  - Contract tests and behavioural mutants. Evidence: build-evidence/plugin-lost-kills-01261-20261207.
- The in-game TEST check comes as a guided script through the PP (handoffs/plugin/test-01261-guide.ps1).

## Rollback

- Rolling the Testing feed back to 0.0.126 brings back the lost outage kills, the stuck "Behind: Item links" marker and the misplaced flags. Nothing needs clearing.
