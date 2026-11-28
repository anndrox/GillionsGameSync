$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$collector = Get-Content (Join-Path $root 'DirectGameSnapshotCollector.cs') -Raw
$readiness = Get-Content (Join-Path $root 'CollectibleReadiness.cs') -Raw

if ($collector -notmatch '(?s)#if GILLIONS_TEST_BUILD\s*\r?\n(?:(?!#endif).)*new\("titleIds",\s*\(\)\s*=>\s*CollectibleOwnership\.WithinLimit\(CollectibleCollector\.ReadTitles\(dataManager, unlockState, budget\)\)\),\s*\r?\n#endif') {
    throw 'The complete Collectibles payload must expose titleIds, Testing only, within the Site limit.'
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

Write-Output 'Titles collector contract passed.'
