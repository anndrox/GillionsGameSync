# Releasing

## Dedicated public Testing distribution

Owner-authorized Testing88 uses `anndrox/GillionsGameSync-Testing`, a
distribution-only repository. Source stays here on a reviewed task branch.
Use the maintained Testing package script with RepositoryUrl and
TestingReleaseBaseUrl set to that exact repository; its raw main-backed
`data/GillionsGameSyncTesting.json` is the update pointer. Publish the immutable
versioned Testing prerelease first, anonymously validate its ZIP/manifests/hash,
then advance only that distribution feed. Preserve all older immutable releases
and the historical v0.0.64 rolling feed. Stable source/feed/tag/artifacts remain
unchanged. Follow [Testing88 limits](releases/testing-0.0.88.md), including one
enabled copy and separate TEST-only enrollment. Historical feed instructions
below apply only to the original stream and do not authorize overwriting it now.

### Publish a new Testing release

1. Give Site the exact four-part Testing assembly version and full game build. TEST must deploy that admission before publication. A source change or an admitted older plugin version is insufficient.
2. After review and publication approval, merge at the exact reviewed PR head and check out its merge commit. Use the qualified Dalamud SDK and run the Testing publisher. The release text is the version's own notes file, `docs/releases/notes/<version>.md` (the text the update window shows), plus fixed lines: how to install, the license files in the ZIP, a link to the technical page `docs/releases/testing-<version>.md`, the source commit and the ZIP hash. The publisher refuses a version without its own Testing notes file or technical page, and checks the published text against them (`scripts/testing-release-body.ps1`).

   ```powershell
   ./scripts/publish-testing-github-release.ps1 -Version 0.0.103 -GameBuild 2026.11.03.0000.0000 -ReviewedHead <40-character-PR-head>
   ```

3. The publisher checks live TEST admission before creating the prerelease and again before updating the feed. It verifies the public ZIP and manifest by checksum and checks the canonical Testing feed after the update. Use this script for new Testing publications.

The Site dependency is an anonymous, read-only HTTPS GET on
`https://test.gillions.app/api/game-sync/testing-release-admission` with
`product=GillionsGameSyncTest`, `version` and `gameBuild` query parameters.
TEST must evaluate its deployed exact-version and current-build admission and
return HTTP 200 with `Cache-Control: no-store` and this JSON shape for a confirmed
match.

```json
{
  "ok": true,
  "admitted": true,
  "origin": "https://test.gillions.app",
  "product": "GillionsGameSyncTest",
  "version": "0.0.103.0",
  "currentGameBuild": "2026.11.03.0000.0000"
}
```

The response above illustrates the contract. The publisher stops on denial,
an unavailable endpoint, a redirect, or a mismatch in product, origin, version,
or current game build. The endpoint must derive the current build from Site's
deployed reference.

## Prepared Public 1.0.31.3 successor

Published Stable remains 1.0.31.2. The isolated window/status correction now has
the unused distinguishable Public identity 1.0.31.3; see its
[candidate notes](releases/v1.0.31.3.md). Package preparation alone must not
advance either feed, create a public tag or integrate main. Current exact Site
admission rejects this successor. Preserve its package/source and finish compatible
admission and physical runtime acceptance before requesting publication approval.
Older freeze sections below are historical candidate context, not current
publication status or authority to reuse an old admitted version.

## Public candidate identity immutability

PUBLIC CANDIDATE VERSION IDENTITIES ARE IMMUTABLE FOR ADMISSION.

Once a public candidate version is frozen and later source changes materially,
the old candidate version is burned for exact-admission purposes. Give the
successor a distinguishable existing product/version identity; never reuse the
same product/version for a different source candidate when Site must distinguish
them. Git SHAs and package hashes remain external evidence, not wire attestation.

Public `1.0.31.0` is invalidated for new capability admission (both earlier and
corrected sources). Preserve its evidence, do not publish it, and use the
[identity-only 1.0.31.1 successor](public-1.0.31.1-freeze.md) as the immutable,
fully accepted TEST-bound predecessor. The production-capable successor is
`GillionsGameSync / 1.0.31.2`, based directly on that accepted source. Its only
runtime delta is exact production-origin support alongside exact TEST support;
each captured pairing still selects its own credential and destination. Testing
remains TEST-only. Permission revision/lease, collectors, contracts, dependency
tuple and frozen UI are unchanged (apart from the displayed actual version).
Four-part versions use `scripts/package.ps1 -Channel stable -Version 1.0.31.2` for local preparation;
the existing three-part version normalization is unchanged. Preparation does not
authorize publication, main integration, tags or feed changes.

## Testing87 accepted; public/Stable held

Testing87 is published at its immutable prerelease and the unchanged rolling
Testing URL after applicable exact-package and practical live gates passed.
Only the rolling JSON advanced after the final checks; no rebuild, retag or
immutable-asset replacement occurred. See [Testing87 evidence](releases/testing-0.0.87.md).
Proposed Stable31 remains preliminary/unpublished. The compact UI and local Hunt
Progress do not grant Site policy authority or public capability admission.
Do not run Stable manifest preparation/publication without the separate
[public/Stable gates](public-release-candidate.md). Distinct channel
assemblies/conditional capabilities prevent a byte-identical cross-channel
promotion; each eventual exact artifact requires equivalent acceptance.

## Historical fixed Testing update feed (Testing 0.0.64–0.0.87)

Superseded by the dedicated distribution repository from Testing 0.0.88:
`https://raw.githubusercontent.com/anndrox/GillionsGameSync-Testing/main/data/GillionsGameSyncTesting.json`.
The rolling JSON below is frozen at 0.0.87 and stays resolvable; moving or
redirecting it needs a separate owner-approved migration. The rest of this
section records how it was maintained.

Owner direction established this existing URL as the rolling Testing feed:

`https://github.com/anndrox/GillionsGameSync/releases/download/v0.0.64-testing/GillionsGameSyncTesting.json`

The historical tag in the URL does not pin the advertised version. Authorized
Testing successors replace this JSON with their reviewed manifest, retaining
`GillionsGameSyncTest` identity. ZIP links point to the actual successor version;
do not rename a new binary to pretend it is 0.0.64. No per-release repository-entry
change is required. This explicitly mutable channel pointer is the exception to
the versioned-artifact preservation rule below; Stable is unaffected.

After required review and successor publication, verify the published versioned
manifest, ZIP checksum and embedded identity first. Then use the existing GitHub
tool (replace X.Y.Z with the approved published Testing successor):

```text
gh release upload v0.0.64-testing artifacts/package/testing/X.Y.Z/GillionsGameSyncTesting.json --repo anndrox/GillionsGameSync --clobber
```

Replace only `GillionsGameSyncTesting.json`, not a ZIP or tag. Before replacement,
capture the current feed digest/version. After replacement, anonymously fetch
the exact fixed URL, check the advertised identity/version/all download links,
download its update ZIP and verify reviewed checksum/embedded version. Record
the changed pointer under [Testing feed evidence](../data/releases/testing-update-feed.json).
Publication is incomplete until this existing update URL resolves to the intended
successor. Do not advance it to a prepared/unpublished or unapproved candidate.

## Testing 0.0.66 submarine addition

Use the existing separate GitHub Testing prerelease/manual JSON path, not the
Stable publication script or Stable feed. Preserve previous immutable artifacts.
The addition is local-only and requires independent privacy judgment for the
new retained history/community-export boundary; packaging/review is not live-game
validation or an authenticated submarine server contract. Keep source, package,
schema/examples, consent/overflow/downgrade notes and installed-game limitations
bound in [Testing66 notes](releases/testing-0.0.66.md).

GitHub is the source-history, stable Dalamud manifest, icon, tag, and immutable stable ZIP authority. Gillions infrastructure is not part of the stable distribution chain.

The stable custom-repository URL is:

`https://raw.githubusercontent.com/anndrox/GillionsGameSync/main/data/GillionsGameSync.json`

The branch-backed URL is intentional: `main` is the reviewed stable source line, and the manifest advances with each stable release without asking users to replace their repository URL. Each stable ZIP is an immutable GitHub Release asset named `GillionsGameSync-X.Y.Z.zip` under tag `vX.Y.Z`; its SHA-256 is recorded under `data/releases/`.

## Completion requirement

Changes to the public plugin must reach its canonical public GitHub distribution and update all affected documentation. A task-branch push, local package or source review alone does not deliver an installed update. Keep the version, changelog, README/update instructions, privacy/testing guidance, manifest, checksum and release notes consistent with the reviewed behavior. Record prepared, reviewed, published and installed identities separately.

An owner-requested public release proceeds through the required independent reviews and normal publication steps without a second generic publication question. New authority boundaries still require their specific decisions. Public plugin release authority does not grant private server integration, deployment, database changes, live game actions or testing-feed publication.

## Local package

Create a candidate without publishing:

```powershell
./scripts/package.ps1 -Channel testing -Version 0.0.0
./scripts/package.ps1 -Channel stable -Version 1.0.30
```

Testing `0.0.0` is a local validation identity, not a testing release. The package script validates inputs, builds Release, creates a deterministic three-file ZIP, writes a feed-compatible manifest, and reports the ZIP SHA-256. Stable manifests use GitHub Release and raw-content URLs; testing manifests retain the separate Gillions testing origin. Identical source and dependencies produce identical packaged file contents and archive metadata. Output stays below ignored `artifacts/`. Keep `PathMap` enabled.

## Publication requirements

1. Reconcile current public `main`, tags, releases and feed before selecting an unused version. Preserve immutable existing tags/assets and concurrent changes.
2. Prepare the exact candidate on an isolated release branch. Update the project version, documentation and release notes. A Stable release needs its own update notes (PP 2026-12-26, #1666): `docs/releases/notes/X.Y.Z.W.md`, or `next.md`, with `Channel: Stable` on line 2, written for this release. The update window shows only the notes of its own channel, so Testing notes never open in a Stable build; don't relabel them, write the Stable ones. Run `./scripts/prepare-stable-github-release.ps1 -Version X.Y.Z`; it and `publish-stable-github-release.ps1` first run `scripts/check-stable-notes.ps1`, which refuses a version with no Stable notes of its own, or with two. Then review its stable manifest, immutable URLs, artifact and checksum record.
3. Run `./scripts/verify.ps1` with zero warnings and errors. Inspect the ZIP and scan source/artifacts for private paths or secrets. Bind the exact source, package, feed, checksum, release notes and publication commands for required independent review. Synthetic checks do not establish installed-game compatibility or visual acceptance.
4. After the release gates pass within explicit publication authority, push the reviewed release branch (it carries the source, manifest, icon changes when any, checksum and documentation) but **do not merge it yet**.
5. From a clean checkout of the reviewed release-PR head, run `./scripts/publish-stable-github-release.ps1 -Version X.Y.Z`. It requires the head to be the exact tip of one open same-repository PR into `main` (never a fork), preserves any existing immutable tag/asset, creates a missing tag/release on that exact commit, reproduces the recorded package (builds are byte-deterministic: SourceLink and source-control queries are off) and verifies the release against the feed at that commit. Only then merge the release PR, so the feed on `main` never advertises a missing asset. CI enforces this order: `scripts/check-stable-feed-asset.ps1` fails any commit whose Stable feed points at an unpublished or mismatched asset. The release PR's check therefore fails until the asset is published; re-run it after publishing and merge only when it passes. After the merge, run `./scripts/verify-public-stable-release.ps1 -Version X.Y.Z` against `main`.
6. Apply the [release title and notes format](release-notes-template.md) to the new GitHub Release using `gh release edit vX.Y.Z --repo anndrox/GillionsGameSync --title "Gillions Game Sync X.Y.Z (Stable)" --notes-file <reviewed-notes-file>`. Include the recorded package SHA-256 in that release body.
7. Confirm that the tag's tree equals the source tree merged into `main` (use a merge commit; do not squash or rebase, and do not merge other changes into the release branch after publishing), the release body, raw manifest, immutable download, checksum and embedded Dalamud identity/version. Report verified public availability separately from any user's installed version.

### When the release branch is not built from `main`

A Stable release branch normally starts from the Testing source on `main`, so its PR merges cleanly and step 7 holds as written. Since Stable 1.0.31.11 (Partner ruling, 2026-11-17), a Stable release can instead be the previous Stable tag plus a small reviewed set of commits, while `main` already carries the same fixes on the Testing source. That release branch then conflicts with `main`, and no merge can give `main` the tag's tree. Land such a release this way:

1. Publish from the reviewed release-PR head exactly as in steps 4 to 6. The tag holds the exact Stable source.
2. Build a landing merge commit with two parents, current `main` and the release head. Its tree is `main`'s tree plus exactly the release commit's own changes (version, Stable feed, checksum record, notes and version checks); `main`'s code is kept in every other file. Apply the release commit's diff onto `main` (for example `git cherry-pick -n <release commit>`), then record both parents with `git commit-tree`. Don't resolve a plain three-way merge by hand: the same fixes in two forms can merge twice.
3. Replace step 7's tree check with two checks: the tag's tree equals the release head's tree, and the landing commit's diff from `main` equals the release commit's diff, line for line.
4. The landing commit is a new head: it needs its own review and its own publication approval. Open it as its own PR into `main` and merge it with a merge commit right after publishing, because the Stable feed is read from `main` and players get the release only when it lands. The release PR then shows as merged.

**The exception: Stable 1.0.31.25 (Partner ruling, 2026-12-24).** 1.0.31.25 was e2aea531 (v1.0.31.24) plus fixes that `main` did not carry yet, so the premise above failed. It landed anyway (#127), because a landing changes only the release files and every other file keeps `main`'s code. The fixes reached the Testing source as ordinary commits in Testing 0.0.129.8, and the 0.0.129.8 PR lists each commit of e2aea531..aa22ab98 with where it is. When a landing goes ahead before `main` has the fixes:

- Say so in the landing PR and its kit, and list every release commit with where its change goes on the Testing source. Nothing may be fixed in Stable and missing in Testing.
- Bring the fixes into Testing with `git cherry-pick -x`, or by hand, **never by merging the release branch**. After the landing, the release head is a parent of `main`, so git counts every release commit as already on `main`. A merge of the release branch then brings nothing, without a warning, and a branch that merged it earlier loses the fixes when it meets the new `main`.
- Prove it by contents, not by history. After merging the new `main` into the Testing branch, every file the release changed holds the release's lines, except where the PR says why.
- Until that Testing version is on `main`, no Stable is cut from `main`. An urgent Stable starts from the last Stable tag.
- After the landing, run the public check with the release's own copy of `scripts/verify-public-stable-release.ps1` from its tag, pinned by sha256. `main`'s copy may expect another package. Also check that `main`'s Testing feed (`data/GillionsGameSyncTesting.json`) is byte for byte what it was before.



Never replace an artifact under an existing version or publish a testing artifact as stable. `DownloadLinkTesting` in the stable entry intentionally equals the stable release URL. The entry does not expose `TestingAssemblyVersion` or `TestingDalamudApiLevel`, so Dalamud cannot select that field as a testing build. Gillions testing uses the distinct `GillionsGameSyncTest` identity and testing feed; it is not published through stable GitHub Releases.

Publishing credentials and server configuration are intentionally not stored in this repository.

## Retainer compatibility and cutover

Version `1.0.30` removes executable planning and AutoRetainer discovery/read/write/apply/restore paths. Stable Retainer observations still require the authenticated product, contract and capability acknowledgement, including `acceptedClientProduct: "GillionsGameSync"` and `acceptedContractVersion: 1`. Missing or mismatched acceptance keeps Retainer uploads disabled while ordinary sync remains available. Neutral legacy presence fields preserve older-server parsing without advertising executable planner capability.

Public plugin publication does not prove or require an assumed server deployment. Review the exact client/server contract and any actual ordering dependency before release. Testing and stable observation admission remain separate server decisions. No planner flag or server response can restore an executable path in `1.0.30`.

Older `1.0.29` and historical testing builds included planner capabilities; their historical behavior remains in the changelog. A new public ZIP does not update every installed client immediately. Already installed external plans and callbacks queued by older loaded clients may continue; neither plugin publication nor disabling new server delivery proves their cancellation. Users manage external automation through its own controls. Preserve legacy local data as inert records; do not purge configurations, introduce automatic restoration, or roll back to planner-capable code as an unreviewed recovery step.

Server maintenance admission, old-client handling, live-game validation and rollback decisions retain their independent review and execution requirements. Keep release verification limited to the public plugin chain unless an additional concrete operation is authorized.

## Pairing, storage and review for 1.0.30

The release includes the adopted one-time legacy re-pairing requirement, immutable issuing-origin binding, new generation/character partitions, exact-version acknowledgements and the shared 10,000-record/8 MiB pending-data budget. The user-facing notes must explain inactive old history, visible coverage gaps, prior generations still counting toward storage, the global Automatic sync control and the separate default-on item-link control. Do not reuse a retirement-only package or release body that says no re-pairing is needed.

Prepare one exact source/package candidate for consolidated UX, Security and Compatibility review. Supply the actual stable/testing serializer evidence, deterministic UI view-state fixtures and explicit live-game/visual limits. Required review acceptance precedes source integration and public publication. The normal server receipt remains unchanged; client Gil payloads omit absent numeric properties to avoid the existing server's null-to-zero normalization. No server migration or runtime operation is part of plugin packaging.

An older binary may ignore the new owned-state fields when saving configuration and can retain its former credential/planner behavior. A downgrade is therefore not a supported automatic recovery path: obtain a specific compatibility/rollback review before using one. Existing older installed clients remain a separate state; publication cannot prove their cancellation or upgrade. Preserve prepared, superseded and final candidate identities, and never replace an already published version's immutable artifact.
