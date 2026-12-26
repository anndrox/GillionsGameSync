$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$collector = Get-Content (Join-Path $root 'src/Sync/DirectGameSnapshotCollector.cs') -Raw
$readiness = Get-Content (Join-Path $root 'src/Collections/CollectibleReadiness.cs') -Raw

if ($collector -notmatch '(?s)#if GILLIONS_TEST_BUILD \|\| GILLIONS_PUBLIC_BUILD\s*\r?\n(?:(?!#endif).)*new\("titleIds",\s*\(\)\s*=>\s*CollectibleOwnership\.WithinLimit\(CollectibleCollector\.ReadTitles\(dataManager, unlockState, budget\)\)\),\s*\r?\n#endif') {
    throw 'The complete Collectibles payload must expose titleIds, in both builds (Stable 1.0.31.23), within the Site limit.'
}
if ($collector -notmatch 'if \(!unlockState\.IsTitleListLoaded\) throw new CollectibleSourceUnavailableException\("TitleList"\);') {
    throw 'An unloaded title list must be left out and named, never sent empty.'
}
if ($collector -notmatch 'Read<Lumina\.Excel\.Sheets\.Title>\(dataManager, unlockState\.IsTitleUnlocked, budget\)') {
    throw 'Title ownership must use the Title sheet rows and IUnlockState.IsTitleUnlocked.'
}
if ($readiness -notmatch '\["titleIds"\] = "titles"') {
    throw 'The titles list needs its player-facing name, matching the Site''s COLLECTION_LIST_LABELS.'
}
if ($readiness -match '"titleIds"[^\r\n]*ClearedWhenOmitted|ClearedWhenOmitted[^\r\n]*"titleIds"') {
    throw 'Titles must never withhold the whole Collections send.'
}

$report = Get-Content (Join-Path $root 'src/Sync/SyncSectionReport.cs') -Raw
if ($report -notmatch 'internal const string TitlesStep = "Open Character > Profile > Acquired Titles once, then sync\.";' -or
    $report -notmatch 'if \(titles\) sentences\.Add\(TitlesStep\);' -or
    $report -notmatch 'list\.Key == "titleIds" && list\.Source == "TitleList"') {
    throw 'An unloaded title list must tell the player to open Acquired Titles once, as the owner checked in game.'
}

Write-Output 'Titles collector contract passed.'
