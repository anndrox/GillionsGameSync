# Changelog

## 1.0.31.28 (Stable candidate)

Game Sync takes the time from Gillions, so a wrong PC clock no longer matters, and achievements go out without "Sync now". See the [release notes](releases/v1.0.31.28.md).

## 1.0.31.27 (Stable candidate)

Scrips, Bicolor Gemstones, society currencies and more are sent, the saddlebag no longer shows as empty after a login, teleports and single market board pieces are named in the gil history, unlocks and quests go out within seconds, and a window shows what's new after an update. See the [release notes](releases/v1.0.31.27.md).

## 1.0.31.26 (Stable candidate)

Hunts, FATEs, Travel and Submarines work again with Dalamud 15.0.5.0. See the [release notes](releases/v1.0.31.26.md).

## 1.0.31.25 (Stable candidate)

Automatic sync that was stuck off can be turned back on, once an account is active again the window says to press Sync now, a wrong pairing code no longer disconnects you, the release holds the license notices and credits for the hunt spawn points, and 25 hunt targets take fewer suggested spots from Console Games Wiki. See the [release notes](releases/v1.0.31.25.md).

## 1.0.31.24 (Stable candidate)

A Hunts fix: the flag marks the spawn area nearest you, the same one gillions.app shows, and it moves when the route moves on. See the [release notes](releases/v1.0.31.24.md).

## 1.0.31.23 (Stable candidate)

Everything Testing has had since 0.0.122, including Dalamud 15.0.4.3 support: one Gillions window, Hunts routing in game, Grand Company missions, watched FATE alerts and the glamour dresser. Appearance and desynthesis sharing, and the site's part of Hunt routing, arrive when Gillions turns them on for Stable. See the [release notes](releases/v1.0.31.23.md).

## 1.0.31.21 (Stable candidate)

Smoother load, cheaper presence, a failing feature pauses alone, frame budgets, and Hunt uploads that keep working after an update. See the [release notes](releases/v1.0.31.21.md).

## 1.0.31.20 (Stable candidate)

Hunt kills reach Gillions straight after login and catch up on their own after a connection drop, with a sync health dot and a sync log you can export. See the [release notes](releases/v1.0.31.20.md).

## 1.0.31.19 (Stable candidate)

Game Sync works with the 2026.11.25 game update: Hunts, Travel, FATEs and submarines read the game again. See the [release notes](releases/v1.0.31.19.md).

## 1.0.31.18 (Stable candidate)

The Connected line in the Game Sync window now shows whether Gillions is actually hearing from Game Sync, and says when you are logged out. See the [release notes](releases/v1.0.31.18.md).

## 1.0.31.17 (Stable candidate)

Gillions can put a flag on your map when you choose a place on the site, including an ordinary hunt mark at its area centre. See the [release notes](releases/v1.0.31.17.md).

## 1.0.31.16 (Stable candidate)

A Hunt bill you pick up again with the same order number starts from its own count once Key Items shows the old one ended. The October 2026 game builds are no longer listed. See the [release notes](releases/v1.0.31.16.md).

## 1.0.31.15 (Stable candidate)

Hunt Progress puts the mark you are hunting at the top and fits each mark on one line. See the [release notes](releases/v1.0.31.15.md).

## 1.0.31.14 (Stable candidate)

Aligns Hunt and Travel uploads with Site validation, verifies every authenticated destination, encrypts device credentials per Windows user, and revokes the device on Disconnect.

**Rolling back to Stable 1.0.31.13 leaves every migrated player unpaired.** See the [release notes](releases/v1.0.31.14.md).

## 1.0.31.13 (Stable candidate)

Hunt bills, Hunt routing, and FATEs work again on the November game build with Dalamud 15.0.4.1.

See the [release notes](releases/v1.0.31.13.md).

## 1.0.31.12 (Stable candidate)

Retainer listings stay current. When you open a retainer's market listings and nothing has changed, Game Sync now tells Gillions it read them again, so the Retainers and Retainer Listings pages show them as seen now instead of when they last changed.

See the [release notes](releases/v1.0.31.12.md).

## 1.0.31.11 (Stable candidate)

Collections now update list by list. If one list isn't ready yet, the others still update, and Game Sync names the one it left out; before this, one list that wasn't ready stopped the whole Collections update without saying so. "Sync completed." appears only when every section was sent or was already up to date, and the Game Sync window says which part is not ready or paused. The Advanced tab lists each sync section with its last-sent time and reason, Copy support summary includes those lines, and /xllog gets one line per section. Achievements that can't be read yet say what to do: open the Achievements window in game, then sync again.

See the [release notes](releases/v1.0.31.11.md).

## 1.0.31.10 (Stable candidate)

Game Sync supports the November game update. Hunt routing can defer a mark while its FATE or B rank is down, and tracked FATEs can announce their start in chat. Appearance shares a complete look with hidden headgear or a sheathed weapon. Settings shows your sharing choices and the result of sharing your location, and the pairing screen shows your saved destination.

See the [release notes](releases/v1.0.31.10.md).

## 0.0.98 (Testing)

- Qualifies Hunt, Travel, FATE, Submarine, Beastmaster and Appearance for the November game build and Dalamud 15.0.4.0. Dashboard stays paused on that runtime.
- Patch-sensitive readers check the loaded runtime versions and revisions before reading. In-game confirmation and any Gillions Site admission are separate.

See the [owner test checklist](releases/testing-0.0.98.md).

## 1.0.31.9 (Stable candidate)

Hunt check-ins, hunt maps and routing location pause while you are in a duty and resume when you leave. Status text no longer says TEST on Stable.

See the [release notes](releases/v1.0.31.9.md).

## 1.0.31.8 (Stable candidate, not published)

- After a terminal Hunt HTTP 400, a changed, accepted Gillions support contract
  can permit one fresh preparation for the same current sample. Unchanged input
  remains stopped after a second rejection. An ignored older permission reply
  preserves the newer permission lease and its support.
- Existing permission, character, freshness and native-source checks still apply.
  No new setup or data collection is introduced. This is a source change only;
  [successor release and admission work](hunt-support-recovery.md) remains.

## 1.0.31.7 (Stable, published 2026-10-28)

- [Published Stable release](https://github.com/anndrox/GillionsGameSync/releases/tag/v1.0.31.7); the immutable asset was verified before the main feed advanced.
- Character-not-linked ordinary uploads wait five minutes after a refusal;
  the local notice names the character. Includes the PR 25 correction that
  an accepted presence does not clear the wait.
- Refused travel uploads wait five minutes, with the PR 22 decision-change gate.
- The regular check-in includes the game version and eight local settings
  from PR 29, without a new capability, permission or consent default.
- Includes PR 24 release tooling and PR 28 contract data. Inventory batching
  already shipped in Stable 1.0.31.6. See [release notes](releases/v1.0.31.7.md).

## 0.0.97 (Testing): settings and game build in the check-in

- The regular check-in to Gillions now includes the game build and the
  plugin's own on/off value for each of its eight Gillions-controlled settings.
  The website can then show "On (from plugin)" for a setting you never chose on
  the website, and clear game-build notices automatically.
- Gillions never treats these values as your website choice or consent, and no
  setting or default changes. Nothing extra is read from the game.
- Updating needs no re-pairing or new permission and adds no new data category
  beyond those settings. No new capability is advertised. Testing keeps its
  existing TEST-only origin. See [Testing 0.0.97](releases/testing-0.0.97.md).

## 0.0.96 (Testing): refused-character back-off

- When Gillions refuses uploads because the character you are playing is not
  linked to your account, Game Sync now waits 5 minutes before uploading
  character data (inventory, currencies, Retainers, Gil and the rest) again
  instead of retrying inventory every 10 seconds (observed on Stable 1.0.31.6:
  141 refused uploads in about 17 minutes; now at most one every 5 minutes).
  Switching character or logging in again retries straight away; after you
  link the character on Gillions, the next attempt (within 5 minutes, or
  Sync now) succeeds. Nothing is lost: changes keep being observed locally and
  upload once the character is linked.
- The one-time chat notice now names the character and says to link it on
  Gillions or play a linked one.

## Release engineering (no release)

- Clean Stable builds are byte-deterministic: the SDK's SourceLink no longer
  embeds the git commit and local checkout path in the PDB, so the same code
  built from a release branch, its merge commit or a folder copy gives the same
  DLL. This also removes the local workspace path from distributed assemblies.
- The Stable asset is published from the reviewed release-PR head before the
  feed change merges, and CI (`scripts/check-stable-feed-asset.ps1`) fails any
  commit whose Stable feed points at an unpublished or mismatched asset.

## 0.0.95 (Testing) — travel refusal back-off

- A travel upload refused by Gillions (for example a game build Gillions has not
  admitted yet) now waits 5 minutes before trying again, instead of retrying at
  every 15-second presence check. That is at most 12 refused attempts an hour
  instead of 240.
- A character change, login, or a real change of the travel decision on Gillions
  retries straight away. A brief presence failure does not. Timeouts and
  redirects keep the usual short retry.
- Travel stays off unless separately consented on Gillions. Nothing else changes.
## Stable 1.0.31.6 — current game build, data protection and clear status

Carries everything proven in Testing 0.0.90 to 0.0.94 to the Stable product
(GillionsGameSync, https://gillions.app):
- 2026.10.16 compatibility, so Hunts no longer show "Update required";
- PR #11 data protection;
- accurate status and named Gillions refusals;
- reliability fixes;
- quieter Retainer uploads;
- grouped inventory uploads.

Updating from 1.0.31.2 keeps the pairing, settings and consent: no re-pairing and
no permission prompt. This was checked with the real serializer.

Published only after Gillions Production admits 1.0.31.6. See
[docs/releases/v1.0.31.6.md](releases/v1.0.31.6.md).

## 0.0.94 (Testing) — inventory burst coalescing

- Inventory uploads during heavy gathering or crafting are grouped. Game Sync
  sends at most one inventory upload per 10 seconds and holds a change for at
  most about 10 seconds (plus any upload already in progress). The website stays
  within about 10 seconds of the game. An upload refused by a loading screen or
  unloaded inventory is retried after 2 s, and a failed one after 10 s.
- Before, each settled change (a median of 6.6 s apart during heavy activity)
  was a full upload of about 41 KB. Replaying the owner's measured upload times
  on TEST, the 10 s window gives about 41% fewer inventory uploads during
  activity, and no change when idle.
- An isolated change still uploads after the usual 1.5 s settle. Sync now is
  unchanged.

## 0.0.93 (Testing) — quieter Retainer uploads

- Retainer data is uploaded when it actually changes, or when venture results
  are pending. Otherwise it is sent only as a freshness refresh every 5 minutes.
  Before, every 30-second roster read refreshed observation times, so the whole
  record (about 40 KB) was re-sent and stored about 120 times an hour with no
  change. Now an unchanged hour sends 12.
- Sync now still uploads immediately. A restart or character change refreshes
  once.
- Site Engineering agreed the 5-minute interval: Gillions has no 30-second
  dependency, and Connected/Offline comes from presence. No Site change is needed.

## 0.0.92 (Testing) — Gillions refusals named, character notices

- A refusal from Gillions is never shown as "Gillions unavailable". The
  connection now says:
  - **Character not linked on Gillions** — the character you're playing isn't
    on your Gillions account;
  - **Paired to a different character** — the device was paired while another
    character was active;
  - **Reconnect required** — the device was paired for a different Game Sync
    product;
  - **Refused by Gillions** — any other refusal.

  "Gillions unavailable" now means only that Gillions couldn't be reached, was
  rate limiting, or had a server error.
- A one-time in-game chat notice explains how to fix the first two: add the
  character in Gillions Preferences (for example from the Lodestone), or pair
  again while playing that character.
- A successful upload no longer hides a refused presence check, and the
  reverse. The refusal code (never the Site's text) is kept in local diagnostics.
- Finishing a reconnect started from Settings returns to Settings, instead of
  opening a second Gillions window.

## 0.0.91 (Testing) — regression audit and accurate status

Includes the native observation integrity changes below.

- Status rows say what is actually wrong. They distinguish an unsupported
  game version, Off, Off on Gillions, Not available on Gillions (the Site has
  not admitted or acknowledged the feature), waiting for data, temporarily
  unavailable and ready. Party Finder no longer always shows Ready. Market no
  longer reports every non-ready case as temporarily unavailable. A Site
  refusal of the FATE source no longer says "Update required".
- Only a request to Gillions can mark Gillions unavailable. Local collection,
  validation and pairing-input failures don't, and authorization or client
  version refusals are shown as such.
- The item-link poll advertises Party Finder native requests only when PF
  links are allowed, so the Site's stricter PF admission cannot refuse item links.
- A Stable presence response without explicit product acceptance keeps its
  permission lease; only Retainer uploads stay off. (Source only; reaches
  Stable users in a future Stable release.)
- Acknowledged uploads no longer force a full configuration save every time.
  A failed save is retried with a backoff instead of every frame. A repeating
  background fault is logged once a minute.
- A Gil flush during a loading screen retries after 2 seconds instead of every
  frame. A failed paired-client hydration is retried.
- Retainer gear and inventory coverage are attributed only to a stably active
  retainer. Retainer gil is ignored until its container is loaded.
- Private Hunt and submarine uploads alternate, so one failing resource cannot
  starve the other. FATE discovery no longer repeats every 10 seconds while you
  are outside a supported area.
- Beastmaster diagnostics (Testing only) stop native reads on runtimes they were
  never qualified on.
- Consent, permissions, payload shapes, endpoints and the native compatibility
  of Hunt, Submarine, Travel and FATE are unchanged.

## Native observation integrity (merged after 0.0.90)

- Never send unavailable native data as an empty or zero result. Inventory,
  currencies and character are withheld until their native sources are loaded,
  and the Site keeps its last value. Withheld resources are named after a
  manual sync.
- Carry each owned character's last loaded saddlebag contents while they are
  unopened, so an unopened saddlebag no longer deletes items on the Site. The
  inventory payload gains additive observed/carried/unobserved location lists.
- Ignore the gil balance until the Currency container is loaded, so login can
  no longer produce a phantom full-balance ledger income.
- Attribute retainer bags and listings only to a retainer that has been
  stably active for 1.5 s; resident pages from a previous retainer are ignored.
- Retry an unavailable armoire catalog instead of caching it empty.
- A sync that cannot start (already running, no character, loading screen)
  no longer reports Gillions as unavailable.
- Manual sync collects one resource per framework tick. Freshness-only
  configuration saves (measured about 19 ms for a 1.5 MB config) now happen at
  most every 5 minutes instead of every 30 seconds.
- Hunt, submarine, FATE, travel, consent and native compatibility are unchanged.

## 0.0.90 (published Testing) / prepared Public1.0.31.6 (unpublished) — 7.57 hotfix compatibility

- Move every native build check into one per-collector table
  (`NativeCompatibility.cs`); qualifying one collector never admits another.
- Qualify Hunt, submarine and travel reads and the FATE source match for game
  2026.10.16 with Dalamud 15.0.3.9 (ClientStructs 7.57.0.9414) after source and
  shipped-binary layout comparison. Dashboard stays September-only; 15.0.3.8 is
  not admitted. Owner in-game test: Hunt Progress accepted on this runtime.
  Submarine reads are source qualified but not physically tested; FATE collection
  and travel await Site admission and were not exercised.
- CI pins the Dalamud 15.0.3.9 release archive, inspects per-collector layout
  fingerprints, re-proves the recorded 15.0.3.6/15.0.3.7 layouts and also runs on
  `codex/**` pushes (the obsolete `feature/venture-planner` trigger is removed).
- Supersedes the unpublished 1.0.31.5/0.0.89 candidates. Consent, Site authority,
  payloads and cadences are unchanged; FATE, Hunt coverage and travel uploads
  still need Site admission of the hotfix tuple.

### Collectible observation readiness

- Withhold the whole Collectibles snapshot while native definitions, character
  unlock state or BannerCondition EXD rows are unavailable. Retry missing catalogs
  on later ordinary syncs; never cache unavailable definitions as owned-empty.
- Preserve complete-empty ownership after a successful full read, separate
  BannerCondition kit IDs from BannerFrame element IDs, and reread ownership for
  every capture. Existing payloads, permissions and publication feeds are unchanged.

## 0.0.89 / prepared Public1.0.31.5 — October compatibility

- Add exact October Hunt/FATE source qualifications after maintained layout/API
  comparison and actual installed managed ABI checks; mixed/future sources stay blocked.
- Preserve Hunt final-completion and coverage, FATE world/instance/episode/freshness,
  consent, cadence, retention, Market/PF and ordinary inventory behavior.
- Keep unrelated personal readers on their existing safety matrix.
- Consolidate accepted window/input/reconnect/Hunt-status corrections and bounded
  private-safe diagnostics. No new contribution scope or gameplay writes.
- Testing uses its established TEST-only channel. October Hunts need qualified Site
  references; FATE89 needs exact source/reference admission. Physical acceptance and
  Public31.5 production admission/publication remain held.

## 1.0.31.4 — frozen regression diagnostic (unpublished)

- Added bounded failure stage/status/method context without credentials or payloads.
- Identified a Site SQL inventory error, repaired separately by Site Operations.
- This diagnostic did not qualify the October game/SDK tuple.

## 0.0.88 - Dedicated public Testing channel

- Publish the existing separate Testing product through a distribution-only
  GitHub repository and standard Dalamud custom feed; keep one source repository.
- Carry the accepted Public1.0.31.3 window/reconnect/Hunt-status corrections.
- Fence all Testing requests to exact HTTPS TEST; preserve but inactivate old
  Testing production pairings, with no Public configuration change.
- Keep one Game Sync copy enabled at a time. FATE88 exact Site admission remains
  unavailable; offline UI testing needs no pairing or contribution permission.

## 1.0.31.3 - Prepared Public window/status correction (unpublished)

- Make Main, Settings and Pairing manually resizable with readable defaults,
  minimum widths and standard scrolling; preserve existing window identities.
- Distinguish saved-connection Reconnect instructions from first-run onboarding.
- Replace misleading fresh empty-area Hunt “updating” text with an explicit
  observed-area/coverage qualification. Stale and unavailable data stay unknown.
- Collection, permissions, transport, contribution and map behavior are unchanged.
- Use a distinguishable Public successor identity; the published 1.0.31.2
  package remains unchanged. Exact Site admission and physical FFXIV validation
  are required before release. No update feed has advanced.

## Unpublished Public 1.0.31 candidate freeze (not a release)

- Promote the accepted Testing functionality into the actual public product,
  preserving the frozen public UI and its recommendation ledger.
- Use actual public product/version identity for authenticated capability
  negotiation; optional shared-TEST transports await exact Site admission.
- Preserve legacy OFF preferences, fresh explicit Site decisions, lease expiry,
  independent ordinary sync and automatic bounded FATE lifecycle.
- Keep research commands, raw exports and Testing diagnostics out of Public.
- Validate upgrade from the immutable Stable 1.0.30 DLL without re-pairing or
  deleting configuration. Stable publication, feeds and main remain held.

## Unpublished final Public 1.0.31 UI recheck (not a release)

- Strengthen only the shallow pairing header with a two-line Gillions identity
  and one approved right-aligned coin/Aetheryte accent.
- Use player-language browser-destination copy; keep repair-origin disclosure,
  navigation and origin validation unchanged.
- Quiet redundant Main values only when all four share the same global outage;
  retain independent feature failures and the underlying health model.
- Separate and relabel Disconnect Game Sync; use Data provided by with a compact
  clickable xivpf.com button. Existing actions/destinations are unchanged.
- Preserve the complete recommendation ledger and all explicit deferral triggers.
  No publication, main/Site/production changes or new functional behavior.

## Unpublished public UI polish (not a release)

- Use shallow, scale-aware Gillions coin/Aetheryte headers for pairing, main and
  the Settings shell; no decorative Hunt Progress header or new artwork.
- Emphasize Connected to Gillions, align existing feature-health rows, and group
  existing Advanced support details. Actions, permissions and collectors are unchanged.
- Keep the existing pairing-code label visible in narrow windows without changing
  field identity, password masking or pairing behavior.
- Preserve the complete UX recommendation ledger in `docs/public-ui-polish.md`,
  including explicit current-target and opacity deferrals.
- Published Testing 0.0.87, Stable, feeds, tags and main are untouched.

## 0.0.87 - Unpublished permission reconciliation and public UX

- Compact main/pairing windows, tabbed Settings, safe support summary and optional
  display-only Hunt Progress preserve existing sync and read-only behavior.
- Hunt Progress can be manually resized and keeps its chosen geometry instead
  of resizing when observations change. Lock position remains independent.
- Separate the Data Provided by label from the clickable xivpf.com provider button.
- Reconcile eight independent Site decisions through authenticated presence:
  legacy local OFF is preserved; fresh explicit Site ON/OFF is authoritative.
  No reset, re-pairing or destructive preference migration.
- Separate explicit PF links from item links and manual Hunt Show from automatic
  map consent. Expired authority fails closed; resumption discards obsolete
  transport copies and requires fresh observations, not pre-consent history.
- Automatically run the existing FATE collector under its separate fresh Site
  policy and exact Testing source admission. The diagnostic command is not activation.
- Testing publication awaits exact-package reviews and real shared-TEST acceptance.

## 0.0.86 - Testing FATE sender

- Wire exact authenticated revision3 discovery and independent default-OFF Site
  FATE policy; no permanent local sharing toggle or change to ordinary permissions.
- Add separate bounded RAM-only upload/retry lanes, immutable batch receipts,
  five-second send floor, ten-second discovery/renewal, expiry and cancellation.
- Preserve HTTP disposition and Retry-After across malformed/stalled bodies,
  delayed framework callbacks and in-flight observation expiry; discovery failures
  retain exponential backoff rather than resetting their counter.
- Keep accepted85 gameplay collection, command polling and all prior resources
  unchanged. Exact Site admission and real intake, renewal, same-occurrence
  progress, privacy, stale/expiry and command responsiveness passed. The same
  reviewed bytes were published without rebuilding; keep the rolling URL.
  No Stable, production, alerts or static UI changes.

## 0.0.85 - Testing local FATE observations

- Add a temporary Advanced/Testing read-only FATE measurement session using typed
  IFateTable/IFate APIs, independently bounded five-second reads and copied scalars.
- Bind the first observed context to its already-settled epoch without a second
  invalidation; steady reads preserve occurrence support and do not re-settle.
- Fence exact installed sources and settled public Overworld world/territory/instance
  context. Retain positive observations only in bounded RAM; no absence, timer or
  progress-based completion claims, private player fields or persistent history.
- Prepare exact schema1 batches, immutable IDs/bodies and fail-closed future policy/
  receipt helpers. No live grants or contribution sender until Site defines exact
  admission discovery. No default-ON sharing, gameplay writes, alerts or static UI changes.
- Preserve84 and all prior capabilities. Publish the unchanged reviewed package
  after real-client positive/cost and command-responsiveness acceptance; remote
  FATE transport remains dormant pending exact Site discovery and follow-up wiring.

## 0.0.84 - Testing Hunt coverage refresh margin

- Schedule acknowledged coverage renewal six seconds from the original observation,
  with UTC/monotonic agreement and a newer RAM sample. Bypass only the routine
  five-second personal tick; retain private single-flight, backoff and consent.
- Never reissue an ACKed unchanged observation under a new nonce. Preserve exact
  immutable retries, source/session freshness and the 15-second Site contract.
- Add numeric local stage durations to existing opt-in diagnostics, with unchanged
  capacity and no identity/payload/credential data. Keep three-second native reads,
  80 final completion,82 commands, V1/V2 and all unrelated resources unchanged.

## 0.0.83 - Testing Hunt bill item coverage

- Complete loaded Key Items snapshots report explicit absent_confirmed,
  present_unresolved or unavailable for all22 catalog bill types. Exact order,
  acquisition/reset and completion remain unsupported by this coverage.
- Keep latest coverage/preparation in RAM, invalidate on transitions/OFF/expiry,
  and preserve historical positive progress unchanged. No new game requests or
  increased observation cadence.
- Negotiate hunt_bills_v2 on the existing authenticated private TEST path and
  existing Hunt permission. Older Site retains unchanged positive-only v1 sync;
  new coverage cannot upload until Site explicitly admits its exact contract.
- Preserve accepted80 final completion,82 command responsiveness, V1/V2 maps,
  item/PF links, Market, Submarines, Dashboard/travel and Stable separation.

## 0.0.80 - Testing supported Hunt progress events

- Compare installed SDK raw/accessor counters and expose bounded numeric stage
  diagnostics. Disagreements and unavailable reads fail closed.
- Bind typed LogMessage4411 NPC/count/required parameters to one recent exact
  character/session bill/order/target and recheck native order before retention.
  No chat text, entity identifiers, packet hooks or completion-by-absence.
- Preserve positive same-order progress against stale counter regression, including
  reload. Repeated same-order reset is unverified, not inferred from lower counts.
- Keep three-second reads, prompt changed personal uploads, eligible Sync now,
  immutable nonce/retry/permissions and all79 capabilities. Map diagnostics identify
  new one-time Site target/candidate revisions; explicit manual Show remains valid.
- Live final capture remains an owner retest, not a fixture-based success claim.

## 0.0.79 - Testing Hunt final-kill progression and prompt sync

- Three-second bounded local Hunt reads; retained semantic changes immediately
  make personal uploads eligible, preserving failure backoff and immutable retries.
- Sync now refreshes eligible Hunt data and prompts independently enabled personal
  resources; ordinary sync remains independent. No permission/capability bypass.
- A same-session, same-order final counter transition can survive item/flag removal
  within six seconds of positive corroboration. All explicit counters must equal
  requirements; disappearance, partial/malformed/stale data never imply completion.
- Suppress Hunt timestamp/observation-ID-only upload successors. Bound private
  headers/receipt flight to30s; diagnostics distinguish raw/retained/prepared/receipt.
- Preserve all78 capabilities, Stable/main/Site/production and prior releases.

## 0.0.78 - Testing automatic Hunt map guidance

- Separate default-OFF Site-to-game Hunt map consent, independent of location
  sharing, Hunt uploads and item/PF links. Use the existing five-second request loop.
- Exact authenticated TEST hunt_map/native_hunt_map_v1 claim/consume contract;
  server current-revision check immediately before supported public map presentation.
- Finite whole-turn/body deadlines and claim-expiry cancellation prevent stalled
  responses from holding the shared item/PF request loop; uncertain consumes never retry.
- Single-use requests, manual same-target retry, explicit FATE/unknown availability,
  reference areas not sightings. Site v1 selects candidate 0; no alternative cycling.
- No remote teleport, movement, targeting, game requests, TLS bypass or new history.
  Preserve all77 capabilities, Stable and immutable releases/rolling feed URL.

## 0.0.77 - Testing private ephemeral Hunt travel transport

- Activate the accepted authenticated HTTPS shared TEST travel-context-v1 only
  with separate default-OFF location consent and the independent server travel grant.
- One immutable RAM-only nonce/payload,45s expiry; >=15s admission/backoff,
  Retry-After for429/503, exact receipts. Lifecycle/OFF cancels travel independently.
- Preserve cached teleport quotes/null final cost/UNKNOWN usability; no history,
  error-body/coordinate logging, redirects, TLS bypass, gameplay actions or new collection.
- Preserve all76 capabilities, immutable releases, and the original rolling URL.

## 0.0.76 - Testing private ephemeral Hunt travel context

- Separate OFF-by-default location consent; rounded current map-space facts
  and naturally visible public teleport cache, RAM/latest-only,15s cadence/45s TTL.
- Positive attunement and Home/free/favored evidence only; cached list Gil is
  diagnostic, final charged prices and current action usability remain unsupported.
- No travel uploads until Site agrees an exact short-lived private intake contract.
  No movement history, housing details, game requests/actions or radar.
- Preserve all75 capabilities and handoffs. Publish Testing only, same rolling URL.

## 0.0.75 - Testing Party Finder origin and native website links

- Testing PF contributions use the approved authenticated secure TEST session,
  not production; explicit pairing permission and local opt-in remain required.
- Reuse item-link polling/one-time consume for a strictly validated, separately
  OFF-by-default PF action. Supported native chat links require a final game click;
  no join/apply, internal invocation or simulated input. Dormant until Site agrees
  the exact request contract and connects its page to current contributed listings.
- Existing item links and Hunt/Submarine/Dashboard/Custom Delivery/Beastmaster/
  Market/ordinary-sync behavior are preserved. Stable transport is unchanged.
- Standard attribution: Data provided by xivpf.com; keep its clickable source link.
- Record a separate production Submarine beta handoff: lack of owner FC access is
  not a blocker, but production intake/kill switch/Stable/privacy gates still apply.

## 0.0.74 - Testing private Hunt/submarine HTTPS transport

- Add separate OFF-by-default Hunt/Submarine personal-sync switches; local retention consent remains independent. Existing configurations/pairings are not silently promoted, and new pairing resets local upload permissions.
- Require exact approved shared TEST HTTPS origin, explicit server Testing pairing permission and personal-observations-v1 presence acknowledgment. Reuse authenticated sync envelopes, immutable nonces and receipts; no new endpoint/auth or production intake.
- Bound prepared private snapshots to 16 owner/resource entries and 1,152 KiB, preserving unacknowledged content across failure/reload without eviction. Terminal errors fail closed; transient failures back off. Ordinary sync, Market preference and other features remain independent.
- Submarine transport uses a fresh current-character workshop batch, not unidentified historical snapshots. Correct numeric sector arrays in the private export; persisted voyage history/schema is unchanged.
- Dashboard facts remain local-only pending an exact Site intake contract. Shared TEST fixture acceptance is not live Hunt/FC validation.

## 0.0.73 - Testing selected Custom Delivery counter correction

- Stop interpreting AgentSatisfactionSupply.NpcData.RemainingAllowances as an independently verified per-client residual. Its exact semantics are unsupported; no clamp/minimum or bypass is used.
- Match the selected ENpcResident to one SatisfactionNpc row, use its bounded RowId-minus-one manager array entry, and require usage/rank/satisfaction agreement with the active initialized agent before admitting client detail.
- Client remaining is explicitly capacity minus corroborated weekly usage, not deliverability when the global allowance is exhausted. Global allowance collection, schema, consent, cadence, persistence and other features are unchanged.
- Owner-approved Testing publication uses the exact validated prepared package, without rebuilding. The unchanged rolling repository URL now advertises73; versioned72 is preserved. No new delivery or live-success claim.

## 0.0.72 - Testing Timers lookup, Custom Delivery diagnostics and Doman

- Preserve valid global allowances when selected-client detail fails validation; independently reject malformed facts without clearing retained client history.
- Persistent session-local Custom Delivery read/rejection reason and attempt time in the facts window and aggregate diagnostics. No identifiers, counters, exception text, extra polling, upload or relaxed native load gates.
- Correct Timers addon lookup/lifecycle name to ContentsInfo with active AgentContentsTimer ownership. Restores the existing allowance/map/squadron source group; source labels corrected without changing retained fields.
- Add loaded-state Doman Enclave native donated/allowance/remaining and accepting-donations flag. Native reset unavailable; no inferred completion. Eight fair bounded source groups, still one group per five seconds.
- Ameliance live report remains unresolved pending the new gate diagnostics; no claim of successful live capture. Other Testing features and Stable remain unchanged.

## 0.0.71 - Testing private daily / weekly native facts

- Separate default-OFF bounded local facts view/private export; no new uploads or Dashboard task/layout configuration.
- Catalog-driven roulette reward flags, initialized selected Custom Delivery counts/satisfaction/rank, loaded Challenge Log completion, weekly-earned tomestones, held Wondrous Tails, natural Timers allowances/expected times and loaded weekly PvP counters.
- Exact game/SDK fail-closed gates, explicit unknown/stale/cache/reset limitations, character isolation, bounded latest-only persistence and overflow without eviction. Unsupported Doman, weekly loot, Fashion, Carnivale and other facts remain manual-only.
- Published to the existing fixed Testing feed after owner acceptance of Hunt testing. Stable, PF/Beastmaster/Market/Hunts/Submarines and ordinary sync remain unchanged. New facts remain local-only and live-unverified.

## 0.0.70 - Testing Hunt target names

- Show each retained Hunt target on its own wrapped line with its localized BNpcName catalog name and observed/required kill counts; retain numeric IDs for diagnostics.
- Resolve static labels when publishing the five-second view, never on each UI frame. Bound the label cache to 512 entries and fall back explicitly when names are unavailable.
- Display-only correction: no retained/export schema change, new collection, upload, consent change, game action or server effect. Existing Testing JSON URL advances to the successor; Stable unchanged.

## 0.0.69 - Testing Hunt cache collection correction

- Remove the insufficient case/expansion-specific bill-window dependency. Observe naturally loaded bill caches every five seconds on the existing framework loop; no opening bills or logout required when corroborated data is loaded.
- Require loaded Key Items containing the matching bill-type item, loaded player, no zoning and the existing exact game/SDK gate. Keep current order/cache ownership explicitly unverified; unavailable never erases retained data.
- Add nullable per-observation source evidence without relabelling older history. Diagnostics expose attempts, last UTC attempt and versions instead of silently waiting.
- Preserve separate opt-in, retention bounds, market/PF/Beastmaster/submarine and ordinary sync. Testing update uses the existing fixed URL; no Stable/server change or Hunt upload.

## 0.0.68 - Testing local Hunt Bills and private submarine observations

- Advance the existing v0.0.64-testing JSON URL as the rolling Testing update feed. Testers keep their repository entry; it now advertises/downloads 0.0.68.0. Future authorized Testing publications advance this same pointer. No binary or Stable behavior changes.
- Add a separate default-OFF, event-only Hunt Bill cache reader with bounded local retention and explicit PRIVATE export. Targets/counters come from the SDK and local Lumina catalogs, not sightings or spawn scans. Acceptance/cache ownership/reset remain unverified; cleared flags never fabricate empty state.
- Extend existing submarine retention with private workshop scoping and positive-only unlocked/explored sector evidence during naturally opened planning interfaces. Keep expected return separate from observed completion and current/planned routes separate from voyage history. No full unlock-set claim.
- Fail these two native experiments closed outside the inspected game/SDK pair. Keep prior observations, opt-outs, bounded storage and ordinary sync; never open UIs, request game data or act on voyages.
- Private copies warn about names/scope/activity and are separate from sanitized community voyage exports. No Hunt/submarine HTTP upload or server contract activation is introduced.
- Preserve published 0.0.66/0.0.67, Party Finder, Beastmaster, market contribution defaults and previous performance work. Stable remains unchanged. See the 0.0.68 checklist and bounded Site handoff.

## 0.0.67 - Testing passive Gillions market contribution candidate

- Continue the published 0.0.66 Testing ancestry, preserving Party Finder, local Beastmaster, performance corrections and submarine retention. Stable unchanged.
- Add an independent default-ON "Contribute observed market data to Gillions" setting. Existing configurations receive that default; saved opt-out persists and stops new sends, clears transient work and leaves ordinary sync available.
- Observe only supported Dalamud listing/history receive events. Keep packet listings explicitly partial, current-world context explicit, and actual sale timestamps separate from observation/server receipt time. Empty/unavailable data never clears a market.
- Exclude buyer/retainer/artisan/player identifiers and names; retain only market listing IDs, item/world, numeric prices/quantities/HQ/location and raw recent-sale facts. Existing paired transport remains authenticated, not anonymous to the server.
- Prepare versioned intake behind exact server compatibility acknowledgment; no endpoint deployment, production traffic, Universalis uploader/preference access, automated searches or crawler.
- Bound transient queues/retries/rate/body/response sizes; serialize and start HTTP on a worker. No market journal or persistent payloads.
- Correct compatible-intake readiness status and preserve later upload outcomes across unchanged refreshes. Make common listing/history validation structurally explicit and cover malformed history events. Disable cookies as well as redirects on contribution transport.
- Qualify market OFF/denial persistence: unsupported older-binary configuration saves can erase these fields; re-check the setting before browsing after such a downgrade.
- Candidate/build/fixtures are not publication, installed-game collection or server cache validation. See Testing67 notes and the Site contract handoff.

## 0.0.66 - Testing local submarine voyage retention

- Add separate off-by-default local retention of naturally loaded workshop/voyage observations; no polling, game actions, requests or third-party plugin dependency.
- Preserve bounded voyage anchors and observed results across ordinary plugin configuration saves/reloads. Separate current/planned routes, expected returns, producing-time versus result-time builds, and linked versus unlinked results; departure stays unavailable.
- Retain verified per-sector rewards/HQ/experience/unlock observations or explicitly limited voyage-level rewards, with duplicate/conflict rules and no later-build substitution.
- Require a second off-by-default community-preparation opt-in plus explicit sanitized export. No server endpoint or automatic sharing; names, scoped local identities, FC/account/reporter identifiers and credentials are excluded.
- Bound this component to 400 records/32 current snapshots below 4 MiB, preserving admitted history and reporting overflow without eviction. Existing ordinary sync, Party Finder and Beastmaster behavior remains.
- Managed/actual-serializer validation does not claim successful in-game collection. See Testing66 checks and the local export draft.

## 0.0.65 - authenticated testing Party Finder intake

- Testing contribution now uses the fixed Gillions HTTPS v1 receiver with a current paired-device credential. Stable direct-xivpf behavior is unchanged.
- Require explicit site-side Testing/Party Finder permission and a new local opt-in; legacy third-party contribution consent is not transferred.
- Bound requests to 100 listings and 256 KiB, validate exact acknowledgement identities/statuses, preserve observation timestamps on retries, and discard stale or expired observations.
- Stop permission failures until a fresh pairing; honor server retry delays with jitter and a rolling six-request ceiling. Logout, re-pair, character changes, opt-out and disposal cancel and clear old-session observations.
- Keep serialization and HTTP startup off the game thread. Diagnostics disclose aggregate results only. Beastmaster remains local-only; no new game queries, map flags or Hunt features.

## Earlier 0.0.64 preparation - HTTPS main-site testing

- The owner selected the main HTTPS site for ordinary testing-client synchronization. The existing published `0.0.64` package already supports this; no successor is needed to pair with the main site.
- Withdraw the unpublished private-HTTP pairing exception and its transport override. Both products remain HTTPS-only and preserve their established pairing and transport behavior.
- Add actual-product HTTPS acceptance and HTTP refusal checks. In `0.0.64`, Party Finder retained its separate loopback-only testing endpoint; `0.0.65` supersedes that recipient with authenticated Gillions HTTPS. Beastmaster results remain local-only.

## 0.0.64 - combined testing performance update

- Refresh the visible settings view four times per second instead of every frame; queued settings changes and session resets remain eligible for an immediate refresh.
- Move Party Finder batch sorting, JSON serialization and HTTP startup to a worker while preserving existing batching, retry, cancellation and request limits.
- Reuse the static Armoire catalog projection and skip JSON header serialization for empty pending-record queues.
- Include framework-thread collection duration in local diagnostic recording. These changes have synthetic validation; live-game FPS and frame-time improvement still require in-game testing.
- Retain the opt-in local Beastmaster ownership view and loopback-only XIVPF contribution integration from testing `0.0.63`. Publish this successor under the same testing product identity with a new manual repository JSON.

## 0.0.63 - combined testing candidate

- Add an opt-in, local-only Beastmaster ownership view to the existing testing plugin. Sampling defaults off; results are not persisted or uploaded. Stable behavior is unchanged. See [testing instructions](beastmaster-local-test.md).
- Add the separate, off-by-default XIVPF Party Finder contribution path with direct loopback-only testing traffic, exact public-listing payloads, bounded batching/retries and redirect refusal.
- Provide a GitHub-hosted testing repository JSON and immutable prerelease package for manual Dalamud installation without changing the existing Gillions testing feed.

- Replaces the published `0.0.62` testing baseline with current Game Sync behavior, including one-time legacy re-pairing, preserved inactive history, bounded pending storage and retired AutoRetainer control. See [replacement notes](releases/testing-0.0.63.md).

## 1.0.30 - 2026-09-08

- Remove venture-plan delivery, apply/restore controls and AutoRetainer discovery/read/write IPC from both products. Retain native observations, inventory, listings and venture results under the existing account/product gates.
- Require one-time pairing for older unbound credentials. Bind new credentials to their issuing HTTPS origin and keep new data in pairing-generation/character partitions. Preserve unverified legacy queues, maps and opaque planner history as inactive data.
- Retire only exact sent event versions after validated receipts. Preserve newer venture evidence, unrelated sales and equal-value ambiguity. Validate all Gil events before sending batches of at most 200, omitting absent numeric fields.
- Cancel affected work on character, pairing, consent and lifetime changes; apply mutable state changes on the framework thread. Bound response reads to 64 KiB/depth 16 and replace remote error echoes with local messages.
- Share a 10,000-record/8 MiB pending-data budget across new generations and characters. Preserve admitted evidence, report a coverage gap at capacity and restart from a fresh balance baseline after acknowledged drainage. Re-pairing does not reset storage.
- Separate Retainer upload deadlines from ordinary rotation, distinguish semantic changes from freshness, coalesce saves and deduplicate unchanged result views. Keep the two-second Gil fallback and 750 ms dirty handling.
- Gate system-log/chat evidence before extraction, bound transient matching buffers and remove unused machine identifiers from enrollment.
- Simplify the opening window around pairing and sync controls. Keep material warnings visible; defer technical history, status and diagnostic work until expanded.
- Verify both actual product configuration serializers, ownership/re-pair/coverage-gap persistence, opaque scalar timestamp preservation and synthetic request, queue, timing, response and UI-state boundaries. Local checks do not establish live-game or rendered visual acceptance.

- Added an off-by-default Party Finder contribution setting that sends only public listings directly to xivpf.com, never through Gillions.
- Match the Remote Party Finder `UploadableListing` byte and numeric contract, deduplicate identities, cap memory-only queued data at 1,000 listings plus one in-flight batch of at most 1,000, and clear/cancel unsent work immediately on opt-out.
- Batch contributions ten seconds after the newest listing, retry failures after at least ten seconds, reject redirects, and enforce no more than six attempted direct requests in any rolling minute during one plugin load. Testing builds require the loopback Remote Party Finder server.

## 1.0.29 - 2026-08-26

- Hydrate the selected character and refresh paired presence once after pairing or an ordinary plugin update/reload, without requiring another pairing or enabling recurring automatic sync.
- Expanded opt-in AutoRetainer Venture Plans to 500 executions and added native Restart Plan completion.
- Added exact per-Retainer readiness and Quick Venture apply/read-back verification while preserving capability gates, prior-plan restoration, and older-client safety.
- Publish stable manifests, icons, and immutable release ZIPs through the canonical public GitHub repository.

## 1.0.28 - 2026-08-17

- Send unlocked Tomes of Regional Folklore as stable, deduplicated item IDs in the existing complete Collectibles snapshot for Mining, Botany, and Fishing tracking on Gillions.

## 0.0.62 - 2026-08-17 (testing)

- Validated the stable Regional Folklore tome-ID Collectibles mapping before promotion to stable `1.0.28`.

## 1.0.27 - 2026-08-15

- Fixed prior-plan restoration after a deliberate conflict review so the exact newly acknowledged AutoRetainer state can be used as the retry baseline.
- Preserved fail-closed behavior if AutoRetainer changes again before restoration, plus the original backup, immediate read-back, device ownership, and execution-limit safeguards.

## 1.0.26 - 2026-08-15

- Promoted the live-validated Retainer observation, result acknowledgement, presence, and bounded AutoRetainer plan-delivery implementation to stable.
- Added explicit stable product and contract acceptance: stable Retainer uploads and plan polling remain unavailable unless Gillions acknowledges `GillionsGameSync` contract v1 and the applicable feature set.
- Kept AutoRetainer plan control off by default after upgrading from stable `1.0.25`; observation remains independent and ordinary Game Sync continues when Retainer support or AutoRetainer is unavailable.
- Preserved latest-only delivery, the 24-execution limit, exact acknowledgements, device ownership, compare-and-set conflict refusal/retry, immediate read-back, and complete prior-plan restoration.
- Made local release ZIP creation reproducible so identical candidate contents produce the same SHA-256.

## 0.0.59 - 2026-08-15 (testing)

- Allowed a new deliberate Sync to compare-and-set from the exact AutoRetainer plan hash previously reported in a bounded `local_plan_changed` acknowledgement.
- Preserved fail-closed behavior when AutoRetainer changes again, plus the existing testing-only opt-in, device ownership, 24-execution limit, backup, read-back, and restoration safeguards. Stable `1.0.25` remains unchanged.

## 0.0.58 - 2026-08-14 (testing)

- Corrected AutoRetainer additional-data IPC calls with a data-only mirror of AutoRetainer's complete writable record, avoiding plugin-owned constructor execution across Dalamud load contexts.
- Preserved the existing testing-only opt-in, bounded-plan, backup, compare-and-set, read-back, and restoration safeguards. Stable `1.0.25` remains unchanged.

## 0.0.57 - 2026-08-14 (testing)

- Superseded testing build; its direct runtime-type binding exposed AutoRetainer's load-context conversion incompatibility before any plan was delivered.

## 0.0.56 - 2026-08-14 (testing)

- Added explicit testing-only AutoRetainer planner opt-in and authenticated latest-only Gillions plan polling.
- Added device-pinned ownership, a complete original embedded-plan and `PlanCompleteBehavior` backup, and compare-and-set protection against outside plan changes.
- Added same-framework-update read, bounded write, immediate read-back verification, exact application acknowledgement, and safe original-plan restoration.
- Enforced a maximum of 24 executions and limited Gillions completion behavior to Assign Quick Venture or Do Nothing. Stable `1.0.25` remains read-only and unchanged.

## 0.0.55 - 2026-08-14 (testing)

- Added character-partitioned Retainer roster, profile, gear, venture, inventory-coverage, and optional read-only AutoRetainer cache observations using the approved v1 evidence vocabulary.
- Added testing-only presence and capability negotiation with jittered heartbeats, bounded retry backoff, and character lifecycle invalidation.
- Added durable venture-result identity with separate reward fingerprints and strict exact-event acknowledgement parsing; malformed or unrelated successful responses preserve every pending event.
- Removed the testing runtime paths that could apply or restore AutoRetainer plans. This build performs no AutoRetainer writes and requires the server's testing-only capability gate before uploading Retainer data.

## 1.0.25 - 2026-08-14

- Added bounded, read-only local observation of retainer identity, venture assignment, readiness, loaded gear, and transient result evidence.
- Added adaptive observation around AutoRetainer's short result window using only Dalamud's loaded-plugin notification. Stable does not call AutoRetainer IPC or automate ventures.
- Kept the unsupported `retainer_ventures` upload resource production-gated; this release does not send it to Gillions.

## 1.0.24 - 2026-08-13

- Added authoritative Armoire ownership collection with unloaded-state preservation.
- Sanitized embedded source paths in distributed diagnostics.

Earlier release history is retained in Git. The Gillions stable and testing feeds remain authoritative for distributed versions and artifacts.
