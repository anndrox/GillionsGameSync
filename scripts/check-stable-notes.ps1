param(
  [Parameter(Mandatory = $true)]
  [ValidatePattern('^\d+\.\d+\.\d+(?:\.\d+)?$')]
  [string]$Version,

  [string]$Root = (Split-Path -Parent $PSScriptRoot)
)

# PP 12-26 (#1666): a Stable release needs its own update notes. The build embeds docs/releases/notes/*.md and the
# update window shows only the notes of its own channel, so Testing notes open nothing in a Stable build. Refuse a
# Stable version unless exactly one notes file is for it: "<version>.md" or "next.md" (next takes the version being
# built), with "Channel: Stable" on line 2. Two such files would stop the plugin's notes ("two notes files for").
$ErrorActionPreference = 'Stop'
$building = [Version]$Version
if ($Version.Split('.').Count -eq 3) { $building = [Version]"$Version.0" }
$label = $building.ToString(4)
$directory = Join-Path $Root 'docs/releases/notes'
if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
  throw "Stable $label has no notes: docs/releases/notes is missing."
}

$found = @()
foreach ($file in @(Get-ChildItem -LiteralPath $directory -Filter '*.md' -File)) {
  $name = $file.BaseName
  $forThis = $false
  if ($name -ceq 'next') { $forThis = $true }
  else {
    $parsed = $null
    if ($name.Split('.').Count -eq 4 -and [Version]::TryParse($name, [ref]$parsed) -and $parsed -eq $building) { $forThis = $true }
  }
  if (-not $forThis) { continue }
  $lines = [IO.File]::ReadAllText($file.FullName).Replace("`r`n", "`n").Split("`n")
  if ($lines.Count -lt 2 -or $lines[0] -cne "# $name") { throw "$($file.Name): line 1 must be '# $name'." }
  if ($lines[1] -ceq 'Channel: Stable') { $found += $file.Name }
}

if ($found.Count -eq 0) {
  throw "Stable $label has no notes of its own: write docs/releases/notes/$label.md (or next.md) with 'Channel: Stable' on line 2. Testing notes are never shown in a Stable build."
}
if ($found.Count -gt 1) {
  throw "Stable $label has two notes files ($($found -join ', ')); keep one."
}
Write-Output "StableNotes=$($found[0])"
