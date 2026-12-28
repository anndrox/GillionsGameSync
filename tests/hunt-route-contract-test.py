"""Hunt routing (Testing, and Stable since 1.0.31.23). 0.0.123 is design v3: no Route planner setting; the plugin always routes and reports its
plan, the website flags while it is reachable, the plugin flags only while contact is lost, and hands back after the
"contact" report is acknowledged (C2). The report is the only network call and lives in PluginHuntRouteReport.cs."""
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]


def read(name):
    return next((root / 'src').rglob(name), root / name).read_text(encoding='utf-8').replace('\r\n', '\n')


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
    page = files['PluginHuntsPage.cs']
    latch = files['HuntRouteClick.cs']
    heads = files['HuntListHeadings.cs']
    need(route.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_HUNT_ROUTE_TESTS\n'), 'HuntRoute.cs is in both builds or test-only')
    need(glue.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n'), 'PluginHuntRoute.cs is in both builds')
    need(report.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n'), 'PluginHuntRouteReport.cs is in both builds')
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
    # 0.0.127 (design v9.1 section 3.1): the route status is the Hunts page notice line, Testing only.
    need('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        if (HuntRouteNotice() is { } notice) {' in page, 'the route notice is drawn in both builds')
    # 0.0.127 (PP 12-08): the route view is headed by zone, one heading per run of rows (a returning zone is headed again),
    # with the run's first row's fare line as its tooltip; never the planner's region groups. Display only.
    need('live.Add(new(stop.Key, stop.Zone, HuntRouteFareTip(leg), true, number,' in page and 'Groups' not in page,
         'route headings are the stop zones with the fare line, never plan.Groups')
    need('var headings = HuntListHeadings.Runs([.. shown.Select(row => row.Group)], [.. shown.Select(row => row.GroupTip)]);' in page
         and page.count('HuntGroupHeading(') == 2 and 'HuntGroupHeading(headings[heading].Label, headings[heading].Tooltip,' in page,
         'every list heading comes from HuntListHeadings.Runs over the shown rows')
    need('if (row == 0 || labels[row] != labels[row - 1]) headings.Add(new(row, labels[row], tooltips[row]));' in heads
         and '=>' not in heads.replace('internal readonly record struct', ''), 'a heading opens each run, with its first row\'s tooltip; no lambdas')
    need('HuntListHeadings' not in route + glue + report and 'HuntListHeadings' not in plugin, 'the headings are display only')
    settings = between(glue, 'private (string Short, string Full)? HuntRouteNotice() {', '\n    }\n')
    need('Combo' not in settings and 'configuration.' not in settings and 'QueueUiAction' not in settings, 'the notice only shows a status')
    # 0.0.127.1 (owner 12-08: "It is not supposed to depend on the site"): routing (following and its flags) stops only on a
    # route error or an isolation pause. The Site's switch (N3, A3) stops the route report and its hand-back only.
    need('private bool HuntRouteActive => !huntRouteBroken && !Isolation.IsPaused("Hunt route");' in glue,
         'routing stops only on a route error or an isolation pause')
    need('private bool HuntRouteReporting => HuntRouteActive && !huntRouteSiteWebsite;' in glue
         and 'HuntRouteActive' not in report and report.count('HuntRouteReporting') == 5
         and 'TickHuntRouteContact(HuntRouteReporting);' in glue, "the Site's switch stops the report only")
    need('ResetHuntRouteFollower' not in report and 'ResetHuntRouteFollower' not in between(glue, 'private void ApplyHuntRoutePresence(string json) {', '\n    }\n'),
         "the Site's switch leaves following as it is")
    # C2: the Site's Hunt map poll is held between contact return and the "contact" ack, and only then.
    poll = between(plugin, 'private void PollHuntMap(DateTime now) {\n', '\n    }\n')
    need(poll.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        if (huntRouteHandBack.HoldPoll) return;'), 'PollHuntMap is held during the hand-back')
    need('!huntMapPollInFlight && ContactReady(SyncCategory.HuntMap) && huntMapPoll.TryBegin(now, HuntFocusActive(now))' in poll, 'the poll itself is unchanged')
    # C2 and the Site agreement: a hunt_map is applied only when the hand-back accepts its planRevision, before it is shown.
    shown = between(plugin, 'if (!HuntMapPermitted(permit, cancellation) || !HuntMapPolicy.Valid(r, commandClock.UtcNow)) return false;', 'timing.MapStarted();')
    need('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n' in shown and 'if (!huntRouteHandBack.Accept(r.PlanRevision)) {' in shown and 'return false;' in shown,
         'stale or held hunt_map flags are not shown')
    # R1/A3 and REQUEST-SHAPE-v2 1.1: both capabilities and the held revision, Testing only; huntRoute is applied only
    # from a successful, current, same-origin presence; a successful presence without huntRoute means website (1.3).
    need(re.search(r'#if GILLIONS_TEST_BUILD \|\| GILLIONS_PUBLIC_BUILD\n(?:(?!#endif)[^\n]*\n)*?                request\.Headers\.Add\(HuntRoutePresence\.Header, HuntRoutePresence\.Capabilities\);', plugin) is not None,
         'the follow and report capabilities are sent by both builds')
    need('request.Headers.Add(HuntRoutePresence.RevisionHeader, heldPlan.ToString(System.Globalization.CultureInfo.InvariantCulture));' in plugin
         and 'if (HuntRoutePresenceRevision is { } heldPlan)' in plugin, 'the held plan revision, only when one is held')
    need(plugin.count('ApplyHuntRoutePresence(') == 1 and 'if (permissionsAccepted && request.Headers.Contains(HuntRoutePresence.Header)\n                    && response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin)\n                    ApplyHuntRoutePresence(responseJson);' in plugin, 'huntRoute is applied from an accepted presence only')
    success = between(plugin, 'await EnsureSuccessfulResponse(response, responseCancellation);', '} catch (Exception error) {')
    need('ApplyHuntRoutePresence(responseJson);' in success, 'only after a successful response')
    apply = between(glue, 'private void ApplyHuntRoutePresence(string json) {', '\n    }\n')
    need('if (state is null) return;' in apply and 'bool website = state.Website ?? true;' in apply, 'unreadable keeps; absent means website (report_v1)')
    tick = between(glue, 'private void TickHuntRoute(DateTime now) {', '\n    }\n')
    need('GetAwaiter().GetResult()' not in tick and tick.count('StopHuntRoute();') == 2, 'a failed sheet read or plan stops the route instead of throwing')
    need('TickHuntRouteContact(HuntRouteReporting);' in tick and 'TickHuntRouteReport();' in tick, 'contact and the report slot are ticked with the route')
    # A kill that does not finish a target does not re-plan (Reviewer N1).
    rows = between(glue, 'private static string HuntRouteRows(HuntRouteCapture capture) {', '\n    }\n')
    need('Current' not in rows and 'Required' not in rows and 'Complete' in rows, 'the signature holds open/finished, not kill counts')
    need(re.search(r'#if GILLIONS_TEST_BUILD \|\| GILLIONS_PUBLIC_BUILD\n        if \(HuntRouteActive\) huntLocal\.ProgressRequested = true;', plugin) is not None, 'bills are read for routing, both builds')
    # Automatic flags need routing and the existing automatic Hunt maps permission; a new target is flagged by the game
    # only while contact is lost or the hand-back is not acknowledged; the arrival flag is always the game's.
    gate = between(glue, 'private bool HuntRouteAutoFlags => ', ';\n')
    need(gate.startswith('HuntRouteActive && HuntRouteFlagsAllowed && clientState.IsLoggedIn'), 'automatic flags need the Hunt maps permission')
    # 0.0.124 (0.0.123 TEST step 10): the permission is allowed (explicit OFF closes it), and while the hand-back flags
    # locally the last decision received counts after its 30 s lease; an answer from Gillions or a new pairing ends it.
    allowed = between(glue, 'private bool HuntRouteFlagsAllowed => ', ';\n')
    need('HuntReceivingEnabled' not in allowed and 'permissionAuthority.AutomaticHuntRouteFlags(configuration.AutomaticallyShowHuntMap,\n'
         '            HuntRouteOwnFlags.HeldConsent(contact.Lost, huntRouteHandBack.LocalFlags), Environment.TickCount64)' in allowed
         and 'internal static bool HeldConsent(bool contactLost, bool handBackLocal) => contactLost || handBackLocal;' in latch,
         'route flags read the held decision whenever contact is lost (0.0.127.1: not only in the hand-back)')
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
    need('internal void Invalidate(bool serverError = false) { valid = false; expiresClock = 0; custody++; if (!serverError) kept = false; }' in authority, 'every answer and new binding moves the custody')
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
    # 0.0.128.3 (Reviewer 1, #107): the rest is planned twice through Plan, as travelled (from the target) for the gil and
    # score, and from where the player stands for the rows shown.
    need('var head = Plan(input with { Stops = [first] }, budget / 2);' in plan_from
         and 'var travelled = Plan(input with { Start = new(first.TerritoryId, first.MapId, after), Stops = others }, budget / 4);' in plan_from
         and 'var shown = Plan(input with { Stops = others }, budget / 4);' in plan_from
         and plan_from.rstrip().endswith('return Join(head, shown) with { Gil = head.Gil + travelled.Gil, Score = head.Score + travelled.Score };'),
         'PlanFrom plans its rest through Plan')
    # 0.0.125 (PP ruling 3) -> 0.0.127 (design v9.1 sections 2 and 7): every actionable overlay row is clickable. Routing
    # actions are Testing only and for open rows; the click is queued, never a map call in Draw.
    progress = between(ui, 'private void DrawHuntOverlay() {', '\n    }\n')
    need('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        bool following=HuntRouteActive;' in progress and 'if(!row.Complete && row.TargetId!=0) {' in progress,
         'routing actions in both builds, and only on open rows')
    need('ImGui.PushID(row.Key);' in progress and 'ImGui.PopID();' in progress, 'an id per row key (R2)')
    need('if(hit.Clicked && overlayHold.Click(row.Key,now)) {' in progress and 'QueueUiAction(()=>ClickHuntRow(target,map,name,fateId));' in progress
         and 'OpenMapWithMapLink' not in ui and 'IsMouseClicked' not in progress, 'the click is queued, on release, once per second (R1, repeat clicks)')
    # Reviewer D1: the row's Selectable claims the press (no window drag by a row); the click is its release, and only when
    # the mouse moved less than 4 px x scale since the press (a drag never clicks).
    row = between(ui, 'private HuntRowHit HuntRow(bool clickable) {', '\n    }\n')
    need('clicked=ImGui.Selectable("##row",false,ImGuiSelectableFlags.AllowItemOverlap,size);' in row
         and 'if(ImGui.IsItemActivated()) huntRowPressedAt=ImGui.GetMousePos();' in row
         and 'if(clicked && Vector2.Distance(huntRowPressedAt,ImGui.GetMousePos())>=4*s) clicked=false;' in row
         and 'IsMouseClicked' not in row and 'IsItemClicked' not in row, 'the row claims the press and clicks on release, never on a drag (D1)')
    click = between(ui, 'private void ClickHuntRow(', '\n    }\n')
    need('if(!huntLocal.TabBills.Rows.Any(row => row.TargetId==targetId && row.MapId==mapId && !row.Target.Complete)) return;' in click,
         'a click on a frozen row resolves against live bills (R3)')
    choose = between(glue, 'private void ClickHuntTarget(uint targetId, uint mapId, string name, uint fateId) {', '\n    }\n')
    need('if (!HuntRouteActive) { FlagHuntTarget(targetId, mapId, name, fateId, following: false); return; }' in choose
         and 'var (leg, pin) = HuntProgressChoice.Choose(huntRoutePlan, huntRouteSkipped, fares, targetId, mapId);' in choose
         and 'if (leg is not null) { FollowHuntRouteClick(leg); return; }' in choose
         and 0 <= choose.find('if (pin is null) {') < choose.find('huntRouteFollower.Pin(pin);') < choose.find('huntRouteClick.AwaitPlan(pin);')
         and 'huntRoutePendingTrigger = RouteChange.Pin;' in choose, 'a click follows its leg; a skipped target is pinned and flagged by the next plan; no pin when unroutable (R3)')
    follow_click = between(glue, 'private void FollowHuntRouteClick(RouteLeg leg) {', '\n    }\n')
    need(follow_click.startswith('\n        if (huntRouteFollower.Pinned == leg.Stop.Key) { FlagClickedTarget(leg, arm: false); return; }')
         and 0 <= follow_click.find('huntRouteFollower.Pin(leg.Stop.Key);') < follow_click.find('FlagClickedTarget(leg, arm: true);'),
         're-clicking the pinned row flags again without arming; a new pin arms the one-command latch')
    flag_clicked = between(glue, 'private void FlagClickedTarget(RouteLeg leg, bool arm) {', '\n    }\n')
    need('HuntRouteAutoFlags' not in flag_clicked and 0 <= flag_clicked.find('huntRouteFlaggedKey = leg.Stop.Key;')
         < flag_clicked.find('huntRouteArrivalKey = clientState.MapId == leg.Stop.MapId ? leg.Stop.Key : null;') < flag_clicked.find('FlagHuntTarget('),
         "a click is the player's request, not an automatic flag; the follower's own flags never repeat it")
    # Reviewer 1 D1: the latch is armed only when the click's own map opened, so a failed flag never hides the website's map.
    need(0 <= flag_clicked.find('bool shown = FlagHuntTarget(') < flag_clicked.find('if (arm) huntRouteClick.Arm(leg.Stop.Key, shown);')
         and glue.count('huntRouteClick.Arm(') == 1 and 'internal void Arm(string key, bool shown) => ClickKey = shown ? key : null;' in latch,
         'the click latch arms only after a shown flag (D1)')
    # The pin not yet planned (design section 7): the latch follows first; the old plan never runs once more after a pin.
    follow = between(glue, 'private void FollowHuntRoute() {', '\n    }\n')
    need(0 <= follow.find('huntRouteClick.Follow(huntRouteFollower.Pinned, huntRouteFollower.Current);')
         < follow.find('if (huntRouteFollower.Pinned is { } pinned && pinned != huntRouteFollower.Current) return;') < follow.find('huntRouteFollower.Observe('),
         'a pin waits for its plan; the latch clears first')
    # The website does not repeat the clicked flag, and (0.0.127.1, PP rulings 12-08) shows no website flag at all while the
    # game follows (a plan flag, or the Site's own picker, which looks like a click on the wire): one flag, the game's. An exact
    # sighting is still shown, and so is a flag the Site marks "source":"click". Awareness still runs and the command's point
    # is kept for the Hunts page; the command counts as shown, so it is not retried. One log line says so.
    presenter = between(plugin, 'var exact = BeginAwareHunt(r, commandClock);', 'var opened = exact is not null')
    head = 'if (exact is null && (clickTaken || whileFollowing || unasked)) {'
    need('bool whileFollowing = HuntRouteOwnFlags.DropsWebsiteFlag(\n'
         '                        HuntRouteOwnFlags.Following(HuntRouteAutoFlags, huntRouteFollower.Pinned, huntRouteFollower.Current), r.ExplicitClick, sighting: false);' in presenter
         and 0 <= presenter.find('bool whileFollowing') < presenter.find('bool unasked') < presenter.find(head), 'following and unasked decided before the drop')
    taken = between(presenter, head, '\n                    }\n') if head in presenter else ''
    need('bool clickTaken = HuntRouteClickTakes(r);' in presenter and 0 <= presenter.find('bool clickTaken') < presenter.find(head), 'the click latch is still taken first')
    need('RememberHuntTabMap(r, new MapLinkPayload(r.TerritoryId, r.MapId, r.MapX, r.MapY), commandClock);' in taken
         and 'return true;' in taken and 'OpenMapWithMapLink' not in taken and 'Guidance' not in taken, 'a dropped website flag or the clicked stop shows no second map')
    need('if (!clickTaken) log.Information("{Line}", unasked' in taken
         and ': $"Gillions Hunt map: website flag ignored while following (target ID {r.TargetId}).");' in taken,
         'one log line when a website flag is ignored while following')
    need('internal static bool DropsWebsiteFlag(bool following, bool explicitClick, bool sighting) =>\n        following && !explicitClick && !sighting;' in latch,
         'every website flag while the game follows, never a sighting or a marked click')
    # Reviewer 1 F2 (PP ruling 12-08): "following" is the game flagging a stop itself, not HuntRouteActive (true all session).
    need('internal static bool Following(bool autoFlags, string? pinned, string? current) =>\n        autoFlags && (pinned ?? current) is not null;' in latch
         and 'DropsWebsiteFlag(HuntRouteActive' not in plugin,
         'website flags are dropped only while automatic flags are on and there is a stop')
    requests = files['HuntMapRequests.cs']
    need('if (source.ValueKind != JsonValueKind.String || source.GetString() is not ("click" or "automatic")) return false;' in requests
         and 'explicitClick = source.GetString() == "click";' in requests and 'ExplicitClick = explicitClick,' in requests,
         'the optional "source" marker: "click" or "automatic", anything else refused')
    need('huntRouteWebsiteFlag' not in plugin + glue and 'HuntRouteWebsiteFlagWaitMs' not in glue and 'huntRouteFlaggedTick' not in glue,
         'nothing waits for a website flag')
    need('!HuntRouteBetweenAreas' in gate, 'no automatic flag between areas')
    follow = between(glue, 'private void FollowHuntRoute() {', '\n    }\n')
    gated = follow.find('if (current is null || !HuntRouteAutoFlags) return;')
    need(follow.count('FlagHuntRouteLeg(') == 1 and 0 <= gated < follow.find('FlagHuntRouteLeg('), 'the automatic flag is behind the gate')
    # 0.0.127.1 (owner 12-08; PP ruling 12-08): the game flags a new target and the arrival itself, in contact or not, with
    # the Site's switch on or off, and never waits for a website flag (supersedes the 0.0.123 Site agreement and Reviewer D3).
    need('var flag = HuntRouteOwnFlags.Next(current.Stop.Key, arrived, allowed, ref huntRouteFlaggedKey, ref huntRouteArrivalKey);' in follow
         and not any(word in '\n'.join(line.split('//')[0] for line in follow.split('\n'))
                     for word in ('LocalFlags', 'contact', 'huntRouteSiteWebsite', 'Sharing', 'HandBack', 'Website')),
         'the follower flags from local state only')
    own = between(latch, 'internal static HuntFollowFlag Next(string current, bool onMap, bool allowed, ref string? flaggedKey, ref string? arrivalKey) {', '\n    }\n')
    need(0 <= own.find('if (!allowed) return HuntFollowFlag.None;') < own.find('if (onMap) {')
         and 'if (arrivalKey == current) return HuntFollowFlag.None;' in own and 'if (flaggedKey == current) return HuntFollowFlag.None;' in own,
         'once per target off its map, once on it, and nothing while the gate says no (keys kept, so it waits)')
    # 0.0.129.6 (owner 12-16: "should only work when in the area of the mob or on the hunts page"; PP ruling 12-19, replacing
    # the 0.0.128.1 owner latch): an automatic flag needs the target's zone (after something happened since load or login) or
    # a hunts page open. Load and login place nothing, even standing on the target's map.
    gate_class = between(latch, 'internal sealed class HuntFlagGate {', '\n}\n')
    need('internal bool Allows(bool onMap, bool pageOpen) => pageOpen || (onMap && !Quiet);' in gate_class
         and 'internal bool Quiet { get; private set; } = true;' in gate_class
         and 'if (seenMap != 0 && map != seenMap) Quiet = false;' in gate_class
         and 'bool acted = siteSeen && change != RouteChange.None;' in gate_class
         and 'internal void Reset() { seenMap = 0; siteSeen = false; Quiet = true; }' in gate_class, 'the zone-or-page gate')
    need('HuntRouteOwnerLatch' not in latch + glue + page and 'huntRouteOwner' not in glue + page and 'huntRouteAnnounce' not in glue,
         'the 0.0.128.1 latch is gone')
    need('bool allowed = huntFlagGate.Allows(arrived, HuntsPageOpen || huntRouteSiteChosen == current.Stop.Key);' in follow,
         'the follower asks the gate, with the Hunts page, the player-opened overlay or a Site choice as the page')
    tick = between(glue, 'private void TickHuntRoute(DateTime now) {', '\n    }\n')
    need(tick.find('huntFlagGate.Map(HuntRouteBetweenAreas || !clientState.IsLoggedIn ? 0 : clientState.MapId);') == tick.find('huntFlagGate.')
         and 'if (HuntsPageOpen) huntFlagGate.Act();' in tick, 'every tick sees the zone and a page opening, routing on or off')
    # #1668: after a login the overlay opens by itself; the Hunts page or a click on it makes it the player's, before the gate looks.
    need(0 <= tick.find('bool tabOpen = tick < Volatile.Read(ref huntTabRequestedUntil);') < tick.find('if (tabOpen) NoteHuntOverlayChoice(true);')
         < tick.find('if (HuntsPageOpen) huntFlagGate.Act();') and glue.count('NoteHuntOverlayChoice(') == 2, 'the Hunts page makes the overlay the player\'s')
    need('return tick < Volatile.Read(ref huntTabRequestedUntil) || (huntOverlayPlayerOpened && tick < huntOverlayDrawnUntil)\n'
         '                || HuntFocusActive(DateTime.UtcNow);' in glue,
         'the Hunts page, the overlay only once the player opened it, or the site\'s /hunts page (its focus lease)')
    ui = files['PluginPublicUi.cs']
    # #1668: the Hunts page's overlay buttons are the one place outside the overlay that opens or hides it.
    click = between(ui, 'private void DrawHuntOverlay() {', 'if(hit.Hovered && HoverDelay')
    need(0 <= click.find('if(hit.Clicked') < click.find('QueueUiAction(()=>NoteHuntOverlayChoice(true));')
         < click.find('QueueUiAction(()=>ClickHuntRow(target,map,name,fateId));'), 'a click on the overlay makes it the player\'s')
    need(ui.count('NoteHuntOverlayChoice(') == 2 and 'NoteHuntOverlayChoice(show);' in ui and 'huntOverlayDrawnUntil=now+1000;' in ui,
         'the player opening the overlay is noted; drawing it is seen')
    reset = between(glue, 'private void ResetHuntRouteFollower() {', '\n    }\n')
    need('huntFlagGate.Reset();' in reset and 'huntOverlayPlayerOpened = false;' in reset and 'huntRouteSiteChosen = null;' in reset,
         'logout, login or another character starts quiet again')
    presence = between(glue, 'private void ApplyHuntRoutePresence(string json) {', '\n    }\n')
    need(0 <= presence.find('if (huntFlagGate.Site(change)) huntRouteSiteChoice = true;') < presence.find('if (change == RouteChange.None) return;'),
         'every presence with preferences reaches the gate, so the first one (the saved state) is not an action')
    # 0.0.129.6 (PP 12-19, option A): a click acts and clears a held website flag (NoteHuntClick); Skip, Mark and Restore act.
    need('private void NoteHuntClick() { huntFlagGate.Act(); huntHeldWebsiteFlag.Clear(); }' in glue
         and glue.count('huntFlagGate.Act();') == 5 and glue.count('NoteHuntClick();') == 2 and all(
        'huntFlagGate.Act();' in between(glue, f'private void {name}(', '\n    }\n')
        for name in ('SkipHuntTarget', 'MarkHuntTarget', 'RestoreSkippedHuntRoute')) and all(
        'NoteHuntClick();' in between(glue, f'private void {name}(', '\n    }\n') for name in ('ClickHuntTarget', 'FlagHuntRouteRow')),
         'acting: a row click, Skip, Mark only, a route-order flag and Restore (and a page opening)')
    need(page.count('NoteHuntClick();') == 2 and 'huntFlagGate.Act();' not in page
         and 'NoteHuntClick(); // a bill-order row click\n#endif\n                FlagHuntTarget(target, map, name, fateId, following: false);' in page
         and 'NoteHuntClick(); // a sighting row click' in page, 'every Hunts page row click counts')
    # Option A: the last unasked website flag is held, flagged once when the gate allows its map, if still current.
    held = between(plugin, 'private void TickHuntHeldWebsiteFlag() {', '\n    }\n')
    need('if (huntHeldWebsiteFlag.Release(HuntWebsiteFlagAllowed) is not { } held) return;' in held
         and '!HuntMapPolicy.Valid(r, held.Clock.UtcNow)' in held and '!HuntReceivingEnabled' in held
         and 'HuntRouteOwnFlags.Following(HuntRouteAutoFlags, huntRouteFollower.Pinned, huntRouteFollower.Current)' in held
         and held.count('OpenMapWithMapLink(') == 1, 'a held flag: once, allowed, current, presentable, not while following')
    tick = between(glue, 'private void TickHuntRoute(DateTime now) {', '\n    }\n')
    need(0 <= tick.find('if (HuntsPageOpen) huntFlagGate.Act();') < tick.find('TickHuntHeldWebsiteFlag();') < tick.find('if (huntRouteGeography is null)'),
         'the held flag is checked every tick, after the gate sees the zone and the page')
    need('if (unasked) huntHeldWebsiteFlag.Hold(new(r, commandClock), r.MapId);' in plugin
         and 0 <= plugin.find('var exact = BeginAwareHunt(r, commandClock);') < plugin.find('huntHeldWebsiteFlag.Clear(); // a newer command replaces a held one')
         < plugin.find('bool clickTaken = HuntRouteClickTakes(r);'), 'an unasked drop is held; any newer command replaces it')
    need('huntHeldWebsiteFlag.Clear();' in reset and 'huntHeldWebsiteFlag.Clear();' in between(plugin, 'private void ClearHuntMapRequests() {', '\n    }\n'),
         'logout, reset and the Hunt map lane stopping clear a held flag')
    need('&& HuntRouteOwnFlags.DropsUnaskedWebsiteFlag(r.ExplicitClick, sighting: exact is not null, HuntWebsiteFlagAllowed(r.MapId));' in plugin
         and 'if (exact is null && (clickTaken || whileFollowing || unasked)) {' in plugin
         and '!explicitClick && !sighting && !allowed;' in latch, 'a website flag the member did not click passes the same gate')
    # 0.0.129.6 (PP 12-19): a sighting the member did not click needs the automatic Hunt maps permission, on both paths.
    aware = files['PluginHuntAwareness.cs']
    need('private bool HuntSightingAllowed(HuntMapRequest command) => !HuntRouteOwnFlags.DropsUnaskedSighting(command.ExplicitClick, sighting: true,\n'
         '        permissionAuthority.Allows("automaticHuntMaps", configuration.AutomaticallyShowHuntMap, Environment.TickCount64));' in aware
         and 'sighting && !explicitClick && !automaticAllowed;' in latch, 'an unclicked sighting needs automaticHuntMaps (fail closed)')
    need('if (!exactHuntFlag && !huntMapPollInFlight && mark.Link is not null && HuntSightingAllowed(command)) {' in aware
         and aware.count('OpenExactHuntFlag(') == 2, 'a B rank seen later is gated too')
    sight = plugin.find('if (exact is not null && !HuntSightingAllowed(r)) {')
    need(0 <= plugin.find('var exact = BeginAwareHunt(r, commandClock);') < sight < plugin.find('var opened = exact is not null ? OpenExactHuntFlag(r, exact) :')
         and plugin.count('OpenExactHuntFlag(') == 1, 'the command path drops an unclicked sighting before it opens')
    need(0 <= plugin.find('if (!huntRouteHandBack.Accept(r.PlanRevision)) {') < plugin.find('HuntRouteOwnFlags.DropsWebsiteFlag(')
         < plugin.find('return opened;'), 'a website flag is dropped after the C2 check')
    # A live sighting the website holds for the followed target is the better point for the game's one flag.
    leg_flag = between(glue, 'private HuntFlagResult FlagHuntRouteLeg(RouteLeg leg) {', '\n    }\n')
    need('var sighting = CurrentHuntTabPoint() is { Exact: true } point && point.Matches(leg.Stop.TargetId, leg.Stop.MapId) ? point.Link : null;' in leg_flag
         and '(sighting ?? HuntRouteLegLink(leg, out noPoint))' in leg_flag and leg_flag.count('OpenMapWithMapLink(') == 1,
         "a sighting upgrades the game's own flag")
    need('private bool HuntRouteGold => HuntRouteActive;' in glue, 'the gold row is the followed target whenever the game follows')
    # 0.0.127: "Flag next" and the row flag button are gone (a row click does it); clicks go through FlagClickedTarget.
    need(glue.count('FlagHuntRouteLeg(') == 2, 'flags: definition and automatic')
    need(glue.count('FlagClickedTarget(') == 4, 'click flags: definition, re-click, new pin and the skipped row planned')
    # #1479: the plan names the setting it was made with, and every presence says whether this website takes it.
    need('return new(fresh, kept, skipped, capture.SkipFate);' in glue and 'configuration.SkipHuntFateTargets);' in glue,
         'the report names the setting its plan was made with')
    need('        NoteHuntRouteFields(state.SkipFateField);\n        if (state.Preferences is not { } preferences) return;' in presence,
         'a presence without /hunts choices still names the report fields')
    # The hand-back: contact back queues the newest plan as "contact" at once; every plan change is queued for reporting.
    contact = between(report, 'private void TickHuntRouteContact(bool active) {', '\n    }\n')
    need('else if (huntRouteHandBack.Back()) {\n            huntRoutePointsRefused = huntRouteSkipFateRefused = false; // the Site may be another version now\n'
         '            QueueHuntRouteReport(HuntRouteReason.Contact, force: true);' in contact, 'contact back sends "contact" first, with points again')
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
    need('if (http is { Status: 403, SiteAnswer: true }) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);' in reply, 'another 403 (owner unavailable) is a wait')
    need('ForgetSyncCategory(SyncCategory.HuntRoute);' in between(report, 'private void LeaveHuntRouteFlow() {', '\n    }\n'), 'leaving forgets the category')
    need('if (!huntRouteReportWithheld) ForgetSyncCategory(SyncCategory.HuntRoute);' in send, 'consent off forgets the category')
    # C1: the 60 s location cadence only while reports flow; it ends at once when they stop.
    need('internal const int HuntRouteLocationSeconds = 60;' in report, 'C1 cadence')
    travel = between(plugin, 'private void TickTravelSync(DateTime now) {', '\n    }\n')
    need(re.search(r'#if GILLIONS_TEST_BUILD \|\| GILLIONS_PUBLIC_BUILD\n(?:        //[^\n]*\n)*        if \(now < travelRouteNextUtc && HuntRouteReportsFlowing\) due = false;\n#endif', travel) is not None,
         'the 60 s gate only while reports flow')
    need('travelRouteNextUtc = now.AddSeconds(HuntRouteLocationSeconds);' in travel
         and travel.find('travelSync.Dispatched(now);') < travel.find('travelRouteNextUtc = now'), 'the gate starts at each upload')
    flowing = between(report, 'private bool HuntRouteReportsFlowing => ', ';\n')
    need('HuntRouteSharing != false' in flowing and '!contact.Lost' in flowing and '!huntRouteHandBack.AwaitingAck' in flowing and 'acked == huntRouteRevision' in flowing, 'flowing means the Site holds the newest plan')
    # The spawn file ships in both builds (Stable 1.0.31.23, PP 12-12).
    need('<EmbeddedResource Include="data/hunt-spawn-points-v1.json" LogicalName="GillionsGameSync.HuntSpawnPoints.json" />' in project, 'the spawn file ships in both builds')
    need('<EmbeddedResource Include="data/hunt-fate-only-v1.json" LogicalName="GillionsGameSync.HuntFateOnly.json" />' in project, 'the list of FATE-only targets ships in both builds')
    # The journal's route lines hold numbers and a reason word only.
    journal = files['SyncJournal.cs']
    target = between(journal, 'if (e.Route is JournalRouteTarget chosen) {', '\n        }\n')
    need(re.findall(r'w\.Write\w+\("(\w+)"', target) == ['mob', 'terr', 'map', 'why', 'stops'], 'target line fields')
    need('w.WriteString("why", RouteChangeWords.Text(chosen.Reason));' in target and 'enum RouteChangeWord : byte' in journal, 'the reason is a fixed word')
    sent = between(journal, 'if (e.Route is JournalRouteReport report) {', '\n        }\n')
    need(re.findall(r'w\.Write\w+\("(\w+)"', sent) == ['rev', 'why'], 'report line fields')
    unused = between(journal, 'if (e.Route is JournalRoutePoint replaced) {', '\n        }\n')
    need(re.findall(r'w\.Write\w+\("(\w+)"', unused) == ['rev', 'key', 'at', 'point'], 'replaced point line fields, never a position')
    # 0.0.127.1 (owner 12-08): a bill row's flag flags. Its own spawn point is FlagHuntTarget's last source (HuntFlagChoice),
    # in Testing only (the spawn file ships there only), from the same points a route stop gets; a row draws a flag only when
    # some point exists; a click that finds none says so (never silent). No new map call: FlagHuntTarget's is the one used.
    tab, choice = files['PluginHuntsTab.cs'], files['HuntFlagChoice.cs']
    flag = between(tab, 'private bool FlagHuntTarget(uint targetId,', '\n    }\n')
    need('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        if (point is null && fate is null && legLink is null) spawn = HuntBillSpawnLink(targetId, mapId, fateId);\n#endif' in flag,
         'the spawn fallback is in both builds and only when no other source exists')
    need('HuntFlagChoice.Choose(following, point is not null, point is { Exact: true }, fate is not null,\n            legLink is not null, spawn is not null);\n        MapLinkPayload? link = source switch {' in flag,
         'FlagHuntTarget takes its source from HuntFlagChoice')
    need('chatGui.Print(noPoint ?? $"{name}: no map point right now. Search the zone.", "Gillions");' in flag, 'a click with no point says so')
    need(flag.count('OpenMapWithMapLink(') == 1, 'one map call in FlagHuntTarget')
    need('return spawn ? HuntFlagSource.Spawn : HuntFlagSource.None;' in choice and choice.count('HuntFlagSource.Spawn') == 1,
         'the spawn point is the last source')
    need('#if' not in choice and 'using ' not in choice, 'HuntFlagChoice is pure and in both builds')
    need('var (points, fateArea) = HuntBillSpawn.Points(geography.Spawns, row.TargetId, row.MapId, row.FateId);' in glue,
         'a route stop and a bill row flag the same points')
    need('return point is { } chosen && HuntSpawnFile.MapCoordinate(chosen) ? chosen : null;' in route, 'a bill spawn point is a map coordinate')
    # #1382 (owner 12-14, PP 12-14): one point for the game's flag and the website: a Site spawn area's anchor, nearest the
    # player on the map, else the Site's first area; the route report sends the point the game flags; each map's own range.
    input_from_all = between(glue, 'private HuntRouteInput HuntRouteInputFrom(', '\n    }\n')
    need('return HuntSpawnArea.Choose(Stop.Points, playerMap == Stop.MapId ? player : null);' in route
         and 'var point = HuntSpawnArea.Choose(points, playerMap == mapId ? player : null);' in route
         and 'MinBy(point => point.To(from))' not in route, 'a leg and a bill row flag a spawn area anchor, never the nearest raw point')
    # The nearest area only for the current target; with location sharing off for none, and no estimate or zone reason either.
    need('[.. plan.Legs.Select((leg, index) => HuntRouteSentPoint(leg, index == 0))], !huntRoutePointsRefused, TravelEnabled,\n            HuntRouteSentSkipFate);' in report
         and 'HuntRouteSentPoint(RouteLeg leg, bool current) => !TravelEnabled && leg.Stop.Points.Length == 0 ? null\n        : !current || !TravelEnabled ? HuntRouteReportPoint(leg, located: false)\n        : huntRouteShown.For(leg.Stop.Key) ?? HuntRouteReportPoint(leg);' in report
         and '(located ? HuntRouteLegShown(leg) : leg.Shown(0, null)) is { } shown' in glue and glue.count('Shown(0, null)') == 1
         and 'FlagPoint(0, null)' not in report and 'Shown(0, null)' not in report, 'the route report sends the points the game flags')
    need('if (first is not null && located) {\n                    json.WriteStartObject("estimate");' in route and 'if (body.Located != TravelEnabled || body.SkipFate != HuntRouteSentSkipFate) {' in report,
         'no estimate, and no waiting report, from before location sharing went off')
    need('ResetHuntRouteFollower(); // logout or another character: the followed target, pin and skips go\n            ForgetHuntRouteReport();' in glue
         and '&& request.Permit.ContentId == activeRetainerCharacterContentId) huntRouteReportSlot = reply.Body;' in report, 'no report goes from one character to the next')
    # #1382: the current target's point is where its flag went: noted at every flag, held through a new plan, and reported.
    need('private RoutePoint? HuntRouteLegPoint(RouteLeg leg) => HuntRouteLegShown(leg)?.Point;' in glue, 'the flag and the report read one point')
    need('            HuntSpawnArea.Of(points); //' in input_from_all and 'var areas = Of(points);' in route, 'the spawn areas are worked out on the worker, once')
    need('huntRouteShown.Planned(target?.Stop.Key, target is null ? null : HuntRouteReportPoint(target));' in between(glue, 'private void ApplyHuntRoute(', 'QueueHuntRouteReport('),
         'each new plan names the current target\'s point before it is reported')
    need('if (!huntMapGui.OpenMapWithMapLink(link)) return HuntFlagResult.NotOpened;\n        NoteHuntRouteFlag(leg);\n        return HuntFlagResult.Placed;' in leg_flag,
         'an automatic flag is noted only once it is on the map')
    need('if (shown) NoteHuntRouteFlag(leg);\n        if (shown) ReportMovedHuntFlag(leg);' in flag_clicked, 'a clicked flag is noted and reported, only when it was put')
    mark = between(glue, 'private void MarkHuntRouteLeg(RouteLeg leg) {', '\n    }\n')
    need('if (!marked || !IsCurrentHuntRouteLeg(leg)) return;\n        NoteHuntRouteFlag(leg);\n        ReportMovedHuntFlag(leg);' in mark, 'Mark only moves the reported point of the current target alone')
    # What a flag shows may be a position this PC read; the report never is (tests/hunt-report-position-test.py runs that path).
    need('private void NoteHuntRouteFlag(RouteLeg leg) => huntRouteShown.Flagged(leg.Stop.Key, HuntRouteReportPoint(leg));' in glue
         and glue.count('huntRouteShown.Flagged(') == 1 and 'enum RoutePointWhy : byte { Area, Fate, Aetheryte }' in route,
         "the report names only the target's own point")
    need('huntRouteFlaggedKey = huntRouteArrivalKey = null;\n        huntRouteShown.Clear();' in glue, 'another character or a logout forgets the point')
    need('if (http is { Status: 400, SiteAnswer: true } && body.Points && !huntRoutePointsRefused) {' in report and 0 <= report.find('huntRoutePointsRefused = true;') < report.find('if (http is { Status: 400, SiteAnswer: true }) {'),
         'refused with points: the same plan once more without them')
    replaced = between(report, 'private void LogReplacedPoints(', '\n    }\n')
    need('MapX' not in replaced and 'Point.X' not in replaced and '.Json' not in replaced and 'if (now == huntRoutePointsReplaced) return;' in replaced, 'replaced points are logged once, without a position')
    need('return leg.Shown(clientState.MapId, player);' in glue and 'HuntSpawnFile.MapCoordinate(shown.Point, map.SizeFactor) ? shown : null;' in glue and glue.count('HuntSpawnFile.MapCoordinate(point, map.Value.SizeFactor)') == 2
         and 'HuntSpawnFile.MapCoordinate(new(mapped.X, mapped.Y), here.SizeFactor)' in glue, 'flags and the start are checked against their own map\'s range')
    need('the report\'s signature holds the point).\n        QueueHuntRouteReport(HuntRouteReason.Zone);' in glue, 'every automatic flag re-reports where it went')
    need('}: spawn area marked on your map."' in glue and 'nearest spawn point marked' not in glue, 'the arrival chat line names a spawn area')
    need('internal static double MaximumCoordinate(ushort sizeFactor) => 1 + 4100.0 / sizeFactor;' in route
         and 'internal const ushort WidestSizeFactor = 95;' in route, 'the coordinate range follows SizeFactor')
    need('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n                    // 0.0.127.1: else its own spawn point (FlagHuntTarget\'s last source); a row with no point draws no flag.\n'
         '                    clickable = clickable || HuntBillSpawnKnown(row.TargetId, row.MapId, row.FateId);\n#endif' in page,
         'a bill row with a spawn point draws its flag (both builds)')
    need('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n                // 0.0.127.1: else its own spawn point (FlagHuntTarget\'s last source); a row with no point stays plain.\n'
         '                else if(HuntBillSpawnKnown(row.TargetId,row.MapId,row.FateId)) action=OverlayAction.Flag;\n#endif' in ui,
         'an overlay row with a spawn point is clickable (both builds)')
    need('if (!local && !tabOpen && huntProgress.Display.Rows.Length == 0\n' in glue, 'the overlay builds the spawn data too')
    need('AllowWhenDisabled' not in page + tab + glue and ui.count('AllowWhenDisabled') == 1
         and 'if(uiState.Model.SyncTooltip(uiState.Paired) is { } syncTip && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Tooltip(syncTip);' in ui,
         'no disabled control shows a live tooltip: the one left is Sync now\'s (why it is off, or what a press does while a sync runs)')
    # #1479 (owner 12-21): "Skip FATE targets", off by default, leaves FATE-linked targets out of the route, its counts and Skip.
    need('    public bool SkipHuntFateTargets { get; set; }\n' in plugin, 'Skip FATE targets is a saved setting, off by default')
    need('local ? [.. huntRouteFollower.Skipped] : [], configuration.SkipHuntFateTargets);' in glue, 'the route capture carries the setting')
    need(".Append(capture.SkipFate ? 'F' : 'f').Append('|')" in between(glue, 'private string HuntRouteSignature(', 'private RouteChange HuntRouteTrigger('),
         'turning the setting on or off re-plans (it is in the signature)')
    input_from = between(glue, 'private HuntRouteInput HuntRouteInputFrom(', 'RoutePoint? start = null;')
    need('var routable = HuntFateSkip.Split(capture.Rows.Where(row => !row.Target.Complete), row => row.TargetId, row => row.FateId, capture.SkipFate).Kept;\n'
         '        foreach (var group in routable.GroupBy(row => (row.TargetId, row.MapId))) {' in input_from,
         'FATE-linked targets are no stops, so Skip and the counts never see them')
    plan_fn = between(glue, 'private HuntRouteResult PlanHuntRoute(', 'private void ApplyHuntRoute(')
    need(plan_fn.index('HuntRouteInputFrom(geography, capture)') < plan_fn.index('capture.Skipped'), 'the FATE skip comes before Skip')
    targets = between(page, 'private void DrawHuntTargets(', 'Section("Targets", summary, tooltip: tip);')
    need('(open, fateLeftOut) = HuntFateSkip.Split(open, row => row.TargetId, row => row.FateId, configuration.SkipHuntFateTargets);\n#endif\n'
         '        int left = open.GroupBy(' in targets, 'the page count and lists leave FATE-linked targets out')
    need(targets.count('HuntFateSkip.Split(') == 1 and targets.index('var done = known ?') < targets.index('HuntFateSkip.Split('), 'done rows are found before the FATE split, once')
    need('if (!known || open.Length == 0 && done.Length == 0 && fateLeftOut.Length == 0) { DimLine(NoBillsLine); return; }' in page,
         'a list of only FATE targets still says what was left out')
    need('HuntDimRow("Left out, FATE targets: "' in page, 'the page names the targets left out')
    # R1 #116 FULL PASS nits (12-21): three UI mutants survived; each now has its check.
    need('if (fateLeftOut.Length > 0) {\n            HuntDimRow("Left out, FATE targets: "' in page, 'the left-out line shows for one FATE target too')
    need('fateLeftOut.GroupBy(row => (row.TargetId, row.MapId)).Select(group => group.First().Target.Name)' in page,
         'the left-out names are one per target and map, as the page counts them')
    need('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        SettingsGroup("Hunt route");\n        var skipFate = configuration.SkipHuntFateTargets;' in ui,
         'the Skip FATE targets checkbox sits under its own Hunt route header')
    need('SettingsHelp("Leaves out hunt targets known only from a FATE. All others stay in the route.");' in ui, 'the setting promises no more than the list holds')
    toggle = between(ui, 'if (ImGui.Checkbox("Skip FATE targets", ref skipFate)) QueueUiAction(() => {', 'SettingsHelp(')
    need('configuration.SkipHuntFateTargets = skipFate;' in toggle and 'huntRoutePendingTrigger = RouteChange.Bill;' in toggle
         and 'RequestConfigurationSave();' in toggle, 'the checkbox saves and re-plans as a bill change')
    return failed


names = ['HuntRoute.cs', 'PluginHuntRoute.cs', 'PluginHuntRouteReport.cs', 'Plugin.cs', 'PluginPublicUi.cs', 'GillionsGameSync.csproj',
         'SyncJournal.cs', 'PermissionAuthority.cs', 'PluginSyncReliability.cs',
         'HuntBills.cs', 'HuntBillLocalView.cs', 'PluginPermissions.cs', 'tests/GillionsGameSync.HuntRecoveryTests/Harness.cs',
         'PluginHuntsPage.cs', 'HuntRouteClick.cs', 'HuntListHeadings.cs', 'PluginHuntsTab.cs', 'HuntFlagChoice.cs', 'HuntMapRequests.cs',
         'PluginHuntAwareness.cs']
files = {name: read(name) for name in names}
failed = check(files)
assert not failed, failed

# The checks catch the changes they exist for.
mutants = {
    'the plan drops the FATE setting (#1479)': ('PluginHuntRoute.cs', 'return new(fresh, kept, skipped, capture.SkipFate);', 'return new(fresh, kept, skipped);'),
    'the report fields are read only with /hunts choices (#1479)': ('PluginHuntRoute.cs', '        NoteHuntRouteFields(state.SkipFateField);\n        if (state.Preferences is not { } preferences) return;\n', '        if (state.Preferences is not { } preferences) return;\n        NoteHuntRouteFields(state.SkipFateField);\n'),
    'poll not held': ('Plugin.cs', '        if (huntRouteHandBack.HoldPoll) return; // 0.0.123 C2: no hunt-map poll between contact return and the "contact" ack\n', ''),
    'stale flag shown': ('Plugin.cs', 'if (!huntRouteHandBack.Accept(r.PlanRevision)) {', 'if (false) {'),
    'kill counts re-plan': ('PluginHuntRoute.cs', 'text.Append(row.Target.Key).Append(row.Target.Complete ? "+;" : "-;");', 'text.Append(row.Target.Key).Append(row.Target.Current);'),
    'unchecked presence': ('Plugin.cs', 'if (permissionsAccepted && request.Headers.Contains(HuntRoutePresence.Header)', 'if (request.Headers.Contains(HuntRoutePresence.Header)'),
    'absent keeps game': ('PluginHuntRoute.cs', 'bool website = state.Website ?? true;', 'bool website = state.Website ?? false;'),
    'follow only': ('Plugin.cs', 'request.Headers.Add(HuntRoutePresence.Header, HuntRoutePresence.Capabilities);', 'request.Headers.Add(HuntRoutePresence.Header, HuntRoutePresence.Follow);'),
    'permission dropped': ('PluginHuntRoute.cs', 'HuntRouteActive && HuntRouteFlagsAllowed && clientState.IsLoggedIn', 'HuntRouteActive && clientState.IsLoggedIn'),
    'held after a refusal (0.0.124)': ('PermissionAuthority.cs', '(held ? valid : Fresh(clock)) && Decided(', '(held || Fresh(clock)) && Decided('),
    'journal not held (0.0.125)': ('Plugin.cs', 'if (huntLocal.SemanticRevision != huntRevision && HuntJournalEnabled)', 'if (huntLocal.SemanticRevision != huntRevision && PersonalEnabled("hunt_bills"))'),
    'journal held only once contact is lost (0.0.126 B1)': ('PluginSyncReliability.cs', 'configuration.SyncPersonalHunts, held: true, Environment.TickCount64)', 'configuration.SyncPersonalHunts, contact.Lost, Environment.TickCount64)'),
    'retention half held (0.0.125)': ('PluginSyncReliability.cs', '(configuration.HuntBills.LocalRetentionEnabled || ExplicitPermission("personalHunts") || huntLocal.HoldAdmitted)', '(true)'),
    'journal skips held kills (0.0.126)': ('PluginSyncReliability.cs', ' || huntLocal.HoldAdmitted);', ');'),
    'queued line blind to held kills (0.0.126)': ('Plugin.cs', 'CoveragePayload(key, at) ?? plugin.huntLocal.HeldExport(key));', 'CoveragePayload(key, at));'),
    'custody on contact.Lost (0.0.126 B1)': ('Plugin.cs', 'HasPairedSession ? permissionAuthority.HeldCustody', 'HasPairedSession && contact.Lost ? permissionAuthority.HeldCustody'),
    'custody on the lease (0.0.126 B1)': ('PermissionAuthority.cs', 'HeldCustody(string key) => valid && decisions', 'HeldCustody(string key) => Fresh(Environment.TickCount64) && decisions'),
    'custody kept by an answer (0.0.126)': ('PermissionAuthority.cs', 'expiresClock = 0; custody++; if (!serverError) kept = false; }', 'expiresClock = 0; if (!serverError) kept = false; }'),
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
    'shared row ids (0.0.125 R2)': ('PluginPublicUi.cs', '            ImGui.PushID(row.Key);\n', ''),
    'click not re-checked (0.0.125 R3)': ('PluginPublicUi.cs', 'if(!huntLocal.TabBills.Rows.Any(row => row.TargetId==targetId && row.MapId==mapId && !row.Target.Complete)) return;', ''),
    'unroutable pinned (0.0.125 R3)': ('PluginHuntRoute.cs', 'huntRouteFollower.Pin(pin);', 'huntRouteFollower.Pin(pin ?? leg?.Stop.Key ?? "");'),
    'held gate leaks to the forced read (0.0.125)': ('Plugin.cs', 'var forced = huntReadForced && PersonalEnabled("hunt_bills");', 'var forced = huntReadForced && HuntJournalEnabled;'),
    'held uploads (0.0.125)': ('PermissionAuthority.cs', 'internal bool Explicit(string key, long clock) => Fresh(clock) && decisions', 'internal bool Explicit(string key, long clock) => valid && decisions'),
    'here-first split removed (0.0.125)': ('HuntRoute.cs', 'if (here.Count == 0 || here.Count == input.Stops.Length) return PlanAll(input, budget);', 'return PlanAll(input, budget);'),
    'head and rest swapped (0.0.125 C1)': ('HuntRoute.cs', 'Stops = input.Stops.Where(stop => !here.Contains(stop.Key)).ToArray() }, left > TimeSpan.Zero ? left : TimeSpan.Zero);\n        return Join(head, rest);', 'Stops = input.Stops.Where(stop => !here.Contains(stop.Key)).ToArray() }, left > TimeSpan.Zero ? left : TimeSpan.Zero);\n        return Join(rest, head);'),
    "PlanFrom's rest calls PlanAll (0.0.125 C1)": ('HuntRoute.cs', 'var travelled = Plan(input with { Start = new(first.TerritoryId', 'var travelled = PlanAll(input with { Start = new(first.TerritoryId'),
    "PlanFrom's shown rest calls PlanAll (0.0.128.3)": ('HuntRoute.cs', 'var shown = Plan(input with { Stops = others }', 'var shown = PlanAll(input with { Stops = others }'),
    'another floor counted as here (0.0.125)': ('HuntRoute.cs', 'stop.TerritoryId == start.TerritoryId && stop.MapId == start.MapId;', 'stop.TerritoryId == start.TerritoryId;'),
    'halved head budget (0.0.125 CI)': ('HuntRoute.cs', 'here.Contains(stop.Key)).ToArray() }, budget);', 'here.Contains(stop.Key)).ToArray() }, budget / 2);'),
    'rest gets the whole budget again (0.0.125 CI)': ('HuntRoute.cs', 'left > TimeSpan.Zero ? left : TimeSpan.Zero);', 'budget);'),
    'queued on press (0.0.125 D1)': ('PluginPublicUi.cs', 'if(hit.Clicked && overlayHold.Click(row.Key,now)) {', 'if(hit.Hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && overlayHold.Click(row.Key,now)) {'),
    'no item claims the press (0.0.125 D1)': ('PluginPublicUi.cs', 'clicked=ImGui.Selectable("##row",false,ImGuiSelectableFlags.AllowItemOverlap,size);', 'clicked=ImGui.IsMouseReleased(ImGuiMouseButton.Left);'),
    'row click maps in Draw (0.0.125)': ('PluginPublicUi.cs', 'QueueUiAction(()=>ClickHuntRow(target,map,name,fateId));', 'ClickHuntRow(target,map,name,fateId);'),
    'route actions Testing-only again (Stable 1.0.31.23)': ('PluginPublicUi.cs', '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        bool following=HuntRouteActive;', '#if GILLIONS_TEST_BUILD\n        bool following=HuntRouteActive;'),
    'complete rows clickable (0.0.125)': ('PluginPublicUi.cs', 'if(!row.Complete && row.TargetId!=0) {', 'if(row.TargetId!=0) {'),
    'a drag clicks (0.0.127)': ('PluginPublicUi.cs', 'if(clicked && Vector2.Distance(huntRowPressedAt,ImGui.GetMousePos())>=4*s) clicked=false;', ''),
    'repeat click flags again (0.0.127)': ('PluginPublicUi.cs', 'if(hit.Clicked && overlayHold.Click(row.Key,now)) {', 'if(hit.Clicked) {'),
    'old plan runs after a pin (0.0.127)': ('PluginHuntRoute.cs', '        if (huntRouteFollower.Pinned is { } pinned && pinned != huntRouteFollower.Current) return;\n', ''),
    'latch not cleared first (0.0.127)': ('PluginHuntRoute.cs', '        huntRouteClick.Follow(huntRouteFollower.Pinned, huntRouteFollower.Current);\n', ''),
    'click flag behind the gate (0.0.127)': ('PluginHuntRoute.cs', '    private void FlagClickedTarget(RouteLeg leg, bool arm) {\n', '    private void FlagClickedTarget(RouteLeg leg, bool arm) {\n        if (!HuntRouteAutoFlags) return;\n'),
    're-click arms (0.0.127)': ('PluginHuntRoute.cs', 'if (huntRouteFollower.Pinned == leg.Stop.Key) { FlagClickedTarget(leg, arm: false); return; }', 'if (huntRouteFollower.Pinned == leg.Stop.Key) { FlagClickedTarget(leg, arm: true); return; }'),
    'arms on a failed flag (0.0.127 D1)': ('PluginHuntRoute.cs', 'if (arm) huntRouteClick.Arm(leg.Stop.Key, shown);', 'if (arm) huntRouteClick.Arm(leg.Stop.Key, true);'),
    'armed before the flag (0.0.127 D1)': ('PluginHuntRoute.cs', '        var link = HuntRouteLegLink(leg, out var noPoint);\n        bool shown',
                                            '        huntRouteClick.Arm(leg.Stop.Key, true);\n        var link = HuntRouteLegLink(leg, out var noPoint);\n        bool shown'),
    'latch ignores the flag result (0.0.127 D1)': ('HuntRouteClick.cs', 'ClickKey = shown ? key : null;', 'ClickKey = key;'),
    'region groups head the route (0.0.127 PP 12-08)': ('PluginHuntsPage.cs', 'live.Add(new(stop.Key, stop.Zone, HuntRouteFareTip(leg), true, number,',
                                                       'live.Add(new(stop.Key, plan.Groups[leg.Group].Label, HuntRouteFareTip(leg), true, number,'),
    'heading tooltip is the fare column (0.0.127 PP 12-08)': ('PluginHuntsPage.cs', 'live.Add(new(stop.Key, stop.Zone, HuntRouteFareTip(leg), true, number,',
                                                             'live.Add(new(stop.Key, stop.Zone, HuntRouteFareText(leg), true, number,'),
    'a returning zone merged (0.0.127 PP 12-08)': ('HuntListHeadings.cs', 'labels[row] != labels[row - 1]', 'System.Array.IndexOf(labels, labels[row]) == row'),
    'tooltip from the run\'s last row (0.0.127 PP 12-08)': ('HuntListHeadings.cs', 'headings.Add(new(row, labels[row], tooltips[row]));', 'headings.Add(new(row, labels[row], tooltips[^1]));'),
    'headings drawn per row label again (0.0.127 PP 12-08)': ('PluginHuntsPage.cs', 'var headings = HuntListHeadings.Runs([.. shown.Select(row => row.Group)], [.. shown.Select(row => row.GroupTip)]);',
                                                             'var headings = HuntListHeadings.Runs([.. shown.Select(row => row.Group).Distinct()], [.. shown.Select(row => row.GroupTip)]);'),
    'follower repeats the click (0.0.127)': ('PluginHuntRoute.cs', '        huntRouteFlaggedKey = leg.Stop.Key;\n        huntRouteArrivalKey = clientState.MapId == leg.Stop.MapId ? leg.Stop.Key : null;\n', ''),
    'held for every permission (0.0.124)': ('PermissionAuthority.cs', '=> Fresh(clock) && Decided(key, historical);', '=> valid && Decided(key, historical);'),
    'ungated flag': ('PluginHuntRoute.cs', 'if (current is null || !HuntRouteAutoFlags) return;', 'if (current is null) return;'),
    'switch turns health red (D1)': ('PluginHuntRouteReport.cs', 'HuntRouteReportOutcome(reply, JournalEvent.Dropped);', 'SyncFailed(SyncCategory.HuntRoute, reply.Error, TimeSpan.Zero);'),
    'owner-unavailable 403 red (D1)': ('PluginHuntRouteReport.cs', 'if (http is { Status: 403, SiteAnswer: true }) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);', 'if (false) HuntRouteReportOutcome(reply, JournalEvent.Retry, wait);'),
    'leaving keeps red (D1)': ('PluginHuntRouteReport.cs', '        ForgetSyncCategory(SyncCategory.HuntRoute); // nothing more is sent', '        // nothing more is sent'),
    'no contact report': ('PluginHuntRouteReport.cs', '            QueueHuntRouteReport(HuntRouteReason.Contact, force: true); // sent first (C2)\n', ''),
    'report while lost': ('PluginHuntRouteReport.cs', 'if (sharing is null || contact.Lost ||', 'if (sharing is null ||'),
    'report on a stale lease': ('PluginHuntRouteReport.cs', 'if (sharing is null || contact.Lost ||', 'if (contact.Lost ||'),
    'report without consent': ('PluginHuntRouteReport.cs', ': ExplicitPermission("personalHunts") && PersonalEnabled("hunt_bills");', ': true;'),
    'disabled ignored': ('PluginHuntRouteReport.cs', 'code == "HUNT_ROUTE_DISABLED"', 'code == "NEVER"'),
    'always slow location': ('Plugin.cs', 'if (now < travelRouteNextUtc && HuntRouteReportsFlowing) due = false;', 'if (now < travelRouteNextUtc) due = false;'),
    'setting back': ('PluginHuntRoute.cs', 'private (string Short, string Full)? HuntRouteNotice() {', 'private (string Short, string Full)? HuntRouteNotice() { ImGui.Combo("Route planner", ref planner, "");'),
    'resource Testing-only again (Stable 1.0.31.23)': ('GillionsGameSync.csproj', '<EmbeddedResource Include="data/hunt-spawn', '<EmbeddedResource Condition="\'$(GillionsTestBuild)\' == \'true\'" Include="data/hunt-spawn'),
    'network in the glue': ('PluginHuntRoute.cs', 'private void ResetHuntRouteFollower() {', 'private void ResetHuntRouteFollower() { _ = personalHttp;'),
    'second send': ('PluginHuntRouteReport.cs', 'private void LeaveHuntRouteFlow() {', 'private void LeaveHuntRouteFlow() { _ = personalHttp.SendAsync(null!);'),
    'the setting promises every FATE target (#1479)': ('PluginPublicUi.cs', 'hunt targets known only from a FATE. All others stay in the route.', 'all FATE targets.'),
    'the FATE-only list does not ship (#1479)': ('GillionsGameSync.csproj', '    <EmbeddedResource Include="data/hunt-fate-only-v1.json" LogicalName="GillionsGameSync.HuntFateOnly.json" />\n', ''),
    'FATE skip on by default (#1479)': ('Plugin.cs', '    public bool SkipHuntFateTargets { get; set; }\n', '    public bool SkipHuntFateTargets { get; set; } = true;\n'),
    'route capture drops the FATE setting (#1479)': ('PluginHuntRoute.cs', 'local ? [.. huntRouteFollower.Skipped] : [], configuration.SkipHuntFateTargets);', 'local ? [.. huntRouteFollower.Skipped] : []);'),
    'FATE setting not in the signature (#1479)': ('PluginHuntRoute.cs', ".Append(capture.SkipFate ? 'F' : 'f').Append('|')", ''),
    'route ignores the FATE setting (#1479)': ('PluginHuntRoute.cs', 'row => row.TargetId, row => row.FateId, capture.SkipFate).Kept;', 'row => row.TargetId, row => row.FateId, false).Kept;'),
    'route plans every open row again (#1479)': ('PluginHuntRoute.cs', 'foreach (var group in routable.GroupBy(', 'foreach (var group in capture.Rows.Where(row => !row.Target.Complete).GroupBy('),
    'page counts FATE targets (#1479)': ('PluginHuntsPage.cs', '        (open, fateLeftOut) = HuntFateSkip.Split(open, row => row.TargetId, row => row.FateId, configuration.SkipHuntFateTargets);\n', ''),
    'page split before done (#1479)': ('PluginHuntsPage.cs',
        '        var open = known ? bills.Rows.Where(row => !row.Target.Complete).ToArray() : [];\n',
        '        var open = known ? bills.Rows.Where(row => !row.Target.Complete).ToArray() : [];\n        (open, _) = HuntFateSkip.Split(open, row => row.TargetId, row => row.FateId, configuration.SkipHuntFateTargets);\n'),
    'only-FATE list says no bills (#1479)': ('PluginHuntsPage.cs', ' && done.Length == 0 && fateLeftOut.Length == 0) {', ' && done.Length == 0) {'),
    'left-out line gone (#1479)': ('PluginHuntsPage.cs', 'HuntDimRow("Left out, FATE targets: "', 'DimLine("Left out, FATE targets: "'),
    'checkbox does not save (#1479)': ('PluginPublicUi.cs', '            configuration.SkipHuntFateTargets = skipFate;\n            huntRoutePendingTrigger = RouteChange.Bill; // #1479: the routable targets changed, as a bill change does\n            RequestConfigurationSave();',
        '            configuration.SkipHuntFateTargets = skipFate;\n            huntRoutePendingTrigger = RouteChange.Bill; // #1479: the routable targets changed, as a bill change does'),
    'checkbox re-plans as nothing (#1479)': ('PluginPublicUi.cs', 'huntRoutePendingTrigger = RouteChange.Bill; // #1479', 'huntRoutePendingTrigger = RouteChange.None; // #1479'),
    'left-out line only for two or more (#1479, R1)': ('PluginHuntsPage.cs', 'if (fateLeftOut.Length > 0) {', 'if (fateLeftOut.Length > 1) {'),
    'left-out names grouped by target only (#1479, R1)': ('PluginHuntsPage.cs', 'fateLeftOut.GroupBy(row => (row.TargetId, row.MapId))', 'fateLeftOut.GroupBy(row => row.TargetId)'),
    'Hunt route header gone (#1479, R1)': ('PluginPublicUi.cs', '        SettingsGroup("Hunt route");\n', ''),
    'error keeps routing': ('PluginHuntRoute.cs', 'HuntRouteActive => !huntRouteBroken && !Isolation', 'HuntRouteActive => !Isolation'),
    'Site switch ignored': ('PluginHuntRoute.cs', 'private bool HuntRouteReporting => HuntRouteActive && !huntRouteSiteWebsite;', 'private bool HuntRouteReporting => HuntRouteActive;'),
    'lease only while lost (0.0.124)': ('PluginHuntRoute.cs', 'HuntRouteOwnFlags.HeldConsent(contact.Lost, huntRouteHandBack.LocalFlags), Environment.TickCount64);', 'false, Environment.TickCount64);'),
    'explicit OFF flags (0.0.124)': ('PluginHuntRoute.cs', 'permissionAuthority.AutomaticHuntRouteFlags(configuration.AutomaticallyShowHuntMap,\n', 'permissionAuthority.HuntReceiving(configuration.AutomaticallyShowHuntMap,\n'),
    'website repeats the click (0.0.127)': ('Plugin.cs', 'if (exact is null && (clickTaken || whileFollowing', 'if (false && (clickTaken || whileFollowing'),
    'click hides a sighting (0.0.127)': ('Plugin.cs', 'if (exact is null && (clickTaken ||', 'if ((clickTaken ||'),
    'switch stops following (0.0.127.1)': ('PluginHuntRoute.cs', 'private bool HuntRouteActive => !huntRouteBroken', 'private bool HuntRouteActive => !huntRouteSiteWebsite && !huntRouteBroken'),
    'report while switched (0.0.127.1)': ('PluginHuntRouteReport.cs', 'if (!HuntRouteReporting || !huntRoutePlanned) {', 'if (!HuntRouteActive || !huntRoutePlanned) {'),
    'hand-back while switched (0.0.127.1)': ('PluginHuntRoute.cs', 'TickHuntRouteContact(HuntRouteReporting);', 'TickHuntRouteContact(local);'),
    'switch resets the follower (0.0.127.1)': ('PluginHuntRouteReport.cs', 'huntRouteSiteWebsite = true; // 0.0.127.1: the report stops; the game\'s following carries on as it is\n',
                                               'huntRouteSiteWebsite = true;\n            ResetHuntRouteFollower();\n'),
    'presence switch resets the follower (0.0.127.1)': ('PluginHuntRoute.cs', 'huntRouteSiteWebsite = website; // 0.0.127.1: the switch stops the report only; following carries on as it is\n',
                                                        'huntRouteSiteWebsite = website;\n            ResetHuntRouteFollower();\n'),
    'consent held only in the hand-back (0.0.127.1)': ('HuntRouteClick.cs', '=> contactLost || handBackLocal;', '=> handBackLocal;'),
    'website flags a new target in contact (0.0.123, superseded)': ('PluginHuntRoute.cs', '        if (flag == HuntFollowFlag.None) return;\n',
                                                                    '        if (flag == HuntFollowFlag.None || flag == HuntFollowFlag.NewTarget && !huntRouteHandBack.LocalFlags) return;\n'),
    'arrival waits for the website (D3, superseded)': ('PluginHuntRoute.cs', '        if (flag == HuntFollowFlag.None) return;\n',
                                                       '        if (flag == HuntFollowFlag.None || !contact.Lost && huntRouteHandBack.AwaitingAck) return;\n'),
    'no new-target flag (0.0.127.1)': ('HuntRouteClick.cs', '        if (flaggedKey == current) return HuntFollowFlag.None;\n', '        return HuntFollowFlag.None;\n'),
    'arrival flag repeats (0.0.127.1)': ('HuntRouteClick.cs', '            if (arrivalKey == current) return HuntFollowFlag.None;\n', ''),
    'the gate ignored (0.0.129.6)': ('HuntRouteClick.cs', '        if (!allowed) return HuntFollowFlag.None;\n', ''),
    'a flag on load in its zone (0.0.129.6)': ('HuntRouteClick.cs', 'pageOpen || (onMap && !Quiet);', 'pageOpen || onMap;'),
    'a flag anywhere (0.0.129.6)': ('HuntRouteClick.cs', 'pageOpen || (onMap && !Quiet);', 'true;'),
    'a zone change not seen (0.0.129.6)': ('HuntRouteClick.cs', 'if (seenMap != 0 && map != seenMap) Quiet = false;', 'if (seenMap != 0 && map != seenMap) { }'),
    'the saved Site state counts as acting (0.0.129.6)': ('HuntRouteClick.cs', 'bool acted = siteSeen && change != RouteChange.None;', 'bool acted = change != RouteChange.None;'),
    'login keeps the gate open (0.0.129.6)': ('HuntRouteClick.cs', 'siteSeen = false; Quiet = true; }', 'siteSeen = false; }'),
    'the overlay counts by itself (0.0.129.6)': ('PluginHuntRoute.cs', '(huntOverlayPlayerOpened && tick < huntOverlayDrawnUntil)', 'tick < huntOverlayDrawnUntil'),
    'the Hunts page leaves the overlay as it was (#1668)': ('PluginHuntRoute.cs', '        if (tabOpen) NoteHuntOverlayChoice(true); // the overlay that opened by itself is the player\'s from here on\n', ''),
    'a click on the overlay leaves it as it was (#1668)': ('PluginPublicUi.cs', '                QueueUiAction(()=>NoteHuntOverlayChoice(true)); // #1668: a click makes an overlay that opened by itself the player\'s\n', ''),
    'the site page ignored (0.0.129.6)': ('PluginHuntRoute.cs', '\n                || HuntFocusActive(DateTime.UtcNow);', ';'),
    'the page is not a page (0.0.129.6)': ('PluginHuntRoute.cs', 'bool allowed = huntFlagGate.Allows(arrived, HuntsPageOpen || huntRouteSiteChosen == current.Stop.Key);', 'bool allowed = huntFlagGate.Allows(arrived, huntRouteSiteChosen == current.Stop.Key);'),
    'an unasked website flag shown (0.0.129.6)': ('HuntRouteClick.cs', '!explicitClick && !sighting && !allowed;', 'false;'),
    'a website click gated (0.0.129.6)': ('HuntRouteClick.cs', '!explicitClick && !sighting && !allowed;', '!sighting && !allowed;'),
    'unasked website flags not checked (0.0.129.6)': ('Plugin.cs', 'if (exact is null && (clickTaken || whileFollowing || unasked)) {', 'if (exact is null && (clickTaken || whileFollowing)) {'),
    'website flag shown while following (0.0.127.1)': ('HuntRouteClick.cs', 'following && !explicitClick && !sighting;', 'false;'),
    'a sighting dropped (0.0.127.1)': ('HuntRouteClick.cs', 'following && !explicitClick && !sighting;', 'following && !explicitClick;'),
    'marked clicks dropped (0.0.127.1)': ('HuntRouteClick.cs', 'following && !explicitClick && !sighting;', 'following && !sighting;'),
    'website flags dropped only offline (0.0.127.1)': ('Plugin.cs', 'huntRouteFollower.Current), r.ExplicitClick', 'huntRouteFollower.Current) && contact.Lost, r.ExplicitClick'),
    'marker ignored (0.0.127.1)': ('Plugin.cs', 'huntRouteFollower.Current), r.ExplicitClick', 'huntRouteFollower.Current), false'),
    'following is the whole session again (F2)': ('Plugin.cs', 'HuntRouteOwnFlags.DropsWebsiteFlag(\n                        HuntRouteOwnFlags.Following(HuntRouteAutoFlags, huntRouteFollower.Pinned, huntRouteFollower.Current)',
                                                   'HuntRouteOwnFlags.DropsWebsiteFlag(\n                        HuntRouteActive'),
    'following ignores the auto-flag gate (F2)': ('HuntRouteClick.cs', 'autoFlags && (pinned ?? current) is not null;', '(pinned ?? current) is not null;'),
    'following ignores the stop (F2)': ('HuntRouteClick.cs', 'autoFlags && (pinned ?? current) is not null;', 'autoFlags;'),
    'following ignores a pin (F2)': ('HuntRouteClick.cs', 'autoFlags && (pinned ?? current) is not null;', 'autoFlags && current is not null;'),
    'any source is a click (0.0.127.1)': ('HuntMapRequests.cs', 'explicitClick = source.GetString() == "click";', 'explicitClick = true;'),
    'unknown source accepted (0.0.127.1)': ('HuntMapRequests.cs', 'source.GetString() is not ("click" or "automatic")', 'source.GetString() is null'),
    'no log line (0.0.127.1)': ('Plugin.cs', 'if (!clickTaken) log.Information("{Line}", unasked', 'if (false) log.Information("{Line}", unasked'),
    'sighting ignored by the follower (0.0.127.1)': ('PluginHuntRoute.cs', '(sighting ?? HuntRouteLegLink(leg, out noPoint))', '(HuntRouteLegLink(leg, out noPoint))'),
    'gold only with sharing (0.0.127.1)': ('PluginHuntRoute.cs', 'private bool HuntRouteGold => HuntRouteActive;', 'private bool HuntRouteGold => HuntRouteActive && HuntRouteSharing != false;'),
    'arrival wait kept (0.0.127.1)': ('PluginHuntRoute.cs', '    private bool huntRouteBroken;\n', '    private bool huntRouteBroken;\n    private long huntRouteFlaggedTick;\n'),
    'spawn point Testing-only again (Stable 1.0.31.23)': ('PluginHuntsTab.cs', '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        if (point is null && fate is null && legLink is null) spawn',
                                          '#if GILLIONS_TEST_BUILD\n        if (point is null && fate is null && legLink is null) spawn'),
    'spawn point before the others (0.0.127.1)': ('PluginHuntsTab.cs', '        if (point is null && fate is null && legLink is null) spawn = HuntBillSpawnLink',
                                                  '        spawn = HuntBillSpawnLink'),
    'source order inline again (0.0.127.1)': ('PluginHuntsTab.cs', '        MapLinkPayload? link = source switch {',
                                              '        MapLinkPayload? link = (point?.Link ?? fate ?? legLink ?? spawn) switch {'),
    'silent no-op (0.0.127.1)': ('PluginHuntsTab.cs', 'chatGui.Print(noPoint ?? $"{name}: no map point right now. Search the zone.", "Gillions");',
                                 'if (noPoint is not null) chatGui.Print(noPoint, "Gillions");'),
    'spawn first in the choice (0.0.127.1)': ('HuntFlagChoice.cs', '        if (following && website && websiteExact) return HuntFlagSource.Website;\n',
                                              '        if (spawn) return HuntFlagSource.Spawn;\n        if (following && website && websiteExact) return HuntFlagSource.Website;\n'),
    'route stops from their own points (0.0.127.1)': ('PluginHuntRoute.cs', 'var (points, fateArea) = HuntBillSpawn.Points(geography.Spawns, row.TargetId, row.MapId, row.FateId);',
                                                      'var (points, fateArea) = HuntBillSpawn.Points(geography.Spawns, row.TargetId, row.MapId, 0);'),
    'off-map spawn point (0.0.127.1)': ('HuntRoute.cs', 'return point is { } chosen && HuntSpawnFile.MapCoordinate(chosen) ? chosen : null;', 'return point;'),
    'nearest raw point again (#1382)': ('HuntRoute.cs', 'return HuntSpawnArea.Choose(Stop.Points, playerMap == Stop.MapId ? player : null);',
                                        'return Stop.Points.MinBy(point => point.To(player ?? Entry?.Position ?? default));'),
    'bill row nearest raw point (#1382)': ('HuntRoute.cs', 'var point = HuntSpawnArea.Choose(points, playerMap == mapId ? player : null);',
                                           'var point = playerMap == mapId && player is { } from ? points.MinBy(point => point.To(from)) : HuntRoutePlanner.Medoid(points);'),
    'report sends the off-map pick (#1382)': ('PluginHuntRouteReport.cs', '?? HuntRouteReportPoint(leg);', '?? leg.Shown(0, null);'),
    'location sharing off: the nearest area is reported (#1382)': ('PluginHuntRouteReport.cs', 'HuntRouteReportPoint(leg, located: false)', 'HuntRouteReportPoint(leg)'),
    'location sharing off: the estimate is reported (#1382)': ('HuntRoute.cs', 'if (first is not null && located) {', 'if (first is not null) {'),
    'a report goes on to the next character (#1382)': ('PluginHuntRoute.cs', '            ForgetHuntRouteReport();\n', ''),
    'areas worked out on the game thread (#1382)': ('PluginHuntRoute.cs', '            HuntSpawnArea.Of(points); // here, on the worker: the flag and the report then only look them up\n', ''),
    'report forgets where the flag went (#1382)': ('PluginHuntRouteReport.cs', 'huntRouteShown.For(leg.Stop.Key) ?? ', ''),
    'an automatic flag is not noted (#1382)': ('PluginHuntRoute.cs', '        NoteHuntRouteFlag(leg);\n        return HuntFlagResult.Placed;\n', '        return HuntFlagResult.Placed;\n'),
    'a clicked flag is not noted (#1382)': ('PluginHuntRoute.cs', '        if (shown) NoteHuntRouteFlag(leg);\n', ''),
    'a clicked flag is not reported (#1382)': ('PluginHuntRoute.cs', '        if (shown) ReportMovedHuntFlag(leg);\n', ''),
    'Mark only on another target moves the point (#1382)': ('PluginHuntRoute.cs', 'if (!marked || !IsCurrentHuntRouteLeg(leg)) return;', 'if (!marked) return;'),
    'a position this PC read leaves it (#1382)': ('PluginHuntRoute.cs', 'huntRouteShown.Flagged(leg.Stop.Key, HuntRouteReportPoint(leg));',
                                                  'huntRouteShown.Flagged(leg.Stop.Key, CurrentHuntTabPoint() is { Exact: true } at ? new(new(at.Link.XCoord, at.Link.YCoord), RoutePointWhy.Area) : HuntRouteReportPoint(leg));'),
    'the point survives a logout (#1382)': ('PluginHuntRoute.cs', '        huntRouteShown.Clear();\n', ''),
    'refused points are sent again and again (#1382)': ('PluginHuntRouteReport.cs', 'if (http is { Status: 400, SiteAnswer: true } && body.Points && !huntRoutePointsRefused) {', 'if (http is { Status: 400, SiteAnswer: true } && body.Points) {'),
    'points stay off after contact (#1382)': ('PluginHuntRouteReport.cs', '            huntRoutePointsRefused = huntRouteSkipFateRefused = false; // the Site may be another version now\n', ''),
    'report point unchecked on its map (#1382)': ('PluginHuntRoute.cs', 'HuntSpawnFile.MapCoordinate(shown.Point, map.SizeFactor) ? shown : null;', 'HuntSpawnFile.MapCoordinate(shown.Point) ? shown : null;'),
    'a replaced point is logged with its place (#1382)': ('SyncJournal.cs', '            w.WriteNumber("at", Math.Clamp(replaced.Index, 0, 999));\n', '            w.WriteNumber("at", Math.Clamp(replaced.Index, 0, 999)); w.WriteNumber("x", 0);\n'),
    'flag checked against 42 (#1382)': ('PluginHuntRoute.cs', 'if (HuntRouteLegPoint(leg) is not { } point || !HuntSpawnFile.MapCoordinate(point, map.Value.SizeFactor)) return null;',
                                        'if (HuntRouteLegPoint(leg) is not { } point || !HuntSpawnFile.MapCoordinate(point)) return null;'),
    'start checked against 42 (#1382)': ('PluginHuntRoute.cs', 'HuntSpawnFile.MapCoordinate(new(mapped.X, mapped.Y), here.SizeFactor)', 'HuntSpawnFile.MapCoordinate(new(mapped.X, mapped.Y))'),
    'no re-report on arrival (#1382)': ('PluginHuntRoute.cs', '        QueueHuntRouteReport(HuntRouteReason.Zone);\n', ''),
    'old arrival chat line (#1382)': ('PluginHuntRoute.cs', '}: spawn area marked on your map."', '}: nearest spawn point marked on your map."'),
    'range fixed at 42 (#1382)': ('HuntRoute.cs', 'internal static double MaximumCoordinate(ushort sizeFactor) => 1 + 4100.0 / sizeFactor;',
                                  'internal static double MaximumCoordinate(ushort sizeFactor) => 42;'),
    'bill row keeps a dead flag (0.0.127.1)': ('PluginHuntsPage.cs', '                    clickable = clickable || HuntBillSpawnKnown(row.TargetId, row.MapId, row.FateId);\n', ''),
    'overlay row keeps no flag (0.0.127.1)': ('PluginPublicUi.cs', '                else if(HuntBillSpawnKnown(row.TargetId,row.MapId,row.FateId)) action=OverlayAction.Flag;\n', ''),
    'overlay never builds the spawn data (0.0.127.1)': ('PluginHuntRoute.cs', 'if (!local && !tabOpen && huntProgress.Display.Rows.Length == 0\n', 'if (!local && !tabOpen\n'),
    'a live tooltip on a dead flag (0.0.127.1)': ('PluginHuntsPage.cs', '        var hit = HuntRow(row.Clickable);\n',
                                                  '        var hit = HuntRow(row.Clickable);\n        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Tooltip("Flag on map");\n'),
    'unclicked sighting shown (command path)': ('Plugin.cs', 'if (exact is not null && !HuntSightingAllowed(r)) {', 'if (false) {'),
    'unclicked sighting shown (B rank seen later)': ('PluginHuntAwareness.cs', 'mark.Link is not null && HuntSightingAllowed(command)) {', 'mark.Link is not null) {'),
    'sighting on HuntReceiving (manual receiver)': ('PluginHuntAwareness.cs', 'permissionAuthority.Allows("automaticHuntMaps", configuration.AutomaticallyShowHuntMap, Environment.TickCount64)',
                                                    'permissionAuthority.HuntReceiving(configuration.AutomaticallyShowHuntMap, Environment.TickCount64)'),
    'sighting gate fails open': ('HuntRouteClick.cs', 'sighting && !explicitClick && !automaticAllowed;', 'false;'),
    'held flag never released': ('PluginHuntRoute.cs', '        TickHuntHeldWebsiteFlag();\n', ''),
    'held flag shown when expired': ('Plugin.cs', ' || !HuntMapPolicy.Valid(r, held.Clock.UtcNow)', ''),
    'held flag shown while following': ('Plugin.cs', '\n            || HuntRouteOwnFlags.Following(HuntRouteAutoFlags, huntRouteFollower.Pinned, huntRouteFollower.Current)) {', ') {'),
    'held flag released anywhere': ('Plugin.cs', 'huntHeldWebsiteFlag.Release(HuntWebsiteFlagAllowed)', 'huntHeldWebsiteFlag.Release(_ => true)'),
    'unasked drop not held': ('Plugin.cs', '                        if (unasked) huntHeldWebsiteFlag.Hold(new(r, commandClock), r.MapId);', '                        if (false) huntHeldWebsiteFlag.Hold(new(r, commandClock), r.MapId);'),
    'newer command keeps the held one': ('Plugin.cs', '                    huntHeldWebsiteFlag.Clear(); // a newer command replaces a held one', '                    // a newer command replaces a held one'),
    'click keeps the held flag': ('PluginHuntRoute.cs', 'private void NoteHuntClick() { huntFlagGate.Act(); huntHeldWebsiteFlag.Clear(); }', 'private void NoteHuntClick() { huntFlagGate.Act(); }'),
    'logout keeps the held flag': ('PluginHuntRoute.cs', 'nothing is flagged by itself until something happens\n        huntHeldWebsiteFlag.Clear();\n', 'nothing is flagged by itself until something happens\n'),
    'lane stop keeps the held flag': ('Plugin.cs', '        huntTabMap = null;\n#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        huntHeldWebsiteFlag.Clear();\n#endif\n', '        huntTabMap = null;\n'),
}
for label, (name, old, new) in mutants.items():
    assert files[name].count(old) == 1, label
    mutated = dict(files)
    mutated[name] = files[name].replace(old, new)
    assert check(mutated), 'mutant survived: ' + label
print(f'hunt route contract: passed, {len(mutants)} mutants caught')
