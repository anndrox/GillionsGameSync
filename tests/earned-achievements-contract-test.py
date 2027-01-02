"""#1968: an earned achievement is kept with the character signed in, goes out only to a site that takes it, and is taken off only
once the site has accepted it. The rules about what and when are in ItemLinkTests (EarnedAchievementsTests); this checks the wiring.

Each rule is shown to fire on a planted fault below.
"""
from pathlib import Path

root = Path(__file__).resolve().parents[1] / 'src'
read = lambda path: (root / path).read_text(encoding='utf-8')
files = {name: read(path) for name, path in {
    'plugin': 'Core/Plugin.cs', 'earned': 'Collections/PluginEarnedAchievements.cs', 'retries': 'Sync/PluginUploadRetries.cs',
    'contact': 'Sync/PluginSyncReliability.cs', 'report': 'Sync/SyncSectionReport.cs', 'copy': 'Core/ConfigurationCheckpoint.cs',
    'window': 'Collections/PluginAchievementsWindow.cs', 'page': 'Ui/PluginPublicUi.cs'}.items()}


def body(text, start, end='\n    }\n'):
    if text.count(start) != 1:
        return ''
    i = text.index(start)
    return text[i:text.index(end, i)]


def ordered(text, *parts):
    at = -1
    for part in parts:
        at = text.find(part, at + 1)
        if at < 0:
            return False
    return True


def check(f):
    plugin, failed = f['plugin'], []

    def need(ok, name):
        if not ok:
            failed.append(name)

    need('        if (unlock.Is<Lumina.Excel.Sheets.Achievement>()) {\n            KeepEarnedAchievement(unlock.RowId);\n' in body(plugin, 'private void OnProgressionUnlock('), 'K1 every announced achievement is kept, with the list loaded or not')
    need(ordered(body(f['earned'], 'private void KeepEarnedAchievement('), '!clientState.IsLoggedIn || !HasPairedSession) return;', 'RefreshSessionContext();',
                 'activeOwnedState is not { } state', 'EarnedAchievementsPolicy.Keep(state.PendingEarnedAchievements, id)', 'RequestConfigurationSave();', 'earnedAchievements.Earned('),
         'K2 kept with the character signed in now, and saved')
    need('copy.PendingEarnedAchievements = PendingEarnedAchievements.ToList();' in f['copy'], 'K3 a save on its way never shares the live list')
    need('                achievementsAddedServerSupported = EarnedAchievementsPolicy.SiteAccepts(responseJson);\n' in plugin
         and '        syncStatusServerSupported = false;\n        achievementsAddedServerSupported = false;\n' in plugin, 'S1 offered by the presence answer, and asked again after a new pairing')
    need('achievementsAddedServerSupported ? state.PendingEarnedAchievements.ToArray() : []);' in plugin
         and 'achievementsAddedServerSupported && activeOwnedState?.PendingEarnedAchievements.Count > 0;' in f['earned'], 'S2 nothing leaves for a site that does not take them')
    send = body(plugin, 'foreach (var ids in captured.EarnedAchievements.Chunk(EarnedAchievementsPolicy.MaxPerSend)) {', '\n            }\n            failureStage = "final_commit";')
    need(ordered(send, 'EarnedAchievementsPolicy.Payload(', 'OrdinaryReadyAsync(', 'SendAsync(', 'OrdinaryResponseAcceptedAsync(',
                 'if (!SyncResponsePolicy.IsSnapshotReceipt(await SyncResponsePolicy.ReadAsync(response.Content, captured.Permit.Cancellation), EarnedAchievementsPolicy.Resource))\n', 'CommitAsync(',
                 'EarnedAchievementsPolicy.Acknowledge(state.PendingEarnedAchievements, ids);', 'RequestConfigurationSave();')
         and plugin.count('EarnedAchievementsPolicy.Acknowledge(') == 1 and plugin.count('PendingEarnedAchievements') == 2, 'S3 taken off only after the site\'s own receipt')
    need(send.count('parked.Add(EarnedAchievementsPolicy.Resource);\n                    break;') == 2, 'S4 a refusal ends this sync\'s sends')
    tick = body(plugin, 'private void UpdateOwnedState() {')
    need(ordered(tick, 'if (!configuration.AutomaticSync) return;', 'if (syncInFlight || characterRefusals.Waiting(now)) return;', 'if (!ContactReady(SyncCategory.Retainer)) return;',
                 '        if (earnedAchievements.Due(now, EarnedAchievementsWaiting)) {\n            _ = SyncAutomaticallyAsync([]);\n            return;\n        }\n'),
         'T1 a send of its own only with automatic sync on, contact, and no sync in flight')
    need('else if (resource == EarnedAchievementsPolicy.Resource) earnedAchievements.At(now.Add(wait));' in f['retries'], 'T2 a refusal\'s wait is kept')
    need('if (background) earnedAchievements.Retry(SiteClock.UtcNow, TimeSpan.FromSeconds(2), EarnedAchievementsWaiting);' in plugin
         and 'earnedAchievements.Retry(now, delay, EarnedAchievementsWaiting);' in plugin, 'T3 a send that could not start or failed is tried again after a wait')
    need('if (EarnedAchievementsWaiting) earnedAchievements.At(now);' in f['contact'], 'T4 contact is back: at once')
    need('earnedAchievements.Reset();' in body(plugin, 'private void ClearTransientState()'), 'T5 another character does not inherit a wait')
    status = body(f['report'], 'private static readonly HashSet<string> SiteStatusSections', '\n    };\n')
    need(status and 'achievements_added' not in status and 'EarnedAchievementsPolicy' not in status, 'R1 never in the report the site would refuse whole')
    window = f['window']
    need(window.startswith('#if GILLIONS_TEST_BUILD\n') and window.rstrip().endswith('#endif')
         and ordered(window, '!clientState.IsLoggedIn || BetweenAreas()', 'if (!GcMissionsCompatibility.SupportsRuntime(GameBuildVersion))', 'UIModule.Instance()',
                     'ui == null || !ui->IsMainCommandUnlocked(AchievementsMainCommand)', 'ui->ExecuteMainCommand(AchievementsMainCommand);'),
         'W1 the window opens only on Testing, in the world, on an exact runtime, and where the game offers it')
    need(sum(text.count('OpenAchievementsWindow') for text in f.values()) == 2
         and 'if(ImGui.Button("Open Achievements in the game")) QueueUiAction(OpenAchievementsWindow);' in f['page'], 'W2 only a click opens it')
    return failed


assert not check(files), check(files)
PLANTED = [
    ('K1', 'plugin', '            KeepEarnedAchievement(unlock.RowId);\n', ''),
    ('K1', 'plugin', 'unlock.Is<Lumina.Excel.Sheets.Achievement>()) {', 'unlock.Is<Lumina.Excel.Sheets.Achievement>() && unlockState.IsAchievementListLoaded) {'),
    ('K2', 'earned', '        RefreshSessionContext(); // the character signed in now, as for an inventory event\n', ''),
    ('K2', 'earned', '        RequestConfigurationSave();\n', ''),
    ('K3', 'copy', 'PendingEarnedAchievements.ToList()', 'PendingEarnedAchievements'),
    ('S1', 'plugin', '        achievementsAddedServerSupported = false;\n', ''),
    ('S2', 'plugin', 'achievementsAddedServerSupported ? state.PendingEarnedAchievements.ToArray() : []', 'state.PendingEarnedAchievements.ToArray()'),
    ('S2', 'earned', 'achievementsAddedServerSupported && activeOwnedState?', 'activeOwnedState?'),
    ('S3', 'plugin', 'captured.Permit.Cancellation), EarnedAchievementsPolicy.Resource))\n', 'captured.Permit.Cancellation), "achievements") && false)\n'),
    ('S3', 'plugin', '                    EarnedAchievementsPolicy.Acknowledge(state.PendingEarnedAchievements, ids);\n', '                    state.PendingEarnedAchievements.Clear();\n'),
    ('S4', 'plugin', 'if (!await OrdinaryResponseAcceptedAsync(response, captured.Permit, EarnedAchievementsPolicy.Resource, revision, parks)) {\n                    parked.Add(EarnedAchievementsPolicy.Resource);\n                    break;',
     'if (!await OrdinaryResponseAcceptedAsync(response, captured.Permit, EarnedAchievementsPolicy.Resource, revision, parks)) {\n                    parked.Add(EarnedAchievementsPolicy.Resource);\n                    continue;'),
    ('T1', 'plugin', '        if (earnedAchievements.Due(now, EarnedAchievementsWaiting)) {\n            _ = SyncAutomaticallyAsync([]);\n            return;\n        }\n', ''),
    ('T2', 'retries', 'earnedAchievements.At(now.Add(wait));', 'earnedAchievements.At(now);'),
    ('T3', 'plugin', '                    earnedAchievements.Retry(now, delay, EarnedAchievementsWaiting);\n', ''),
    ('T4', 'contact', '            if (EarnedAchievementsWaiting) earnedAchievements.At(now);\n', ''),
    ('T5', 'plugin', '        earnedAchievements.Reset();\n', ''),
    ('W1', 'window', '        if (!GcMissionsCompatibility.SupportsRuntime(GameBuildVersion)) {', '        if (false) {'),
    ('W1', 'window', ' || !ui->IsMainCommandUnlocked(AchievementsMainCommand)', ''),
    ('W2', 'page', 'if(ImGui.Button("Open Achievements in the game")) QueueUiAction(', 'QueueUiAction('),
    ('R1', 'report', '        "glamour_plates", "gil_ledger", "retainer_ventures",\n    };', '        "glamour_plates", "gil_ledger", "retainer_ventures", "achievements_added",\n    };'),
]
for rule, name, before, after in PLANTED:
    assert files[name].count(before) == 1, (rule, files[name].count(before), before)
    failed = check({**files, name: files[name].replace(before, after)})
    assert any(line.startswith(rule) for line in failed), (rule, before, failed)
print(f'Earned achievements wiring PASS: {len(PLANTED)} planted faults fired.')
