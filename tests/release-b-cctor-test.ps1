param(
  [Parameter(Mandatory = $true)][string[]]$Assemblies,
  [switch]$List
)
$ErrorActionPreference = "Stop"
# Release B item 2(a), design D3: pre-JIT may run beforefieldinit static constructors while compiling. Every type with a
# .cctor in the built DLLs must be in tests/release-b-cctor-reviewed.txt, so a new static initializer is reviewed (it must
# not read a Dalamud service or game memory) before pre-JIT can touch it. Metadata only: the DLL is never loaded.

$pluginRoot = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
Add-Type -AssemblyName System.Reflection.Metadata

function Get-TypeName($Reader, $Definition) {
  $name = $Reader.GetString($Definition.Name)
  $declaring = $Definition.GetDeclaringType()
  if (-not $declaring.IsNil) { return (Get-TypeName $Reader $Reader.GetTypeDefinition($declaring)) + "+" + $name }
  $namespace = $Reader.GetString($Definition.Namespace)
  if ($namespace) { return "$namespace.$name" }
  return $name
}

$found = [System.Collections.Generic.SortedDictionary[string, string]]::new([StringComparer]::Ordinal)
foreach ($path in $Assemblies) {
  $stream = [System.IO.File]::OpenRead((Resolve-Path -LiteralPath $path).Path)
  try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    foreach ($handle in $reader.TypeDefinitions) {
      $definition = $reader.GetTypeDefinition($handle)
      $hasCctor = $false
      foreach ($methodHandle in $definition.GetMethods()) {
        if ($reader.GetString($reader.GetMethodDefinition($methodHandle).Name) -ceq ".cctor") { $hasCctor = $true; break }
      }
      if (-not $hasCctor) { continue }
      $kind = if (($definition.Attributes -band [System.Reflection.TypeAttributes]::BeforeFieldInit) -ne 0) { "beforefieldinit" } else { "precise" }
      $found[(Get-TypeName $reader $definition)] = $kind
    }
    $pe.Dispose()
  } finally { $stream.Dispose() }
}
if ($found.Count -eq 0) { throw "No static constructors found: the assembly paths are wrong." }

if ($List) {
  foreach ($entry in $found.GetEnumerator()) { Write-Output "$($entry.Key)`t$($entry.Value)" }
  return
}

$reviewedPath = Join-Path $pluginRoot "tests/release-b-cctor-reviewed.txt"
$reviewed = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($line in Get-Content -LiteralPath $reviewedPath) {
  if (-not $line.Trim() -or $line.StartsWith("#")) { continue }
  [void]$reviewed.Add(($line -split "`t", 2)[0].Trim())
}
$missing = @($found.Keys | Where-Object { -not $reviewed.Contains($_) })
if ($missing.Count -gt 0) {
  throw "Static constructors not yet reviewed for pre-JIT (add each to tests/release-b-cctor-reviewed.txt after checking it reads no Dalamud service or game memory, or add its type to PreJit.ExcludedTypes): $($missing -join ', ')"
}
Write-Output "Release B static constructor review passed: $($found.Count) types with a .cctor, all reviewed."
