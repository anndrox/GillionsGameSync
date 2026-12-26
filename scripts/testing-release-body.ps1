# #1666: one source for a Testing release's text. The GitHub release body is the version's own notes file,
# docs/releases/notes/<version>.md (the text the update window shows), plus fixed lines: how to install, the license
# files in the ZIP, the technical page, the source commit and the ZIP hash. The long docs/releases/testing-<version>.md
# stays the technical page. Dot-source this file; it changes nothing by itself.

# The notes file for exactly this Testing version, as release text: its summary, then its sections as written.
# Refuses a version without notes of its own (next.md does not count: the release step names the file), a Stable note,
# or a file the update window could not read.
function Get-TestingReleaseNotes([string]$Root, [string]$Version) {
  if ($Version -cnotmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Give the four-part Testing version, not $Version." }
  $label = ([Version]$Version).ToString(4)
  $path = Join-Path $Root "docs/releases/notes/$label.md"
  if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
    throw "Testing $label has no notes of its own: write docs/releases/notes/$label.md with 'Channel: Testing' on line 2 (next.md is not used for a release)."
  }
  $lines = [IO.File]::ReadAllText($path).Replace("`r`n", "`n").Split("`n")
  if ($lines.Count -lt 3 -or $lines[0] -cne "# $label") { throw "$label.md: line 1 must be '# $label'." }
  if ($lines[1] -cne 'Channel: Testing') { throw "$label.md: line 2 must be 'Channel: Testing'; this is the Testing publisher." }
  $at = 2
  if ($lines[$at].StartsWith('Date: ', [StringComparison]::Ordinal)) { $at++ }
  if ($at -ge $lines.Count -or -not $lines[$at].StartsWith('Summary: ', [StringComparison]::Ordinal) -or $lines[$at].Length -le 9) {
    throw "$label.md: line $($at + 1) must be 'Summary: ' and one line of text."
  }
  $summary = $lines[$at].Substring(9)
  $rest = ($lines[($at + 1)..($lines.Count - 1)] -join "`n").Trim("`n")
  if (-not $rest.StartsWith('## ', [StringComparison]::Ordinal)) { throw "$label.md: the summary must be followed by a '## ' section." }
  $technical = Join-Path $Root "docs/releases/testing-$label.md"
  if (-not (Test-Path -LiteralPath $technical -PathType Leaf)) { throw "Testing $label has no technical page: docs/releases/testing-$label.md is missing." }
  return "$summary`n`n$rest"
}

# The whole release body. LicenseFiles: the license files the ZIP really holds, in the order given.
function New-TestingReleaseBody([string]$Notes, [string]$Version, [string]$Source, [string]$ZipHash, [string[]]$LicenseFiles) {
  if ($Source -cnotmatch '^[0-9a-f]{40}$') { throw 'The release body needs the full source commit.' }
  if ($ZipHash -cnotmatch '^[0-9a-f]{64}$') { throw 'The release body needs the ZIP SHA-256.' }
  if (@($LicenseFiles).Count -eq 0) { throw 'The ZIP contains no license file.' }
  if ($Version -cnotmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Give the four-part Testing version, not $Version." }
  $label = ([Version]$Version).ToString(4)
  $licenses = if (@($LicenseFiles).Count -eq 1) { $LicenseFiles[0] } else { (@($LicenseFiles)[0..(@($LicenseFiles).Count - 2)] -join ', ') + ' and ' + @($LicenseFiles)[-1] }
  return (@(
    $Notes.Trim("`n"),
    '',
    '## Install',
    '',
    'Gillions Game Sync Testing is for invited testers. How to add it to Dalamud: https://github.com/anndrox/GillionsGameSync-Testing#install',
    '',
    '## Licenses',
    '',
    "The ZIP contains $licenses. The plugin's own license is LICENSE in https://github.com/anndrox/GillionsGameSync.",
    '',
    '## Technical notes',
    '',
    "https://github.com/anndrox/GillionsGameSync/blob/$Source/docs/releases/testing-$label.md",
    '',
    "Source commit $Source",
    '',
    "ZIP SHA-256 $ZipHash"
  ) -join "`n")
}

# GitHub keeps the body as sent; line ends and trailing blank lines are the only differences allowed.
function Assert-TestingReleaseBody([string]$Published, [string]$Expected) {
  $a = "$Published".Replace("`r`n", "`n").TrimEnd()
  $b = "$Expected".Replace("`r`n", "`n").TrimEnd()
  if ($a -cne $b) { throw 'The Testing prerelease text differs from its notes file and the fixed lines.' }
}

# The license files in a built ZIP, in a fixed order.
function Get-TestingZipLicenseFiles([string]$Zip) {
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
  try { $names = @($archive.Entries | ForEach-Object FullName) } finally { $archive.Dispose() }
  return @(@('THIRD-PARTY-NOTICES.txt', 'HUNT-POINTS-WIKI-LICENSE.txt') | Where-Object { $names -contains $_ })
}
