"""#1967: the clock's tests must catch a clock that runs ahead, trusts a changed Windows clock or a late answer, or moves an old
time; and the Hunt lane's must catch a stale or a repeated send.

Copies each test project and the sources it links to a folder of its own, runs a CONTROL first (it must pass), then applies
one mutation at a time, builds and runs it there. A mutant counts as caught only when the run stops on the named check. A build
error, a pass, or a different failure is not a catch. Each runs in a copy of its own, four at a time. The working tree is never modified.
"""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import re
import shutil
import subprocess

from build_folder import build_folder

root = Path(__file__).resolve().parents[1]
at = lambda name: next((root / 'src').rglob(name)).relative_to(root)  # a source's place, from its bare name
CLOCK, HUNTS = 'GillionsGameSync.SyncReliabilityTests', 'GillionsGameSync.PersonalStateTests'
PASSED = {CLOCK: r'^PASS SC1-SC9 ', HUNTS: r'Hunt/private-state/patch/retention/transport fixtures passed: \d+'}
mutations = {CLOCK: [
    ('the clock is set to the latest time possible', 'SiteClock.cs', 'anchor = earliest; anchorAt = received;', 'anchor = latest; anchorAt = received;',
     'SC1 ahead 0, 0 ppm: the settled clock was ahead'),
    ('the clock does not run slow', 'SiteClock.cs', 'internal const double Slow = 0.0002;', 'internal const double Slow = 0;', 'SC1 ahead 0, 100 ppm:'),
    ('a changed Windows clock is not noticed', 'SiteClock.cs', 'if (settled) { settled = false; unsettledFrom = At(now); }', '', 'SC2 moved 3.58: not noticed'),
    ('the time follows Windows', 'SiteClock.cs', 'return At(elapsed()); } }', 'return settled ? wall().AddSeconds(-1) : At(elapsed()); } }', 'SC1 ahead 2, 0 ppm: a time was'),
    ('a late answer is used', 'SiteClock.cs', 'if (roundTrip < TimeSpan.Zero || roundTrip > LongestRoundTrip) return default;', '', 'SC4: an answer of 31 s was used'),
    ('a rounded clock counts as wrong', 'SiteClock.cs', 'shown > earliest + SiteTime.WholeSeconds + roundTrip);', 'shown > latest);', 'SC8: from a proxy'),
    ('Date comes before the site\'s own time', 'SiteClock.cs', 'return new(exact, TimeSpan.Zero);', 'return response.Headers.Date is { } first ? FromDate(first) : new(exact, TimeSpan.Zero);', 'SC9: the site\'s own time'),
    ('a time from before this start moves', 'SiteClock.cs', 'ours && value >= change.From && ', 'ours && ', 'SC6 ahead 0: an old time moved'),
    ('an earlier session\'s time moves', 'SiteClock.cs', ' && !kept.Contains(value)', ' && kept is not null', 'SC6 restart, PC 120 s behind: a kept time from'),
    ('times move when the kept ones are not known', 'SiteClock.cs', 'change.Kept is { } kept && !kept.Contains(value)', 'change.Kept?.Contains(value) != true', 'SC6 restart: a time moved though'),
    ('a time from the future stays', 'SiteClock.cs', 'return moved > now ? now : moved;', 'return moved;', 'SC6 ahead 0: a time from the future stayed'),
    ('early times are not repaired', 'SiteClock.cs', '? value + change.Step : value;', '? value : value;', 'SC6 ahead 0: the distance between two times changed'),
    ('a wait inside another object stays', 'SiteClock.cs', 'open.Push(next);', '', 'SC7:'),
], HUNTS: [
    ('a pinned sample is kept past UploadFresh (stale send)', 'HuntSplitUpload.cs',
     '''        if (pending is { } previous && IsCurrent(previous, revision, sample, now)
            && HuntBillItemCoverage.UploadFresh(previous.Key.ObservedAtUtc, now)) return previous;''',
     '''        if (pending is { } previous && IsCurrent(previous, revision, sample, now)) return previous;''',
     'HH3: the 14 s old pinned sample was sent stale instead of dropped'),
    ('an acknowledged preparation stays pending (sent twice)', 'HuntSplitUpload.cs',
     '''        if (preparation.Reconciles) nextHistory = clock + HistoryInterval;
        pending = null;''',
     '''        if (preparation.Reconciles) nextHistory = clock + HistoryInterval;''',
     'HH1 ahead 0: a sample was sent twice'),
]}

STOPPED = {CLOCK: r'^FAIL SC1-SC9 .*?kept times: (.*)$', HUNTS: r'^Unhandled exception\. System\.Exception: (.*)$'}


def sources(project):
    text = (root / 'tests' / project / (project + '.csproj')).read_text(encoding='utf-8')
    names = re.findall(r'Compile Include="\.\./\.\./src/\w+/([^"/\\]+\.cs)"', text)
    assert len(names) >= 6 and {name for _, name, *_ in mutations[project]} <= set(names), names
    return names


def run(project, folder):
    build = subprocess.run(['dotnet', 'build', '-c', 'Release', '-nologo', '-v', 'q', '-m:2'], cwd=folder, stdin=subprocess.DEVNULL,
                           capture_output=True, text=True)
    if build.returncode != 0:
        raise SystemExit('Mutation build failed (not a catch):\n' + build.stdout[-2000:] + build.stderr[-2000:])
    dll = folder / 'bin' / 'Release' / 'net10.0-windows' / (project + '.dll')
    result = subprocess.run(['dotnet', str(dll)], cwd=folder, stdin=subprocess.DEVNULL, capture_output=True, text=True)
    stopped = re.search(STOPPED[project], result.stdout + result.stderr, re.M)
    passed = re.search(PASSED[project], result.stdout, re.M)
    failed = re.findall(r'^FAIL .*', result.stdout, re.M)
    return result.returncode, (stopped.group(1) if stopped else None), passed is not None, failed


def copy(project, base):
    tests = base / 'tests' / project
    shutil.copytree(root / 'tests' / project, tests, ignore=shutil.ignore_patterns('bin', 'obj'))
    for name in sources(project):
        (base / at(name)).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(root / at(name), base / at(name))
    return tests


def control(project, base):
    code, stopped, passed, failed = run(project, copy(project, base))
    if code != 0 or stopped is not None or not passed:
        raise SystemExit(f'CONTROL of {project} failed (rc {code}, stopped {stopped!r}); fix the suite before mutating.\n' + '\n'.join(failed))
    return f'CONTROL of {project} passed.'


def mutate(project, base, label, name, before, after, reason):
    tests = copy(project, base)
    original = (root / at(name)).read_text(encoding='utf-8')
    if original.count(before) != 1:
        raise SystemExit(f'Mutation anchor for "{label}" not found exactly once in {name}.')
    (base / at(name)).write_text(original.replace(before, after), encoding='utf-8')
    code, stopped, passed, _ = run(project, tests)
    if code == 0 or passed or stopped is None or not stopped.startswith(reason):
        raise SystemExit(f'Missed "{label}": rc {code}, stopped {stopped!r}, expected a stop on {reason!r}.')
    return f'Mutation caught: {label} -> {stopped}'


with build_folder('gillions-site-clock-mutation-') as temp, ThreadPoolExecutor(4) as pool:
    for line in pool.map(lambda project: control(project, Path(temp) / project), mutations):
        print(line, flush=True)
    jobs = [(project, Path(temp) / f'{project}-{i}', *mutation) for project in mutations for i, mutation in enumerate(mutations[project])]
    for line in pool.map(lambda job: mutate(*job), jobs):
        print(line, flush=True)
print(f'Site clock mutation check PASS: {sum(map(len, mutations.values()))} caught, each on the named check.')
