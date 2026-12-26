param()

# PP 12-26 (#1666): scripts/check-stable-notes.ps1 refuses a Stable version without notes of its own. One fixture
# folder per case under the ignored artifacts/ folder; each run rewrites the same files and deletes nothing.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$check = Join-Path $root 'scripts/check-stable-notes.ps1'
$base = Join-Path $root 'artifacts/stable-notes-check-test'

function Note([string]$Name, [string]$Channel) {
  "# $Name`nChannel: $Channel`nSummary: Fixture.`n`n## Fixed`n- A fixture line.`n"
}

# name, version, files (file name -> text, or $null for no notes folder), expected: the passing file or a refusal text
$cases = @(
  @{ Name = 'testing-next-only'; Version = '1.0.31.26'; Files = @{ 'next.md' = (Note 'next' 'Testing') }; Refused = 'has no notes of its own' },
  @{ Name = 'stable-next'; Version = '1.0.31.26'; Files = @{ 'next.md' = (Note 'next' 'Stable') }; Passes = 'next.md' },
  @{ Name = 'stable-versioned'; Version = '1.0.31.26'; Files = @{ '1.0.31.26.md' = (Note '1.0.31.26' 'Stable'); 'next.md' = (Note 'next' 'Testing') }; Passes = '1.0.31.26.md' },
  @{ Name = 'stable-other-version'; Version = '1.0.31.26'; Files = @{ '1.0.31.25.md' = (Note '1.0.31.25' 'Stable') }; Refused = 'has no notes of its own' },
  @{ Name = 'testing-same-version'; Version = '1.0.31.26'; Files = @{ '1.0.31.26.md' = (Note '1.0.31.26' 'Testing') }; Refused = 'has no notes of its own' },
  @{ Name = 'two-stable'; Version = '1.0.31.26'; Files = @{ '1.0.31.26.md' = (Note '1.0.31.26' 'Stable'); 'next.md' = (Note 'next' 'Stable') }; Refused = 'has two notes files' },
  @{ Name = 'three-part'; Version = '1.0.32'; Files = @{ '1.0.32.0.md' = (Note '1.0.32.0' 'Stable') }; Passes = '1.0.32.0.md' },
  @{ Name = 'bad-title'; Version = '1.0.31.26'; Files = @{ 'next.md' = (Note 'other' 'Stable') }; Refused = "line 1 must be '# next'" },
  @{ Name = 'no-notes-folder'; Version = '1.0.31.26'; Files = $null; Refused = 'docs/releases/notes is missing' }
)

$failures = @()
foreach ($case in $cases) {
  $caseRoot = Join-Path $base $case.Name
  New-Item -ItemType Directory -Path $caseRoot -Force | Out-Null
  $notes = Join-Path $caseRoot 'docs/releases/notes'
  if ($null -ne $case.Files) {
    New-Item -ItemType Directory -Path $notes -Force | Out-Null
    foreach ($entry in $case.Files.GetEnumerator()) {
      [IO.File]::WriteAllText((Join-Path $notes $entry.Key), $entry.Value, [Text.UTF8Encoding]::new($false))
    }
    $present = @(Get-ChildItem -LiteralPath $notes -File | ForEach-Object Name | Sort-Object)
    $wanted = @($case.Files.Keys | Sort-Object)
    if (($present -join '|') -cne ($wanted -join '|')) {
      throw "Fixture $($case.Name) holds other files ($($present -join ', ')); remove artifacts/stable-notes-check-test by hand."
    }
  } elseif (Test-Path -LiteralPath $notes) {
    throw "Fixture $($case.Name) must have no notes folder; remove artifacts/stable-notes-check-test by hand."
  }

  $output = $null; $refusal = $null
  try { $output = & $check -Version $case.Version -Root $caseRoot } catch { $refusal = $_.Exception.Message }
  if ($case.ContainsKey('Passes')) {
    if ($null -ne $refusal -or ($output -cne "StableNotes=$($case.Passes)")) { $failures += "$($case.Name): expected to pass with $($case.Passes), got '$output' '$refusal'" }
  } else {
    if ($null -eq $refusal -or -not $refusal.Contains($case.Refused)) { $failures += "$($case.Name): expected a refusal with '$($case.Refused)', got '$output' '$refusal'" }
  }
}

# Both Stable scripts run the check before they build or publish anything.
$prepare = [IO.File]::ReadAllText((Join-Path $root 'scripts/prepare-stable-github-release.ps1'))
$publish = [IO.File]::ReadAllText((Join-Path $root 'scripts/publish-stable-github-release.ps1'))
$call = "& (Join-Path `$PSScriptRoot 'check-stable-notes.ps1') -Version `$Version"
$atPrepare = $prepare.IndexOf($call); $atPackage = $prepare.IndexOf("'package.ps1'")
if ($atPrepare -lt 0 -or $atPackage -lt 0 -or $atPrepare -gt $atPackage) { $failures += 'prepare-stable-github-release.ps1 does not run the Stable notes check before packaging.' }
$atPublish = $publish.IndexOf($call); $atGh = $publish.IndexOf('Get-Command gh')
if ($atPublish -lt 0 -or $atGh -lt 0 -or $atPublish -gt $atGh) { $failures += 'publish-stable-github-release.ps1 does not run the Stable notes check first.' }

if ($failures.Count -gt 0) { throw ("Stable notes check: " + ($failures -join '; ')) }
Write-Output "Stable notes check: $($cases.Count) cases and both Stable scripts passed."
