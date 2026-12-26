# Native compatibility

Appearance is a Testing-only family. Its exact accessor comparison,
slot basis, packaged layout fingerprint and pending physical acceptance are in
[Appearance native qualification](character-appearance-native.md). Stable does
not include the appearance collector or setting. Source qualification does not
authorize release or replace the owner's later read-only physical check.

Desynthesis is a separate Testing-only reader with a first source and metadata
baseline for November. See [Desynthesis native source review](desynthesis-native.md).

`NativeCompatibility.cs` is the one place that decides on which exact client
runtimes the patch-sensitive collector families (Hunt, Submarine, Travel, FATE, Dashboard, Beastmaster and
Appearance and Desynthesis) may read native game state. Each family lists the exact runtimes it was
qualified on. A runtime is the game data version Dalamud reports
for `ffxiv`, plus the Dalamud release and the FFXIVClientStructs assembly that
release ships. For those families, anything not listed fails closed before
any of their native reads, and qualifying one family never admits another.

The ordinary snapshot collectors (`DirectGameSnapshotCollector.cs`) are outside this
table. Their reads are guarded by per-source loaded/ready checks, and they rely on
Dalamud shipping ClientStructs rebuilt for each patch.

The table is native safety only. Player consent, Site authority, Site source
admission and capability negotiation stay where they were and are still required.

## Dalamud 15.0.5.0 on 2026.11.25 qualification

The [Dalamud 15.0.5.0 promotion](https://github.com/goatcorp/dalamud-distrib/commit/ab5a79e4759de309924415f2c11ebb7a3f870793)
landed at 2026-12-25 14:11:36 UTC with no game patch. Its root archive hashes to
`180F92091CE4860DB43F8033E3A33C614D6BF57BD1CB6A9F8D1DE1B5EE6A114B` (SHA-256), the same bytes as Dalamud's own release download.
The runtime is `2026.11.25.0000.0000` (unchanged; ClientStructs `ida/data.yml`),
Dalamud `15.0.5.0+c8eef8d3a1ce7a854cec9182040ca6125fdbc69f` (API 15),
ClientStructs `7.58.1.9653+1f97c64bc2a89ffae4b64cb3eb19551c1b2a708e`,
Lumina `7.7.0` and Lumina.Excel `7.5.1`. Until this entry, players on it saw every family as
"Game version not supported yet", because the tuple is matched exactly.

- **Layout report:** `--native-layout-report` on that archive gives the same fingerprint as December for all
  eight families, and the full 404-line report equals the one of 15.0.4.3 apart from its version header.
- **[ClientStructs comparison](https://github.com/aers/FFXIVClientStructs/compare/8de5337fa4288a68ff049247619d52a4c92fbaaa...1f97c64bc2a89ffae4b64cb3eb19551c1b2a708e)**
  (89 commits, 51 files). Of the sources the plugin reads, two changed:
  - `InventoryContainer`: two added `/// <remarks>` comments. No member or offset changed.
  - `CharacterBase`: added and renamed animation fields and methods. The object and model type checks that Appearance
    calls are unchanged.
  - The std containers free memory through their own memory space. The plugin never frees or changes a game container.
  - The rest covers graphics, layout, sound and file handles, new addons, ida data and CI files.
- **[Dalamud comparison](https://github.com/goatcorp/Dalamud/compare/ccac3bfac84ca2538148ede23ff390c1bf1197e9...c8eef8d3a1ce7a854cec9182040ca6125fdbc69f)**
  (98 commits): the new native overlay service, plugin installer changelogs, settings fixes, the version and the
  submodules. The FATE and appearance wrappers are unchanged. The addon and agent lifecycle services only allocate their
  tables zeroed.

`LateDecemberDalamudUpdate` is listed for exactly the December families (Hunt, FATE, Travel, Submarine,
Appearance, Desynthesis and Beastmaster); Dashboard stays September-only. `GcMissionsCompatibility`, which the housing
storage and item order reads share, admits the three December tuples and no mix of them. CI pins this archive and
rechecks the 15.0.4.2 and 15.0.4.3 release archives, since both stay listed. Physical acceptance on 15.0.5.0 is pending.

## Dalamud 15.0.4.3 on 2026.11.25 qualification

The [Dalamud 15.0.4.3 promotion](https://github.com/goatcorp/dalamud-distrib/commit/def51a4c46309bc091803ca4b83df5154387699c)
landed at 2026-12-12 12:04:41 UTC with no game patch. Its root archive hashes to
`E91CA4FC52599221DD754F54C9C965B17CA8329479047B7DA75F44082CDCEA96` (SHA-256).
The runtime is `2026.11.25.0000.0000` (unchanged; ClientStructs `ida/data.yml`),
Dalamud `15.0.4.3+ccac3bfac84ca2538148ede23ff390c1bf1197e9` (API 15),
ClientStructs `7.58.1.9564+8de5337fa4288a68ff049247619d52a4c92fbaaa`,
Lumina `7.7.0` and Lumina.Excel `7.5.1`. Until this entry, players on it saw every family as
"Game version not supported yet", because the tuple is matched exactly.

- **Layout report:** `--native-layout-report` on that archive gives the same fingerprint as December for all
  eight families: Hunt `2312d897d65b4177`, Submarine `8c4e37e328c571a9`, Travel `22c25911f7cc88bf`,
  FATE `6923c1e09b662322`, Appearance `555794b7a8157af9`, Desynthesis `e25c169d60f8290b`,
  Beastmaster `7984e5ebc96f48c5` and Dashboard `72e3d331203627af`. The full 404-line report is identical
  apart from its version header.
- **[ClientStructs comparison](https://github.com/aers/FFXIVClientStructs/compare/7a01d7b1af981801f11367ee0c7e939bb9d9dc1a...8de5337fa4288a68ff049247619d52a4c92fbaaa)**
  (40 commits, 22 files):
  - `AgentGrandCompanySupply` adds a pointer at 0x70 and corrects `GrandCompanyItem` from 0x88 on.
    The agent stays 0x98, `SupplyProvisioningData` stays at 0x60, and `SupplyProvisioningItem` is byte-identical,
    so the GC missions read is unchanged.
  - `HousingManager.RequestWardInfo` goes from static to instance; the plugin never calls it.
  - `LifeSkillContainer`, `AgentWorldTravel` and `InfoProxyDetail` rename or alias fields at the same offsets
    and sizes.
  - The rest adds methods, a new addon, ida data and CI files.
  - No file a family reads changed a field it reads.
- **[Dalamud comparison](https://github.com/goatcorp/Dalamud/compare/2a7b31cb7bd09fc1c9ac87b5052043c1539b2f41...ccac3bfac84ca2538148ede23ff390c1bf1197e9)**
  (12 files): title-screen badges, the boot signature scanner (dotall), the version and the ClientStructs
  submodule. No service the plugin uses changed.

`DecemberDalamudUpdate` is listed for exactly the December families (Hunt, FATE, Travel, Submarine,
Appearance, Desynthesis and Beastmaster); Dashboard stays September-only. `GcMissionsCompatibility` admits
both December tuples and no mix of them. CI pins this archive and rechecks the 15.0.4.2 release archive,
since December stays listed. Physical acceptance on 15.0.4.3 is pending, in the owner's in-game check of the
Testing build that carries this entry.

## 2026.11.25 (7.58 hotfix) qualification

The [Dalamud 15.0.4.2 promotion](https://github.com/goatcorp/dalamud-distrib/commit/a30a47dbb11dbab750bacf8d9a647801d1b9efad)
for the 7.58 hotfix landed at 2026-12-01 21:14:52 UTC. Its root archive hashes to
`2EAD3C5917276763CD872C9B8594C66B2E1AAE1A7181E6D35AAFF3E0111AEF08` (SHA-256).
The runtime is `2026.11.25.0000.0000` ([ClientStructs game build](https://github.com/aers/FFXIVClientStructs/blob/7a01d7b1af981801f11367ee0c7e939bb9d9dc1a/ida/data.yml);
the same as `game/ffxivgame.ver` on a patched client),
Dalamud `15.0.4.2+2a7b31cb7bd09fc1c9ac87b5052043c1539b2f41` (API 15),
ClientStructs `7.58.1.9524+7a01d7b1af981801f11367ee0c7e939bb9d9dc1a`,
Lumina `7.7.0` and Lumina.Excel `7.5.1`.

Ran `--native-layout-report` on that archive. Every family fingerprint matches
its November value with no missing member. The
[ClientStructs source comparison](https://github.com/aers/FFXIVClientStructs/compare/80cb4a7b7e11a6702e2eb8839afd301a918c638e...7a01d7b1af981801f11367ee0c7e939bb9d9dc1a)
changes 37 files. Of the sources the families read, only these changed:
- `PlayerState`: one added `/// <remarks>` comment on `_selectedPoses`. No member or offset changed.
- `XBMManager`: the `HandlePetListPacket` signature string changed. Beastmaster's reader doesn't call it.
  The `Instance` address, `NumUnlockedPets` (0x10), `State` (0x14), `IsPetUnlocked`, the
  `DataState` values and the 0x20 size are unchanged (Reviewer ruling, 2026-12-01).

| Family | Fingerprint | 2026.11.25 source qualification |
|---|---|---|
| Hunt | `2312d897d65b4177` | Yes. MobHunt and key-item inventory are byte-identical; PlayerState adds only a comment. |
| Travel | `22c25911f7cc88bf` | Yes. AgentTeleport, Telepo/TeleportInfo, UIState, AtkUnitBase and AgentInterface are byte-identical. |
| FATE | `6923c1e09b662322` | Yes. FateContext and FateManager are byte-identical; the Dalamud FATE wrapper is unchanged. |
| Submarine | `8c4e37e328c571a9` | Yes. Housing/workshop and exploration agents are byte-identical; PlayerState adds only a comment. The D reference comparison (Scribe, 400/400 rows equal) is the data evidence. |
| Appearance | `555794b7a8157af9` | Yes. The rendered equipment, stains and type-query sources are byte-identical; the Dalamud appearance APIs are unchanged. |
| Desynthesis | `e25c169d60f8290b` | Yes. The salvage agent and addons and AtkUnitBase are byte-identical. |
| Beastmaster | `7984e5ebc96f48c5` | Yes, by reviewed call. `XBMManager` changes only the signature of `HandlePetListPacket`, which the reader never calls; PlayerState adds only a comment. In-game local check pending before Stable claims it. |
| Dashboard | `72e3d331203627af` | **No.** Still not requalified after September; measured for comparison only. |

The [Dalamud source comparison](https://github.com/goatcorp/Dalamud/compare/d0e93484f99fdb7d58b3a2f22152cf108f3486ff...2a7b31cb7bd09fc1c9ac87b5052043c1539b2f41)
changes only `RentedSeStringBuilder`, `SeStringBuilderExtensions`, a self-test
step, the Dalamud version and the ClientStructs submodule. It doesn't touch the
FATE or appearance wrappers used here. No layout change required an offset or signature fix.

Testing 0.0.128.0 (PP 12-09) adds a local-only read of today's Grand Company missions. It is deliberately **not** a
family here: adding one would change `NativeCompatibility.cs`, a core file of every fingerprint set the Site admits.
`GcMissionsCompatibility` (GcMissionsLocal.cs) admits only the exact December tuple above, and the packaged test pins
what it reads: `AgentGrandCompanySupply.SupplyProvisioningData` at 0x60, 8 supply rows at 0x40 and 3 provisioning rows
at 0x580 of 0xA8 bytes each, `ItemId` at 0x0 and `NumRequested` at 0x1A. Nothing from it is uploaded until the Site
registers `gc_missions`; physical check pending.

Testing 0.0.129.3 (Forgejo #1350, owner 12-12 "Test build first") adds read-only housing storage diagnostics, local only.
Like GC missions it is not a family: `HousingStorageCompatibility` (HousingStorageLocal.cs) is GC's gate (the two December
tuples; `HousingManager` is in the same ClientStructs assembly). The packaged test pins what it reads: `HousingManager`
(0xE8; the territory pointers at 0x0-0x18; `GetCurrentHousingTerritoryType`, `GetCurrentHouseId`, `HasHousePermissions`,
static `GetOwnedHouseId(EstateType, int)`), `HouseId` (8 bytes, `Id` at 0x0), the housing territory and estate kinds, the
`Housing*` container kinds (25000-27200) and `InventoryContainer` (`Items` 0x8, `Size` 0x14, `IsLoaded` 0x18). Nothing is
uploaded, no address field is read, and the fingerprint sets are unchanged; physical check pending.

CI pins this archive, and rechecks the recorded values against the 15.0.4.1
release archive as well, since November stays listed. Physical acceptance for
2026.11.25 is pending; use the [Testing 0.0.118 checklist](releases/testing-0.0.118.md).

## November 2026 patch qualification

The [Dalamud 15.0.4.0 promotion](https://github.com/goatcorp/dalamud-distrib/commit/38d5859b17b014bfdbfbbd5d60d9433333ce330b)
landed at 2026-11-10 22:00:59 UTC. Its root archive hashes to
`E94D993BF91C8A43CE0959942602EBD18C831B788A133700150CEB928283129F` (SHA-256).
The runtime is `2026.11.03.0000.0000` ([ClientStructs game build](https://github.com/aers/FFXIVClientStructs/blob/80cb4a7b7e11a6702e2eb8839afd301a918c638e/ida/data.yml)),
Dalamud `15.0.4.0+12e318c1936e449e5883faa61214eb2ced478349`,
ClientStructs `7.57.0.9480+80cb4a7b7e11a6702e2eb8839afd301a918c638e`,
Lumina `7.7.0` and Lumina.Excel `7.5.1`.

Ran `--native-layout-report` on the promoted archive and both baselines:
[October hotfix to November](https://github.com/aers/FFXIVClientStructs/compare/dd57986b8287e7c6ed9c27198f8c76cb04a81dfe...80cb4a7b7e11a6702e2eb8839afd301a918c638e)
and [September to November](https://github.com/aers/FFXIVClientStructs/compare/313161e448e335adddd928f8a0212b2c328b5659...80cb4a7b7e11a6702e2eb8839afd301a918c638e).
Every previously qualified family fingerprint matches its baseline with no missing member.

| Family | Baseline | Fingerprint | November source qualification |
|---|---|---|---|
| Hunt | 15.0.3.9 | `2312d897d65b4177` | Yes. MobHunt, key-item inventory and PlayerState sources are byte-identical. |
| Travel | 15.0.3.9 | `22c25911f7cc88bf` | Yes. AgentTeleport, Telepo/TeleportInfo, UIState, AtkUnitBase and AgentInterface are byte-identical. |
| FATE | 15.0.3.9 | `6923c1e09b662322` | Yes. FateContext and FateManager are byte-identical; the Dalamud FATE wrapper is unchanged. |
| Submarine | 15.0.3.9 | `8c4e37e328c571a9` | Yes. Housing/workshop, exploration agents and PlayerState sources are byte-identical. |
| Dashboard | 15.0.3.6 | `72e3d331203627af` | **No.** AtkUnitBase replaces two unrelated parameter names/comments. The measured members match, but the September source diff is neither byte-identical nor additive-only. |
| Beastmaster | 15.0.3.6 | `7984e5ebc96f48c5` | Yes. XBMManager is byte-identical, including loading states and the ownership query. PlayerState adds only an unused method. Changes to bestiary addons and agents are outside this reader. |
| Appearance | 15.0.3.9 | `555794b7a8157af9` (Testing 0.0.101) | Yes. The rendered equipment, equipped-item stains, and type queries match every previously qualified runtime. |
| Desynthesis | First baseline, 15.0.4.0 | `e25c169d60f8290b` | November-only source review and layout baseline. Physical single and bulk capture pending. |

The [Dalamud source comparison](https://github.com/goatcorp/Dalamud/compare/30509c3b4fd00edd9a3d65b7bbf16433d84be03b...12e318c1936e449e5883faa61214eb2ced478349)
has no changes to the FATE and appearance wrappers used here. No layout change
required an offset or signature fix. The runtime guards check the actual
loaded assembly identities before entering the readers. Dashboard's measured
fingerprint is recorded for comparison; the runtime remains unlisted for it.

These are source and managed metadata checks. Physical acceptance is pending
for the entire November runtime. Use the [Testing 0.0.98 checklist](releases/testing-0.0.98.md).
Any Site capability and source admission requires its own evidence.

### Dalamud 15.0.4.1

The [15.0.4.1 source diff](https://github.com/goatcorp/Dalamud/compare/12e318c1936e449e5883faa61214eb2ced478349...d0e93484f99fdb7d58b3a2f22152cf108f3486ff)
changes only the Dalamud version. The [release archive](https://github.com/goatcorp/dalamud-distrib/commit/74c1ebada2e4b2036d39c2f1ff52f1d4b95180fa)
reports the same game and ClientStructs revisions and library versions as
15.0.4.0. The layout fingerprints match for Hunt bills (`2312d897d65b4177`),
Hunt routing (`22c25911f7cc88bf`) and FATEs (`6923c1e09b662322`). Those
families are source-qualified for the exact new runtime. In-game acceptance
is pending.

FATE discovery sends `X-Gillions-Fate-Dalamud-Revision` so Site can issue a grant
for the observed runtime. Older clients omit the header and receive their
existing version-specific grant. The plugin still requires an exact source and
reference epoch match before sending FATE observations.

## October runtimes retired

The 2026.11.03 patch replaced the 2026.10.06 and 2026.10.16 game builds, so no client can run them.
`NativeCompatibility.Qualified` no longer lists `October` or `OctoberHotfix` for any family, so they fail closed like any
unlisted runtime.
- The two records stay in the file as identities for fail-closed tests.
- Their recorded layout fingerprints and CI archive rechecks stay too, because the November qualification compared against them.
- The Site retires the matching dated native-build parity exceptions once both released channels drop them.

## Historical table (through October)

| Family | Native layouts read | Qualified runtimes |
|---|---|---|
| Hunt (Hunt Progress, Hunt bills, Hunt item coverage) | `MobHunt`, `InventoryManager`/`InventoryContainer`/`InventoryItem` (Key Items), `PlayerState` | 2026.09.15 / 15.0.3.6; 2026.10.06 / 15.0.3.7; **2026.10.16 / 15.0.3.9** |
| Submarine | `HousingManager`, `WorkshopTerritory` and submersible data, `AgentSubmersibleExploration(Result)`, `AgentInterface`, `PlayerState` | 2026.09.15 / 15.0.3.6; **2026.10.16 / 15.0.3.9** |
| Travel (Hunt routing location) | `AgentTeleport`, `Telepo`/`TeleportInfo`, `UIState` aetherytes, `AtkUnitBase`, `AgentInterface` | 2026.09.15 / 15.0.3.6; **2026.10.16 / 15.0.3.9** |
| FATE | Dalamud `IFateTable` (maintained `FateContext`) | 2026.09.15 / 15.0.3.6; 2026.10.06 / 15.0.3.7; **2026.10.16 / 15.0.3.9** |
| Dashboard (Testing-only, local) | many UI/agent/content structs | 2026.09.15 / 15.0.3.6 only (not requalified) |

Exact identities:

| Runtime | Dalamud | ClientStructs |
|---|---|---|
| September | 15.0.3.6 `b666d821a47306fb447c60155b5d99377f91a5ee` | 7.56.2.9136 `313161e448e335adddd928f8a0212b2c328b5659` |
| October | 15.0.3.7 `c9dacb095340ebe6513f13af6c38b13517ae70e4` | 7.57.0.9378 `78975d8306c2766250ee4dca1925ef81f5dfd4f7` |
| October hotfix | 15.0.3.9 `30509c3b4fd00edd9a3d65b7bbf16433d84be03b` | 7.57.0.9414 `dd57986b8287e7c6ed9c27198f8c76cb04a81dfe` |

All three ship Lumina 7.7.0 and Lumina.Excel 7.5.1. Dalamud 15.0.3.8
(`f7d06f36`, ClientStructs 7.57.0.9386 `d6397a76`) predated the hotfix game
data. Its layouts match too, but it is not listed, because 15.0.3.9 replaced it
on the release channel within hours of the hotfix.

## Evidence for the 2026.10.16 qualification

1. **Maintained sources.** Every ClientStructs file the Hunt, Submarine, Travel
   and FATE families read is byte-identical between `78975d83` (15.0.3.7),
   `d6397a76` (15.0.3.8) and `dd57986b` (15.0.3.9). The files compared were
   MobHunt, InventoryManager, InventoryContainer, InventoryItem, PlayerState,
   HousingManager, HousingTerritory, WorkshopTerritory,
   AgentSubmersibleExploration, AgentInterface, AgentTeleport, Telepo, UIState,
   AtkUnitBase, FateManager and FateContext (the struct Dalamud's `IFateTable`
   wraps; also unchanged since September). Among the C# sources, the maintainers'
   "7.57 hotfix1" signature pass changed only `PacketDispatcher`.
2. **September → current changes for Submarine and Travel.** All of them are
   additive or cosmetic:
   - `HousingManager.RequestWardInfo` and `PlayerState.GetCurrentClassJobContentMaxLevel` were added;
   - `AgentTeleport.ContextMenuAetheryteIndex` was documented at `0x58` (the plugin reads `0x5C`/`0x60`/`0x68`);
   - two `AtkUnitBase` parameters were renamed;
   - `Telepo` doc comments were removed.
3. **Shipped binaries.** `tests/GillionsGameSync.ConfigurationTests` has a
   `--native-layout-report <dalamud directory>` mode. For exactly the members each
   collector reads, it hashes:
   - struct sizes, and field offsets, types and fixed-size-array attributes;
   - the enum constants the plugin compiles in (e.g. `InventoryType.KeyItems = 2004`);
   - property and method signatures;
   - member-function and static-address signature strings;
   - agent identities and `Inherits` relations.

   It does not hash accessor bodies, because IL metadata tokens differ between
   unrelated builds. The byte-identical source comparison in item 1 covers those.

   Against the official 15.0.3.6, 15.0.3.7, 15.0.3.8 and 15.0.3.9 release archives,
   every family's fingerprint was identical, with no missing member:
   - Hunt `2312d897d65b4177`
   - Submarine `8c4e37e328c571a9`
   - Travel `22c25911f7cc88bf`
   - FATE `6923c1e09b662322`

   On every run, CI inspects the pinned runtime and also re-proves the recorded
   values against the 15.0.3.6 and 15.0.3.7 archives with `--native-layout-check`.
4. **Dalamud 15.0.3.7 → 15.0.3.9.** The service changes don't affect the APIs
   used. `AddonArgs.Addon` became an init property with the same getter, and
   there were no `IFateTable`, `IPlayerState`, `IClientState` or `IGameInventory`
   changes.

This is reference evidence. It is not physical proof: game data or behaviour can
still differ in ways ClientStructs doesn't describe. Each newly listed runtime
stays **physical client pending** until the owner procedure in the release notes
passes.

## Physical acceptance on 2026.10.16 / 15.0.3.9

| Family | State |
|---|---|
| Hunt | Physically accepted (owner, Testing 0.0.90) |
| Submarine | Source qualified, not physically tested |
| Travel | Source qualified, not exercised (consent OFF, Site-held) |
| FATE | Client source identity observed; collection Site-held |

## Site dependencies (outside this repository)

Exact hotfix tuple, endpoints and fields for Site Engineering: [hotfix Site admission handoff](contracts/hotfix-2026.10.16-site-admission.md).

The Site validates its own exact tuples. As of its 2026-10-20 source, it still
accepts only the September tuple (`2026.09.15.0000.0000` / `7.56.2.9136`) for:

- **FATE source admission:** `fate-observations.mjs`. It also requires the exact Dalamud revision and plugin collector version.
- **Hunt item coverage:** `hunt-bill-coverage.mjs`.
- **Travel context:** `travel-context.mjs`.
- **Hunt v1 and submarine personal observations:** these are checked against Site reference catalogs by game version.

The Site also admits Public versions individually. So on the hotfix, local Hunt
Progress and local retention can work from this client alone. Uploads of the
affected resources need separate Site admission of the new runtime and plugin
version; until then the Site rejects them and the client backs off.

## Patch-day procedure

1. **Identify the runtime players will run.**
   - Dalamud release `version` at the newest `goatcorp/dalamud-distrib`
     "Promoting for … from stg" commit.
   - The `FFXIVClientStructs.dll` version and `+revision` inside that commit's
     root `latest.zip`.
   - The game build from ClientStructs `ida/data.yml` (and `game/ffxivgame.ver`
     on a patched client).
2. **Compare sources.**
   ```bash
   gh api repos/aers/FFXIVClientStructs/compare/<last-qualified>...<new> --jq '.files[].filename'
   ```
   Check the result against the files in the table above. Review any change to
   them before going further.
3. **Compare binaries.** Extract the new archive and run the layout report:
   ```bash
   dotnet run --project tests/GillionsGameSync.ConfigurationTests -c Release -- --native-layout-report <dir>
   ```
   An unchanged family fingerprint plus a byte-identical
   (or reviewed additive-only) source diff qualifies that family at source level. A changed fingerprint means reading the diff and the
   collector code before anything else.
4. **Update the table and CI together.**
   - Add the runtime to `NativeCompatibility.cs` for the qualified families only.
   - Add the measured values to `NativeCompatibilityPackagedTests.Expected`.
   - Add the archive to the workflow's layout recheck step when an earlier runtime stays listed.
   - Pin `.github/workflows/verify.yml` to the promotion commit's root
     `latest.zip` and its SHA-256.
5. **Build a Testing candidate** and run the owner in-game procedure from its
   release notes on the release Dalamud channel.
6. **Tell Site Operations** the exact tuple and collector version for each
   resource the Site validates. Release Stable only after the Testing check and
   the Site admission.
