param()

# #1666: a Testing release's text is its own notes file plus fixed lines (scripts/testing-release-body.ps1).
# One fixture folder per case under the ignored artifacts/ folder; each run rewrites the same files and deletes nothing.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/testing-release-body.ps1')
$base = Join-Path $root 'artifacts/testing-release-body-test'
$failures = @()
function Fail([string]$Text) { $script:failures += $Text }

$good = "# 0.0.200.1`nChannel: Testing`nSummary: A fixture summary.`n`n## New`n- A new line.`n  wrapped on.`n`n## Fixed`n- A fixed line.`n"
$cases = @(
  @{ Name = 'good'; Version = '0.0.200.1'; Note = $good; Technical = $true; Passes = $true },
  @{ Name = 'good-with-date'; Version = '0.0.200.1'; Note = $good.Replace("Channel: Testing`n", "Channel: Testing`nDate: 2026-12-27`n"); Technical = $true; Passes = $true },
  @{ Name = 'crlf'; Version = '0.0.200.1'; Note = $good.Replace("`n", "`r`n"); Technical = $true; Passes = $true },
  @{ Name = 'no-notes'; Version = '0.0.200.1'; Note = $null; Technical = $true; Refused = 'has no notes of its own' },
  @{ Name = 'next-only'; Version = '0.0.200.1'; Note = $null; Next = $good.Replace('# 0.0.200.1', '# next'); Technical = $true; Refused = 'has no notes of its own' },
  @{ Name = 'stable-note'; Version = '0.0.200.1'; Note = $good.Replace('Channel: Testing', 'Channel: Stable'); Technical = $true; Refused = "line 2 must be 'Channel: Testing'" },
  @{ Name = 'bad-title'; Version = '0.0.200.1'; Note = $good.Replace('# 0.0.200.1', '# 0.0.200.2'); Technical = $true; Refused = "line 1 must be '# 0.0.200.1'" },
  @{ Name = 'no-summary'; Version = '0.0.200.1'; Note = $good.Replace('Summary: A fixture summary.', 'A fixture summary.'); Technical = $true; Refused = "must be 'Summary: '" },
  @{ Name = 'no-section'; Version = '0.0.200.1'; Note = "# 0.0.200.1`nChannel: Testing`nSummary: S.`n`n- A loose line.`n"; Technical = $true; Refused = "followed by a '## ' section" },
  @{ Name = 'no-technical-page'; Version = '0.0.200.1'; Note = $good; Technical = $false; Refused = 'has no technical page' },
  @{ Name = 'three-part'; Version = '0.0.200'; Note = $good; Technical = $true; Refused = 'four-part Testing version' }
)
foreach ($case in $cases) {
  $caseRoot = Join-Path $base $case.Name
  $notes = Join-Path $caseRoot 'docs/releases/notes'
  New-Item -ItemType Directory -Path $notes -Force | Out-Null
  $wanted = @()
  if ($null -ne $case.Note) { [IO.File]::WriteAllText((Join-Path $notes '0.0.200.1.md'), $case.Note, [Text.UTF8Encoding]::new($false)); $wanted += '0.0.200.1.md' }
  if ($case.ContainsKey('Next')) { [IO.File]::WriteAllText((Join-Path $notes 'next.md'), $case.Next, [Text.UTF8Encoding]::new($false)); $wanted += 'next.md' }
  $present = @(Get-ChildItem -LiteralPath $notes -File | ForEach-Object Name | Sort-Object)
  if (($present -join '|') -cne (@($wanted | Sort-Object) -join '|')) { throw "Fixture $($case.Name) holds other files; remove artifacts/testing-release-body-test by hand." }
  $page = Join-Path $caseRoot 'docs/releases/testing-0.0.200.1.md'
  if ($case.Technical) { [IO.File]::WriteAllText($page, "# Technical page`n", [Text.UTF8Encoding]::new($false)) }
  elseif (Test-Path -LiteralPath $page) { throw "Fixture $($case.Name) must have no technical page; remove artifacts/testing-release-body-test by hand." }

  $text = $null; $refusal = $null
  try { $text = Get-TestingReleaseNotes -Root $caseRoot -Version $case.Version } catch { $refusal = $_.Exception.Message }
  if ($case.ContainsKey('Passes')) {
    if ($null -ne $refusal) { Fail "$($case.Name): refused: $refusal"; continue }
    $expected = "A fixture summary.`n`n## New`n- A new line.`n  wrapped on.`n`n## Fixed`n- A fixed line."
    if ($text -cne $expected) { Fail "$($case.Name): the release text is '$text'" }
  } elseif ($null -eq $refusal -or -not $refusal.Contains($case.Refused)) {
    Fail "$($case.Name): expected a refusal with '$($case.Refused)', got '$text' '$refusal'"
  }
}

# The real notes file of every Testing version that has a technical page renders, without its header lines.
foreach ($file in @(Get-ChildItem -LiteralPath (Join-Path $root 'docs/releases/notes') -Filter '*.md' -File | Where-Object BaseName -cne 'next')) {
  $lines = [IO.File]::ReadAllText($file.FullName).Replace("`r`n", "`n").Split("`n")
  if ($lines[1] -cne 'Channel: Testing') { continue }
  try { $text = Get-TestingReleaseNotes -Root $root -Version $file.BaseName } catch { Fail "$($file.Name): refused: $($_.Exception.Message)"; continue }
  $summary = ($lines | Where-Object { $_.StartsWith('Summary: ') } | Select-Object -First 1).Substring(9)
  if (-not $text.StartsWith("$summary`n`n## ") -or $text.Contains('Channel: ') -or $text.Contains("# $($file.BaseName)")) { Fail "$($file.Name): renders as '$text'" }
  foreach ($line in $lines | Where-Object { $_.StartsWith('- ') -or $_.StartsWith('## ') }) { if (-not $text.Contains($line)) { Fail "$($file.Name): the release text lacks '$line'" } }
}

# The body: notes first, then the fixed lines with this source, hash and the license files given.
$source = 'a' * 40; $hash = 'b' * 64
$body = New-TestingReleaseBody -Notes "S.`n`n## New`n- N." -Version '0.0.200.1' -Source $source -ZipHash $hash -LicenseFiles @('THIRD-PARTY-NOTICES.txt', 'HUNT-POINTS-WIKI-LICENSE.txt')
$want = @("S.", '', '## New', '- N.', '', '## Install', '',
  'Gillions Game Sync Testing is for invited testers. How to add it to Dalamud: https://github.com/anndrox/GillionsGameSync-Testing#install', '',
  '## Licenses', '', "The ZIP contains THIRD-PARTY-NOTICES.txt and HUNT-POINTS-WIKI-LICENSE.txt. The plugin's own license is LICENSE in https://github.com/anndrox/GillionsGameSync.", '',
  '## Technical notes', '', "https://github.com/anndrox/GillionsGameSync/blob/$source/docs/releases/testing-0.0.200.1.md", '',
  "Source commit $source", '', "ZIP SHA-256 $hash") -join "`n"
if ($body -cne $want) { Fail "the release body is '$body'" }
$one = New-TestingReleaseBody -Notes "S.`n`n## New`n- N." -Version '0.0.200.1' -Source $source -ZipHash $hash -LicenseFiles @('THIRD-PARTY-NOTICES.txt')
if (-not $one.Contains('The ZIP contains THIRD-PARTY-NOTICES.txt. ')) { Fail 'one license file is not named alone' }
foreach ($bad in @(@{ Source = 'a' * 39; Hash = $hash; Files = @('X') }, @{ Source = $source; Hash = 'B' * 64; Files = @('X') }, @{ Source = $source; Hash = $hash; Files = @() })) {
  $refused = $false
  try { New-TestingReleaseBody -Notes 'S.' -Version '0.0.200.1' -Source $bad.Source -ZipHash $bad.Hash -LicenseFiles $bad.Files | Out-Null } catch { $refused = $true }
  if (-not $refused) { Fail "a body with source '$($bad.Source)', hash '$($bad.Hash)' and $(@($bad.Files).Count) license files was made" }
}

# The comparison: line ends and trailing blank lines only.
Assert-TestingReleaseBody -Published ($want.Replace("`n", "`r`n") + "`r`n`r`n") -Expected $want
foreach ($changed in @($want.Replace('- N.', '- M.'), $want.Replace("`n## Install", "`n`n## Install"), $want.Substring(0, $want.Length - 1), ($want + "`nmore"), '')) {
  $refused = $false
  try { Assert-TestingReleaseBody -Published $changed -Expected $want } catch { $refused = $true }
  if (-not $refused) { Fail "a changed body passed: '$changed'" }
}

# The ZIP's license files: only those it holds, in a fixed order.
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($zipCase in @(@{ Name = 'both'; Entries = @('HUNT-POINTS-WIKI-LICENSE.txt', 'a.dll', 'THIRD-PARTY-NOTICES.txt'); Want = 'THIRD-PARTY-NOTICES.txt|HUNT-POINTS-WIKI-LICENSE.txt' },
                       @{ Name = 'notice-only'; Entries = @('a.dll', 'THIRD-PARTY-NOTICES.txt'); Want = 'THIRD-PARTY-NOTICES.txt' })) {
  $zip = Join-Path $base "zip-$($zipCase.Name).zip"
  $stream = [IO.File]::Open($zip, [IO.FileMode]::Create)
  try {
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    foreach ($entry in $zipCase.Entries) { $archive.CreateEntry($entry) | Out-Null }
    $archive.Dispose()
  } finally { $stream.Dispose() }
  $found = (Get-TestingZipLicenseFiles $zip) -join '|'
  if ($found -cne $zipCase.Want) { Fail "zip $($zipCase.Name): license files '$found'" }
}

# The publisher: no free notes file; the notes check before GitHub or packaging; the published text checked.
$publisher = [IO.File]::ReadAllText((Join-Path $root 'scripts/publish-testing-github-release.ps1'))
if ($publisher.Contains('NotesFile')) { Fail 'the publisher still takes a notes file of its own' }
$atNotes = $publisher.IndexOf('$notes = Get-TestingReleaseNotes -Root $root -Version $assemblyVersion')
$atFeed = $publisher.IndexOf('gh api "${endpoint}?ref=main"'); $atPackage = $publisher.IndexOf("'package.ps1'")
if ($atNotes -lt 0 -or $atFeed -lt 0 -or $atPackage -lt 0 -or $atNotes -gt $atFeed -or $atNotes -gt $atPackage) { Fail 'the publisher does not check the notes before reading GitHub and packaging' }
$atBody = $publisher.IndexOf('$body = New-TestingReleaseBody -Notes $notes -Version $assemblyVersion -Source $source -ZipHash $zipHash -LicenseFiles (Get-TestingZipLicenseFiles $zip)')
$atCreate = $publisher.IndexOf("'--notes-file',`$releaseNotes"); $atView = $publisher.IndexOf('$release = gh release view')
$atAssert = $publisher.IndexOf('Assert-TestingReleaseBody -Published $release.body -Expected $body')
if ($atBody -lt 0 -or $atCreate -lt $atBody -or $atView -lt $atCreate -or $atAssert -lt $atView -or $atAssert -gt $publisher.IndexOf('Invoke-WebRequest')) {
  Fail 'the publisher does not build the body from the notes and check the published text before downloading'
}

if ($failures.Count -gt 0) { throw ("Testing release body: " + ($failures -join '; ')) }
Write-Output "Testing release body: $($cases.Count) note cases, the real notes files, body, comparison, ZIP and publisher wiring passed."
