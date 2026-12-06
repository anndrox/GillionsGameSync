"""Hunt routing phases 1 and 2 (Testing only): local, no network, flags only, and the Site's Hunt map poll off while In game is on."""
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]


def read(name):
    return (root / name).read_text(encoding='utf-8').replace('\r\n', '\n')


def between(text, start, end):
    assert start in text, start
    rest = text.split(start, 1)[1]
    assert end in rest, end
    return rest.split(end, 1)[0]


def check(files):
    failed = []

    def need(value, name):
        if not value:
            failed.append(name)

    route, glue = files['HuntRoute.cs'], files['PluginHuntRoute.cs']
    plugin, ui, project = files['Plugin.cs'], files['PluginPublicUi.cs'], files['GillionsGameSync.csproj']
    need(route.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_HUNT_ROUTE_TESTS\n'), 'HuntRoute.cs is Testing or test-only')
    need(glue.startswith('#if GILLIONS_TEST_BUILD\n'), 'PluginHuntRoute.cs is Testing only')
    # Nothing in the route talks to a server, and the planner has no game types.
    for name, text in (('HuntRoute.cs', route), ('PluginHuntRoute.cs', glue)):
        for word in ('HttpClient', 'HttpRequestMessage', 'SendAsync', 'personalHttp', 'Request(', 'WebRequest', 'Socket', 'new Uri('):
            need(word not in text, f'{name} has no network: {word}')
        # A flag is the only game action: no teleport, movement, targeting or action use.
        for word in ('Telepo.Instance', 'ActionManager', 'UseAction', 'TargetSystem', 'TargetManager', 'ExecuteCommand', 'Teleport('):
            need(word not in text, f'{name} has no game actions: {word}')
    for word in ('using Dalamud', 'using FFXIVClientStructs', 'using Lumina', 'ImGui', 'Dalamud.', 'Lumina.'):
        need(word not in route, f'HuntRoute.cs is pure: {word}')
    need(glue.count('OpenMapWithMapLink(') == 1, 'one map call, in FlagHuntRouteLeg')
    # The Site's Hunt map poll stops while In game routing is on.
    poll = between(plugin, 'private void PollHuntMap(DateTime now) {\n', '\n    }\n')
    need(poll.startswith('#if GILLIONS_TEST_BUILD\n        if (HuntRouteLocal) return;'), 'PollHuntMap returns first with In game routing')
    # In game routing is off again after a route error or an isolation pause, so the website's poll comes back (N3).
    need('private bool HuntRouteLocal => configuration.HuntRouteInGame && !huntRouteSiteWebsite && !huntRouteBroken && !Isolation.IsPaused("Hunt route");' in glue, 'routing errors and the Site switch hand back to the website')
    # R1/A3: the follow capability is a Testing presence header; huntRoute is applied only from a successful, current,
    # same-origin presence (inside the success commit, never from the failure path), so a drop keeps routing.
    need(re.search(r'#if GILLIONS_TEST_BUILD\n(?:(?!#endif)[^\n]*\n)*?                request\.Headers\.Add\(HuntRoutePresence\.Header, HuntRoutePresence\.Follow\);', plugin) is not None, 'the follow capability is sent by Testing only')
    need(plugin.count('ApplyHuntRoutePresence(') == 1 and 'if (permissionsAccepted && request.Headers.Contains(HuntRoutePresence.Header)\n                    && response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin)\n                    ApplyHuntRoutePresence(responseJson);' in plugin, 'huntRoute is applied from an accepted presence only')
    success = between(plugin, 'await EnsureSuccessfulResponse(response, responseCancellation);', '} catch (Exception error) {')
    need('ApplyHuntRoutePresence(responseJson);' in success, 'only after a successful response')
    apply = between(glue, 'private void ApplyHuntRoutePresence(string json) {', '\n    }\n')
    need('if (state is null) return;' in apply and 'bool website = state.Website ?? false;' in apply, 'unreadable keeps; absent keeps the member setting (follow_v1)')
    tick = between(glue, 'private void TickHuntRoute(DateTime now) {', '\n    }\n')
    need('GetAwaiter().GetResult()' not in tick and tick.count('StopHuntRoute();') == 2, 'a failed sheet read or plan stops the route instead of throwing')
    # A kill that does not finish a target does not re-plan (Reviewer N1).
    rows = between(glue, 'private static string HuntRouteRows(HuntRouteCapture capture) {', '\n    }\n')
    need('Current' not in rows and 'Required' not in rows and 'Complete' in rows, 'the signature holds open/finished, not kill counts')
    need('!huntMapPollInFlight && ContactReady(SyncCategory.HuntMap) && huntMapPoll.TryBegin(now, HuntFocusActive(now))' in poll, 'the poll itself is unchanged')
    # The setting: Testing only, off by default; turning it on drops the Site's pending Hunt map state.
    setting = re.search(r'#if GILLIONS_TEST_BUILD\n(?:(?!#endif)[^\n]*\n)*?    public bool HuntRouteInGame \{ get; set; \}\n', plugin)
    need(setting is not None, 'HuntRouteInGame is a Testing setting with no default but false')
    need(re.search(r'#if GILLIONS_TEST_BUILD\n        DrawHuntAwarenessSettings\(\);\n        DrawHuntRouteSettings\(\);\n#endif', ui) is not None, 'the setting is drawn in Testing only')
    settings = between(glue, 'private void DrawHuntRouteSettings() {', '\n    }\n')
    need('if (on) ClearHuntMapRequests();' in settings and 'ResetHuntRouteFollower();' in settings, 'turning it on clears Hunt map requests')
    need(re.search(r'#if GILLIONS_TEST_BUILD\n        if \(HuntRouteLocal\) huntLocal\.ProgressRequested = true;', plugin) is not None, 'bills are read for In game routing, Testing only')
    # Automatic flags need In game routing and the existing automatic Hunt maps permission.
    gate = between(glue, 'private bool HuntRouteAutoFlags => ', ';\n')
    need(gate.startswith('HuntRouteLocal && HuntReceivingEnabled && clientState.IsLoggedIn'), 'automatic flags need the Hunt maps permission')
    need('!HuntRouteBetweenAreas' in gate, 'no automatic flag between areas')
    follow = between(glue, 'private void FollowHuntRoute() {', '\n    }\n')
    gated = follow.find('if (current is null || !HuntRouteAutoFlags) return;')
    need(follow.count('FlagHuntRouteLeg(') == 1 and 0 <= gated < follow.find('FlagHuntRouteLeg('), 'the automatic flag is behind the gate')
    need(glue.count('FlagHuntRouteLeg(') == 5, 'flags: definition, automatic, pin, Flag next and the row button')
    # The spawn file ships in the Testing build only.
    need('<EmbeddedResource Condition="\'$(GillionsTestBuild)\' == \'true\'" Include="data/hunt-spawn-points-v1.json" LogicalName="GillionsGameSync.HuntSpawnPoints.json" />' in project, 'the spawn file is Testing only')
    # The journal's route lines hold numbers and a reason word only.
    journal = files['SyncJournal.cs']
    target = between(journal, 'if (e.Route is JournalRouteTarget chosen) {', '\n        }\n')
    need(re.findall(r'w\.Write\w+\("(\w+)"', target) == ['mob', 'terr', 'map', 'why', 'stops'], 'target line fields')
    need('w.WriteString("why", RouteChangeWords.Text(chosen.Reason));' in target and 'enum RouteChangeWord : byte' in journal, 'the reason is a fixed word')
    return failed


names = ['HuntRoute.cs', 'PluginHuntRoute.cs', 'Plugin.cs', 'PluginPublicUi.cs', 'GillionsGameSync.csproj', 'SyncJournal.cs']
files = {name: read(name) for name in names}
failed = check(files)
assert not failed, failed

# The checks catch the changes they exist for.
mutants = {
    'poll guard removed': ('Plugin.cs', "        if (HuntRouteLocal) return; // Hunt routing phase 2: the game follows its own route; the website's again if routing stops\n", ''),
    'kill counts re-plan': ('PluginHuntRoute.cs', 'text.Append(row.Target.Key).Append(row.Target.Complete ? "+;" : "-;");', 'text.Append(row.Target.Key).Append(row.Target.Current);'),
    'error keeps the poll off': ('PluginHuntRoute.cs', ' && !huntRouteBroken && !Isolation.IsPaused("Hunt route");', ';'),
    'Site switch ignored': ('PluginHuntRoute.cs', 'configuration.HuntRouteInGame && !huntRouteSiteWebsite && ', 'configuration.HuntRouteInGame && '),
    'unchecked presence': ('Plugin.cs', 'if (permissionsAccepted && request.Headers.Contains(HuntRoutePresence.Header)', 'if (request.Headers.Contains(HuntRoutePresence.Header)'),
    'absent turns off': ('PluginHuntRoute.cs', 'bool website = state.Website ?? false;', 'bool website = state.Website ?? true;'),
    'permission dropped': ('PluginHuntRoute.cs', 'HuntRouteLocal && HuntReceivingEnabled && clientState.IsLoggedIn', 'HuntRouteLocal && clientState.IsLoggedIn'),
    'ungated flag': ('PluginHuntRoute.cs', 'if (current is null || !HuntRouteAutoFlags) return;', 'if (current is null) return;'),
    'resource in Stable': ('GillionsGameSync.csproj', '<EmbeddedResource Condition="\'$(GillionsTestBuild)\' == \'true\'" Include="data/hunt', '<EmbeddedResource Include="data/hunt'),
    'network call': ('PluginHuntRoute.cs', 'private void ResetHuntRouteFollower() {', 'private void ResetHuntRouteFollower() { _ = personalHttp;'),
    'map requests kept': ('PluginHuntRoute.cs', 'if (on) ClearHuntMapRequests();', ''),
}
for label, (name, old, new) in mutants.items():
    assert files[name].count(old) == 1, label
    mutated = dict(files)
    mutated[name] = files[name].replace(old, new)
    assert check(mutated), 'mutant survived: ' + label
print(f'hunt route contract: passed, {len(mutants)} mutants caught')
