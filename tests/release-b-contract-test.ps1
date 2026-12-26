$ErrorActionPreference = "Stop"
# Release B (12-06): the installer's Open button, one native-collection summary line per scope, and game-scoped drop-test docs.

$pluginRoot = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
$pluginSource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Core/Plugin.cs") -Raw

function Assert-Contains([string]$Text, [string]$Needle, [string]$Message) {
  if ($Text.IndexOf($Needle, [StringComparison]::Ordinal) -lt 0) { throw $Message }
}
function Assert-Count([string]$Text, [string]$Needle, [int]$Want, [string]$Message) {
  $count = ([regex]::Matches($Text, [regex]::Escape($Needle))).Count
  if ($count -ne $Want) { throw "$Message (found $count, want $Want)" }
}

# 1. Open button: OpenMainUi is added once beside OpenConfigUi, removed once in Dispose, and opens the main window.
Assert-Count $pluginSource "UiBuilder.OpenMainUi += OpenMain;" 1 "OpenMainUi must be hooked exactly once."
Assert-Count $pluginSource "UiBuilder.OpenMainUi -= OpenMain;" 1 "OpenMainUi must be unhooked exactly once."
Assert-Count $pluginSource "UiBuilder.OpenConfigUi += OpenSettings;" 1 "OpenConfigUi must stay hooked exactly once."
Assert-Count $pluginSource "UiBuilder.OpenConfigUi -= OpenSettings;" 1 "OpenConfigUi must stay unhooked exactly once."
$ctorHook = $pluginSource.IndexOf("UiBuilder.OpenMainUi += OpenMain;", [StringComparison]::Ordinal)
$frameworkHook = $pluginSource.IndexOf("framework.Update += OnFrameworkUpdate;", [StringComparison]::Ordinal)
if ($ctorHook -lt 0 -or $frameworkHook -le $ctorHook) { throw "OpenMainUi must be hooked in the constructor, before the framework update." }
$dispose = $pluginSource.IndexOf("UiBuilder.OpenConfigUi -= OpenSettings;", [StringComparison]::Ordinal)
$unhook = $pluginSource.IndexOf("UiBuilder.OpenMainUi -= OpenMain;", [StringComparison]::Ordinal)
if ($unhook -lt $dispose -or $unhook - $dispose -gt 200) { throw "OpenMainUi must be unhooked beside OpenConfigUi in Dispose." }
Assert-Contains $pluginSource "private void OpenMain() { publicUi.ShowMain(); settingsVisible = publicUi.Visible; }" "Open must show the main window, not settings."
if ($pluginSource -match '#if[^\n]*\n[^#]*OpenMainUi \+=') { throw "OpenMainUi must be hooked for every build, not under a build condition." }

# 3. Native collection: per-tick detail is Debug only; the INF diagnostics line is one summary per scope after the loop.
Assert-Count $pluginSource 'RecordDiagnostic($"Native collection' 0 "The per-tick INF native collection line must be gone."
Assert-Count $pluginSource "RecordDiagnostic(NativeCollectionSummary(scope, collectTicks, collectTotalMs, collectMaxMs));" 1 "One native collection summary per scope."
$loopEnd = $pluginSource.IndexOf("delayTicks: 1, cancellationToken: permit.Cancellation", [StringComparison]::Ordinal)
$summary = $pluginSource.IndexOf("RecordDiagnostic(NativeCollectionSummary(", [StringComparison]::Ordinal)
if ($loopEnd -lt 0 -or $summary -le $loopEnd) { throw "The native collection summary must be written after the per-tick loop, not inside it." }
$finallyStart = $pluginSource.LastIndexOf("} finally {", $loopEnd, [StringComparison]::Ordinal)
$finallyBody = $pluginSource.Substring($finallyStart, $loopEnd - $finallyStart)
if ($finallyBody -match 'RecordDiagnostic\(|log\.Information') { throw "The per-tick finally must not log at INF." }
Assert-Contains $finallyBody "log.Debug(" "Per-tick native collection detail must stay available at Debug."

# 4. Drop-test docs: every GillionsDropTest block rule in a release doc is scoped to the game. 0.0.119's published notes are a record.
$docs = Get-ChildItem -LiteralPath (Join-Path $pluginRoot "docs") -Recurse -Filter *.md
foreach ($doc in $docs) {
  if ($doc.Name -ceq "testing-0.0.119.md") { continue }
  foreach ($line in Get-Content -LiteralPath $doc.FullName) {
    if ($line -match 'New-NetFirewallRule' -and $line -match 'GillionsDropTest' -and $line -notmatch '-Program\s+"[^"]*\\game\\ffxiv_dx11\.exe"') {
      throw "$($doc.Name): a GillionsDropTest rule must be scoped to the game with -Program ...\game\ffxiv_dx11.exe."
    }
  }
}

# Points 6 and 9: the registry names every Observe("...") and backgroundObservation.Run("...") literal, both ways.
$isolationSource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Core/FeatureIsolation.cs") -Raw
$registryBlock = $isolationSource.Substring($isolationSource.IndexOf("internal static readonly ComponentSpec[] All = [", [StringComparison]::Ordinal))
$registryBlock = $registryBlock.Substring(0, $registryBlock.IndexOf("];", [StringComparison]::Ordinal))
$registry = @{}
foreach ($match in [regex]::Matches($registryBlock, '(?:Core|Feature)\("([^"]+)"|new\("([^"]+)", ComponentKind\.(\w+)')) {
  $name = if ($match.Groups[1].Success) { $match.Groups[1].Value } else { $match.Groups[2].Value }
  $kind = if ($match.Value.StartsWith("Core(")) { "Core" } elseif ($match.Value.StartsWith("Feature(")) { "Feature" } else { $match.Groups[3].Value }
  if ($registry.ContainsKey($name)) { throw "Registry name '$name' is listed twice." }
  $registry[$name] = $kind
}
if ($registry.Count -lt 50) { throw "The registry parse found only $($registry.Count) names." }
$used = @{}
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $pluginRoot "src") -Recurse -Filter *.cs) {
  # Whole-line comments describe the calls; only code counts.
  $text = [regex]::Replace((Get-Content -LiteralPath $file.FullName -Raw), '(?m)^\s*//.*$', '')
  foreach ($match in [regex]::Matches($text, '(?:\bObserve|backgroundObservation\.Run)\("([^"]+)"')) {
    $used[$match.Groups[1].Value] = $file.Name
    if (-not $registry.ContainsKey($match.Groups[1].Value)) { throw "$($file.Name): component '$($match.Groups[1].Value)' is not in FeatureRegistry.All." }
  }
}
foreach ($name in $registry.Keys) { if (-not $used.ContainsKey($name)) { throw "FeatureRegistry.All names '$name', which no Observe or Run call uses." } }

# Answer 1: every consent path is core, so permission off clears and cancels while a feature is paused.
$consent = @("sharing permissions", "market permission", "travel permission", "Party Finder permission", "private upload cancellation",
  "private permission changes", "appearance permission", "connection status", "appearance reset", "Watched FATE reset", "desynthesis reset",
  "Hunt awareness reset", "Hunt observation reset", "travel reset", "Hunt map reset", "FATE reset", "Hunt coverage reset", "presence")
foreach ($name in $consent) { if ($registry[$name] -ne "Core") { throw "Consent or reset component '$name' must be core." } }
foreach ($name in @("framework update", "status display")) { if ($registry[$name] -ne "Container") { throw "'$name' must be a container." } }
$permissionsSource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Account/PluginPermissions.cs") -Raw
$isolationPartial = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Core/PluginFeatureIsolation.cs") -Raw
$privateCore = 'Observe("private permission changes", now, static (plugin, _) => plugin.ApplyPrivatePermissionChanges());'
Assert-Count $pluginSource $privateCore 1 "Private permission changes must run as their own core component."
if ($pluginSource.IndexOf($privateCore, [StringComparison]::Ordinal) -gt $pluginSource.IndexOf('backgroundObservation.Run("private uploads"', [StringComparison]::Ordinal)) {
  throw "Private permission changes must run before private uploads."
}
Assert-Contains $isolationPartial "personalCancellation.Remove(resource, out var canceled)) { canceled.Cancel(); canceled.Dispose(); }" "Permission off must still cancel in-flight private uploads."
Assert-Contains $pluginSource "if (!plugin.AppearanceAuthorized(at) && plugin.appearanceGrant is not null) plugin.PauseAppearance();" "Appearance permission off must apply while appearance is paused."
Assert-Contains $permissionsSource "if (!plugin.TravelEnabled) plugin.ClearTravelPending();" "Travel permission off must drop the pending sample while travel upload is paused."
Assert-Contains $pluginSource "|| PrivateLanePaused(resource)) continue;" "A refused private lane must stay paused in the dispatch loop."
Assert-Contains $pluginSource 'if (!PrivateLanePaused("hunt_bills")) TickHuntCoverage(now, prompt);' "A refused Hunt lane must not send coverage."
$huntSplitSource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Hunts/PluginHuntSplit.cs") -Raw
Assert-Contains $huntSplitSource '|| PrivateLanePaused("hunt_bills")) return false;' "A refused Hunt lane must not send Testing hunt splits."
Assert-Contains $pluginSource '!Isolation.IsPaused("private uploads"))' "Sync now must not resume paused private uploads."

# Counting lives in Run, never in Report (permission keys and upload names also reach Report).
$observation = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Sync/BackgroundObservation.cs") -Raw
$report = $observation.Substring($observation.IndexOf("internal void Report(", [StringComparison]::Ordinal))
if ($report -match 'Isolation') { throw "Report must never count toward a pause." }
Assert-Contains $pluginSource 'backgroundObservation.Run("Hunt observation", this, now, static (plugin, at) => plugin.TickHuntObservation(at), false);' "Hunt observation must run through the gate."
$reliabilitySource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Sync/PluginSyncReliability.cs") -Raw
Assert-Count $reliabilitySource "Isolation.Refused(category, (error as GillionsHttpException)?.ServerCode);" 1 "Build refusals are counted once in SyncFailed (Hunt and Submarine)."
# Reviewer D1: every row of Refused's mapping has a production call site. Travel and FATE don't reach SyncFailed.
$huntSplitAll = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Hunts/PluginHuntSplit.cs") -Raw
$productionSource = $pluginSource + $reliabilitySource + $huntSplitAll
if ($productionSource -notmatch 'SyncFailed\([^;]*SyncCategory\.Hunt') { throw "Hunt refusals must reach SyncFailed." }
if ($productionSource -notmatch 'SyncFailed\([^;]*SyncCategory\.Submarine') { throw "Submarine refusals must reach SyncFailed." }
Assert-Count $pluginSource "Isolation.Refused(SyncCategory.Travel, (error as GillionsHttpException)?.ServerCode);" 1 "Travel refusals must reach the breaker."
Assert-Count $pluginSource "if(named && responseStatus is not (200 or 201)) Isolation.Refused(SyncCategory.Fate,code);" 1 "FATE response refusals must reach the breaker."
Assert-Count $pluginSource "Isolation.Refused(SyncCategory.Fate,(error as GillionsHttpException)?.ServerCode);" 1 "FATE exception refusals must reach the breaker."
$travelCatch = $pluginSource.Substring($pluginSource.IndexOf("travelRetries.Failed(Environment.TickCount64, revision, error,", [StringComparison]::Ordinal) - 400, 900)
if ($travelCatch -notmatch '!PermitIsCurrent\(permit\)' -or $travelCatch -notmatch 'Isolation\.Refused\(SyncCategory\.Travel') { throw "The travel refusal count must sit inside the current-permit check." }
$fateCurrent = $pluginSource.IndexOf("if(!FateRequestCurrent(permit,binding,batch.Epoch,feature)) return;", [StringComparison]::Ordinal)
$fateRefused = $pluginSource.IndexOf("Isolation.Refused(SyncCategory.Fate,code);", [StringComparison]::Ordinal)
if ($fateCurrent -lt 0 -or $fateRefused -lt $fateCurrent -or $fateRefused - $fateCurrent -gt 300) { throw "The FATE refusal count must sit inside FateRequestCurrent." }
# Reviewer D2: Sync now doesn't run a paused Hunt read.
Assert-Contains $pluginSource 'if (PersonalEnabled("hunt_bills") && !Isolation.IsPaused("Hunt observation")) {' "Sync now must not run a paused Hunt read."

# Frames: begin before the first component, end after the status display; the breaker reads the disposing flag first.
$frame = $pluginSource.Substring($pluginSource.IndexOf("private void OnFrameworkUpdate(", [StringComparison]::Ordinal))
$frame = $frame.Substring(0, $frame.IndexOf("private bool Observe(", [StringComparison]::Ordinal))
if ($frame.IndexOf("Isolation.BeginFrame();") -gt $frame.IndexOf('Observe("sync reliability"')) { throw "BeginFrame must come before the first component." }
if ($frame.IndexOf("Isolation.EndFrame();") -lt $frame.IndexOf('Observe("status display"')) { throw "EndFrame must come after the status display." }
Assert-Contains $isolationPartial "Disposed = () => disposing || disposed," "The breaker must read the disposing flag."
$disposeStart = $pluginSource.IndexOf("public void Dispose() {", [StringComparison]::Ordinal)
if ($pluginSource.IndexOf("disposing = true;", $disposeStart, [StringComparison]::Ordinal) - $disposeStart -gt 80) { throw "Dispose must set disposing first." }
Assert-Contains $pluginSource "StopPreJit();" "Dispose must stop the pre-JIT worker."
Assert-Contains $isolationPartial "!worker.Wait(250)" "Dispose waits at most 250 ms for the pre-JIT worker."

# ---- 0.0.121 (handoffs\plugin\DESIGN-TESTING-0121-20261206.md, Reviewer PASS 418119f8 with conditions) ----
# Item 4 (c): local consent is noted on every frame, before the load hold; the hold comes before BeginFrame and every component.
Assert-Count $pluginSource "if (HoldForWarmUp()) return;" 1 "One load hold, in OnFrameworkUpdate."
$disposedAt = $frame.IndexOf("if (disposed) return;", [StringComparison]::Ordinal)
$consentAt = $frame.IndexOf("try { NoteLocalConsent(); }", [StringComparison]::Ordinal)
$holdAt = $frame.IndexOf("if (HoldForWarmUp()) return;", [StringComparison]::Ordinal)
if ($consentAt -lt 0 -or $consentAt -lt $disposedAt -or $holdAt -lt $consentAt) { throw "Local consent must be noted on every frame, before the load hold (Reviewer condition c)." }
if ($holdAt -gt $frame.IndexOf("Isolation.BeginFrame();", [StringComparison]::Ordinal)) { throw "The load hold must come before BeginFrame and every component." }
Assert-Count $isolationPartial "Isolation.ReleaseHold();" 1 "The stagger starts once, when the hold ends."
# Item 4: once Dispose has canceled it, the warm-up worker logs and stores nothing.
$worker = $isolationPartial.Substring($isolationPartial.IndexOf("private void StartPreJit() {", [StringComparison]::Ordinal))
$worker = $worker.Substring(0, $worker.IndexOf("private static PreJit.WarmStep[] HuntSheetWarmUp", [StringComparison]::Ordinal))
$canceledAt = $worker.IndexOf("if (token.IsCancellationRequested) return;", [StringComparison]::Ordinal)
if ($canceledAt -lt 0 -or $worker.IndexOf("warmUpSummary = summary;", [StringComparison]::Ordinal) -lt $canceledAt -or $worker.IndexOf("log.Information(", [StringComparison]::Ordinal) -lt $canceledAt) {
  throw "The warm-up worker must check cancellation before it stores or logs anything (Reviewer, item 4)."
}
if ($worker -match 'log\.(Information|Warning|Error|Debug|Verbose)\(' -and $worker -notmatch '&& !token\.IsCancellationRequested\)\s*\r?\n\s*log\.Information\(') { throw "The warm-up worker's late line must be guarded by the token." }
# Item 4: the sheets are warmed in the language the Hunt read uses (no language argument, as HuntBillLocalView calls them).
if ($isolationPartial -match 'Get(Subrow)?ExcelSheet<[^>]+>\(\s*[^)\s]') { throw "The warm-up must load the sheets with no language argument, as the Hunt read does." }
# Item 3: presence reads the game on the frame, builds and sends on a worker, and charges its frame-side dispatch to Presence.
Assert-Count $pluginSource "_ = Task.Run(() => SendRetainerPresenceAsync(permit, presence, frame));" 1 "Presence must build and send on a worker."
$presenceAsync = $pluginSource.Substring($pluginSource.IndexOf("private async Task SendRetainerPresenceAsync(", [StringComparison]::Ordinal))
$presenceAsync = $presenceAsync.Substring(0, $presenceAsync.IndexOf("private PresenceLocalPreferences? LocalPreferences()", [StringComparison]::Ordinal))
# Its framework.RunOnFrameworkThread(() => { ... }) and CommitAsync(permit, _ => { ... }) callbacks run on the frame
# (CommitAsync wraps RunOnFrameworkThread); only the rest runs on the worker.
Assert-Contains $pluginSource "await framework.RunOnFrameworkThread(() => { RequirePermit(permit); change(CurrentState); });" "CommitAsync must apply its change on the frame."
function Remove-FrameCallbacks([string]$Text) {
  while ($true) {
    $at = -1; $open = ""
    foreach ($candidate in @("framework.RunOnFrameworkThread(() => {", "CommitAsync(permit, _ => {")) {
      $found = $Text.IndexOf($candidate, [StringComparison]::Ordinal)
      if ($found -ge 0 -and ($at -lt 0 -or $found -lt $at)) { $at = $found; $open = $candidate }
    }
    if ($at -lt 0) { break }
    $depth = 0; $end = -1
    for ($i = $at + $open.Length - 1; $i -lt $Text.Length; $i++) {
      if ($Text[$i] -eq '{') { $depth++ } elseif ($Text[$i] -eq '}') { $depth--; if ($depth -eq 0) { $end = $i; break } }
    }
    if ($end -lt 0) { throw "Unbalanced frame callback in SendRetainerPresenceAsync." }
    $Text = $Text.Remove($at, $end - $at + 1)
  }
  return $Text
}
$presenceWorker = Remove-FrameCallbacks $presenceAsync
if ($presenceWorker.Length -ge $presenceAsync.Length) { throw "SendRetainerPresenceAsync no longer applies its answer on the frame." }
foreach ($frameOnly in @("HuntFocusEligible(", "AwarenessWorld(", "clientState.", "objects.", "CurrentState", "dataManager.")) {
  if ($presenceWorker.IndexOf($frameOnly, [StringComparison]::Ordinal) -ge 0) { throw "SendRetainerPresenceAsync runs on a worker and must not read $frameOnly (capture it on the frame)." }
}
Assert-Contains $pluginSource 'Isolation.Charge("presence", Stopwatch.GetTimestamp() - started);' "Presence's frame-side dispatch must be charged to the Presence row (Reviewer item 3a)."
# Item 3 (b): the presence document a worker reads holds no live mutable collection. Its arrays are fresh ([]) or
# RetainerCapabilities.Client, and its fingerprints NativeFingerprints.ByFamily; nothing in the plugin writes into those.
$allSource = (Get-ChildItem -LiteralPath (Join-Path $pluginRoot "src") -Recurse -Filter *.cs | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
if ($allSource -match 'RetainerCapabilities\.Client\s*\[|NativeFingerprints\.ByFamily\s*\[|\.Capabilities\s*\[[^\]]*\]\s*=|\.AppliedPlans\s*\[[^\]]*\]\s*=') { throw "Nothing may write into the presence document's shared arrays or dictionary." }
$presenceDoc = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Retainers/RetainerPresence.cs") -Raw
if ($presenceDoc -match '(?s)record RetainerPresenceDocument\(.*?\);' -and $Matches[0] -match '\b(List|Dictionary|HashSet|Queue|Stack)<') { throw "RetainerPresenceDocument must hold no mutable collection type." }
if ($pluginSource -notmatch 'presence = presence with \{ NativeFingerprints = NativeFingerprints\.ByFamily \};') { throw "The only change to the presence document is the generated fingerprint map." }
# Item 4, Reviewer D1 (12-06): presence never starts before stagger frame 3. Every SendCurrentRetainerPresence call is made
# by a component on frame 3: inside its own Observe/Run line, or inside a method whose every caller is one. The one other
# caller allowed is Sync now (user-driven), which runs the "private uploads" tick and is held to that component's frame.
$staggerSource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Core/FeatureIsolation.cs") -Raw
function Get-StaggerFrame([string]$Name) {
  if ($staggerSource -match ('\["' + [regex]::Escape($Name) + '"\] = (\d+)')) { return [int]$Matches[1] }
  return 1
}
$sourceLines = $allSource -split "`r?`n"
function Get-CallingComponent([int]$Index) {
  # The gate is on the call's own line, or on the line before when that statement continues onto the call's line.
  $previous = $(if ($Index -gt 0) { $sourceLines[$Index - 1] } else { "" })
  $context = $previous + " " + $sourceLines[$Index]
  if ($sourceLines[$Index] -match '(?:Observe|\.Run)\("([^"]+)"') { return $Matches[1] }
  if ($previous.TrimEnd() -match '(?:=>|,)$' -and $previous -match '(?:Observe|\.Run)\("([^"]+)"') { return $Matches[1] }
  if ($sourceLines[$Index].Trim() -eq "TickPersonalSync(DateTime.UtcNow, prompt: true);" -and
      $context.IndexOf('!Isolation.IsPaused("private uploads"))', [StringComparison]::Ordinal) -ge 0) { return "private uploads" }
  return $null
}
$presenceCallers = 0
for ($i = 0; $i -lt $sourceLines.Length; $i++) {
  $line = $sourceLines[$i]
  if ($line.IndexOf("SendCurrentRetainerPresence(", [StringComparison]::Ordinal) -lt 0 -or $line -match 'void SendCurrentRetainerPresence\(') { continue }
  $components = @()
  $direct = Get-CallingComponent $i
  if ($direct) { $components += $direct }
  else {
    $method = $null
    for ($j = $i; $j -ge 0; $j--) {
      if ($sourceLines[$j] -match '^\s{4}(?:private|internal|public|protected)\b[^=;(]*?\b(\w+)\s*\(') { $method = $Matches[1]; break }
    }
    if (-not $method) { throw "A SendCurrentRetainerPresence call is outside any method (line: $($line.Trim()))." }
    for ($k = 0; $k -lt $sourceLines.Length; $k++) {
      $caller = $sourceLines[$k]
      if ($caller.IndexOf("$method(", [StringComparison]::Ordinal) -lt 0 -or $caller -match ('\b(?:void|bool|Task)\s+' + $method + '\(')) { continue }
      $component = Get-CallingComponent $k
      if (-not $component) { throw "$method sends presence but is called outside a component gate (line: $($caller.Trim()))." }
      $components += $component
    }
    if ($components.Count -eq 0) { throw "$method sends presence but has no caller the contract can see." }
  }
  foreach ($component in $components) {
    if ((Get-StaggerFrame $component) -ne 3) { throw "Presence can be sent by `"$component`" before stagger frame 3 (Reviewer D1)." }
  }
  $presenceCallers++
}
if ($presenceCallers -lt 6) { throw "Expected at least 6 SendCurrentRetainerPresence call sites; found $presenceCallers." }
# Item 2: the refused-upload line is written where each response is read and in SyncFailed, through one gate.
$retriesSource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Sync/PluginUploadRetries.cs") -Raw
Assert-Contains $pluginSource 'if (refusalLines.Allow(failure, Environment.TickCount64) is { } line) log.Information("{Line}", line);' "Personal uploads must write the refused-upload line."
Assert-Contains $retriesSource 'if (refusalLines.Allow(error, Environment.TickCount64) is { } line) log.Information("{Line}", line);' "Snapshot uploads must write the refused-upload line."
Assert-Contains $reliabilitySource 'refusalLines.Allow(refused, now) is { } line' "SyncFailed must write the refused-upload line for the other categories."
if ($allSource -match 'JournalAdd\([^;]*SiteText') { throw "The Site's text must never reach the journal." }
# Item 1: every Hunt upload lane notes the bills it leaves out (coverage, legacy personal, split).
Assert-Count ($pluginSource + $huntSplitAll) "NoteSkippedHuntBills(" 3 "Each Hunt upload lane must note skipped bills."
# Item 1: the filter's version is the stamp's version (same expression, same assembly); the packaged test pins it to the User-Agent.
$billsSource = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Hunts/HuntBills.cs") -Raw
$localView = Get-Content -LiteralPath (Join-Path $pluginRoot "src/Hunts/HuntBillLocalView.cs") -Raw
Assert-Contains $localView 'private readonly string collectorVersion = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "unavailable";' "The Hunt bill stamp changed; recheck RunningCollectorVersion."
Assert-Contains $billsSource 'internal static readonly string RunningCollectorVersion = typeof(HuntBillRetentionPolicy).Assembly.GetName().Version?.ToString() ?? "unavailable";' "The upload filter must use the stamp's version expression."

Write-Output "Release B contract test passed."
