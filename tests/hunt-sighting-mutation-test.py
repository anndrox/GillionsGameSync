"""Stable 1.0.31.24 (PP 12-21): the Hunts flag fix ported from Testing 0.0.129.6 (anndrox/GillionsGameSync#114) carries
the sighting and held-flag mutants of #114's tests/hunt-cheapest-first-mutation-test.py, without the cheapest-first (H14,
H15) ones, since that change stays in Testing.
PP 12-19: W8 must catch each condition of HuntRouteOwnFlags.DropsUnaskedSighting (an unclicked live sighting needs the
automatic Hunt maps permission; a clicked one always shows), and W9 each rule of HuntHeldWebsiteFlag (option A: held,
flagged once when the gate allows its map, replaced by a newer command, cleared).

Copies HuntRouteTests, the sources it links and the data it reads to a temp folder, runs a CONTROL first (W8 and W9
must pass; the only other failure allowed is the known P2 timing flake), then applies one mutation at a time, builds
and runs it there. A mutant counts as caught only when the named case fails with the expected message (the line
"FAIL <case>: <message>"). A build error, a pass, or a different failure is not a catch. The working tree is never
modified.
"""
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
project = 'GillionsGameSync.HuntRouteTests'
W8 = 'W8 a live sighting the member did not click'
W9 = 'W9 a website flag dropped in town is held'
# A known base failure, also on 8e7e8b2: a planner time budget on a loaded runner. Nothing else may fail in CONTROL.
TOLERATED = ()  # PP 12-24: the order cases no longer depend on the clock (HuntRouteTests Planned), so nothing is tolerated
mutations = [
    ('an unclicked sighting shown with automatic off (fail open)', 'HuntRouteClick.cs',
     'sighting && !explicitClick && !automaticAllowed;', 'false;',
     W8, 'an unclicked sighting with automatic off: dropped'),
    ('the click is ignored', 'HuntRouteClick.cs',
     'sighting && !explicitClick && !automaticAllowed;', 'sighting && !automaticAllowed;',
     W8, 'a clicked sighting with automatic off: shown'),
    ('the permission is ignored', 'HuntRouteClick.cs',
     'sighting && !explicitClick && !automaticAllowed;', 'sighting && !explicitClick;',
     W8, 'an unclicked sighting with automatic on: shown'),
    ('any unclicked flag is treated as a sighting', 'HuntRouteClick.cs',
     'sighting && !explicitClick && !automaticAllowed;', '!explicitClick && !automaticAllowed;',
     W8, 'not a sighting: the website flag rules decide'),
    ('a held flag ignores the gate', 'HuntRouteClick.cs',
     'if (held is not { } command || !allowed(mapId)) return null;', 'if (held is not { } command) return null;',
     W9, 'in town, no page: still held'),
    ('a held flag is released twice', 'HuntRouteClick.cs',
     '''        if (held is not { } command || !allowed(mapId)) return null;
        Clear();''', '''        if (held is not { } command || !allowed(mapId)) return null;''',
     W9, 'once only'),
    ('a newer command does not replace the held one', 'HuntRouteClick.cs',
     'internal void Hold(T command, uint map) { held = command; mapId = map; }', 'internal void Hold(T command, uint map) { held ??= command; if (mapId == 0) mapId = map; }',
     W9, 'a newer command replaces the held one'),
    ('a cleared flag stays held', 'HuntRouteClick.cs',
     '    internal void Clear() { held = null; mapId = 0; }\n    // The held command', '    internal void Clear() { }\n    // The held command',
     W9, 'once only'),
]


def sources():
    text = (root / 'tests' / project / (project + '.csproj')).read_text(encoding='utf-8')
    names = re.findall(r'Compile Include="(?:\.\./\.\./|\.\.\\\.\.\\)([^"/\\]+\.cs)"', text)
    assert 'HuntRoute.cs' in names and len(names) >= 5, names
    return names


def run(folder):
    build = subprocess.run(['dotnet', 'build', '-c', 'Release', '-nologo', '-v', 'q', '-m:4'], cwd=folder,
                           capture_output=True, text=True)
    if build.returncode != 0:
        raise SystemExit('Mutation build failed (not a catch):\n' + build.stdout[-2000:] + build.stderr[-2000:])
    dll = folder / 'bin' / 'Release' / 'net10.0-windows' / (project + '.dll')
    result = subprocess.run(['dotnet', str(dll)], cwd=folder, capture_output=True, text=True)
    fails = re.findall(r'^FAIL (.*)$', result.stdout, re.M)
    passes = re.findall(r'^PASS (.*)$', result.stdout, re.M)
    summary = re.search(r'^hunt route tests: (\d+) passed, (\d+) failed$', result.stdout, re.M)
    if summary is None:
        raise SystemExit(f'No summary line (rc {result.returncode}):\n' + (result.stdout + result.stderr)[-2000:])
    return fails, passes


with tempfile.TemporaryDirectory(prefix='gillions-sighting-mutation-') as temp:
    base = Path(temp)
    tests = base / 'tests' / project
    shutil.copytree(root / 'tests' / project, tests, ignore=shutil.ignore_patterns('bin', 'obj'))
    for name in sources():
        shutil.copy2(root / name, base / name)
    (base / 'data').mkdir()
    shutil.copy2(root / 'data' / 'hunt-spawn-points-v1.json', base / 'data' / 'hunt-spawn-points-v1.json')
    shutil.copy2(root / 'data' / 'hunt-spawn-points-wiki-v1.json', base / 'data' / 'hunt-spawn-points-wiki-v1.json')  # read with it (PP 12-24)
    shutil.copy2(root / 'GillionsGameSync.csproj', base / 'GillionsGameSync.csproj')  # FindRoot's marker; not built
    fails, passes = run(tests)
    unexpected = [line for line in fails if not line.startswith(TOLERATED)]
    if unexpected or not all(any(p.startswith(case) for p in passes) for case in (W8, W9)):
        raise SystemExit(f'CONTROL failed: {unexpected or "W8 or W9 did not pass"}; fix the suite before mutating.')
    print(f'CONTROL passed ({len(passes)} cases; tolerated: {[line[:40] for line in fails]}).')
    caught = 0
    for label, name, before, after, case, message in mutations:
        original = (root / name).read_text(encoding='utf-8')
        if original.count(before) != 1:
            raise SystemExit(f'Mutation anchor for "{label}" not found exactly once in {name}.')
        (base / name).write_text(original.replace(before, after), encoding='utf-8')
        try:
            fails, _ = run(tests)
        finally:
            shutil.copy2(root / name, base / name)
        hit = [line for line in fails if line.startswith(case) and (': ' + message) in line]
        if not hit:
            raise SystemExit(f'Missed "{label}": expected "FAIL {case}...: {message}", got {fails!r}.')
        caught += 1
        print(f'Mutation caught: {label} -> {hit[0][:60]}...: {message}')
    if caught != len(mutations):
        raise SystemExit(f'{caught} of {len(mutations)} caught.')
    print(f'Hunt sighting and held-flag mutation check PASS: {caught} of {len(mutations)} caught on the named check.')
