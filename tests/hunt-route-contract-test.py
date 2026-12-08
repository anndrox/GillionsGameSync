"""Hunt routing (Testing only). 0.0.123 is design v3: no Route planner setting; the plugin always routes and reports its
plan, the website flags while it is reachable, the plugin flags only while contact is lost, and hands back after the
"contact" report is acknowledged (C2). The report is the only network call and lives in PluginHuntRouteReport.cs."""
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

    route, glue, report = files['HuntRoute.cs'], files['PluginHuntRoute.cs'], files['PluginHuntRouteReport.cs']
    plugin, ui, project = files['Plugin.cs'], files['PluginPublicUi.cs'], files['GillionsGameSync.csproj']
    need(route.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_HUNT_ROUTE_TESTS\n'), 'HuntRoute.cs is Testing or test-only')
    need(glue.startswith('#if GILLIONS_TEST_BUILD\n'), 'PluginHuntRoute.cs is Testing only')
    need(report.startswith('#if GILLIONS_TEST_BUILD\n'), 'PluginHuntRouteReport.cs is Testing only')
    # The planner and the route glue talk to no server; the report file has exactly one send, to the report path.
    for name, text in (('HuntRoute.cs', route), ('PluginHuntRoute.cs', glue)):
        for word in ('HttpClient', 'HttpRequestMessage', 'SendAsync', 'personalHttp', 'Request(', 'WebRequest', 'Socket', 'new Uri('):
            need(word not in text, f'{name} has no network: {word}')
    need(report.count('SendAsync(') == 1 and report.count('new HttpRequestMessage(HttpMethod.Post, permit.Origin + HuntRouteReport.Path)') == 1,
         'one POST, to the report path')
    need(report.find('RequireDispatch(request, permit);') < report.find('personalHttp.SendAsync(') and 'RequireDispatch(request, permit);' in report,
         'the report is dispatched through the session permit')
    need('const string Path = "/api/game-sync/hunt-route/report";' in route, 'the report path')
    # A flag is the only game action: no teleport, movement, targeting or action use.
    for name, text in (('HuntRoute.cs', route), ('PluginHuntRoute.cs', glue), ('PluginHuntRouteReport.cs', report)):
        for word in ('Telepo.Instance', 'ActionManager', 'UseAction', 'TargetSystem', 'TargetManager', 'ExecuteCommand', 'Teleport('):
            need(word not in text, f'{name} has no game actions: {word}')
    for word in ('using Dalamud', 'using FFXIVClientStructs', 'using Lumina', 'ImGui', 'Dalamud.', 'Lumina.'):
        need(word not in route, f'HuntRoute.cs is pure: {word}')
    need(glue.count('OpenMapWithMapLink(') == 1 and 'OpenMapWithMapLink(' not in report, 'one map call, in FlagHuntRouteLeg')
    # No setting (design v3): nothing reads or writes HuntRouteInGame, and the settings only show a status.
    need('HuntRouteInGame' not in plugin.replace('A HuntRouteInGame value saved by 0.0.122 is not read', '') and 'HuntRouteInGame' not in glue,
         'no Route planner setting')
    need(re.search(r'#if GILLIONS_TEST_BUILD\n        DrawHuntAwarenessSettings\(\);\n        DrawHuntRouteSettings\(\);\n#endif', ui) is not None, 'the route status is drawn in Testing only')
    settings = between(glue, 'private void DrawHuntRouteSettings() {', '\n    }\n')
    need('Combo' not in settings and 'configuration.' not in settings and 'QueueUiAction' not in settings, 'the settings only show a status')
    # Routing is off after a route error, an isolation pause or the Site's switch, so the website's flow is as today (N3, A3).
    need('private bool HuntRouteActive => !huntRouteSiteWebsite && !huntRouteBroken && !Isolation.IsPaused("Hunt route");' in glue,
         'routing errors and the Site switch hand back to the website')
    # C2: the Site's Hunt map poll is held between contact return and the "contact" ack, and only then.
    poll = between(plugin, 'private void PollHuntMap(DateTime now) {\n', '\n    }\n')
    need(poll.startswith('#if GILLIONS_TEST_BUILD\n        if (huntRouteHandBack.HoldPoll) return;'), 'PollHuntMap is held during the hand-back')
    need('!huntMapPollInFlight && ContactReady(SyncCategory.HuntMap) && huntMapPoll.TryBegin(now, HuntFocusActive(now))' in poll, 'the poll itself is unchanged')
    # C2 and the Site agreement: a hunt_map is applied only when the hand-back accepts its planRevision, before it is shown.
    shown = between(plugin, 'if (!HuntMapPermitted(permit, cancellation) || !HuntMapPolicy.Valid(r, commandClock.UtcNow)) return false;', 'timing.MapStarted();')
    need('#if GILLIONS_TEST_BUILD\n' in shown and 'if (!huntRouteHandBack.Accept(r.PlanRevision)) {' in shown and 'return false;' in shown,
         'stale or held hunt_map flags are not shown')
    # R1/A3 and REQUEST-SHAPE-v2 1.1: both capabilities and the held revision, Testing only; huntRoute is applied only
    # from a successful, current, same-origin presence; a successful presence without huntRoute means website (1.3).
    need(re.search(r'#if GILLIONS_TEST_BUILD\n(?:(?!#endif)[^\n]*\n)*?                request\.Headers\.Add\(HuntRoutePresence\.Header, HuntRoutePresence\.Capabilities\);', plugin) is not None,
         'the follow and report capabilities are sent by Testing only')
    need('request.Headers.Add(HuntRoutePresence.RevisionHeader, heldPlan.ToString(System.Globalization.CultureInfo.InvariantCulture));' in plugin
         and 'if (HuntRoutePresenceRevision is { } heldPlan)' in plugin, 'the held plan revision, only when one is held')
    need(plugin.count('ApplyHuntRoutePresence(') == 1 and 'if (permissionsAccepted && request.Headers.Contains(HuntRoutePresence.Header)\n                    && response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin)\n                    ApplyHuntRoutePresence(responseJson);' in plugin, 'huntRoute is applied from an accepted presence only')
    success = between(plugin, 'await EnsureSuccessfulResponse(response, responseCancellation);', '} catch (Exception error) {')
    need('ApplyHuntRoutePresence(responseJson);' in success, 'only after a successful response')
    apply = between(glue, 'private void ApplyHuntRoutePresence(string json) {', '\n    }\n')
    need('if (state is null) return;' in apply and 'bool website = state.Website ?? true;' in apply, 'unreadable keeps; absent means website (report_v1)')
    tick = between(glue, 'private void TickHuntRoute(DateTime now) {', '\n    }\n')
    need('GetAwaiter().GetResult()' not in tick and tick.count('StopHuntRoute();') == 2, 'a failed sheet read or plan stops the route instead of throwing')
    need('TickHuntRouteContact(local);' in tick and 'TickHuntRouteReport();' in tick, 'contact and the report slot are ticked with the route')
    # A kill that does not finish a target does not re-plan (Reviewer N1).
    rows = between(glue, 'private static string HuntRouteRows(HuntRouteCapture capture) {', '\n    }\n')
    need('Current' not in rows and 'Required' not in rows and 'Complete' in rows, 'the signature holds open/finished, not kill counts')
    need(re.search(r'#if GILLIONS_TEST_BUILD\n        if \(HuntRouteActive\) huntLocal\.ProgressRequested = true;', plugin) is not None, 'bills are read for routing, Testing only')
    # Automatic flags need routing and the existing automatic Hunt maps permission; a new target is flagged by the game
    # only while contact is lost or the hand-back is not acknowledged; the arrival flag is always the game's.
    gate = between(glue, 'private bool HuntRouteAutoFlags => ', ';\n')
    need(gate.startswith('HuntRouteActive && HuntRouteFlagsAllowed && clientState.IsLoggedIn'), 'automatic flags need the Hunt maps permission')
    # 0.0.124 (0.0.123 TEST step 10): the permission is allowed (explicit OFF closes it), and while the hand-back flags
    # locally the last decision received counts after its 30 s lease; an answer from Gillions or a new pairing ends it.
    allowed = between(glue, 'private bool HuntRouteFlagsAllowed => ', ';\n')
    need('HuntReceivingEnabled' not in allowed and 'permissionAuthority.AutomaticHuntRouteFlags(configuration.AutomaticallyShowHuntMap, huntRouteHandBack.LocalFlags, Environment.TickCount64)' in allowed,
         'route flags read the held decision while the hand-back flags')
    authority = files['PermissionAuthority.cs']
    need('AllowsHeld("automaticHuntMaps", historicalAutomatic, held, clock);' in authority
         and 'internal bool AllowsHeld(string key, bool historical, bool held, long clock) => (held ? valid : Fresh(clock)) && Decided(key, historical);' in authority,
         'held means received and not revoked')
    need('ExplicitHeld' not in authority, 'no held explicit decision (Reviewer C2 withdrawn: retention keeps the lease)')
    need('internal bool Allows(string key, bool historical, long clock) => Fresh(clock) && Decided(key, historical);' in authority, 'other permissions keep the lease')
    need('internal bool Explicit(string key, long clock) => Fresh(clock) && decisions.TryGetValue(key, out var p) && p.State == "explicit";' in authority,
         'uploads keep the lease')
    # 0.0.125 (PP ruling 2): the Hunt journal's queued line is the only held personal gate, and every other hunt_bills read
    # (forced read, uploads) is not. 0.0.126 (lost kills, Reviewer B1): its permission half holds while the decision is
    # valid (not only once contact is lost), and its retention half admits the kills held in memory with retention off.
    reliability = files['PluginSyncReliability.cs']
    journal_gate = between(reliability, 'private bool HuntJournalEnabled => ', ';\n')
    need(journal_gate == '!SitePermissionOrigin ? PersonalEnabled("hunt_bills")\n'
         '        : HasPairedSession && activeOwnedState is not null\n'
         '            && permissionAuthority.AllowsHeld("personalHunts", configuration.SyncPersonalHunts, held: true, Environment.TickCount64)\n'
         '            && (configuration.HuntBills.LocalRetentionEnabled || ExplicitPermission("personalHunts") || huntLocal.HoldAdmitted)',
         'the journal gate is PersonalEnabled with the held permission and the held kills')
    need('plugin.JournalHuntQueued(plugin.huntLocal.CoveragePayload(key, at) ?? plugin.huntLocal.HeldExport(key));' in plugin,
         'the queued line reads the held kills while retention is off')
    # 0.0.126 (lost kills, PP 12-07; Reviewer design PASS with B1): with local retention off, kills read while the lease
    # has lapsed are held in memory under the custody of the last explicit ON decision, never persisted while held, joined
    # to the store before any store read once retention is on under the same custody, and dropped unwritten when it changes.
    # The custody never reads the clock or contact.Lost (a presence request can hang past the lease before contact is lost).
    need('internal void Invalidate() { valid = false; expiresClock = 0; custody++; }' in authority, 'every answer and new binding moves the custody')
    need('internal string? HeldCustody(string key) => valid && decisions.TryGetValue(key, out var p) && p.State == "explicit" && p.Enabled == true' in authority,
         'the custody is a valid explicit ON decision, never the lease')
    custody = between(plugin, 'private string? HuntHeldCustody() {', '\n    }')
    # 0.0.126.1 A (PP 12-07): the Site's explicit ON decision alone; the local Hunts flag (false after pairing) is not read.
    need(custody.strip() == 'return SitePermissionOrigin && HasPairedSession ? permissionAuthority.HeldCustody("personalHunts") : null;'
         and 'SyncPersonalHunts' not in custody, 'the plugin custody: the Site decision only, no local flag, clock or contact.Lost')
    need('huntLocal.SiteRetentionCustody = HuntHeldCustody;' in plugin and 'SiteRetentionCustody=HuntHeldCustody' in files['tests/GillionsGameSync.HuntRecoveryTests/Harness.cs'],
         'the view and the recovery harness hold under the plugin custody')
    bills = files['HuntBills.cs']
    need('return !hold; // true asks the caller to persist; a held read is never persisted' in bills, 'a held read is never persisted')
    need('if (!hold) { store.Characters = candidates; return; }' in bills, 'a held read never writes the store')
    need('if (hold) return false; // held reads never touch the store, its capacity flag included' in bills, 'held reads keep the bounds, not the capacity flag')
    need(bills.count('Supported && RetentionEnabled && FlushFirst() && PersonalObservationCompatibility.Key(characterKey)') == 2
         and '!Supported || !RetentionEnabled || !FlushFirst() || !PersonalObservationCompatibility.Key(characterKey)' in bills, 'held reads join the store before it is read')
    need('if (custody != SiteRetentionCustody()) return false;' in bills, 'held reads join the store only under the same custody')
    code = chr(10).join(line.split('//')[0] for line in bills.split(chr(10)))
    need('contact' not in code and 'Fresh' not in code and 'Fresh' not in custody, 'no contact or lease state in the hold')
    view = files['HuntBillLocalView.cs']
    need('private bool ReadEnabled => policy.RetentionEnabled || policy.HoldAdmitted || ProgressRequested;' in view, 'reads continue while held')
    need('if (policy.FlushHeld()) SemanticRevision++;' in view and 'Flushed = () => { export = ""; persist(); }' in view, 'held reads that join the store are saved and uploaded at once')
    need('        huntLocal.DropHeldIfEnded();\n' in files['PluginPermissions.cs'], 'held reads are dropped at the event')
    need(plugin.count('HuntJournalEnabled') == 1 and 'if (huntLocal.SemanticRevision != huntRevision && HuntJournalEnabled)' in plugin
         and reliability.count('HuntJournalEnabled') == 1, 'the held gate is used for the queued line only')
    need('var forced = huntReadForced && PersonalEnabled("hunt_bills");' in plugin, 'the forced read keeps the lease')
    need('AllowsHeld' not in plugin and reliability.count('AllowsHeld') == 1, 'no other held personal gate')
    # 0.0.125 (owner 12-06): the targets on the player's map first, from where the player stands; the rest from the last
    # of them; PlanFrom's rest goes through Plan, so after a pin that map is finished first. Another floor is not here.
    plan = between(route, 'internal static HuntRoutePlan Plan(HuntRouteInput input, TimeSpan budget) {', '\n    }\n')
    need('var here = input.Stops.Where(stop => OnPlayerMap(stop, input.Start))' in plan
         and 'if (here.Count == 0 || here.Count == input.Stops.Length) return PlanAll(input, budget);' in plan
         and 'var head = PlanAll(input with { Stops = input.Stops.Where(stop => here.Contains(stop.Key)).ToArray() }, budget);' in plan
         and 'Stops = input.Stops.Where(stop => !here.Contains(stop.Key)).ToArray() }, left > TimeSpan.Zero ? left : TimeSpan.Zero);' in plan
         and plan.rstrip().endswith('return Join(head, rest);'), 'own map first, then the rest')
    # CI 12-06 (P2 not exact on a cold runner): one budget for the whole plan, never two halves; the rest gets what is left.
    need(0 <= plan.find('var started = Stopwatch.GetTimestamp();') < plan.find('var head = PlanAll(')
         < plan.find('var left = budget - Stopwatch.GetElapsedTime(started);') < plan.find('var rest = PlanAll(')
         and 'budget / 2' not in plan, 'one budget for the plan: the head takes what it needs, the rest what is left')
    need('stop.TerritoryId != 0 && stop.TerritoryId == start.TerritoryId && stop.MapId == start.MapId;' in route, 'another floor is not here')
    plan_from = between(route, 'internal static HuntRoutePlan? PlanFrom(', '\n    }\n')
    need('var head = Plan(input with { Stops = [first] }, budget / 2);' in plan_from and 'var rest = Plan(input with { Start = new(first.TerritoryId' in plan_from
         and plan_from.rstrip().endswith('return Join(head, rest);'), 'PlanFrom plans its rest through Plan')
    # 0.0.125 (PP ruling 3): Hunt Progress rows choose a target in Testing only; the click is queued, never a map call in Draw.
    progress = between(ui, 'private void DrawHuntProgress() {', '\n    }\n')
    need('#if GILLIONS_TEST_BUILD\n            if(!row.Complete && HuntRouteActive) { DrawHuntProgressChoice(row.Key,$"{row.Name} · {progress}"); continue; }\n#endif' in progress,
         'rows choose only in Testing, while routing, and only open rows')
    outer = between(ui, 'private void DrawHuntProgressChoice(string key,string text) {', '\n    }\n')
    need('ImGui.PushID(key);' in outer and 'finally { ImGui.PopID(); }' in outer, 'an id per bill key (R2)')
    choice = between(ui, 'private void DrawHuntProgressChoiceRow(string key,string text) {', '\n    }\n')
    need('if(clicked) QueueUiAction(()=>ChooseHuntProgressRow(key));' in choice and 'OpenMapWithMapLink' not in ui
         and 'Label(text);' in choice and 'ImGui.Selectable' not in choice, 'the click is queued; the row is drawn as before, wrapped (R1)')
    # Reviewer D1: a button over the row claims the press (no window drag by a row); the choice is its release, never a press.
    need(0 <= choice.find('Label(text);') < choice.find('var after=ImGui.GetCursorScreenPos();') < choice.find('ImGui.SetCursorScreenPos(min);')
         < choice.find('bool clicked=ImGui.InvisibleButton("##row",size);') < choice.find('ImGui.SetCursorScreenPos(after);')
         and 'after.Y-min.Y' in choice and 'IsMouseClicked' not in choice and 'IsItemClicked' not in choice and 'IsMouseHoveringRect' not in choice,
         'the row button claims the press and chooses on release; the layout is kept (D1)')
    choose = between(glue, 'private void ChooseHuntProgressRow(string key) {', '\n    }\n')
    need('if (!HuntRouteActive || huntProgress.Display.Rows.FirstOrDefault(row => row.Key == key && !row.Complete) is not { } row) return;' in choose
         and 'var (leg, pin) = HuntProgressChoice.Choose(huntRoutePlan, huntRouteSkipped, fares, key);' in choose
         and 'if (leg is not null) { PinHuntRouteLeg(leg); return; }' in choose and choose.find('if (pin is null) {') < choose.find('huntRouteFollower.Pin(pin);')
         and 'huntRoutePendingTrigger = RouteChange.Pin;' in choose, 'a row click re-checks, then pins as the Hunts tab does; no pin when unroutable (R3)')
    need('!HuntRouteBetweenAreas' in gate, 'no automatic flag between areas')
    follow = between(glue, 'private void FollowHuntRoute() {', '\n    }\n')
    gated = follow.find('if (current is null || !HuntRouteAutoFlags) return;')
    need(follow.count('FlagHuntRouteLeg(') == 1 and 0 <= gated < follow.find('FlagHuntRouteLeg('), 'the automatic flag is behind the gate')
    fresh = between(follow, 'if (huntRouteFlaggedKey != current.Stop.Key) {', '} else {')
    need('if (!huntRouteHandBack.LocalFlags) return;' in fresh, 'in contact the website flags a new target')
    # Reviewer D3: in contact a same-map target's arrival flag is not used up at the target change; it follows the
    # website's flag for that target (or a 15 s wait), never before it.
    need(0 <= fresh.find('if (!huntRouteHandBack.LocalFlags) return;') < fresh.find('if (arrived) huntRouteArrivalKey = current.Stop.Key;'),
         'the arrival flag is not used up by a target change in contact')
    arrival = follow[follow.find('} else {'):]
    need('if (!huntRouteHandBack.LocalFlags && huntRouteWebsiteFlag != (current.Stop.TargetId, current.Stop.MapId)\n'
         '                && Environment.TickCount64 - huntRouteFlaggedTick < HuntRouteWebsiteFlagWaitMs) return;' in arrival,
         'in contact the arrival flag waits for the website flag')
    need(0 <= plugin.find('if (!huntRouteHandBack.Accept(r.PlanRevision)) {') < plugin.find('huntRouteWebsiteFlag = (r.TargetId, r.MapId);')
         < plugin.find('return opened;'), 'a shown website flag is remembered after the C2 check')
    need(glue.count('FlagHuntRouteLeg(') == 5, 'flags: definition, automatic, pin, Flag next and the row button')
    # The hand-back: contact back queues the newest plan as "contact" at once; every plan change is queued for reporting.
    contact = between(report, 'private void TickHuntRouteContact(bool active) {', '\n    }\n')
    need('else if (huntRouteHandBack.Back()) QueueHuntRouteReport(HuntRouteReason.Contact, force: true);' in contact, 'contact back sends "contact" first')
    need('QueueHuntRouteReport(HuntRouteReport.Reason(change, trigger));' in glue, 'each plan is offered to the report slot')
    send = between(report, 'private void TickHuntRouteReport() {', '\n    }\n')
    need('if (sharing is null || contact.Lost ||' in send, 'no report while contact is lost or the consent is unread; the newest goes when it returns')
    # A report carries bill targets: the Hunt bill upload's consent gates it, the presence revision and C1 too.
    need('private bool? HuntRouteSharing => !SitePermissionOrigin ? false : !permissionAuthority.Fresh(Environment.TickCount64) ? null\n'
         '        : ExplicitPermission("personalHunts") && PersonalEnabled("hunt_bills");' in report, 'the bill consent gates reports')
    need('if (sharing == false) {' in send and 'huntRouteReportSlot = null;' in between(send, 'if (sharing == false) {', '\n        }\n')
         and send.find('if (sharing == false) {') < send.find('SendHuntRouteReportAsync('), 'no consent: nothing sent')
    need('HuntRouteSharing == true' in between(report, 'private long? HuntRoutePresenceRevision => ', ';\n'), 'no consent: no revision in presence')
    need('huntRouteHandBack.Sent(body.PlanRevision, body.Reason == HuntRouteReason.Contact);' in send, 'the hand-back waits for the contact report sent')
    reply = between(report, 'private void ApplyHuntRouteReportReply(HuntRouteReportReply reply) {', '\n    }\n')
    need('huntRouteHandBack.Acknowledged(acked);' in reply and reply.find('huntRouteHandBack.Acknowledged(acked);') < reply.find('var http = '), 'only an ack acknowledges')
    need('code == "HUNT_ROUTE_DISABLED"' in reply and 'LeaveHuntRouteFlow();' in reply, '403 HUNT_ROUTE_DISABLED leaves the flow')
    # Reviewer D1: the Site's switch and a 409 are outcomes, not failures; leaving the flow or the consent forgets the category.
    disabled = between(reply, 'code == "HUNT_ROUTE_DISABLED") {', 'return;') if 'code == "HUNT_ROUTE_DISABLED") {' in reply else ''
    stale = between(reply, 'code == "HUNT_ROUTE_STALE") {', 'return;') if 'code == "HUNT_ROUTE_STALE") {' in reply else ''
    need('SyncFailed(' not in disabled and 'HuntRouteReportOutcome(reply, JournalEvent.Dropped);' in disabled, 'the switch is never a refusal')
    need('SyncFailed(' not in stale and 'HuntRouteReportOutcome(reply, JournalEvent.Retry);' in stale, 'a 409 is never a failure')
    outcome = between(report, 'private void HuntRouteReportOutcome(HuntRouteReportReply reply, JournalEvent journalEvent, TimeSpan? wait = null) {', '\n    }\n')
    need('health.' not in outcome and 'Isolation.' not in outcome and 'behind.Forget' not in outcome, 'outcomes are never a refusal')
    need('if (http?.Status == 403) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);' in reply, 'another 403 (owner unavailable) is a wait')
    need('ForgetSyncCategory(SyncCategory.HuntRoute);' in between(report, 'private void LeaveHuntRouteFlow() {', '\n    }\n'), 'leaving forgets the category')
    need('if (!huntRouteReportWithheld) ForgetSyncCategory(SyncCategory.HuntRoute);' in send, 'consent off forgets the category')
    # C1: the 60 s location cadence only while reports flow; it ends at once when they stop.
    need('internal const int HuntRouteLocationSeconds = 60;' in report, 'C1 cadence')
    travel = between(plugin, 'private void TickTravelSync(DateTime now) {', '\n    }\n')
    need(re.search(r'#if GILLIONS_TEST_BUILD\n(?:        //[^\n]*\n)*        if \(now < travelRouteNextUtc && HuntRouteReportsFlowing\) due = false;\n#endif', travel) is not None,
         'the 60 s gate only while reports flow')
    need('travelRouteNextUtc = now.AddSeconds(HuntRouteLocationSeconds);' in travel
         and travel.find('travelSync.Dispatched(now);') < travel.find('travelRouteNextUtc = now'), 'the gate starts at each upload')
    flowing = between(report, 'private bool HuntRouteReportsFlowing => ', ';\n')
    need('HuntRouteSharing != false' in flowing and '!contact.Lost' in flowing and '!huntRouteHandBack.AwaitingAck' in flowing and 'acked == huntRouteRevision' in flowing, 'flowing means the Site holds the newest plan')
    # The spawn file ships in the Testing build only.
    need('<EmbeddedResource Condition="\'$(GillionsTestBuild)\' == \'true\'" Include="data/hunt-spawn-points-v1.json" LogicalName="GillionsGameSync.HuntSpawnPoints.json" />' in project, 'the spawn file is Testing only')
    # The journal's route lines hold numbers and a reason word only.
    journal = files['SyncJournal.cs']
    target = between(journal, 'if (e.Route is JournalRouteTarget chosen) {', '\n        }\n')
    need(re.findall(r'w\.Write\w+\("(\w+)"', target) == ['mob', 'terr', 'map', 'why', 'stops'], 'target line fields')
    need('w.WriteString("why", RouteChangeWords.Text(chosen.Reason));' in target and 'enum RouteChangeWord : byte' in journal, 'the reason is a fixed word')
    sent = between(journal, 'if (e.Route is JournalRouteReport report) {', '\n        }\n')
    need(re.findall(r'w\.Write\w+\("(\w+)"', sent) == ['rev', 'why'], 'report line fields')
    return failed


names = ['HuntRoute.cs', 'PluginHuntRoute.cs', 'PluginHuntRouteReport.cs', 'Plugin.cs', 'PluginPublicUi.cs', 'GillionsGameSync.csproj',
         'SyncJournal.cs', 'PermissionAuthority.cs', 'PluginSyncReliability.cs',
         'HuntBills.cs', 'HuntBillLocalView.cs', 'PluginPermissions.cs', 'tests/GillionsGameSync.HuntRecoveryTests/Harness.cs']
files = {name: read(name) for name in names}
failed = check(files)
assert not failed, failed

# The checks catch the changes they exist for.
mutants = {
    'poll not held': ('Plugin.cs', '        if (huntRouteHandBack.HoldPoll) return; // 0.0.123 C2: no hunt-map poll between contact return and the "contact" ack\n', ''),
    'stale flag shown': ('Plugin.cs', 'if (!huntRouteHandBack.Accept(r.PlanRevision)) {', 'if (false) {'),
    'kill counts re-plan': ('PluginHuntRoute.cs', 'text.Append(row.Target.Key).Append(row.Target.Complete ? "+;" : "-;");', 'text.Append(row.Target.Key).Append(row.Target.Current);'),
    'error keeps routing': ('PluginHuntRoute.cs', ' && !huntRouteBroken && !Isolation.IsPaused("Hunt route");', ';'),
    'Site switch ignored': ('PluginHuntRoute.cs', 'private bool HuntRouteActive => !huntRouteSiteWebsite && ', 'private bool HuntRouteActive => '),
    'unchecked presence': ('Plugin.cs', 'if (permissionsAccepted && request.Headers.Contains(HuntRoutePresence.Header)', 'if (request.Headers.Contains(HuntRoutePresence.Header)'),
    'absent keeps game': ('PluginHuntRoute.cs', 'bool website = state.Website ?? true;', 'bool website = state.Website ?? false;'),
    'follow only': ('Plugin.cs', 'request.Headers.Add(HuntRoutePresence.Header, HuntRoutePresence.Capabilities);', 'request.Headers.Add(HuntRoutePresence.Header, HuntRoutePresence.Follow);'),
    'permission dropped': ('PluginHuntRoute.cs', 'HuntRouteActive && HuntRouteFlagsAllowed && clientState.IsLoggedIn', 'HuntRouteActive && clientState.IsLoggedIn'),
    'lease only while lost (0.0.124)': ('PluginHuntRoute.cs', 'huntRouteHandBack.LocalFlags, Environment.TickCount64);', 'false, Environment.TickCount64);'),
    'explicit OFF flags (0.0.124)': ('PluginHuntRoute.cs', 'permissionAuthority.AutomaticHuntRouteFlags(configuration.AutomaticallyShowHuntMap, huntRouteHandBack.LocalFlags, Environment.TickCount64)', 'permissionAuthority.HuntReceiving(configuration.AutomaticallyShowHuntMap, Environment.TickCount64)'),
    'held after a refusal (0.0.124)': ('PermissionAuthority.cs', '(held ? valid : Fresh(clock)) && Decided(', '(held || Fresh(clock)) && Decided('),
    'journal not held (0.0.125)': ('Plugin.cs', 'if (huntLocal.SemanticRevision != huntRevision && HuntJournalEnabled)', 'if (huntLocal.SemanticRevision != huntRevision && PersonalEnabled("hunt_bills"))'),
    'journal held only once contact is lost (0.0.126 B1)': ('PluginSyncReliability.cs', 'configuration.SyncPersonalHunts, held: true, Environment.TickCount64)', 'configuration.SyncPersonalHunts, contact.Lost, Environment.TickCount64)'),
    'retention half held (0.0.125)': ('PluginSyncReliability.cs', '(configuration.HuntBills.LocalRetentionEnabled || ExplicitPermission("personalHunts") || huntLocal.HoldAdmitted)', '(true)'),
    'journal skips held kills (0.0.126)': ('PluginSyncReliability.cs', ' || huntLocal.HoldAdmitted);', ');'),
    'queued line blind to held kills (0.0.126)': ('Plugin.cs', 'CoveragePayload(key, at) ?? plugin.huntLocal.HeldExport(key));', 'CoveragePayload(key, at));'),
    'custody on contact.Lost (0.0.126 B1)': ('Plugin.cs', 'HasPairedSession ? permissionAuthority.HeldCustody', 'HasPairedSession && contact.Lost ? permissionAuthority.HeldCustody'),
    'custody on the lease (0.0.126 B1)': ('PermissionAuthority.cs', 'HeldCustody(string key) => valid && decisions', 'HeldCustody(string key) => Fresh(Environment.TickCount64) && decisions'),
    'custody kept by an answer (0.0.126)': ('PermissionAuthority.cs', 'expiresClock = 0; custody++; }', 'expiresClock = 0; }'),
    'custody under explicit OFF (0.0.126)': ('PermissionAuthority.cs', 'p.State == "explicit" && p.Enabled == true\n        ? custody', 'p.State == "explicit"\n        ? custody'),
    'custody needs the local Hunts flag again (0.0.126.1 A)': ('Plugin.cs', 'HasPairedSession ? permissionAuthority.HeldCustody', 'HasPairedSession && configuration.SyncPersonalHunts ? permissionAuthority.HeldCustody'),
    'held read persisted (0.0.126)': ('HuntBills.cs', 'return !hold; // true asks', 'return true; // true asks'),
    'held read written to the store (0.0.126)': ('HuntBills.cs', 'if (!hold) { store.Characters = candidates; return; }', 'store.Characters = candidates; if (!hold) return;'),
    'held capacity flag (0.0.126)': ('HuntBills.cs', '            if (hold) return false; // held reads never touch the store, its capacity flag included\n', ''),
    'no flush before PrivateBills (0.0.126)': ('HuntBills.cs', 'PrivateBills(string characterKey, DateTime freshFrom) =>\n        Supported && RetentionEnabled && FlushFirst() &&', 'PrivateBills(string characterKey, DateTime freshFrom) =>\n        Supported && RetentionEnabled &&'),
    'no flush before an export (0.0.126)': ('HuntBills.cs', '!RetentionEnabled || !FlushFirst() ||', '!RetentionEnabled ||'),
    'flush under another custody (0.0.126)': ('HuntBills.cs', 'if (custody != SiteRetentionCustody()) return false;', 'if (custody is null) return false;'),
    'reads stop while held (0.0.126)': ('HuntBillLocalView.cs', 'policy.RetentionEnabled || policy.HoldAdmitted || ProgressRequested;', 'policy.RetentionEnabled || ProgressRequested;'),
    'flush not saved (0.0.126)': ('HuntBillLocalView.cs', 'Flushed = () => { export = ""; persist(); }', 'Flushed = () => { export = ""; }'),
    'no drop at the event (0.0.126)': ('PluginPermissions.cs', '        huntLocal.DropHeldIfEnded();\n', ''),
    'shared row ids (0.0.125 R2)': ('PluginPublicUi.cs', '        ImGui.PushID(key);\n', ''),
    'click not re-checked (0.0.125 R3)': ('PluginHuntRoute.cs', 'if (!HuntRouteActive || huntProgress.Display.Rows.FirstOrDefault(row => row.Key == key && !row.Complete) is not { } row) return;', 'var row = huntProgress.Display.Rows.First(row => row.Key == key);'),
    'unroutable pinned (0.0.125 R3)': ('PluginHuntRoute.cs', 'huntRouteFollower.Pin(pin);', 'huntRouteFollower.Pin(key);'),
    'held gate leaks to the forced read (0.0.125)': ('Plugin.cs', 'var forced = huntReadForced && PersonalEnabled("hunt_bills");', 'var forced = huntReadForced && HuntJournalEnabled;'),
    'held uploads (0.0.125)': ('PermissionAuthority.cs', 'internal bool Explicit(string key, long clock) => Fresh(clock) && decisions', 'internal bool Explicit(string key, long clock) => valid && decisions'),
    'here-first split removed (0.0.125)': ('HuntRoute.cs', 'if (here.Count == 0 || here.Count == input.Stops.Length) return PlanAll(input, budget);', 'return PlanAll(input, budget);'),
    'head and rest swapped (0.0.125 C1)': ('HuntRoute.cs', 'Stops = input.Stops.Where(stop => !here.Contains(stop.Key)).ToArray() }, left > TimeSpan.Zero ? left : TimeSpan.Zero);\n        return Join(head, rest);', 'Stops = input.Stops.Where(stop => !here.Contains(stop.Key)).ToArray() }, left > TimeSpan.Zero ? left : TimeSpan.Zero);\n        return Join(rest, head);'),
    "PlanFrom's rest calls PlanAll (0.0.125 C1)": ('HuntRoute.cs', 'var rest = Plan(input with { Start = new(first.TerritoryId', 'var rest = PlanAll(input with { Start = new(first.TerritoryId'),
    'another floor counted as here (0.0.125)': ('HuntRoute.cs', 'stop.TerritoryId == start.TerritoryId && stop.MapId == start.MapId;', 'stop.TerritoryId == start.TerritoryId;'),
    'halved head budget (0.0.125 CI)': ('HuntRoute.cs', 'here.Contains(stop.Key)).ToArray() }, budget);', 'here.Contains(stop.Key)).ToArray() }, budget / 2);'),
    'rest gets the whole budget again (0.0.125 CI)': ('HuntRoute.cs', 'left > TimeSpan.Zero ? left : TimeSpan.Zero);', 'budget);'),
    'queued on press (0.0.125 D1)': ('PluginPublicUi.cs', 'if(clicked) QueueUiAction(', 'if(hovered&&ImGui.IsMouseClicked(ImGuiMouseButton.Left)) QueueUiAction('),
    'no button claims the press (0.0.125 D1)': ('PluginPublicUi.cs', 'bool clicked=ImGui.InvisibleButton("##row",size);', 'bool clicked=ImGui.IsMouseReleased(ImGuiMouseButton.Left);'),
    'row click maps in Draw (0.0.125)': ('PluginPublicUi.cs', 'QueueUiAction(()=>ChooseHuntProgressRow(key));', 'ChooseHuntProgressRow(key);'),
    'rows clickable in Stable (0.0.125)': ('PluginPublicUi.cs', '#if GILLIONS_TEST_BUILD\n            if(!row.Complete && HuntRouteActive)', '            if(!row.Complete && HuntRouteActive)'),
    'complete rows clickable (0.0.125)': ('PluginPublicUi.cs', 'if(!row.Complete && HuntRouteActive) {', 'if(HuntRouteActive) {'),
    'held for every permission (0.0.124)': ('PermissionAuthority.cs', '=> Fresh(clock) && Decided(key, historical);', '=> valid && Decided(key, historical);'),
    'ungated flag': ('PluginHuntRoute.cs', 'if (current is null || !HuntRouteAutoFlags) return;', 'if (current is null) return;'),
    'plugin flags in contact': ('PluginHuntRoute.cs', '            if (!huntRouteHandBack.LocalFlags) return; // in contact the website flags it; the arrival flag follows (below)\n', ''),
    'arrival used up in contact (D3)': ('PluginHuntRoute.cs', '            if (!huntRouteHandBack.LocalFlags) return; // in contact the website flags it; the arrival flag follows (below)\n            if (arrived) huntRouteArrivalKey = current.Stop.Key;\n', '            if (arrived) huntRouteArrivalKey = current.Stop.Key;\n            if (!huntRouteHandBack.LocalFlags) return; // in contact the website flags it; the arrival flag follows (below)\n'),
    'arrival before the website flag (D3)': ('PluginHuntRoute.cs', 'if (!huntRouteHandBack.LocalFlags && huntRouteWebsiteFlag != (current.Stop.TargetId, current.Stop.MapId)', 'if (false && huntRouteWebsiteFlag != (current.Stop.TargetId, current.Stop.MapId)'),
    'switch turns health red (D1)': ('PluginHuntRouteReport.cs', 'HuntRouteReportOutcome(reply, JournalEvent.Dropped);', 'SyncFailed(SyncCategory.HuntRoute, reply.Error, TimeSpan.Zero);'),
    'owner-unavailable 403 red (D1)': ('PluginHuntRouteReport.cs', 'if (http?.Status == 403) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);', 'if (false) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);'),
    'leaving keeps red (D1)': ('PluginHuntRouteReport.cs', '        ForgetSyncCategory(SyncCategory.HuntRoute); // nothing more is sent', '        // nothing more is sent'),
    'no contact report': ('PluginHuntRouteReport.cs', 'else if (huntRouteHandBack.Back()) QueueHuntRouteReport(HuntRouteReason.Contact, force: true);', 'else huntRouteHandBack.Back();'),
    'report while lost': ('PluginHuntRouteReport.cs', 'if (sharing is null || contact.Lost ||', 'if (sharing is null ||'),
    'report on a stale lease': ('PluginHuntRouteReport.cs', 'if (sharing is null || contact.Lost ||', 'if (contact.Lost ||'),
    'report without consent': ('PluginHuntRouteReport.cs', ': ExplicitPermission("personalHunts") && PersonalEnabled("hunt_bills");', ': true;'),
    'disabled ignored': ('PluginHuntRouteReport.cs', 'code == "HUNT_ROUTE_DISABLED"', 'code == "NEVER"'),
    'always slow location': ('Plugin.cs', 'if (now < travelRouteNextUtc && HuntRouteReportsFlowing) due = false;', 'if (now < travelRouteNextUtc) due = false;'),
    'setting back': ('PluginHuntRoute.cs', 'private void DrawHuntRouteSettings() {', 'private void DrawHuntRouteSettings() { ImGui.Combo("Route planner", ref planner, "");'),
    'resource in Stable': ('GillionsGameSync.csproj', '<EmbeddedResource Condition="\'$(GillionsTestBuild)\' == \'true\'" Include="data/hunt', '<EmbeddedResource Include="data/hunt'),
    'network in the glue': ('PluginHuntRoute.cs', 'private void ResetHuntRouteFollower() {', 'private void ResetHuntRouteFollower() { _ = personalHttp;'),
    'second send': ('PluginHuntRouteReport.cs', 'private void LeaveHuntRouteFlow() {', 'private void LeaveHuntRouteFlow() { _ = personalHttp.SendAsync(null!);'),
}
for label, (name, old, new) in mutants.items():
    assert files[name].count(old) == 1, label
    mutated = dict(files)
    mutated[name] = files[name].replace(old, new)
    assert check(mutated), 'mutant survived: ' + label
print(f'hunt route contract: passed, {len(mutants)} mutants caught')
