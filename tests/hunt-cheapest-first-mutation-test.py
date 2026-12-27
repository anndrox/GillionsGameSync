"""0.0.129.6 (owner 12-16, Forgejo #1274 "Cheapest from here"): HuntRouteTests H14 and H15 must catch a follower that
keeps a target dearer to reach than the fresh plan's first, and each condition of HuntRouteFollower.CheaperFromHere.
PP 12-19: W8 must catch each condition of HuntRouteOwnFlags.DropsUnaskedSighting (an unclicked live sighting needs the
automatic Hunt maps permission; a clicked one always shows), and W9 each rule of HuntHeldWebsiteFlag (option A: held,
flagged once when the gate allows its map, replaced by a newer command, cleared).
#1479: H16 must catch each rule of HuntFateSkip ("Skip FATE targets": the setting and a listed target with its own FATE are
both needed; kept and left-out lists not swapped).

Copies HuntRouteTests, the sources it links and the data it reads to a temp folder, runs a CONTROL first (H14 and H15
must pass, and no other case may fail: 12-22, the route cases no longer depend on the runner's speed), then applies one mutation at a time, builds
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
at = lambda name: next((root / 'src').rglob(name)).relative_to(root)  # a source's place, from its bare name
project = 'GillionsGameSync.HuntRouteTests'
H14 = 'H14 cheapest from here'
H15 = 'H15 cheapest from here on the fixture'
W8 = 'W8 a live sighting the member did not click'
W9 = 'W9 a website flag dropped in town is held'
T2B, T2C, T2D = 'T2b points (#1382)', 'T2c the current target', 'T2d the points the Site did not use'
H16 = 'H16 Skip FATE targets'
mutations = [
    ('the follower ignores the fare from here (0.0.129.5)', 'HuntRoute.cs',
     '!(ClearlyBetter(fresh, kept) || CheaperFromHere(fresh, kept))', '!ClearlyBetter(fresh, kept)',
     H14, 'the 199 target goes first'),
    ('the pin no longer wins', 'HuntRoute.cs',
     '(Pinned is not null || !(ClearlyBetter(fresh, kept) || CheaperFromHere(fresh, kept)))',
     '(!(ClearlyBetter(fresh, kept) || CheaperFromHere(fresh, kept)))',
     H14, 'a pinned 1,300 target stays first'),
    ('a fresh first in the same zone replaces it', 'HuntRoute.cs',
     '&& first.Stop.TerritoryId != held.Stop.TerritoryId', '',
     H14, 'the same zone: the whole-route rule decides'),
    ('a dearer fresh first replaces it', 'HuntRoute.cs',
     'gil < heldGil', 'gil != heldGil',
     H14, 'a dearer fresh first keeps it'),
    ('an unknown fresh fare counts as free', 'HuntRoute.cs',
     'fresh.Legs.FirstOrDefault() is { Gil: { } gil } first', 'fresh.Legs.FirstOrDefault() is { } first && (first.Gil ?? 0) is var gil',
     H14, 'an unknown fresh fare keeps it'),
    ('an equal fare replaces it (flaps)', 'HuntRoute.cs',
     'gil < heldGil', 'gil <= heldGil',
     H14, 'an equal fare keeps the target'),
    ('an unknown kept fare is never beaten', 'HuntRoute.cs',
     '(held.Gil is not { } heldGil || gil < heldGil)', '(held.Gil is { } heldGil && gil < heldGil)',
     H14, 'a known fare beats an unknown one'),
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
    ('the setting is ignored (always skips FATE targets)', 'HuntRoute.cs',
     '        setting && fateId != 0 && FateOnly.TryGetValue(targetId, out var fate) && fate == fateId;', '        fateId != 0 && FateOnly.TryGetValue(targetId, out var fate) && fate == fateId;',
     H16, 'off: nothing left out'),
    ('the FATE link alone decides again', 'HuntRoute.cs',
     '        setting && fateId != 0 && FateOnly.TryGetValue(targetId, out var fate) && fate == fateId;', '        setting && fateId != 0;',
     H16, 'on: every target not proven is kept, in order'),
    ('a listed target with another FATE is skipped', 'HuntRoute.cs',
     '        setting && fateId != 0 && FateOnly.TryGetValue(targetId, out var fate) && fate == fateId;', '        setting && fateId != 0 && FateOnly.ContainsKey(targetId);',
     H16, 'on: every target not proven is kept, in order'),
    ('a FATE of zero is read from the list', 'HuntRoute.cs',
     '|| !property.Value.TryGetUInt32(out var fate) || fate == 0 || ', '|| !property.Value.TryGetUInt32(out var fate) || ',
     H16, 'a damaged list leaves nothing out'),
    ('kept and left-out swapped', 'HuntRoute.cs',
     '(LeftOut(setting, targetId(row), fateId(row)) ? left : kept).Add(row);', '(LeftOut(setting, targetId(row), fateId(row)) ? kept : left).Add(row);',
     H16, 'off: nothing left out'),
    ('a FATE area is named a spawn area', 'HuntRoute.cs', 'Stop.FateArea ? RoutePointWhy.Fate : RoutePointWhy.Area', 'RoutePointWhy.Area', T2B, 'reasons'),
    ('a target\'s FATE is named an aetheryte', 'HuntRoute.cs', 'RoutePointWhy.Fate => "fate", RoutePointWhy.Aetheryte => "aetheryte", _ => "area",', 'RoutePointWhy.Fate => "aetheryte", RoutePointWhy.Aetheryte => "aetheryte", _ => "area",', T2B, 'no reason stands for a position this PC read'),
    ('a point outside every map is sent', 'HuntRoute.cs', 'points[i] is { } point && HuntSpawnFile.MapCoordinate(point.Point);', 'points[i] is not null;', T2B, 'a point outside every map is never sent'),
    ('the size limit drops the whole report', 'HuntRoute.cs', '        if (carried && bytes.Length > MaximumBytes) bytes = Write(carried = false);\n', '', T2B, 'too large with points'),
    ('points are not in the signature', 'HuntRoute.cs', "string.Join(',', places.Select(place =>", "string.Join(',', places.Take(1).Select(place =>", T2B, "a later leg's changed point too"),
    ('a refused Site still gets points', 'HuntRoute.cs', 'bool carried = withPoints && order.Count > 0;', 'bool carried = order.Count > 0;', T2B, 'without points for a Site that refused them'),
    ('a new plan moves a put flag', 'HuntRoute.cs', '        if (flagged && key == target) return;\n', '', T2C, "flagged: a new plan with the same target keeps the flag's place"),
    ('another target keeps the old place', 'HuntRoute.cs', 'if (flagged && key == target) return;', 'if (flagged) return;', T2C, 'another target starts anew'),
    ('a place in the order past its end is read', 'HuntRoute.cs', 'index < 0 || index >= order', 'index < 0', T2D, 'malformed: '),
]


def sources():
    text = (root / 'tests' / project / (project + '.csproj')).read_text(encoding='utf-8')
    names = re.findall(r'Compile Include="\.\./\.\./src/\w+/([^"/\\]+\.cs)"', text)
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


with tempfile.TemporaryDirectory(prefix='gillions-cheapest-first-mutation-') as temp:
    base = Path(temp)
    tests = base / 'tests' / project
    shutil.copytree(root / 'tests' / project, tests, ignore=shutil.ignore_patterns('bin', 'obj'))
    for name in sources():
        (base / at(name)).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(root / at(name), base / at(name))
    (base / 'data').mkdir()
    shutil.copy2(root / 'data' / 'hunt-spawn-points-v1.json', base / 'data' / 'hunt-spawn-points-v1.json')
    shutil.copy2(root / 'data' / 'hunt-spawn-points-wiki-v1.json', base / 'data' / 'hunt-spawn-points-wiki-v1.json')  # read with it (PP 12-24)
    shutil.copy2(root / 'data' / 'hunt-fate-only-v1.json', base / 'data' / 'hunt-fate-only-v1.json')
    shutil.copy2(root / 'GillionsGameSync.csproj', base / 'GillionsGameSync.csproj')  # FindRoot's marker; not built
    fails, passes = run(tests)
    unexpected = fails
    if unexpected or not all(any(p.startswith(case) for p in passes) for case in (H14, H15, W8, W9, H16, T2B, T2C, T2D)):
        raise SystemExit(f'CONTROL failed: {unexpected or "H14, H15, W8, W9, H16, T2b, T2c or T2d did not pass"}; fix the suite before mutating.')
    print(f'CONTROL passed ({len(passes)} cases, none failed).')
    caught = 0
    for label, name, before, after, case, message in mutations:
        original = (root / at(name)).read_text(encoding='utf-8')
        if original.count(before) != 1:
            raise SystemExit(f'Mutation anchor for "{label}" not found exactly once in {name}.')
        (base / at(name)).write_text(original.replace(before, after), encoding='utf-8')
        try:
            fails, _ = run(tests)
        finally:
            shutil.copy2(root / at(name), base / at(name))
        hit = [line for line in fails if line.startswith(case) and (': ' + message) in line]
        if not hit:
            raise SystemExit(f'Missed "{label}": expected "FAIL {case}...: {message}", got {fails!r}.')
        caught += 1
        print(f'Mutation caught: {label} -> {hit[0][:60]}...: {message}')
    if caught != len(mutations):
        raise SystemExit(f'{caught} of {len(mutations)} caught.')
    print(f'Hunt cheapest-first and sighting mutation check PASS: {caught} of {len(mutations)} caught on the named check.')
