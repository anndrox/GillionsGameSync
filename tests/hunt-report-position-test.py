"""#1382: no position this PC read leaves it with the Hunt route report.

Runs the plugin's own code from the website's Hunt command to the bytes of the report's request, with a monster, a FATE
and a chat message whose positions only this PC knows. Complete production methods are copied from today's source into a
temp folder (nothing here is a second version of them); the game and the website are plain stand-ins in the same process.
No package source, socket or game is needed, and the working tree is not written to.

Then the same with one planted fault at a time. A fault counts as caught only when the named case fails with the expected
message; a build error, a pass or another failure is not a catch.
"""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
project = 'GillionsGameSync.HuntReportTests'
ROUTE, TAB, AWARE, PLUGIN = ('src/Hunts/PluginHuntRoute.cs', 'src/Hunts/PluginHuntsTab.cs', 'src/Hunts/PluginHuntAwareness.cs', 'src/Core/Plugin.cs')
NOTE = 'huntRouteShown.Flagged(leg.Stop.Key, HuntRouteReportPoint(leg));'
FLAGGED = 'huntRouteShown.Flagged(leg.Stop.Key, {} is {{ }} at ? new(new(Math.Round(at.XCoord, 1), Math.Round(at.YCoord, 1)), RoutePointWhy.Area) : HuntRouteReportPoint(leg));'
AREA = "the target's coordinates are its own area's"
faults = [
    ("a monster's position is reported", ROUTE, NOTE, FLAGGED.format('(CurrentHuntTabPoint() is { Exact: true, RelayUntil: null } point ? point.Link : null)'), 'M1 ', AREA),
    ("a monster's position is reported after a click", ROUTE, 'if (shown) NoteHuntRouteFlag(leg);',
     'if (shown) ' + FLAGGED.format('(CurrentHuntTabPoint() is { Exact: true } point ? point.Link : null)'), 'M3 ', AREA),
    ("a chat message's position is reported", ROUTE, NOTE, FLAGGED.format('(CurrentHuntTabPoint() is { RelayUntil: not null } point ? point.Link : null)'), 'M5 ', AREA),
    ("a FATE's live position is reported", ROUTE, NOTE, FLAGGED.format('LiveFateLink(HuntBillFate(leg.Stop.TargetId, leg.Stop.MapId), leg.Stop.MapId)'), 'M6 ', AREA),
    ("the player's position is reported", ROUTE, 'return leg.Shown(clientState.MapId, player);', 'return player is { } here ? new(here, RoutePointWhy.Area) : leg.Shown(clientState.MapId, player);', 'M4 ', AREA),
    ('a monster nearby is not seen (the cases would prove nothing)', AWARE, 'npc.NameId != nameId', 'npc.NameId == nameId', 'M2 ', 'the flag in the game is on the position this PC read'),
]


def cut(source, start, end):
    begin = source.index(start)
    return source[begin:source.index(end, begin) + len(end)]


def generated(read):
    route, tab, aware, plugin = (read(name) for name in (ROUTE, TAB, AWARE, PLUGIN))
    method = lambda source, anchor: cut(source, anchor, '\n    }\n')
    line = lambda source, anchor: cut(source, anchor, ';\n')
    parts = [method(route, '    private ' + name + '(') for name in (
        'void ApplyHuntRoute', 'void FollowHuntRoute', 'void FollowHuntRouteClick', 'void FlagClickedTarget', 'bool HuntRouteClickTakes',
        'bool HuntRouteStopIs', 'void MarkHuntRouteLeg', 'void ReportMovedHuntFlag', 'MapLinkPayload? HuntRouteLegLink',
        'RouteShownPoint? HuntRouteLegShown', 'MapLinkPayload? HuntBillSpawnLink', 'HuntFlagResult FlagHuntRouteLeg')]
    parts += [line(route, '    private ' + name) for name in (
        'bool IsCurrentHuntRouteLeg(', 'RoutePoint? HuntRouteLegPoint(', 'RouteShownPoint? HuntRouteReportPoint(', 'void NoteHuntRouteFlag(',
        'bool HuntWebsiteFlagAllowed(', 'sealed record HeldWebsiteFlag(')]
    parts.append(cut(route, '    private static RouteChangeWord HuntRouteChangeWord(', '\n    };\n'))
    parts += [method(tab, '    private ' + name + '(') for name in (
        'void RememberHuntTabMap', 'bool FlagHuntTarget', 'MapLinkPayload? LiveFateLink', 'HuntTabMapPoint? CurrentHuntTabPoint')]
    parts += [line(tab, '    private string HuntBillName('), line(tab, '    private uint HuntBillFate(')]
    parts += [method(aware, '    private ' + name + '(') for name in (
        'void ForgetAwareHunt', 'void RetireAwareHuntFlag', 'bool OpenExactHuntFlag', 'MapLinkPayload? BeginAwareHunt',
        '(HuntAvailability Availability, MapLinkPayload? Link) ObserveBRank', 'Map? ValidatedAwarenessMap', 'static MapLinkPayload? PositionLink')]
    parts += [line(aware, '    private ' + name + '(') for name in (
        'uint AwarenessWorld', 'bool HuntAwarenessReady', 'bool HuntSightingAllowed', 'DateTime BRankSightingTime', 'bool HasCurrentHuntRelay', 'uint HuntNpcNameId')]
    # Two stretches inside longer methods: what a consumed website command does, and a B rank seen on a later tick.
    present = cut(plugin, '                    var exact = BeginAwareHunt(r, commandClock);', '                    return opened;\n')
    seen = cut(aware, '                var mark = ObserveBRank(command);\n                currentHuntAvailability', '\n                }\n')
    parts.append('    private bool PresentHuntMap(HuntMapRequest r, WebsiteResponseClock commandClock, WebsiteCommandTrace timing) {\n'
                 '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n' + present + '    }\n')
    parts.append('    private void SeeBRank(HuntMapRequest command, bool settled, DateTime now) {\n' + seen + '    }\n')
    capture = cut(route, 'internal sealed record HuntRouteResult(', ';\n')
    records = tab[tab.index('internal sealed record HuntTabBillRow('):tab.index('internal sealed record HuntTabMark(')]
    failure = cut(read('src/Sync/SyncTransportPolicy.cs'), 'public class GillionsHttpException(', '\n}\n')
    refusal = 'internal static class SiteRefusalPolicy { internal const string Rejected = "REJECTED"; }\n'
    return ('// Copied from the plugin\'s source by tests/hunt-report-position-test.py; do not edit.\n'
            'using System.Numerics;\nusing Dalamud.Game.ClientState.Conditions;\nusing Dalamud.Game.Text.SeStringHandling.Payloads;\n'
            'using Dalamud.Utility;\nusing Lumina.Excel.Sheets;\nnamespace GillionsGameSync;\n'
            + capture + records + failure + refusal + 'public sealed partial class Plugin {\n' + '\n'.join(parts) + '}\n')


def run(base, fault=None):
    """Builds and runs the cases in their own folder, with one text replaced when a fault is given."""
    folder = base / 'tests' / project
    shutil.copytree(root / 'tests' / project, folder, ignore=shutil.ignore_patterns('bin', 'obj'))
    shutil.copytree(root / 'src', base / 'src')
    if fault:
        _, name, before, after, _, _ = fault
        text = (base / name).read_text(encoding='utf-8')
        if text.count(before) != 1:
            raise SystemExit(f'Fault anchor for "{fault[0]}" not found exactly once in {name}.')
        (base / name).write_text(text.replace(before, after), encoding='utf-8')
    (folder / 'PluginPaths.cs').write_text(generated(lambda name: (base / name).read_text(encoding='utf-8')), encoding='utf-8')
    (folder / 'NuGet.Config').write_text('<configuration><packageSources><clear /></packageSources></configuration>', encoding='utf-8')
    build = subprocess.run(['dotnet', 'build', '-c', 'Release', '-nologo', '-v', 'q', '-m:1', '-p:UseSharedCompilation=false'],
                           cwd=folder, capture_output=True, text=True)
    if build.returncode != 0:
        raise SystemExit('Build failed (not a catch):\n' + build.stdout[-6000:] + build.stderr[-2000:])
    result = subprocess.run(['dotnet', str(folder / 'bin/Release/net10.0-windows' / (project + '.dll'))], cwd=folder, capture_output=True, text=True)
    if not re.search(r'^hunt report position tests: \d+ passed, \d+ failed$', result.stdout, re.M):
        raise SystemExit(f'No summary line (rc {result.returncode}):\n' + (result.stdout + result.stderr)[-2000:])
    return result.returncode, result.stdout


with tempfile.TemporaryDirectory(prefix='gillions-hunt-report-position-') as temp, ThreadPoolExecutor(4) as pool:
    jobs = [pool.submit(run, Path(temp) / str(index), fault) for index, fault in enumerate([None, *faults])]
    code, output = jobs[0].result()
    print(output, end='')
    if code != 0 or '\nFAIL ' in '\n' + output:
        raise SystemExit('Hunt report positions failed.')
    for fault, job in zip(faults, jobs[1:]):
        lines = [line for line in job.result()[1].splitlines() if line.startswith('FAIL ' + fault[4])]
        if len(lines) != 1 or ': ' + fault[5] not in lines[0]:
            raise SystemExit(f'Missed "{fault[0]}": expected {fault[4]}... {fault[5]}, got:\n{job.result()[1]}')
        print(f'Fault caught: {fault[0]} ({fault[4].strip()})')
print(f'Hunt report positions PASS: {len(faults)} of {len(faults)} planted faults caught on the named case.')
