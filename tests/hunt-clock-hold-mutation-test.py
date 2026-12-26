"""0.0.129.6 (owner 12-16; PP 12-19): HuntClockHoldTests must catch a lane that holds the newest read, ignores the hold,
sends a stale pinned sample, or sends one sample twice.

Copies PersonalStateTests and the sources it links to a temp folder, runs a CONTROL first (it must pass), then applies
one mutation at a time, builds and runs it there. A mutant counts as caught only when the run stops on the named check
(the line "Unhandled exception. System.Exception: <reason>" starts with the expected reason). A build error, a pass, or a
different failure is not a catch. The working tree is never modified.
"""
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
at = lambda name: next((root / 'src').rglob(name)).relative_to(root)  # a source's place, from its bare name
project = 'GillionsGameSync.PersonalStateTests'
mutations = [
    ('the hold waits on the newest read again (0.0.129.5 order)', 'HuntSplitUpload.cs',
     'held = preparation is not null && hold(preparation.Key.ObservedAtUtc) > TimeSpan.Zero;',
     'held = preparation is not null && hold(sample.ObservedAtUtc) > TimeSpan.Zero;',
     'HH1 ahead 2.5: 0 Hunt uploads in 10 minutes'),  # the Date-header rounding already starves 2.5 s
    ('the hold is ignored', 'HuntSplitUpload.cs',
     'held = preparation is not null && hold(preparation.Key.ObservedAtUtc) > TimeSpan.Zero;',
     'held = false;',
     'HH1 ahead 2.5: a sample reached Site from its future'),
    ('a held pinned sample is kept past UploadFresh (stale send)', 'HuntSplitUpload.cs',
     '''        if (pending is { } previous && IsCurrent(previous, revision, sample, now)
            && HuntBillItemCoverage.UploadFresh(previous.Key.ObservedAtUtc, now)) return previous;''',
     '''        if (pending is { } previous && IsCurrent(previous, revision, sample, now)) return previous;''',
     'HH3: the 14 s old pinned sample was sent stale instead of dropped'),
    ('an acknowledged preparation stays pending (sent twice)', 'HuntSplitUpload.cs',
     '''        if (preparation.Reconciles) nextHistory = clock + HistoryInterval;
        pending = null;''',
     '''        if (preparation.Reconciles) nextHistory = clock + HistoryInterval;''',
     'HH1 ahead 0: a sample was sent twice'),
]

def sources():
    text = (root / 'tests' / project / (project + '.csproj')).read_text(encoding='utf-8')
    names = re.findall(r'Compile Include="\.\./\.\./src/\w+/([^"/\\]+\.cs)"', text)
    assert len(names) >= 10 and 'HuntSplitUpload.cs' in names and 'SyncReliability.cs' in names, names
    return names

def run(folder):
    build = subprocess.run(['dotnet', 'build', '-c', 'Release', '-nologo', '-v', 'q', '-m:4'], cwd=folder,
                           capture_output=True, text=True)
    if build.returncode != 0:
        raise SystemExit('Mutation build failed (not a catch):\n' + build.stdout[-2000:] + build.stderr[-2000:])
    dll = folder / 'bin' / 'Release' / 'net10.0-windows' / (project + '.dll')
    result = subprocess.run(['dotnet', str(dll)], cwd=folder, capture_output=True, text=True)
    stopped = re.search(r'^Unhandled exception\. System\.Exception: (.*)$', result.stdout + result.stderr, re.M)
    passed = re.search(r'Hunt/private-state/patch/retention/transport fixtures passed: \d+', result.stdout)
    return result.returncode, (stopped.group(1) if stopped else None), passed is not None

with tempfile.TemporaryDirectory(prefix='gillions-clock-hold-mutation-') as temp:
    base = Path(temp)
    tests = base / 'tests' / project
    shutil.copytree(root / 'tests' / project, tests, ignore=shutil.ignore_patterns('bin', 'obj'))
    names = sources()
    for name in names:
        (base / at(name)).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(root / at(name), base / at(name))
    code, stopped, passed = run(tests)
    if code != 0 or stopped is not None or not passed:
        raise SystemExit(f'CONTROL failed (rc {code}, stopped {stopped!r}); fix the suite before mutating.')
    print('CONTROL passed.')
    caught = 0
    for label, name, before, after, reason in mutations:
        original = (root / at(name)).read_text(encoding='utf-8')
        if original.count(before) != 1:
            raise SystemExit(f'Mutation anchor for "{label}" not found exactly once in {name}.')
        (base / at(name)).write_text(original.replace(before, after), encoding='utf-8')
        try:
            code, stopped, passed = run(tests)
        finally:
            shutil.copy2(root / at(name), base / at(name))
        if code == 0 or passed or stopped is None or not stopped.startswith(reason):
            raise SystemExit(f'Missed "{label}": rc {code}, stopped {stopped!r}, expected a stop on {reason!r}.')
        caught += 1
        print(f'Mutation caught: {label} -> {stopped}')
    if caught != len(mutations):
        raise SystemExit(f'{caught} of {len(mutations)} caught.')
    print(f'Hunt clock hold mutation check PASS: {caught} of {len(mutations)} caught on the named check.')
