"""#1382: no position this PC read leaves it with the Hunt route report, and what follows from the website's answers, a logout
and location sharing that is switched off.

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

from build_folder import build_folder

root = Path(__file__).resolve().parents[1]
project = 'GillionsGameSync.HuntReportTests'
REPORT, MODEL = 'src/Hunts/PluginHuntRouteReport.cs', 'src/Hunts/HuntRoute.cs'
ROUTE, TAB, AWARE, PLUGIN = ('src/Hunts/PluginHuntRoute.cs', 'src/Hunts/PluginHuntsTab.cs', 'src/Hunts/PluginHuntAwareness.cs', 'src/Core/Plugin.cs')
NOTE = 'huntRouteShown.Flagged(leg.Stop.Key, HuntRouteReportPoint(leg));'
FLAGGED = 'huntRouteShown.Flagged(leg.Stop.Key, {} is {{ }} at ? new(new(Math.Round(at.XCoord, 1), Math.Round(at.YCoord, 1)), RoutePointWhy.Area) : HuntRouteReportPoint(leg));'
AREA = "the target's coordinates are its own area's"
OLD = '|| body.Located != TravelEnabled || body.SkipFate != HuntRouteSentSkipFate) {'
faults = [
    ("a monster's position is reported", ROUTE, NOTE, FLAGGED.format('(CurrentHuntTabPoint() is { Exact: true, RelayUntil: null } point ? point.Link : null)'), 'M1 ', AREA),
    ("a monster's position is reported after a click", ROUTE, 'if (shown) NoteHuntRouteFlag(leg);',
     'if (shown) ' + FLAGGED.format('(CurrentHuntTabPoint() is { Exact: true } point ? point.Link : null)'), 'M3 ', AREA),
    ("a chat message's position is reported", ROUTE, NOTE, FLAGGED.format('(CurrentHuntTabPoint() is { RelayUntil: not null } point ? point.Link : null)'), 'M5 ', AREA),
    ("a FATE's live position is reported", ROUTE, NOTE, FLAGGED.format('LiveFateLink(HuntBillFate(leg.Stop.TargetId, leg.Stop.MapId), leg.Stop.MapId)'), 'M6 ', AREA),
    ("the player's position is reported", ROUTE, 'return leg.Shown(clientState.MapId, player);', 'return player is { } here ? new(here, RoutePointWhy.Area) : leg.Shown(clientState.MapId, player);', 'M4 ', AREA),
    ('a monster nearby is not seen (the cases would prove nothing)', AWARE, 'npc.NameId != nameId', 'npc.NameId == nameId', 'M2 ', 'the flag in the game is on the position this PC read'),
    ('location sharing off still names the nearest area', REPORT, 'HuntRouteReportPoint(leg, located: false)', 'HuntRouteReportPoint(leg, located: current)', 'S1 ', "the target's own area is the one with the most points"),
    ("a later target names the area nearest the player", REPORT, '!current || !TravelEnabled', '!TravelEnabled', 'S2 ', "a later target's area is the one with the most points"),
    ('location sharing off still says that the zone changed', MODEL, '!located && reason is HuntRouteReason.Zone or HuntRouteReason.Quote', '!located && reason is HuntRouteReason.Quote', 'S1 ', 'no reason names the zone'),
    ('location sharing off still says that a price was seen', MODEL, '!located && reason is HuntRouteReason.Zone or HuntRouteReason.Quote', '!located && reason is HuntRouteReason.Zone', 'S1 ', 'no reason names the zone'),
    ('the zone is never named', MODEL, '!located && reason is', 'reason is', 'S2 ', 'the reason as it is'),
    ('location sharing off still sends the estimate', MODEL, 'if (first is not null && located) {', 'if (first is not null) {', 'S1 ', 'no estimate'),
    ('a report made before location sharing went off is sent as it is', REPORT, OLD, OLD.replace('body.Located != TravelEnabled', '!body.Located && TravelEnabled'), 'S3 ', 'made again without the location'),
    ('a report made without the permission stays so after contact', REPORT, OLD, OLD.replace('body.Located != TravelEnabled', 'body.Located && !TravelEnabled'), 'S4 ', 'made again with the location'),
    ('the end of a pin says that the player left the zone', REPORT, 'ReportedPinned(first.Stop.Key, TravelEnabled)', 'ReportedPinned(first.Stop.Key, true)', 'P1 ', 'no report about it'),
    ('the end of a pin is never reported', MODEL, 'Pinned == key || !located && leftPin == key', 'Pinned == key || leftPin == key', 'P2 ', 'the end is reported'),
    ('switching off brings the pin back', REPORT, '            if (body is { Located: true, Pinned: false }) huntRouteFollower.LeftPinReported();\n', '', 'P2 ', 'still not pinned'),
    ('a clear on /hunts is not reported', MODEL, 'Pinned == pinBefore && !leftPinCleared && ', 'Pinned == pinBefore && ', 'P3 ', 'the choice asks for a plan'),
    ('any change on /hunts ends it', MODEL, 'leftPin is not null && (pinStamped || preferences.Pin != sitePin)', 'leftPin is not null', 'P3 ', 'a change of something else'),
    ('the pin outlives another target', MODEL, '        if (leftPin != Current) leftPin = null;\n', '', 'P4 ', 'the same target later is not pinned'),
    ('the pin outlives the character', MODEL, 'Current = Pinned = leftPin = null;', 'Current = Pinned = null;', 'P5 ', 'the next character has no pin'),
    ('an end that was not sent counts as reported', REPORT, '        huntRouteReportSlot = body;\n    }', '        huntRouteReportSlot = body;\n        if (body is { Located: true, Pinned: false }) huntRouteFollower.LeftPinReported();\n    }', 'P6 ', 'the next report still says pinned'),
    ('switching off sends nothing', REPORT, 'if (sharing == true && !TravelEnabled && huntRouteLocatedSent) {', 'if (sharing == null && !TravelEnabled && huntRouteLocatedSent) {', 'W1 ', 'one report at the switch'),
    ('a waiting report keeps the location after the switch', REPORT, OLD, OLD.replace('body.Located != TravelEnabled', '!body.Located && TravelEnabled'), 'W2 ', 'the next one holds no location'),
    ('a plan too long to send leaves the old report standing', REPORT, '            huntRouteReportSignature = "";\n            if (huntRouteReportSlot is null) Queue', '            if (huntRouteReportSlot is null) Queue', 'W6 ', 'the next one without the location'),
    ('an aetheryte near the player is named with sharing off', REPORT, '!TravelEnabled && leg.Stop.Points.Length == 0 ? null', 'false ? null', 'N1 ', 'no point for either target'),
    ('a target without points never has one', REPORT, '!TravelEnabled && leg.Stop.Points.Length == 0 ? null', 'leg.Stop.Points.Length == 0 ? null', 'N1 ', 'with sharing on the aetheryte'),
    ('a 403 from elsewhere counts as contact', REPORT, 'http is { Status: 403, SiteAnswer: true }', 'http is { Status: 403 }', 'A6 ', 'it is no contact with Gillions'),
    ('any 400 switches the points off', REPORT, 'http is { Status: 400, SiteAnswer: true } && body.Points', 'http is { Status: 400 } && body.Points', 'A1 ', 'it is no contact with Gillions'),
    ('a 400 from elsewhere drops the report', REPORT, '        if (http is { Status: 400, SiteAnswer: true }) {\n', '        if (http is { Status: 400 }) {\n', 'A1 ', "it can't set a long wait"),
    ('a 409 is answered at once', REPORT, 'JournalEvent.Retry, WaitForHuntRouteReport(http), expected: true);', 'JournalEvent.Retry);', 'A7 ', 'one report for each wait'),
    ('after a 409 the refused number goes out again', REPORT, '            huntRouteReportRenumber = true;\n', '', 'A7 ', 'numbered when it goes'),
    ('a 409 counts as behind', REPORT, 'WaitForHuntRouteReport(http), expected: true);', 'WaitForHuntRouteReport(http));', 'A7 ', 'no failure, and not behind'),
    ('any page sets the wait', REPORT, 'http is { SiteAnswer: true, RetryAfter: { } after }', 'http is { RetryAfter: { } after }', 'A1 ', "it can't set a long wait"),
    ('a logout keeps the waiting report', ROUTE, '            ForgetHuntRouteReport();\n', '', 'L1 ', 'the next character sends nothing of it'),
    ('a logout keeps the last signature', REPORT, '        huntRouteReportSignature = "";\n        huntRouteLocatedSent = false; //',
     '        huntRouteLocatedSent = false; //', 'L1 ', "the next character's own plan goes out"),
    ('a report under way is sent again for the next character', REPORT, ' && huntRoutePlanned\n                && request.Permit.ContentId == activeRetainerCharacterContentId)', ')', 'L2 ', 'it is not sent again for the next character'),
    ("the followed target's flag comes over the first clicked row", ROUTE, 'following: false)) KeepClickedHuntFlag(); // a target', 'following: false)) { } // a target', 'K1 ', 'the clicked row stays marked'),
    ("the same in the followed target's own zone", ROUTE, '        if (clientState.MapId == stop.MapId) huntRouteArrivalKey = stop.Key;\n', '', 'K2 ', 'the clicked row stays marked'),
    ("the followed target's flag comes over a target marked only", ROUTE, '        if (marked) KeepClickedHuntFlag();\n', '', 'K3 ', 'the marked target stays marked'),
    ('a clicked row takes the arrival flag away', ROUTE, '        if (clientState.MapId == stop.MapId) huntRouteArrivalKey', '        huntRouteArrivalKey', 'K1 ', "reaching the followed target's zone still flags it"),
    ('a click without a map point counts too', ROUTE, 'else if (FlagHuntTarget(targetId, mapId, name, fateId, following: false)) KeepClickedHuntFlag();', 'else { FlagHuntTarget(targetId, mapId, name, fateId, following: false); KeepClickedHuntFlag(); }', 'K4 ', 'the followed target is flagged'),
    ('a contact report is awaited from a plan that is gone', REPORT, '        huntRouteHandBack.NoPlan(); // a hand-back has no plan', '        // a hand-back has no plan', 'L4 ', 'no plan to wait for'),
    ('a website that does not name the setting gets it', REPORT, 'huntRouteSkipFateNamed && !huntRouteSkipFateRefused ?', '!huntRouteSkipFateRefused ?', 'F1 ', 'the field is left out'),
    ('the first naming is not answered', REPORT, '        if (first) QueueHuntRouteReport(HuntRouteReason.Start);\n', '', 'F2 ', 'one report with the setting'),
    ('a changed setting alone is not sent', MODEL, '\n            + (skipFate is { } setting ? $"|{setting}" : "");', ';', 'F3 ', 'one report for each change'),
    ('a waiting report keeps a field the website no longer names', REPORT, OLD, '|| body.Located != TravelEnabled) {', 'F4 ', 'sent without it'),
    ('a refusal takes the points instead', REPORT, 'body.SkipFate is not null && !huntRouteSkipFateRefused', 'body.SkipFate is not null && huntRouteSkipFateRefused', 'F5 ', 'once more, the points stay'),
    ('every presence brings a refused setting back', REPORT, 'if (!skipFate) huntRouteSkipFateRefused = false;', 'huntRouteSkipFateRefused = false;', 'F5 ', 'still without it while presence goes on naming it'),
    ('a refused setting never comes back', REPORT, '        if (!skipFate) huntRouteSkipFateRefused = false;\n', '', 'F5 ', 'back when a website names it anew'),
    ('nor when contact returns', REPORT, 'huntRoutePointsRefused = huntRouteSkipFateRefused = false;', 'huntRoutePointsRefused = false;', 'F7 ', 'the contact report has it'),
    ('any 400 switches the setting off', REPORT, 'http is { Status: 400, SiteAnswer: true } && body.SkipFate', 'http is { Status: 400 } && body.SkipFate', 'F8 ', 'the same report again'),
    ('the report says what was clicked since', REPORT, '? huntRoutePlanSkipFate : null;', '? configuration.SkipHuntFateTargets : null;', 'F9 ', 'the plan still holds its FATE targets'),
    ('the plan forgets the setting it was made with', ROUTE, '        huntRoutePlanSkipFate = result.SkipFate;\n', '', 'F10 ', 'an empty plan with the setting'),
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
        'RouteShownPoint? HuntRouteLegShown', 'MapLinkPayload? HuntBillSpawnLink', 'HuntFlagResult FlagHuntRouteLeg',
        'void RecordHuntRouteQuotes', 'void ResetHuntRouteFollower', 'void ApplyHuntRoutePresence', 'void ClickHuntTarget', 'void KeepClickedHuntFlag', 'void MarkHuntTarget')]
    parts += [line(route, '    private ' + name) for name in (
        'bool IsCurrentHuntRouteLeg(', 'RoutePoint? HuntRouteLegPoint(', 'RouteShownPoint? HuntRouteReportPoint(', 'void NoteHuntRouteFlag(',
        'bool HuntWebsiteFlagAllowed(', 'sealed record HeldWebsiteFlag(', 'RouteLeg? HuntRouteLegFor(')]
    parts.append(cut(route, '    private void NoteHuntClick() {', ' }\n'))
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
    capture = cut(route, 'internal sealed record HuntRouteResult(', ';\n') + cut(route, 'internal sealed record HuntRouteGeography(', ';\n')
    records = tab[tab.index('internal sealed record HuntTabBillRow('):tab.index('internal sealed record HuntTabMark(')]
    return ('// Copied from the plugin\'s source by tests/hunt-report-position-test.py; do not edit.\n'
            'using System.Numerics;\nusing Dalamud.Game.ClientState.Conditions;\nusing Dalamud.Game.Text.SeStringHandling.Payloads;\n'
            'using Dalamud.Utility;\nusing System.Text.Json;\nusing Lumina.Excel.Sheets;\nnamespace GillionsGameSync;\n'
            + capture + records + 'public sealed partial class Plugin {\n' + '\n'.join(parts) + '}\n')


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


with build_folder('gillions-hunt-report-position-') as temp, ThreadPoolExecutor(4) as pool:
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
