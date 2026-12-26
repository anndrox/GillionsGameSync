"""Release A point 5: the outage suite must catch a broken retry schedule, contact gate, not-current spiral, false dropped line or SITE_BUSY pause.

Copies the suite and its linked sources to a temp folder, applies one mutation at a time,
builds and runs it there, and requires a completed run with at least one named failure.
The working tree is never modified. A build error or a missing summary line is an error,
not a catch.
"""
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parents[1]
at = lambda name: next((root / 'src').rglob(name)).relative_to(root)  # a source's place, from its bare name
project = 'GillionsGameSync.SyncReliabilityTests'
sources = ['SyncReliability.cs', 'SyncJournal.cs', 'HuntSyncOutbox.cs', 'SyncTransportPolicy.cs', 'FeatureIsolation.cs']
mutations = [
    ('retry schedule: 60 s step becomes 600 s', 'SyncReliability.cs',
     'internal static readonly int[] ShortSeconds = [5, 15, 30, 60];',
     'internal static readonly int[] ShortSeconds = [5, 15, 30, 600];',
     ['T19', 'O1']),
    ('contact gate: categories send while contact is lost', 'SyncReliability.cs',
     '!Lost && now >= BackAt + (long)category * StepMilliseconds;',
     'now >= BackAt + (long)category * StepMilliseconds;',
     ['T3', 'O1']),
    ('not current climbs the old 5-300 s schedule (slow uplink spiral)', 'SyncTransportPolicy.cs',
     'until = now + (tries < 3 ? 1000 : (long)TransportRetryPolicy.NotCurrentWait(tries).TotalMilliseconds);',
     'until = now + (tries < 3 ? 1000 : (long)TransportRetryPolicy.Jittered(Math.Min(300, 5 << Math.Min(tries - 3, 6))).TotalMilliseconds);',
     ['O8']),
    ('journal: a retried "not current" is written as dropped', 'SyncReliability.cs',
     'Classify(error) == SyncFailureKind.Refusal && !Resampled(error) ? JournalEvent.Dropped : JournalEvent.Retry;',
     'Classify(error) == SyncFailureKind.Refusal ? JournalEvent.Dropped : JournalEvent.Retry;',
     ['T23', 'O8']),
    ('a Gillions SITE_BUSY 503 (Retry-After 2-5 s) takes the old doubling schedule (a pause)', 'SyncReliability.cs',
     '&& after <= TimeSpan.FromSeconds(ShortServerWaitLimitSeconds);',
     '&& after < TimeSpan.Zero;',
     ['T23', 'O8b']),
    ('R1 F1(a): past the clamp the notice is not held (says delayed while Site refuses)', 'SyncReliability.cs',
     'bool stalled = Stalled(clock) || refused;', 'bool stalled = Stalled(clock);',
     ['HC4']),
    ('R1 F1(b): a non-clock wait counts toward held', 'SyncReliability.cs',
     'internal void Released() => heldSince = null;', 'internal void Released() { }',
     ['HC5']),
]

def run(folder):
    build = subprocess.run(['dotnet', 'build', '-c', 'Release', '-nologo', '-v', 'q'], cwd=folder,
                           capture_output=True, text=True)
    if build.returncode != 0:
        raise SystemExit('Mutation build failed (not a catch):\n' + build.stdout[-2000:] + build.stderr[-2000:])
    dll = folder / 'bin' / 'Release' / 'net10.0-windows' / (project + '.dll')
    result = subprocess.run(['dotnet', str(dll)], cwd=folder, capture_output=True, text=True)
    summary = re.search(r'Sync reliability fixtures: (\d+)/(\d+) passed', result.stdout)
    if summary is None:
        raise SystemExit('Mutation run gave no summary (not a catch):\n' + result.stdout[-2000:] + result.stderr[-2000:])
    failed = re.findall(r'^FAIL (\S+)', result.stdout, re.M)
    return result.returncode, failed, summary.group(0)

with tempfile.TemporaryDirectory(prefix='gillions-mutation-') as temp:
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
            raise SystemExit(f'Outage suite missed the mutation "{label}" ({summary}; failed: {failed}).')
        print(f'Mutation caught: {label} -> {", ".join(caught)} ({summary}).')
print('Outage suite mutation check PASS: a broken retry schedule, a broken contact gate, a not-current backoff spiral, a false dropped journal line and a SITE_BUSY pause are all caught.')
