"""Release B (12-06), design v2: the feature isolation suite must catch a broken breaker or broken budgets.

Point 6: a threshold of 2, the 60 s window dropped, episodes replaced by raw throws, the Reviewer's 1 s join removed.
Point 9: a budget off by 10x, a p95 read from the upper edge, hysteresis removed (1 minute, or 100% instead of 80%),
and a deferred feature counted at zero in the frame total (D4).

Copies the suite and its linked sources to a temp folder, applies one mutation at a time, builds and runs it there,
and requires a completed run with at least one expected named failure. The working tree is never modified.
A build error or a missing summary line is an error, not a catch.
"""
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
at = lambda name: next((root / 'src').rglob(name)).relative_to(root)  # a source's place, from its bare name
project = 'GillionsGameSync.FeatureIsolationTests'
sources = ['FeatureIsolation.cs', 'BackgroundObservation.cs', 'PreJit.cs', 'SyncReliability.cs', 'SyncJournal.cs',
           'HuntSyncOutbox.cs', 'SyncTransportPolicy.cs']
F = 'FeatureIsolation.cs'
mutations = [
    ('threshold of 2 episodes', F,
     'internal const int EpisodesToPause = 3;', 'internal const int EpisodesToPause = 2;', ['F3']),
    ('60 s window dropped', F,
     'if (now - slot.Starts[slot.StartCursor] <= EpisodeWindowMilliseconds)', 'if (true)', ['F4']),
    ('episodes replaced by raw throws', F,
     'if (!slot.InEpisode) {', 'if (true) {', ['F1']),
    ("Reviewer's 1 s join removed", F,
     'internal const long EpisodeJoinMilliseconds = 1_000;', 'internal const long EpisodeJoinMilliseconds = 0;', ['F7']),
    ('budget off by 10x', F,
     'internal const int FeatureBudgetMicroseconds = 512;', 'internal const int FeatureBudgetMicroseconds = 5120;', ['B1', 'B4']),
    ('p95 read from the upper edge', F,
     'if (Histogram.LowerMicroseconds(p95Bucket) >= budgetMicroseconds) {', 'if (Histogram.UpperMicroseconds(p95Bucket) >= budgetMicroseconds) {', ['B4']),
    ('hysteresis removed: one minute under comes back', F,
     'internal const int BackUnderMinutes = 2;', 'internal const int BackUnderMinutes = 1;', ['B8']),
    ('hysteresis removed: back at 100% instead of 80%', F,
     'internal const double BackUnderFraction = 0.8;', 'internal const double BackUnderFraction = 1.0;', ['B8']),
    ('D4: a deferred feature counts zero in the frame total', F,
     '            frameTotal += slot.LastCost;\n', '', ['B6']),
    # 0.0.121: B10 now takes the least of three allocation windows (a one-off tiered-JIT allocation); it must still catch
    # an allocation on every gate call.
    ('0.0.121: the gate allocates on every call', F,
     'internal Gate Enter(string component, out object handle) {', 'internal Gate Enter(string component, out object handle) { GC.KeepAlive(new object());', ['B10']),
    # 0.0.121 item 4: the load hold, its cap, the stagger and the warm-up.
    ('0.0.121: no load hold', F,
     'if (now - startedMilliseconds < CapMilliseconds) { HeldFrames++; return true; }', 'if (HeldFrames < 0) { HeldFrames++; return true; }', ['L1']),
    ('0.0.121: no 5 s cap', F,
     'internal const long CapMilliseconds = 5_000;', 'internal const long CapMilliseconds = long.MaxValue / 4;', ['L2']),
    ('0.0.121: no stagger', F,
     'frame - staggerFirst + 1 < slot.StaggerFrame) return Gate.Deferred;', 'slot.StaggerFrame < 0) return Gate.Deferred;', ['L4', 'L6']),
    ('0.0.121: the stagger never ends', F,
     '        if (staggerFirst > 0 && frame - staggerFirst >= FeatureRegistry.StaggerFrames) staggerFirst = 0;\n', '', ['L4']),
    ('0.0.121: session context staggered (Reviewer condition d)', F,
     '["Hunt observation"] = 2, ["Hunt bills"] = 2,', '["session context"] = 2, ["Hunt observation"] = 2, ["Hunt bills"] = 2,', ['L4', 'L5']),
    ('0.0.121: a Hunt reader before the first observation', F,
     '["Hunt observation"] = 2, ["Hunt bills"] = 2,', '["Hunt observation"] = 2, ["Hunt bills"] = 1,', ['L4']),
    ('0.0.121: the warm-up ignores cancel', 'PreJit.cs',
     '            if (token.IsCancellationRequested) return new("", Elapsed(started), failed, true);\n', '', ['L7']),
    # Reviewer D1 (12-06): private uploads sends presence itself, so it starts on frame 3 with the other senders.
    ('0.0.121 D1: private uploads back on frame 2', F,
     '["travel upload"] = 3, ["private uploads"] = 3,', '["travel upload"] = 3, ["private uploads"] = 2,', ['L4']),
]


def run(folder):
    build = subprocess.run(['dotnet', 'build', '-c', 'Release', '-nologo', '-v', 'q'], cwd=folder, capture_output=True, text=True)
    if build.returncode != 0:
        raise SystemExit('Mutation build failed (not a catch):\n' + build.stdout[-2000:] + build.stderr[-2000:])
    dll = folder / 'bin' / 'Release' / 'net10.0-windows' / (project + '.dll')
    result = subprocess.run(['dotnet', str(dll)], cwd=folder, capture_output=True, text=True, encoding='utf-8', errors='replace')
    summary = re.search(r'Feature isolation fixtures: (\d+)/(\d+) passed', result.stdout)
    if summary is None:
        raise SystemExit('Mutation run gave no summary (not a catch):\n' + result.stdout[-2000:] + result.stderr[-2000:])
    failed = re.findall(r'^FAIL (\S+)', result.stdout, re.M)
    return result.returncode, failed, summary.group(0)


with tempfile.TemporaryDirectory(prefix='gillions-isolation-mutation-') as temp:
    base = Path(temp)
    tests = base / 'tests' / project
    shutil.copytree(root / 'tests' / project, tests, ignore=shutil.ignore_patterns('bin', 'obj'))
    for name in sources:
        (base / at(name)).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(root / at(name), base / at(name))
    code, failed, summary = run(tests)
    if code != 0 or failed:
        raise SystemExit(f'Unmutated copy failed ({summary}; {failed}); the mutation check cannot judge.')
    for label, name, before, after, expected in mutations:
        original = (root / at(name)).read_text(encoding='utf-8')
        if original.count(before) != 1:
            raise SystemExit(f'Mutation anchor missing for "{label}" in {name}.')
        (base / at(name)).write_text(original.replace(before, after), encoding='utf-8', newline='')
        code, failed, summary = run(tests)
        (base / at(name)).write_text(original, encoding='utf-8', newline='')
        caught = [case for case in expected if case in failed]
        if code == 0 or not caught:
            raise SystemExit(f'Feature isolation suite missed the mutation "{label}" ({summary}; failed: {failed}).')
        print(f'Mutation caught: {label} -> {", ".join(caught)} ({summary}; all failed: {", ".join(failed)}).')

# Reviewer D1/D2 (12-06): plugin wiring the fixtures can't compile is held by the release B contract test instead.
contract_mutations = [
    ('D1: the travel refusal call dropped', 'Plugin.cs',
     '                Isolation.Refused(SyncCategory.Travel, (error as GillionsHttpException)?.ServerCode);\n', '',
     'Travel refusals must reach the breaker.'),
    ('D1: the FATE response refusal call dropped', 'Plugin.cs',
     '                if(named && responseStatus is not (200 or 201)) Isolation.Refused(SyncCategory.Fate,code);\n', '',
     'FATE response refusals must reach the breaker.'),
    ('D2: Sync now runs a paused Hunt read', 'Plugin.cs',
     'if (PersonalEnabled("hunt_bills") && !Isolation.IsPaused("Hunt observation")) {', 'if (PersonalEnabled("hunt_bills")) {',
     'Sync now must not run a paused Hunt read.'),
    # 0.0.121 wiring (Reviewer conditions on items 3 and 4).
    ('0.0.121 (c): local consent skipped on held frames', 'Plugin.cs',
     '        try { NoteLocalConsent(); } catch (Exception error) { backgroundObservation.Report("sharing permissions", error); }\n', '',
     'Local consent must be noted on every frame, before the load hold'),
    ('0.0.121: the load hold dropped', 'Plugin.cs',
     '        if (HoldForWarmUp()) return;\n', '', 'One load hold, in OnFrameworkUpdate.'),
    ('0.0.121: the warm-up worker logs after cancel', 'PluginFeatureIsolation.cs',
     '            if (token.IsCancellationRequested) return;\n', '', 'The warm-up worker must check cancellation'),
    ('0.0.121: presence built on the frame again', 'Plugin.cs',
     '_ = Task.Run(() => SendRetainerPresenceAsync(permit, presence, frame));', '_ = SendRetainerPresenceAsync(permit, presence, frame);',
     'Presence must build and send on a worker.'),
    ('0.0.121: the presence worker reads frame state', 'Plugin.cs',
     'var requestFocus = frame.RequestFocus;', 'var requestFocus = HuntFocusEligible();',
     'must not read HuntFocusEligible('),
    # Reviewer D1 (12-06): every presence call site belongs to a component on stagger frame 3.
    ('0.0.121 D1: private uploads back on frame 2', 'FeatureIsolation.cs',
     '["travel upload"] = 3, ["private uploads"] = 3,', '["travel upload"] = 3, ["private uploads"] = 2,',
     'Presence can be sent by "private uploads" before stagger frame 3'),
    ('0.0.121 D1: a frame-2 component sends presence in its own gate', 'Plugin.cs',
     'Observe("dashboard", now, static (plugin, at) => plugin.dashboardLocal.Tick(at));',
     'Observe("dashboard", now, static (plugin, at) => { plugin.dashboardLocal.Tick(at); plugin.SendCurrentRetainerPresence(plugin.activeRetainerCharacterContentId, at); });',
     'Presence can be sent by "dashboard" before stagger frame 3'),
    ('0.0.121 D1: a frame-2 component sends presence through its tick method', 'PluginHuntSplit.cs',
     '    private void TickHuntSplit(DateTime now) {',
     '    private void TickHuntSplit(DateTime now) { SendCurrentRetainerPresence(activeRetainerCharacterContentId, now);',
     'Presence can be sent by "Hunt bills" before stagger frame 3'),
]


def unwrapped(text):
    """PP 12-26: pwsh's error view wraps a thrown message at the console width (narrower on Linux than in CI) and puts a
    '     | ' gutter and colour codes on each wrapped line. Join it back to the message itself, so a mutation is judged by
    what the contract said, never by where pwsh broke the line."""
    text = re.sub(r'\x1b\[[0-9;?]*[A-Za-z]', '', text)
    text = re.sub(r'\n\s*\|[ \t]?', ' ', text)
    return re.sub(r'\s+', ' ', text)


def contract(folder):
    result = subprocess.run(['pwsh', '-NoProfile', '-File', str(folder / 'tests' / 'release-b-contract-test.ps1')],
                            capture_output=True, text=True, encoding='utf-8', errors='replace')
    return result.returncode, result.stdout + result.stderr


# The unwrapping joins a wrapped message and still keeps a missing one missing.
wrapped = ('\x1b[31;1mException: x.ps1:176\x1b[0m\nLine |\n 176 | throw\n     | \x1b[31;1mSendRetainerPresenceAsync runs on a worker and must not read\x1b[0m\n'
           '     | \x1b[31;1mHuntFocusEligible( (capture it on the frame).\x1b[0m\n')
assert unwrapped('must not read HuntFocusEligible(') in unwrapped(wrapped), 'the unwrapping lost a wrapped message'
assert unwrapped('must not read AwarenessWorld(') not in unwrapped(wrapped), 'the unwrapping found a message that is not there'

with tempfile.TemporaryDirectory(prefix='gillions-contract-mutation-') as temp:
    base = Path(temp)
    (base / 'tests').mkdir()
    shutil.copy2(root / 'tests' / 'release-b-contract-test.ps1', base / 'tests' / 'release-b-contract-test.ps1')
    shutil.copytree(root / 'src', base / 'src')
    shutil.copytree(root / 'docs', base / 'docs')
    code, output = contract(base)
    if code != 0 or 'Release B contract test passed.' not in output:
        raise SystemExit('Unmutated contract copy failed; the mutation check cannot judge:\n' + output[-2000:])
    for label, name, before, after, expected in contract_mutations:
        original = (root / at(name)).read_text(encoding='utf-8')
        if original.count(before) != 1:
            raise SystemExit(f'Mutation anchor missing for "{label}" in {name}.')
        (base / at(name)).write_text(original.replace(before, after), encoding='utf-8', newline='')
        code, output = contract(base)
        (base / at(name)).write_text(original, encoding='utf-8', newline='')
        if code == 0 or unwrapped(expected) not in unwrapped(output):
            raise SystemExit(f'Release B contract missed the mutation "{label}":\n' + output[-1500:])
        print(f'Mutation caught: {label} -> contract "{expected}"')
print('Feature isolation mutation check PASS: every breaker and budget mutation in design v2, the D1/D2 wiring, and the 0.0.121 hold, stagger and presence wiring, is caught.')
