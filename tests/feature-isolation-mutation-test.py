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
        shutil.copy2(root / name, base / name)
    code, failed, summary = run(tests)
    if code != 0 or failed:
        raise SystemExit(f'Unmutated copy failed ({summary}; {failed}); the mutation check cannot judge.')
    for label, name, before, after, expected in mutations:
        original = (root / name).read_text(encoding='utf-8')
        if original.count(before) != 1:
            raise SystemExit(f'Mutation anchor missing for "{label}" in {name}.')
        (base / name).write_text(original.replace(before, after), encoding='utf-8', newline='')
        code, failed, summary = run(tests)
        (base / name).write_text(original, encoding='utf-8', newline='')
        caught = [case for case in expected if case in failed]
        if code == 0 or not caught:
            raise SystemExit(f'Feature isolation suite missed the mutation "{label}" ({summary}; failed: {failed}).')
        print(f'Mutation caught: {label} -> {", ".join(caught)} ({summary}; all failed: {", ".join(failed)}).')
print('Feature isolation mutation check PASS: every breaker and budget mutation in design v2 is caught.')
