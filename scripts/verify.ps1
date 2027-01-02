param([switch]$NoFileDeletion)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'GillionsGameSync.csproj'
$tests = Join-Path $root 'tests/GillionsGameSync.ItemLinkTests/GillionsGameSync.ItemLinkTests.csproj'

dotnet restore $project --locked-mode
if ($LASTEXITCODE -ne 0) { throw 'Plugin restore failed.' }

dotnet run --project $tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Focused fixture executable failed.' }

$partyFinderTests = Join-Path $root 'tests/GillionsGameSync.PartyFinderTests/GillionsGameSync.PartyFinderTests.csproj'
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.AppearanceTests/GillionsGameSync.AppearanceTests.csproj') -c Release -- --fixture (Join-Path $root 'artifacts/verification/appearance/character-appearance-v1.json')
if ($LASTEXITCODE -ne 0) { throw 'Appearance contract, consent and queue fixtures failed.' }
dotnet run --project $partyFinderTests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Party Finder contribution behavior fixture failed.' }

dotnet run --project (Join-Path $root 'tests/GillionsGameSync.FateTests/GillionsGameSync.FateTests.csproj') -c Release -- --fixture (Join-Path $root 'artifacts/verification/fate/fate-live-observations-v1.json')
if ($LASTEXITCODE -ne 0) { throw 'FATE positive-only/source/privacy/epoch/transport fixtures failed.' }
python (Join-Path $root 'tests/fate-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'FATE typed-source/lifecycle/privacy boundaries failed.' }
python (Join-Path $root 'tests/public-ui-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Public presentation/reader/privacy boundaries failed.' }
python (Join-Path $root 'tests/public-candidate-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Public candidate frozen-UI/product/diagnostic release boundaries failed.' }
python (Join-Path $root 'tests/testing-distribution-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Testing distribution/isolation/source correspondence failed.' }
python (Join-Path $root 'tests/character-refusal-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Character refusal back-off wiring failed.' }
python (Join-Path $root 'tests/site-scope-minimums-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Site scope minimums table failed.' }
python (Join-Path $root 'tests/presence-local-preferences-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Presence local preferences failed.' }
python (Join-Path $root 'tests/unlock-send-wiring-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Unlock send, queued Sync now and section journal wiring failed.' }
python (Join-Path $root 'tests/pc-audit-5-chat-test.py')
if ($LASTEXITCODE -ne 0) { throw '/gillionssync sync answers in chat failed.' }
python (Join-Path $root 'tests/login-load-wiring-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Login load watch wiring (glamour plates, Shared FATEs, saddlebags) failed.' }
python (Join-Path $root 'tests/login-flags-diagnostic-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Login flags diagnostic line failed.' }
python (Join-Path $root 'tests/native-fingerprints-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Native fingerprint sets failed.' }
python (Join-Path $root 'tests/channel-equivalence-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Stable is not the Testing build minus its diagnostics and identity.' }
python (Join-Path $root 'tests/portrait-shrink-wiring-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Portrait never-shrink wiring contract failed.' }

dotnet run --project (Join-Path $root 'tests/GillionsGameSync.HuntMapTests/GillionsGameSync.HuntMapTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Hunt map contract/lifecycle/race fixtures failed.' }
python (Join-Path $root 'tests/hunt-map-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt map source boundaries failed.' }

$submarineTests = Join-Path $root 'tests/GillionsGameSync.SubmarineTests/GillionsGameSync.SubmarineTests.csproj'
dotnet run --project $submarineTests -c Release -- --fixture (Join-Path $root 'artifacts/verification/submarine-policy/retained-fixture.json')
if ($LASTEXITCODE -ne 0) { throw 'Submarine retention/consent fixtures failed.' }
python (Join-Path $root 'tests/submarine-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Submarine source-boundary fixtures failed.' }
python (Join-Path $root 'tests/hunt-recovery-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt support/authority recovery fixtures failed.' }
# #1382: the route report's bytes while a flag stands on a position this PC read (six cases, six planted faults).
python (Join-Path $root 'tests/hunt-report-position-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt report positions failed.' }
# Hunt sync hotfix: outage/retry/pacing/outbox/journal fixtures and wiring.
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.SyncReliabilityTests/GillionsGameSync.SyncReliabilityTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Sync reliability fixtures failed.' }
python (Join-Path $root 'tests/sync-reliability-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Sync reliability wiring failed.' }
# 0.0.126.1 item 1: the real item-link poll clears Item links behind on a valid Gillions answer.
python (Join-Path $root 'tests/item-link-poll-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Item-link poll fixtures failed.' }
# The real pairing and account block (a trial that ends and an account active again, a wrong code, a proxy 403).
python (Join-Path $root 'tests/pairing-joined-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Pairing joined tests failed.' }
# Release A point 5: the outage suite must catch a broken retry schedule and contact gate.
python (Join-Path $root 'tests/sync-reliability-mutation-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Outage suite mutation check failed.' }
# Release B points 6 and 9: the breaker, the frame-time budgets and the pre-JIT skips, then their mutation check.
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.FeatureIsolationTests/GillionsGameSync.FeatureIsolationTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Feature isolation fixtures failed.' }
python (Join-Path $root 'tests/feature-isolation-mutation-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Feature isolation mutation check failed.' }
# Hunt routing: the fare port against the Site, the shipped spawn file, the planner and the follower.
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.HuntRouteTests/GillionsGameSync.HuntRouteTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Hunt route fixtures failed.' }
# 0.0.129.6 (#1274): H14/H15 must catch a follower that keeps a target dearer to reach than the cheapest from here; W8 an unclicked sighting shown without automatic Hunt maps.
python (Join-Path $root 'tests/hunt-cheapest-first-mutation-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt cheapest-first mutation check failed.' }
# Testing 0.0.128.0: the GC missions capture policy (slots, change rule, the payload agreed with Crafting Lists).
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.GcMissionsTests/GillionsGameSync.GcMissionsTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'GC missions fixtures failed.' }
# Testing 0.0.129.0: the gc_missions upload wiring (Testing-only scope, on change, no retry of a shape refusal).
python (Join-Path $root 'tests/gc-missions-upload-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'GC missions upload wiring failed.' }
# Testing 0.0.129.3 (Forgejo #1350): housing storage diagnostics: the policy fixtures and the source boundaries
# (Testing only, local only, read-only, no address, no colours).
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.HousingStorageTests/GillionsGameSync.HousingStorageTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Housing storage fixtures failed.' }
python (Join-Path $root 'tests/housing-storage-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Housing storage source boundaries failed.' }
# Testing 0.0.129.5 (Forgejo #1321 item 1): item order (display tab and slot): the policy fixtures and the source boundaries.
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.ItemOrderTests/GillionsGameSync.ItemOrderTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Item order fixtures failed.' }
python (Join-Path $root 'tests/item-order-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Item order source boundaries failed.' }
# Forgejo #1847: the currencies outside the Currency container (scrips, Bicolor Gemstones and more): the rules and the source boundaries.
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.SpecialCurrencyTests/GillionsGameSync.SpecialCurrencyTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Special currency fixtures failed.' }
python (Join-Path $root 'tests/special-currency-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Special currency source boundaries failed.' }
python (Join-Path $root 'tests/saddlebag-open-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Saddlebag-open contract failed.' }
python (Join-Path $root 'tests/empty-container-wiring-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Empty container wiring failed.' }
# Hunt routing phase 2: local only, flags behind the Hunt maps permission, the Site's poll off while In game is on.
python (Join-Path $root 'tests/hunt-route-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt route source boundaries failed.' }
# #1666: the update window: its notes and credits model with the real files, and its wiring.
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.UpdateNotesTests/GillionsGameSync.UpdateNotesTests.csproj') -c Release -- $root
if ($LASTEXITCODE -ne 0) { throw 'Update notes tests failed.' }
python (Join-Path $root 'tests/update-notes-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Update window contract failed.' }
# #1666: a Stable release needs its own notes; both Stable scripts refuse a version without them.
& (Join-Path $root 'tests/stable-notes-check-test.ps1')
# #1615: the check of a published Stable release accepts the older ones too.
& (Join-Path $root 'tests/verify-public-release-test.ps1')
# #1666: a Testing release's text is its own notes file plus fixed lines; the publisher checks it.
& (Join-Path $root 'tests/testing-release-body-test.ps1')
# #1382 items 5 and 11; The spawn-file maker guards with the Site's stray rule and splits by source.
python (Join-Path $root 'tests/hunt-spawn-points-maker-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt spawn points maker failed.' }
# Two spawn files, each with its license; joined, 1.0.31.24's file except the 27 listed targets.
python (Join-Path $root 'tests/hunt-spawn-files-joined-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt spawn files failed.' }

dotnet run --project (Join-Path $root 'tests/GillionsGameSync.PersonalStateTests/GillionsGameSync.PersonalStateTests.csproj') -c Release -- --fixture (Join-Path $root 'artifacts/verification/personal-state/hunt-bills-v1.json')
if ($LASTEXITCODE -ne 0) { throw 'Hunt/private-state/patch fixtures failed.' }
# #1967: no source reads the PC's clock past the one clock, and its tests must catch a clock that runs ahead or trusts a changed Windows clock.
python (Join-Path $root 'tests/site-clock-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Site clock source contract failed.' }
# An earned achievement is kept until Gillions has accepted it, and goes only to a site that takes it (#1968).
python (Join-Path $root 'tests/earned-achievements-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Earned achievements source contract failed.' }
# The folder these tests build in: a file Windows still holds after a build never turns a green test red.
python (Join-Path $root 'tests/build-folder-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Temporary build folder check failed.' }
python (Join-Path $root 'tests/site-clock-mutation-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Site clock mutation check failed.' }
python (Join-Path $root 'tests/personal-state-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Personal-state source contracts failed.' }
python (Join-Path $root 'tests/hunt-bill-items-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Hunt bill item coverage source contracts failed.' }

dotnet run --project (Join-Path $root 'tests/GillionsGameSync.DashboardTests/GillionsGameSync.DashboardTests.csproj') -c Release -- --fixture (Join-Path $root 'artifacts/verification/dashboard/dashboard-facts-v1.json')
if ($LASTEXITCODE -ne 0) { throw 'Dashboard private-fact policy fixtures failed.' }
python (Join-Path $root 'tests/dashboard-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Dashboard source/fixture boundaries failed.' }

dotnet run --project (Join-Path $root 'tests/GillionsGameSync.TravelTests/GillionsGameSync.TravelTests.csproj') -c Release -- --fixture (Join-Path $root 'artifacts/verification/travel/travel-context-v1.json')
if ($LASTEXITCODE -ne 0) { throw 'Ephemeral private travel policy fixtures failed.' }
python (Join-Path $root 'tests/travel-context-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Travel read/consent/retention/source boundaries failed.' }

dotnet run --project (Join-Path $root 'tests/GillionsGameSync.MarketTests/GillionsGameSync.MarketTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Passive market event/transport fixtures failed.' }
python (Join-Path $root 'tests/market-contribution-contract-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Passive market source boundaries failed.' }
# Every tests/*.py and tests/live/*.py, run without GILLIONS_LIVE_HOST_TARGET, calls no ssh, docker, gh or
# non-loopback host, and each tests/live file refuses. One job: the mutation tests share dotnet build folders.
# Its exit code says what failed, and its last line which test and that test's own error.
$notRun = @()
python (Join-Path $root 'tests/no-live-host-test.py') --jobs 1 | Tee-Object -Variable liveHostLines
switch ($LASTEXITCODE) {
    0 { }
    1 { throw "A test reached, or would reach, a live host without the opt-in. $(@($liveHostLines)[-1])" }
    4 { throw "A test failed of itself; none reached a live host. $(@($liveHostLines)[-1])" }
    5 { throw "The live-host check itself failed; it says nothing about the tests. $(@($liveHostLines)[-1])" }
    6 {
        # GitHub's own machine has to run it: a refusal there means that one of its names changed.
        if ($env:GITHUB_ACTIONS -eq 'true') { throw "The live-host check did not start on GitHub Actions. $(@($liveHostLines)[-1])" }
        $notRun += 'the live-host check (GitHub Actions and Linux only)'
    }
    default { throw "The live-host check could not judge the tests. $(@($liveHostLines)[-1])" }
}
python (Join-Path $root 'tests/pc-audit-1-wiring-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Account block and link pause wiring (automatic sync back on, pairing kept, link pause) failed.' }
# #1615 item 14: every fix and license file of the last Stable is still here, by contents, with its firing cases.
python (Join-Path $root 'tests/stable-carry-test.py') --self-test
if ($LASTEXITCODE -ne 0) { throw 'A fix or a license file of the last Stable is missing (stable carry).' }

& (Join-Path $root 'tests/dalamud-manifest-contract-test.ps1')
# The package fixture replaces existing local ZIPs. The uninstall fixture
# deletes its disposable configuration. Omit both when deletions are disabled.
if (!$NoFileDeletion) { & (Join-Path $root 'tests/package-manifest-contract-test.ps1') }
& (Join-Path $root 'tests/testing-site-admission-contract-test.ps1')
& (Join-Path $root 'tests/bardings-collector-contract-test.ps1')
& (Join-Path $root 'tests/folklore-collector-contract-test.ps1')
& (Join-Path $root 'tests/titles-collector-contract-test.ps1')
& (Join-Path $root 'tests/performance-contract-test.ps1')
& (Join-Path $root 'tests/release-b-contract-test.ps1')
& (Join-Path $root 'tests/audit-orchestration-contract-test.ps1')
& (Join-Path $root 'tests/stable-readiness-contract-test.ps1')
& (Join-Path $root 'tests/party-finder-contribution-contract-test.ps1')

$stableOutput = Join-Path $root 'artifacts/verification/stable/'
dotnet build $project -c Release --no-restore -warnaserror -p:Version=0.0.0 -p:OutputPath=$stableOutput
if ($LASTEXITCODE -ne 0) { throw 'Stable-compatible Release build failed.' }

$testingOutput = Join-Path $root 'artifacts/verification/testing/'
dotnet build $project -c Release --no-restore -warnaserror -p:GillionsTestBuild=true -p:Version=0.0.0 -p:OutputPath=$testingOutput
if ($LASTEXITCODE -ne 0) { throw 'Testing-compatible Release build failed.' }
# Release B item 2(a): every static constructor pre-JIT may run is reviewed (metadata only).
& (Join-Path $root 'tests/release-b-cctor-test.ps1') -Assemblies @((Join-Path $stableOutput 'GillionsGameSync.dll'), (Join-Path $testingOutput 'GillionsGameSyncTest.dll'))

$configurationTests = Join-Path $root 'tests/GillionsGameSync.ConfigurationTests/GillionsGameSync.ConfigurationTests.csproj'
$dalamudPath = dotnet msbuild $project -getProperty:DalamudLibPath -nologo
if ($LASTEXITCODE -ne 0) { throw 'Unable to identify the actual Dalamud serializer libraries.' }
# #1666: where the windows open, with the plugin's window file and Dalamud's own ImGui, also on a second monitor.
dotnet run --project (Join-Path $root 'tests/GillionsGameSync.WindowPlacementTests/GillionsGameSync.WindowPlacementTests.csproj') -c Release -- $dalamudPath
if ($LASTEXITCODE -ne 0) { throw 'Window placement tests failed.' }
python (Join-Path $root 'tests/window-placement-mutation-test.py')
if ($LASTEXITCODE -ne 0) { throw 'Window placement mutation check failed.' }
# The pages and windows are drawn from both built files with Dalamud's own ImGui, so a case that throws stops here. The font is
# Dalamud's, where XIVLauncher keeps it (three folders above the Dalamud folder); nothing is fetched here.
$drawingFont = [IO.Path]::GetFullPath((Join-Path $dalamudPath '../../../dalamudAssets/dev/UIRes/NotoSansCJKjp-Medium.otf'))
if (-not (Test-Path -LiteralPath $drawingFont)) { throw "The drawing test needs Dalamud's font at $drawingFont." }
if ((Get-FileHash -LiteralPath $drawingFont -Algorithm SHA256).Hash -cne '6FB729C205020908E61AF84C198720306694C2B7D3DEBF804CA6EBCACBC0DB06') { throw "The font at $drawingFont is not the expected NotoSansCJKjp-Medium.otf." }
foreach ($channel in @('stable', 'testing')) {
    $assemblyName = if ($channel -eq 'stable') { 'GillionsGameSync.dll' } else { 'GillionsGameSyncTest.dll' }
    $binary = Join-Path $root "artifacts/verification/$channel/$assemblyName"
    $fixtureDirectory = Join-Path $root "artifacts/verification/configuration-fixtures/$channel"
    $fixtureArguments = @($binary, $dalamudPath, $fixtureDirectory)
    if ($NoFileDeletion) { $fixtureArguments += '--skip-channel-uninstall' }
    dotnet run --project $configurationTests -c Release -- @fixtureArguments
    if ($LASTEXITCODE -ne 0) { throw "$channel actual-serializer preservation fixtures failed." }
    dotnet run --project (Join-Path $root 'tests/GillionsGameSync.PublicUiTests/GillionsGameSync.PublicUiTests.csproj') -c Release -- $binary $dalamudPath (Join-Path $root "artifacts/verification/drawn/$channel")
    if ($LASTEXITCODE -ne 0) { throw "$channel pages and windows could not all be drawn." }
}

Write-Output 'Gillions Game Sync verification passed.'
if ($notRun) { Write-Output "Without: $($notRun -join '; ')." }
