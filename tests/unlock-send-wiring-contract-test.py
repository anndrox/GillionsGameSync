"""A game event's section goes out within seconds, Sync now is never lost, and every section's read, send and skip is journaled
("Master Carpenter: Demimateria" stayed "Need" on the tome guide: Collections waited for its turn in the 30 s
rotation, and a Sync now pressed during the start-up syncs did nothing). Source only: no network, game state or build.
UnlockSendTests covers UnlockUploadSchedule, EventSendSchedule, SectionJournalThinning and UnlockJournal; this covers where
Plugin.cs uses them:
  - Dalamud's Unlock (Collections; a Quest row also the quest journal and allied societies), LevelChanged and ClassJobChanged
    (character) and a currency-container inventory event (currencies) bump counters that every frame observes, even while a
    sync is in flight; the queued section goes out alone ahead of the rotation; the unlock sheet names are journaled;
  - an event's send that was withheld whole, could not start, or failed is tried again (a few times for one event), for every
    event section; only an unlock of a kind Collections holds queues Collections;
  - a login, character change, pairing or recovery drops what is pending and starts the login quiet time;
  - Sync now pressed during another sync is queued with a visible line, starts as soon as that sync ends and no loading screen
    is up, before any automatic sync, keeps its mark until it really starts, changes its line then, does not run its private
    refresh twice, and ends with the time it finished (the button is SyncNowQueue's);
  - each section status of every sync becomes a journal line, with what was not read and each read's time; background repeats
    are thinned, Sync now keeps everything.
Every check has a mutant below that must make it fail.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'PluginUploadRetries.cs', 'PluginWindowModel.cs')


def between(text, start, end):
    """The text from start to the first end after it; '' if start is missing (a check then fails, it never raises)."""
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return text[at:stop if stop >= 0 else len(text)]


def ordered(text, *needles):
    """Each needle occurs exactly once, in this order."""
    if any(text.count(n) != 1 for n in needles):
        return False
    places = [text.index(n) for n in needles]
    return places == sorted(places)


OBSERVE = ('        eventSends.Observe(now, CollectibleSnapshotPolicy.Resource, Volatile.Read(ref collectibleEventRevision));\n'
           '        var quests = Volatile.Read(ref questRevision);\n'
           '        eventSends.Observe(now, "quest_journal", quests);\n'
           '        eventSends.Observe(now, "reputation", quests);\n'
           '        eventSends.Observe(now, "character", Volatile.Read(ref characterEventRevision));\n'
           '        eventSends.Observe(now, "currencies", Volatile.Read(ref currencyEventRevision));\n')
ACHIEVEMENTS = ('        eventSends.Observe(now, "achievements", Volatile.Read(ref achievementEventRevision));\n'
                '        var achievementsLoaded = unlockState.IsAchievementListLoaded;\n'
                '        if (achievementsLoaded && !achievementsWereLoaded) Interlocked.Increment(ref achievementEventRevision);\n'
                '        achievementsWereLoaded = achievementsLoaded;\n')
DRAIN = ('        unlockSheetBatch.Clear();\n'
         '        while (unlockSheetBatch.Count < 64 && unlockSheets.TryDequeue(out var sheet)) unlockSheetBatch.Add(sheet);\n'
         '        foreach (var line in unlockJournal.Drain(now, eventSends.Quiet(now), unlockSheetBatch)) JournalAdd(line);\n')
DISPATCH = ('        if (!betweenAreas && eventSends.Due(now) is { } changed) {\n            _ = SyncAutomaticallyAsync([changed]);\n'
            '            return;\n        }\n')
UNLOCK = ('    private void OnProgressionUnlock(Lumina.Excel.RowRef unlock) {\n'
          '        Interlocked.Increment(ref unlockRevision);\n'
          '        var sheet = unlock.RowType?.Name;\n'
          '        // A recipe, trait, action, quest or duty is not in Collections and no longer reads it again.\n'
          '        if (EventSendSchedule.CountsForCollections(sheet)) Interlocked.Increment(ref collectibleEventRevision);\n'
          '        // #1968: an earned achievement goes out by itself, and sends the list again once the game has loaded it.\n'
          '        if (unlock.Is<Lumina.Excel.Sheets.Achievement>()) {\n'
          '            KeepEarnedAchievement(unlock.RowId);\n'
          '            if (unlockState.IsAchievementListLoaded) Interlocked.Increment(ref achievementEventRevision);\n'
          '        }\n'
          '        // A completed quest also queues the quest journal and allied societies; the sheet name goes to the journal.\n'
          '        if (unlock.Is<Lumina.Excel.Sheets.Quest>()) Interlocked.Increment(ref questRevision);\n'
          '        if (unlockSheets.Count < 256) unlockSheets.Enqueue(sheet ?? "other");\n    }\n')
LEVELS = ('    private void OnLevelChanged(uint classJobId, uint level) => Interlocked.Increment(ref characterEventRevision);\n'
          '    private void OnClassJobChanged(uint classJobId) => Interlocked.Increment(ref characterEventRevision);\n')
CURRENCY = ('        if (activeOwnedState is null) return;\n'
            '        // A change in a currency container queues the Currencies section (EventSendSchedule).\n'
            '        if (changes.Any(change => change.Item.ContainerType == GameInventoryType.Currency)) Interlocked.Increment(ref currencyEventRevision);\n'
            '        inventoryRevision++;\n')
SUBSCRIBE = ('        unlockState.Unlock += OnProgressionUnlock;\n        clientState.LevelChanged += OnLevelChanged;\n'
             '        clientState.ClassJobChanged += OnClassJobChanged;\n')
UNSUBSCRIBE = ('        unlockState.Unlock -= OnProgressionUnlock;\n        clientState.LevelChanged -= OnLevelChanged;\n'
               '        clientState.ClassJobChanged -= OnClassJobChanged;\n')
RUN_QUEUED = ('        var betweenAreas = BetweenAreas();\n'
              '        if (syncNowQueue.Ready(syncInFlight || ClockPending, betweenAreas)) {\n'
              '            JournalAdd(new JournalEntry(now, SyncCategory.Sections, JournalEvent.Started));\n'
              '            _ = SyncAsync(queued: true);\n            return;\n        }\n'
              '        if (syncNowQueue.Queued && !syncInFlight && settingsMessage != SyncNowQueue.Line(betweenAreas)) settingsMessage = SyncNowQueue.Line(betweenAreas);\n')
START_QUEUED = ('                if (BetweenAreas())\n'
                '                    throw new SyncNotStartedException(queued ? SyncNowQueue.WaitingForLoadingScreen : "Wait for the loading screen to finish, then sync again.");\n'
                '                var permit = CapturePermit(mode);\n                operationPermit = permit;\n                syncInFlight = true; ownsSync = true;\n'
                '                // The queued press is used only now that its sync holds the sync, and the line says so.\n'
                '                if (queued) { syncNowQueue.Clear(); settingsMessage = SyncNowQueue.StartedLine; }\n')
NOT_STARTED = ('                if (background && scopes is not null)\n'
               '                    foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains)) RequeueEventSend(resource, SiteClock.UtcNow, UnlockUploadSchedule.Settle);\n'
               '                // A queued press that can never start (logged out, unpaired, shutting down) is dropped\n'
               '                // with its reason shown; one that waits for a loading screen stays queued.\n'
               '                if (queued && notStarted.Message != SyncNowQueue.WaitingForLoadingScreen) syncNowQueue.Clear();\n')
WITHHELD = ('                if (background && scopes is not null)\n'
            '                    foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains))\n'
            '                        if (notReady.Contains(resource, StringComparer.Ordinal)) RequeueEventSend(resource, SiteClock.UtcNow, UnlockUploadSchedule.Settle);\n'
            '                        else if (!parked.Contains(resource)) eventSends.Sent(resource);\n')
FAILED = ('                    if (scopes is not null)\n'
          '                        foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains)) RequeueEventSend(resource, now, delay);\n')
IN_FLIGHT = ('                if (syncInFlight || ClockPending && force && mode == SyncRequestMode.Manual) {\n'
             '                    // Sync now is never lost to a sync already in flight (the start-up syncs, a rotation turn).\n'
             '                    if (force && mode == SyncRequestMode.Manual) {\n                        syncNowQueue.Press();\n'
             '                        JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Sections, JournalEvent.Queued));\n'
             '                        throw new SyncNotStartedException(SyncNowQueue.WaitingForSync);\n'
             '                    }\n                    throw new SyncNotStartedException("A sync is already in progress. Please wait.");\n                }')
STAMP = ('                if (!background) settingsMessage = SyncSectionReport.Stamped(SyncSectionReport.Message(sectionReport, submitted > 0), '
         'submitted > 0, SiteClock.LocalNow);')
REQUEUE = ('    private void RequeueEventSend(string resource, DateTime now, TimeSpan delay) {\n'
           '        if (resource == CollectibleSnapshotPolicy.Resource && collectibleCaptureRevision == Volatile.Read(ref unlockRevision)) { eventSends.Sent(resource); return; }\n'
           '        eventSends.NotSent(resource, now, delay);\n    }')
JOURNAL = ('            var entry = SectionJournal.Entry(status, notDue.Contains(status.Resource), readMilliseconds.TryGetValue(status.Resource, out var ms) ? ms : null,\n'
           '                !background, now);\n'
           '            if (sectionJournal.Next(entry, !background, now) is { } kept) JournalAdd(kept);\n')


def check(files):
    """Returns the names of the failed checks."""
    plugin, retries = files['Plugin.cs'], files['PluginUploadRetries.cs']
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    need(UNLOCK in plugin and plugin.count('Interlocked.Increment(ref collectibleEventRevision);') == 1 and SUBSCRIBE in plugin and UNSUBSCRIBE in plugin and plugin.count('+= OnProgressionUnlock;') == 1
         and LEVELS in plugin and plugin.count('+= OnLevelChanged;') == 1 and plugin.count('+= OnClassJobChanged;') == 1,
         'E1 Dalamud\'s Unlock, LevelChanged and ClassJobChanged bump their section counters, subscribed once and released on dispose')
    need(CURRENCY in plugin, 'E2 an inventory event in a currency container bumps the currencies counter')
    tick = between(plugin, 'private void UpdateOwnedState() {', '\n    }\n')
    need(ordered(tick, 'if (!configuration.AutomaticSync) return;', OBSERVE, ACHIEVEMENTS, DRAIN, 'if (syncInFlight || characterRefusals.Waiting(now)) return;'),
         'U2 every frame, even while a sync is in flight, each counter is observed and the unlock sheets are journaled')
    need(ordered(tick, 'if (syncInFlight || characterRefusals.Waiting(now)) return;', 'if (!ContactReady(SyncCategory.Retainer)) return;',
                 '        if (inventoryUploads.TryDispatch(now)) {', DISPATCH, 'if (retainerUploadServerSupported && now >= nextRetainerUploadUtc) {'),
         'U3 a queued section goes out alone once no sync is in flight and contact is ready, right after inventory')
    final = between(plugin, 'var notReady = WithheldResources(withheld);', 'sectionReport = RecordSectionStatuses(')
    not_started = between(plugin, 'catch (SyncNotStartedException notStarted) {', '            });\n')
    failure = between(plugin, 'var network = SyncFailureDiagnostic.IsTransportStage(failureStage)', '                }\n                // The connection state')
    need(WITHHELD in final and NOT_STARTED in not_started and FAILED in failure and plugin.count('RequeueEventSend(resource, ') == 3,
         'U4 every event section withheld whole, not started or failed is tried again; a section read whole (and not parked) ends its event send')
    need(REQUEUE in plugin and plugin.count('eventSends.NotSent(') == 1, 'U5 the retry stops once that unlock was read, or after UnlockUploadSchedule.Retries tries (EventSendSchedule.NotSent)')
    need('else if (resource == CollectibleSnapshotPolicy.Resource || eventSends.Waiting(resource)) eventSends.Requeue(resource, now, wait);'
         in between(retries, 'private void ScheduleOrdinaryRetry(', '\n    }\n'),
         'U6 a refused send of Collections or of any section an event queued retries on the ordinary retry schedule')
    reset = between(plugin, 'private void ClearTransientState() {', '\n    }\n')
    need('inventoryUploads.Reset(); eventSends.Restart(); settingsMessage = syncNowQueue.Drop(settingsMessage);' in reset,
         'U7 a login, character change, pairing or recovery drops pending sends and a queued Sync now, and starts the quiet time')
    need(IN_FLIGHT in plugin and plugin.count('syncNowQueue.Press();') == 1, 'Q1 Sync now during another sync is queued and journaled; other syncs are refused as before')
    need(ordered(tick, 'PollWebsiteRequests(now);', RUN_QUEUED, 'if (pairedClientHydration.TryBeginCharacterSync(syncInFlight, now)) {', 'if (!configuration.AutomaticSync) return;'),
         'Q2 a queued Sync now starts when no sync is in flight and no loading screen is up, before any automatic sync, with automatic sync on or off')
    need(START_QUEUED in plugin and plugin.count('syncNowQueue.Clear();') == 2 and plugin.count('syncNowQueue.Drop(') == 1 and 'syncNowQueued' not in plugin,
         'Q5 the queued mark is used only once its sync holds the sync, which changes the line; a loading screen keeps it; a reset drops it')
    need('SyncNowQueue.CanPress(paired, loggedIn, queued)' in files['PluginWindowModel.cs'] and 'syncNowQueue.Queued),' in plugin,
         'Q6 the Sync now button is on while a sync runs and off once a press is queued (SyncNowQueue.CanPress)')
    need('if (!disposed && force && mode == SyncRequestMode.Manual && !queued) {' in plugin
         and 'SyncRequestMode mode = SyncRequestMode.Manual,\n        bool queued = false) {' in plugin, 'Q3 a queued Sync now does not skip waits or refresh private data twice')
    need(STAMP in plugin and plugin.count('SyncSectionReport.Stamped(') == 1, 'Q4 Sync now\'s result names what was held back and the time it finished')
    loop = between(plugin, 'foreach (var scope in laterScopes) {', 'var snapshots = captured.Snapshots;')
    need('&& now < nextCollectibleAuditUtc)) {\n                            notDue.Add(scope);\n                            return Array.Empty<GameSnapshot>();\n                        }' in loop,
         'J1 a background turn that does not read a section marks it not due')
    need('if (collectTicks > 0 && !notDue.Contains(scope)) readMilliseconds[scope] = (int)Math.Min(int.MaxValue, Math.Round(collectTotalMs));' in loop,
         'J2 each read records its time; a section not read has none')
    record = between(plugin, 'private IReadOnlyList<SyncSectionStatus> RecordSectionStatuses(', '\n        return statuses;\n')
    need('sectionReport = RecordSectionStatuses(laterScopes, sent, withheld, parks, background, notDue, readMilliseconds);' in plugin
         and ordered(record, 'foreach (var status in statuses) {', JOURNAL), 'J3 every section status becomes a journal line, thinned only for background repeats')
    need('sectionStatuses.Clear(); sectionLastSent.Clear(); sectionJournal.Clear(); sectionStatusOwner = activeOwnedState;' in record,
         'J4 a character change starts the journal thinning afresh')
    return failed


def main():
    files = {name: next((ROOT / 'src').rglob(name), ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
    failed = check(files)
    if failed:
        raise SystemExit('Unlock send wiring FAILED: ' + '; '.join(failed))
    # label: (file, old, new, the check that must fail), or (file, [(old, new), ...], the check) for a move
    mutants = {
        'unlock event not handled': ('Plugin.cs', 'unlockState.Unlock += OnProgressionUnlock;\n', '', 'E1'),
        'unlock not released': ('Plugin.cs', 'unlockState.Unlock -= OnProgressionUnlock;\n', '', 'E1'),
        'quest not counted': ('Plugin.cs', '        if (unlock.Is<Lumina.Excel.Sheets.Quest>()) Interlocked.Increment(ref questRevision);\n', '', 'E1'),
        'sheet queue unbounded': ('Plugin.cs', 'if (unlockSheets.Count < 256) unlockSheets.Enqueue(', 'unlockSheets.Enqueue(', 'E1'),
        'level not counted': ('Plugin.cs', 'private void OnLevelChanged(uint classJobId, uint level) => Interlocked.Increment(ref characterEventRevision);', 'private void OnLevelChanged(uint classJobId, uint level) { }', 'E1'),
        'job change not handled': ('Plugin.cs', '        clientState.ClassJobChanged += OnClassJobChanged;\n', '', 'E1'),
        'level subscribed twice': ('Plugin.cs', '        clientState.LevelChanged += OnLevelChanged;\n', '        clientState.LevelChanged += OnLevelChanged;\n        clientState.LevelChanged += OnLevelChanged;\n', 'E1'),
        'currency not counted': ('Plugin.cs', ' Interlocked.Increment(ref currencyEventRevision);\n        inventoryRevision++;', '\n        inventoryRevision++;', 'E2'),
        'every container is a currency': ('Plugin.cs', 'change.Item.ContainerType == GameInventoryType.Currency', 'true', 'E2'),
        'every unlock reads Collections': ('Plugin.cs', 'if (EventSendSchedule.CountsForCollections(sheet)) Interlocked.Increment(ref collectibleEventRevision);',
                                           'Interlocked.Increment(ref collectibleEventRevision);', 'E1'),
        'Collections never queued by an unlock': ('Plugin.cs', '        if (EventSendSchedule.CountsForCollections(sheet)) Interlocked.Increment(ref collectibleEventRevision);\n', '', 'E1'),
        'collectibles not observed': ('Plugin.cs', '        eventSends.Observe(now, CollectibleSnapshotPolicy.Resource, Volatile.Read(ref collectibleEventRevision));\n', '', 'U2'),
        'collectibles observes every unlock': ('Plugin.cs', 'eventSends.Observe(now, CollectibleSnapshotPolicy.Resource, Volatile.Read(ref collectibleEventRevision));',
                                               'eventSends.Observe(now, CollectibleSnapshotPolicy.Resource, Volatile.Read(ref unlockRevision));', 'U2'),
        'reputation not observed': ('Plugin.cs', '        eventSends.Observe(now, "reputation", quests);\n', '', 'U2'),
        'character not observed': ('Plugin.cs', '        eventSends.Observe(now, "character", Volatile.Read(ref characterEventRevision));\n', '', 'U2'),
        'currencies not observed': ('Plugin.cs', '        eventSends.Observe(now, "currencies", Volatile.Read(ref currencyEventRevision));\n', '', 'U2'),
        'achievements not observed': ('Plugin.cs', '        eventSends.Observe(now, "achievements", Volatile.Read(ref achievementEventRevision));\n', '', 'U2'),
        'a loaded list is no change': ('Plugin.cs', '        if (achievementsLoaded && !achievementsWereLoaded) Interlocked.Increment(ref achievementEventRevision);\n', '', 'U2'),
        'a loaded list is a change every frame': ('Plugin.cs', '        achievementsWereLoaded = achievementsLoaded;\n', '', 'U2'),
        'an achievement without the list queues a send': ('Plugin.cs', 'if (unlockState.IsAchievementListLoaded) Interlocked.Increment(ref achievementEventRevision);', 'Interlocked.Increment(ref achievementEventRevision);', 'E1'),
        'observed only when idle': ('Plugin.cs', [(OBSERVE, ''), ('        if (inventoryUploads.TryDispatch(now)) {', OBSERVE + '        if (inventoryUploads.TryDispatch(now)) {')], 'U2'),
        'sheets never journaled': ('Plugin.cs', '        foreach (var line in unlockJournal.Drain(now, eventSends.Quiet(now), unlockSheetBatch)) JournalAdd(line);\n', '', 'U2'),
        'login fill journaled line by line': ('Plugin.cs', 'unlockJournal.Drain(now, eventSends.Quiet(now), unlockSheetBatch)', 'unlockJournal.Drain(now, false, unlockSheetBatch)', 'U2'),
        'sheet drain unbounded': ('Plugin.cs', 'while (unlockSheetBatch.Count < 64 && unlockSheets.TryDequeue(', 'while (unlockSheets.TryDequeue(', 'U2'),
        'queued send never dispatched': ('Plugin.cs', DISPATCH, '', 'U3'),
        'queued send to the rotation': ('Plugin.cs', '_ = SyncAutomaticallyAsync([changed]);', '_ = SyncAutomaticallyAsync([NextAutomaticScope()]);', 'U3'),
        'dispatch while in flight': ('Plugin.cs', [(DISPATCH, ''), ('        if (!configuration.AutomaticSync) return;\n', '        if (!configuration.AutomaticSync) return;\n' + DISPATCH)], 'U3'),
        'dispatch in a loading screen': ('Plugin.cs', '!betweenAreas && eventSends.Due(now)', 'eventSends.Due(now)', 'U3'),
        'withheld not retried': ('Plugin.cs', ' RequeueEventSend(resource, SiteClock.UtcNow, UnlockUploadSchedule.Settle);\n                        else', ' { }\n                        else', 'U4'),
        'withheld retried only for Collections': ('Plugin.cs', '                    foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains))\n                        if (notReady',
                                                  '                    foreach (var resource in scopes.Where(r => r == CollectibleSnapshotPolicy.Resource))\n                        if (notReady', 'U4'),
        'read whole never ends the send': ('Plugin.cs', '                        else if (!parked.Contains(resource)) eventSends.Sent(resource);\n', '', 'U4'),
        'parked ends the send': ('Plugin.cs', 'else if (!parked.Contains(resource)) eventSends.Sent(resource);', 'else eventSends.Sent(resource);', 'U4'),
        'not started not retried': ('Plugin.cs', '                    foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains)) RequeueEventSend(resource, SiteClock.UtcNow, UnlockUploadSchedule.Settle);\n', '', 'U4'),
        'failure not retried': ('Plugin.cs', '                        foreach (var resource in scopes.Where(EventSendSchedule.Resources.Contains)) RequeueEventSend(resource, now, delay);\n', '', 'U4'),
        'failure retried at once': ('Plugin.cs', 'RequeueEventSend(resource, now, delay);', 'RequeueEventSend(resource, now, TimeSpan.Zero);', 'U4'),
        'retries forever': ('Plugin.cs', '        eventSends.NotSent(resource, now, delay);\n    }', '        eventSends.Requeue(resource, now, delay);\n    }', 'U5'),
        'retries after the read': ('Plugin.cs', 'if (resource == CollectibleSnapshotPolicy.Resource && collectibleCaptureRevision == Volatile.Read(ref unlockRevision)) { eventSends.Sent(resource); return; }', '', 'U5'),
        'failure not retried on the ordinary schedule': ('PluginUploadRetries.cs', '        else if (resource == CollectibleSnapshotPolicy.Resource || eventSends.Waiting(resource)) eventSends.Requeue(resource, now, wait);\n', '', 'U6'),
        'ordinary retry only for Collections': ('PluginUploadRetries.cs', 'resource == CollectibleSnapshotPolicy.Resource || eventSends.Waiting(resource)', 'resource == CollectibleSnapshotPolicy.Resource', 'U6'),
        'reset keeps the sends': ('Plugin.cs', 'inventoryUploads.Reset(); eventSends.Restart();', 'inventoryUploads.Reset();', 'U7'),
        'reset keeps Sync now': ('Plugin.cs', 'eventSends.Restart(); settingsMessage = syncNowQueue.Drop(settingsMessage);', 'eventSends.Restart();', 'U7'),
        'Sync now refused again': ('Plugin.cs', '                        syncNowQueue.Press();\n', '', 'Q1'),
        'every sync queued': ('Plugin.cs', '                    if (force && mode == SyncRequestMode.Manual) {\n                        syncNowQueue.Press();',
                              '                    if (true) {\n                        syncNowQueue.Press();', 'Q1'),
        'queue not journaled': ('Plugin.cs', '                        JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Sections, JournalEvent.Queued));\n', '', 'Q1'),
        'queued message hidden': ('Plugin.cs', 'throw new SyncNotStartedException(SyncNowQueue.WaitingForSync);', 'throw new SyncNotStartedException("Sync now is queued.");', 'Q1'),
        'queued never runs': ('Plugin.cs', '            _ = SyncAsync(queued: true);\n', '', 'Q2'),
        'queued runs during a sync': ('Plugin.cs', 'if (syncNowQueue.Ready(syncInFlight || ClockPending, betweenAreas)) {', 'if (syncNowQueue.Queued) {', 'Q2'),
        'queued runs during a loading screen': ('Plugin.cs', 'if (syncNowQueue.Ready(syncInFlight || ClockPending, betweenAreas)) {', 'if (syncNowQueue.Ready(syncInFlight || ClockPending, false)) {', 'Q2'),
        'loading screen line never shown': ('Plugin.cs', '        if (syncNowQueue.Queued && !syncInFlight && settingsMessage != SyncNowQueue.Line(betweenAreas)) settingsMessage = SyncNowQueue.Line(betweenAreas);\n', '', 'Q2'),
        'queued only with automatic sync': ('Plugin.cs', [(RUN_QUEUED, ''), ('        if (!configuration.AutomaticSync) return;\n', '        if (!configuration.AutomaticSync) return;\n' + RUN_QUEUED)], 'Q2'),
        'queued runs twice': ('Plugin.cs', '                if (queued) { syncNowQueue.Clear(); settingsMessage = SyncNowQueue.StartedLine; }\n', '', 'Q5'),
        'queue cleared before it starts': ('Plugin.cs', '            JournalAdd(new JournalEntry(now, SyncCategory.Sections, JournalEvent.Started));\n            _ = SyncAsync(queued: true);',
                                           '            syncNowQueue.Clear();\n            JournalAdd(new JournalEntry(now, SyncCategory.Sections, JournalEvent.Started));\n            _ = SyncAsync(queued: true);', 'Q5'),
        'line unchanged at the start': ('Plugin.cs', '{ syncNowQueue.Clear(); settingsMessage = SyncNowQueue.StartedLine; }', '{ syncNowQueue.Clear(); }', 'Q5'),
        'loading screen drops the press': ('Plugin.cs', 'if (queued && notStarted.Message != SyncNowQueue.WaitingForLoadingScreen) syncNowQueue.Clear();', 'if (queued) syncNowQueue.Clear();', 'U4'),
        'loading screen line generic': ('Plugin.cs', 'throw new SyncNotStartedException(queued ? SyncNowQueue.WaitingForLoadingScreen : "Wait', 'throw new SyncNotStartedException(false ? SyncNowQueue.WaitingForLoadingScreen : "Wait', 'Q5'),
        'button off while a sync runs': ('PluginWindowModel.cs', 'SyncNowQueue.CanPress(paired, loggedIn, queued)', 'paired && loggedIn && !busy', 'Q6'),
        'button never told of the queue': ('Plugin.cs', 'configuration.SyncBlockedCode, syncNowQueue.Queued),', 'configuration.SyncBlockedCode),', 'Q6'),
        'private refresh twice': ('Plugin.cs', 'force && mode == SyncRequestMode.Manual && !queued) {', 'force && mode == SyncRequestMode.Manual) {', 'Q3'),
        'no finish time': ('Plugin.cs', STAMP, '                if (!background) settingsMessage = SyncSectionReport.Message(sectionReport, submitted > 0);', 'Q4'),
        'always says sent': ('Plugin.cs', 'SyncSectionReport.Message(sectionReport, submitted > 0), submitted > 0, SiteClock.LocalNow);', 'SyncSectionReport.Message(sectionReport, submitted > 0), true, SiteClock.LocalNow);', 'Q4'),
        'background stamps the line': ('Plugin.cs', '                if (!background) settingsMessage = SyncSectionReport.Stamped(', '                settingsMessage = SyncSectionReport.Stamped(', 'Q4'),
        'not due unmarked': ('Plugin.cs', '                            notDue.Add(scope);\n', '', 'J1'),
        'time for a skipped read': ('Plugin.cs', 'if (collectTicks > 0 && !notDue.Contains(scope)) readMilliseconds', 'if (collectTicks > 0) readMilliseconds', 'J2'),
        'no time recorded': ('Plugin.cs', 'readMilliseconds[scope] = (int)Math.Min(int.MaxValue, Math.Round(collectTotalMs));', '_ = collectTotalMs;', 'J2'),
        'not journaled': ('Plugin.cs', ' is { } kept) JournalAdd(kept);\n', ' is { } kept) { }\n', 'J3'),
        'thinning skipped': ('Plugin.cs', 'if (sectionJournal.Next(entry, !background, now) is { } kept) JournalAdd(kept);', 'JournalAdd(entry);', 'J3'),
        'everything thinned': ('Plugin.cs', 'sectionJournal.Next(entry, !background, now)', 'sectionJournal.Next(entry, false, now)', 'J3'),
        'background marked manual': ('Plugin.cs', '                !background, now);\n            if (sectionJournal', '                true, now);\n            if (sectionJournal', 'J3'),
        'not due lost': ('Plugin.cs', 'parks, background, notDue, readMilliseconds);', 'parks, background, new HashSet<string>(), readMilliseconds);', 'J3'),
        'thinning across characters': ('Plugin.cs', 'sectionLastSent.Clear(); sectionJournal.Clear();', 'sectionLastSent.Clear();', 'J4'),
    }
    for label, (name, *edit, expect) in mutants.items():
        text = files[name]
        for old, new in (edit[0] if isinstance(edit[0], list) else [edit]):
            if text.count(old) != 1:
                raise SystemExit(f'Unlock send wiring: mutant "{label}" does not apply (its text is not in {name} exactly once)')
            text = text.replace(old, new)
        hit = check(dict(files, **{name: text}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Unlock send wiring: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Unlock send wiring PASS: 18 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
