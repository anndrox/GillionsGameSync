# The public release check, run as it is on releases made here: three files before 1.0.31.25, four or six from then on.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression.FileSystem
$work = Join-Path ([IO.Path]::GetTempPath()) ("gillions-release-check-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $work 'scripts'), (Join-Path $work 'data/releases') | Out-Null
$three = @('GillionsGameSync.deps.json', 'GillionsGameSync.dll', 'GillionsGameSync.json')
$notice = 'THIRD-PARTY-NOTICES.txt'; $points = 'hunt-spawn-points-wiki-v1.json'; $license = 'HUNT-POINTS-WIKI-LICENSE.txt'
$wrongFiles = 'The release ZIP does not contain the expected Dalamud package files.'

# Stands in for the network: the check downloads nothing.
function global:Invoke-WebRequest([switch]$UseBasicParsing, [string]$Uri, [string]$OutFile, [switch]$PassThru) {
  if ($Uri -ceq 'https://example.invalid/feed.json') { return @{ StatusCode = 200; Content = $global:GillionsFeed } }
  $bytes = if ($Uri.EndsWith('.png')) { [byte[]](137, 80, 78, 71, 13, 10, 26, 10) } elseif ($Uri.EndsWith('.zip')) { [IO.File]::ReadAllBytes($global:GillionsZip) } else { throw "Unexpected address: $Uri" }
  [IO.File]::WriteAllBytes($OutFile, $bytes)
  return @{ StatusCode = 200 }
}

function Test-Release([string]$Version, [string[]]$Files) {
  $global:GillionsZip = Join-Path $work ([Guid]::NewGuid().ToString('N') + '.zip')
  $archive = [IO.Compression.ZipFile]::Open($global:GillionsZip, 'Create')
  try {
    foreach ($file in $Files) {
      $writer = [IO.StreamWriter]::new($archive.CreateEntry($file).Open())
      try { $writer.Write("{`"InternalName`":`"GillionsGameSync`",`"AssemblyVersion`":`"$Version`"}") } finally { $writer.Dispose() }
    }
  } finally { $archive.Dispose() }
  $hash = (Get-FileHash -LiteralPath $global:GillionsZip -Algorithm SHA256).Hash.ToLowerInvariant()
  [IO.File]::WriteAllText((Join-Path $work "data/releases/v$Version.sha256"), "$hash  GillionsGameSync-$Version.zip`n")
  $link = "https://github.com/anndrox/GillionsGameSync/releases/download/v$Version/GillionsGameSync-$Version.zip"
  $global:GillionsFeed = ConvertTo-Json @(@{ InternalName = 'GillionsGameSync'; AssemblyVersion = $Version; RepoUrl = 'https://github.com/anndrox/GillionsGameSync'
      IconUrl = 'https://raw.githubusercontent.com/anndrox/GillionsGameSync/main/assets/GillionsGameSync-icon-v4.png'
      DownloadLink = $link; DownloadLinkInstall = $link; DownloadLinkUpdate = $link; DownloadLinkTesting = $link })
  try { return [string](& (Join-Path $work 'scripts/verify-public-stable-release.ps1') -Version $Version -ManifestUrl 'https://example.invalid/feed.json') }
  catch { return $_.Exception.Message }
}

try {
  Copy-Item -LiteralPath (Join-Path $root 'scripts/verify-public-stable-release.ps1') -Destination (Join-Path $work 'scripts')
  $cases = 0
  foreach ($case in @(
      @('1.0.31.24', $true, $three), @('1.0.31.24', $false, ($three + $notice)), @('1.0.31.24', $false, $three[0..1]),
      @('1.0.31.25', $false, $three), @('1.0.31.25', $true, ($three + $notice)), @('1.0.31.25', $false, ($three + $notice + $points)),
      @('1.0.31.26', $true, ($three + $notice + $points + $license)), @('1.0.31.26', $false, ($three + $points + $license)))) {
    $version, $accepted, $files = $case
    $answer = Test-Release $version $files
    $right = if ($accepted) { $answer.StartsWith("Public stable release verification passed: v$version ") } else { $answer -ceq $wrongFiles }
    if (-not $right) { throw "Release check, $version with $($files.Count) files: $answer" }
    $cases++
  }
  Write-Output "Public release check on made releases passed: $cases cases."
}
finally {
  Remove-Item -LiteralPath Function:\Invoke-WebRequest
  Remove-Variable -Scope Global -Name GillionsFeed, GillionsZip -ErrorAction SilentlyContinue
  Remove-Item -LiteralPath $work -Recurse -Force
}
