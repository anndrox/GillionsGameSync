"""#1666: WindowPlacementTests must catch a window that opens in the wrong place.

Copies WindowPlacementTests and the window file to a temp folder, runs a CONTROL first (it must pass), then builds and runs
each mutation in a folder of its own, four at a time. A mutant counts as caught only when the run stops on the named check. A
build error, a pass, or a different failure is not a catch. The working tree is never modified.
"""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import re
import shutil
import subprocess

from build_folder import build_folder

root = Path(__file__).resolve().parents[1]
project = 'GillionsGameSync.WindowPlacementTests'
asked = subprocess.run(['dotnet', 'msbuild', str(root / 'tests' / project / (project + '.csproj')), '-getProperty:DalamudLibPath', '-nologo'],
                       capture_output=True, text=True)
libs = Path(asked.stdout.strip() or 'none')
if asked.returncode != 0 or not (libs / 'Dalamud.dll').is_file():
    raise SystemExit(f'The Dalamud libraries are not at {libs}: {asked.stdout[-500:]}{asked.stderr[-500:]}')
source = Path('src/Ui/PublicGameSyncUi.cs')
condition = 'opensAt==OpensAt.CenterEveryTime ? ImGuiCond.Always : ImGuiCond.FirstUseEver'
mutations = [
    ('the update window has no place of its own (0.0.129.8)', 'new(440,400),OpensAt.CenterEveryTime);', 'new(440,400));',
     'update window first opening, main monitor, scale 1:'),
    ('the main window has no place of its own (0.0.129.8)', 'new(520,340),OpensAt.CenterFirstTime);', 'new(520,340));',
     'main window without a saved place, main monitor, scale 1:'),
    ('the welcome window has no place of its own (0.0.129.8)', 'new(400,300),OpensAt.CenterFirstTime);', 'new(400,300));',
     'welcome window without a saved place, main monitor, scale 1:'),
    ('the update window is centered only the first time', condition, 'ImGuiCond.FirstUseEver',
     'update window opened again, main monitor, scale 1:'),
    ('the main window loses its saved place', condition, 'ImGuiCond.Always',
     'main window opened again stays where the player left it, main monitor, scale 1:'),
    ('the center counts from 0,0 and not from the game screen', 'screen.Pos+screen.Size/2', 'screen.Size/2',
     'update window first opening, second monitor on the right, scale 1:'),
    ('the size is not counted in', ',new Vector2(0.5f,0.5f));', ');',
     'update window first opening, main monitor, scale 1:'),
    ('the window is held in the center', 'placing=false; placed=true;', 'placed=true;',
     'update window stays where the player moved it, main monitor, scale 1:'),
    ('the window is centered again after a cutscene',
     [('if(!placing) return;', ''), (condition, condition.replace('Always', 'Appearing'))], None,
     'update window stays after a cutscene, main monitor, scale 1:'),
    ('a window opened collapsed is held in the center',
     [('placing=false; placed=true;', 'placed=true;'), ('                placed=false;', '                placing=placed=false;')], None,
     'update window moved while collapsed, main monitor, scale 1:'),
    ('a window larger than the screen loses its title bar', 'if(visible!=place && fromCenter.X<=1 && fromCenter.Y<=1) ImGui.SetWindowPos(visible);', '',
     'update window larger than the screen keeps its title bar in view:'),
    ('only the update window keeps its title bar', 'placed=true;', 'placed=opensAt==OpensAt.CenterEveryTime;',
     'main window larger than the screen keeps its title bar in view:'),
    ('any window above the screen is moved', ' && fromCenter.X<=1 && fromCenter.Y<=1', '',
     'main window larger than the screen opened again stays where the player left it:'),
]

def run(folder):
    build = subprocess.run(['dotnet', 'build', '-c', 'Release', '-nologo', '-v', 'q', '-m:1', '-p:DalamudLibPath=' + str(libs)],
                           cwd=folder, capture_output=True, text=True)
    if build.returncode != 0:
        raise SystemExit('Mutation build failed (not a catch):\n' + build.stdout[-2000:] + build.stderr[-2000:])
    dll = folder / 'bin' / 'Release' / 'net10.0-windows' / (project + '.dll')
    result = subprocess.run(['dotnet', str(dll), str(libs)], cwd=folder, capture_output=True, text=True)
    stopped = re.search(r'^Unhandled exception\. System\.Exception: (.*)$', result.stdout + result.stderr, re.M)
    passed = re.search(r'^Window placement passed: \d+ checks\.$', result.stdout, re.M)
    return result.returncode, (stopped.group(1) if stopped else None), passed is not None

def attempt(folder, text):
    tests = folder / 'tests' / project
    shutil.copytree(root / 'tests' / project, tests, ignore=shutil.ignore_patterns('bin', 'obj'))
    (folder / source).parent.mkdir(parents=True)
    (folder / source).write_bytes(text.encode('utf-8'))
    return run(tests)

def mutated(original, label, before, after):
    for old, new in before if isinstance(before, list) else [(before, after)]:
        if original.count(old) != 1:
            raise SystemExit(f'Mutation anchor for "{label}" not found exactly once.')
        original = original.replace(old, new)
    return original

original = (root / source).read_bytes().decode('utf-8').replace('\r\n', '\n')
texts = [mutated(original, label, before, after) for label, before, after, _ in mutations]
# A short name: Windows allows 259 characters in a path, and a build here goes deep.
with build_folder('gwp-') as temp:
    base = Path(temp)
    code, stopped, passed = attempt(base / 'control', original)
    if code != 0 or stopped is not None or not passed:
        raise SystemExit(f'CONTROL failed (rc {code}, stopped {stopped!r}); fix the suite before mutating.')
    print('CONTROL passed.')
    with ThreadPoolExecutor(4) as pool:
        results = list(pool.map(lambda job: attempt(base / f'mutant-{job[0]}', job[1]), enumerate(texts)))
    for (label, _, _, reason), (code, stopped, passed) in zip(mutations, results):
        if code == 0 or passed or stopped is None or not stopped.startswith(reason):
            raise SystemExit(f'Missed "{label}": rc {code}, stopped {stopped!r}, expected a stop on {reason!r}.')
        print(f'Mutation caught: {label} -> {stopped}')
    print(f'Window placement mutation check PASS: {len(mutations)} of {len(mutations)} caught on the named check.')
