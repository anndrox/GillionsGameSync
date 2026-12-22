"""A game event's section goes out within seconds, Sync now is never lost, and every section's read, send and skip is journaled
(PP 12-22: the owner's Master Carpenter: Demimateria stayed "Need" on the tome guide; Collections waited for its turn in the 30 s
rotation, and a Sync now pressed during the start-up syncs did nothing). Source only: no network, game state or build.
UnlockSendTests covers UnlockUploadSchedule, EventSendSchedule, SectionJournalThinning and UnlockJournal; this covers where
Plugin.cs uses them:
  - Dalamud's Unlock (Collections; a Quest row also the quest journal and allied societies), LevelChanged and ClassJobChanged
    (character) and a currency-container inventory event (currencies) bump counters that every frame observes, even while a
    sync is in flight; the queued section goes out alone ahead of the rotation; the unlock sheet names are journaled;
  - a Collections send that was withheld whole, could not start, or failed is tried again (a few times for one unlock);
  - a login, character change, pairing or recovery drops what is pending and starts the login quiet time;
  - Sync now pressed during another sync is queued with a visible line, starts as soon as that sync ends, before any automatic
    sync, does not run its private refresh twice, and ends with the time it finished;
  - each section status of every sync becomes a journal line, with what was not read and each read's time; background repeats
    are thinned, Sync now keeps everything.
Every check has a mutant below that must make it fail.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'PluginUploadRetries.cs')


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


OBSERVE = ('        var unlocks = Volatile.Read(ref unlockRevision);\n'
           '        if (unlocks != collectibleQueuedRevision) { collectibleQueuedRevision = unlocks; collectibleUnlockRetries = 0; }\n'
           '        eventSends.Observe(now, CollectibleSnapshotPolicy.Resource, unlocks);\n'
           '        var quests = Volatile.Read(ref questRevision);\n'
           '        eventSends.Observe(now, "quest_journal", quests);\n'
           '        eventSends.Observe(now, "reputation", quests);\n'
           '        eventSends.Observe(now, "character", Volatile.Read(ref characterEventRevision));\n'
           '        eventSends.Observe(now, "currencies", Volatile.Read(ref currencyEventRevision));\n')
DRAIN = ('        unlockSheetBatch.Clear();\n'
         '        while (unlockSheetBatch.Count < 64 && unlockSheets.TryDequeue(out var sheet)) unlockSheetBatch.Add(sheet);\n'
         '        foreach (var line in unlockJournal.Drain(now, eventSends.Quiet(now), unlockSheetBatch)) JournalAdd(line);\n')
DISPATCH = ('        if (eventSends.Due(now) is { } changed) {\n            _ = SyncAutomaticallyAsync([changed]);\n'
            '            return;\n        }\n')
UNLOCK = ('    private void OnProgressionUnlock(Lumina.Excel.RowRef unlock) {\n'
          '        Interlocked.Increment(ref unlockRevision);\n'
          '        // PP 12-22: a completed quest also queues the quest journal and allied societies; the sheet name goes to the journal.\n'
          '        if (unlock.Is<Lumina.Excel.Sheets.Quest>()) Interlocked.Increment(ref questRevision);\n'
          '        if (unlockSheets.Count < 256) unlockSheets.Enqueue(unlock.RowType?.Name ?? "other");\n    }\n')
LEVELS = ('    private void OnLevelChanged(uint classJobId, uint level) => Interlocked.Increment(ref characterEventRevision);\n'
          '    private void OnClassJobChanged(uint classJobId) => Interlocked.Increment(ref characterEventRevision);\n')
CURRENCY = ('        if (activeOwnedState is null) return;\n'
            '        // PP 12-22: a change in a currency container queues the Currencies section (EventSendSchedule).\n'
            '        if (changes.Any(change => change.Item.ContainerType == GameInventoryType.Currency)) Interlocked.Increment(ref currencyEventRevision);\n'
            '        inventoryRevision++;\n')
SUBSCRIBE = ('        unlockState.Unlock += OnProgressionUnlock;\n        clientState.LevelChanged += OnLevelChanged;\n'
             '        clientState.ClassJobChanged += OnClassJobChanged;\n')
UNSUBSCRIBE = ('        unlockState.Unlock -= OnProgressionUnlock;\n        clientState.LevelChanged -= OnLevelChanged;\n'
               '        clientState.ClassJobChanged -= OnClassJobChanged;\n')
RUN_QUEUED = ('        if (syncNowQueued && !syncInFlight) {\n            syncNowQueued = false;\n'
              '            JournalAdd(new JournalEntry(now, SyncCategory.Sections, JournalEvent.Started));\n'
              '            _ = SyncAsync(queued: true);\n            return;\n        }\n')
IN_FLIGHT = ('                if (syncInFlight) {\n'
             '                    // PP 12-22: Sync now is never lost to a sync already in flight (the start-up syncs, a rotation turn).\n'
             '                    if (force && mode == SyncRequestMode.Manual) {\n                        syncNowQueued = true;\n'
             '                        JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Sections, JournalEvent.Queued));\n'
             '                        throw new SyncNotStartedException(SyncSectionReport.Queued);\n'
             '                    }\n                    throw new SyncNotStartedException("A sync is already in progress. Please wait.");\n                }')
STAMP = ('                if (!background) settingsMessage = SyncSectionReport.Stamped(SyncSectionReport.Message(sectionReport, submitted > 0), '
         'submitted > 0, DateTime.Now);')
REQUEUE = ('    private void RequeueUnlockedCollectibles(DateTime now) {\n'
           '        if (collectibleCaptureRevision == Volatile.Read(ref unlockRevision) || collectibleUnlockRetries >= UnlockUploadSchedule.Retries) return;\n'
           '        collectibleUnlockRetries++;\n        eventSends.Requeue(CollectibleSnapshotPolicy.Resource, now, UnlockUploadSchedule.Settle);\n    }')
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

    need(UNLOCK in plugin and SUBSCRIBE in plugin and UNSUBSCRIBE in plugin and plugin.count('+= OnProgressionUnlock;') == 1
         and LEVELS in plugin and plugin.count('+= OnLevelChanged;') == 1 and plugin.count('+= OnClassJobChanged;') == 1,
         'E1 Dalamud\'s Unlock, LevelChanged and ClassJobChanged bump their section counters, subscribed once and released on dispose')
    need(CURRENCY in plugin, 'E2 an inventory event in a currency container bumps the currencies counter')
    tick = between(plugin, 'private void UpdateOwnedState() {', '\n    }\n')
    need(ordered(tick, 'if (!configuration.AutomaticSync) return;', OBSERVE, DRAIN, 'if (syncInFlight || characterRefusals.Waiting(now)) return;'),
         'U2 every frame, even while a sync is in flight, each counter is observed and the unlock sheets are journaled')
    need(ordered(tick, 'if (syncInFlight || characterRefusals.Waiting(now)) return;', 'if (!ContactReady(SyncCategory.Retainer)) return;',
                 '        if (inventoryUploads.TryDispatch(now)) {', DISPATCH, 'if (retainerUploadServerSupported && now >= nextRetainerUploadUtc) {'),
         'U3 a queued section goes out alone once no sync is in flight and contact is ready, right after inventory')
    final = between(plugin, 'var notReady = WithheldResources(withheld);', 'sectionReport = RecordSectionStatuses(')
    need('if (background && notReady.Contains(CollectibleSnapshotPolicy.Resource, StringComparer.Ordinal))\n                    RequeueUnlockedCollectibles(DateTime.UtcNow);' in final
         and 'if (background && scopes?.Contains(CollectibleSnapshotPolicy.Resource) == true) RequeueUnlockedCollectibles(DateTime.UtcNow);' in plugin,
         'U4 a Collections send withheld whole or not started is tried again')
    need(REQUEUE in plugin, 'U5 the retry stops once that unlock was read, or after UnlockUploadSchedule.Retries tries')
    need('else if (resource == CollectibleSnapshotPolicy.Resource) eventSends.Requeue(resource, now, wait);' in between(retries, 'private void ScheduleOrdinaryRetry(', '\n    }\n'),
         'U6 a failed Collections send retries on the ordinary retry schedule')
    reset = between(plugin, 'private void ClearTransientState() {', '\n    }\n')
    need('inventoryUploads.Reset(); eventSends.Restart(); collectibleUnlockRetries = 0; syncNowQueued = false;' in reset,
         'U7 a login, character change, pairing or recovery drops pending sends and a queued Sync now, and starts the quiet time')
    need(IN_FLIGHT in plugin and plugin.count('syncNowQueued = true;') == 1, 'Q1 Sync now during another sync is queued and journaled; other syncs are refused as before')
    need(ordered(tick, 'PollWebsiteRequests(now);', RUN_QUEUED, 'if (pairedClientHydration.TryBeginCharacterSync(syncInFlight, now)) {', 'if (!configuration.AutomaticSync) return;'),
         'Q2 a queued Sync now starts when no sync is in flight, before any automatic sync, with automatic sync on or off')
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
    files = {name: (ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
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
        'collectibles not observed': ('Plugin.cs', '        eventSends.Observe(now, CollectibleSnapshotPolicy.Resource, unlocks);\n', '', 'U2'),
        'reputation not observed': ('Plugin.cs', '        eventSends.Observe(now, "reputation", quests);\n', '', 'U2'),
        'character not observed': ('Plugin.cs', '        eventSends.Observe(now, "character", Volatile.Read(ref characterEventRevision));\n', '', 'U2'),
        'currencies not observed': ('Plugin.cs', '        eventSends.Observe(now, "currencies", Volatile.Read(ref currencyEventRevision));\n', '', 'U2'),
        'observed only when idle': ('Plugin.cs', [(OBSERVE, ''), ('        if (inventoryUploads.TryDispatch(now)) {', OBSERVE + '        if (inventoryUploads.TryDispatch(now)) {')], 'U2'),
        'retries not reset by a new unlock': ('Plugin.cs', 'collectibleQueuedRevision = unlocks; collectibleUnlockRetries = 0; }', 'collectibleQueuedRevision = unlocks; }', 'U2'),
        'sheets never journaled': ('Plugin.cs', '        foreach (var line in unlockJournal.Drain(now, eventSends.Quiet(now), unlockSheetBatch)) JournalAdd(line);\n', '', 'U2'),
        'login fill journaled line by line': ('Plugin.cs', 'unlockJournal.Drain(now, eventSends.Quiet(now), unlockSheetBatch)', 'unlockJournal.Drain(now, false, unlockSheetBatch)', 'U2'),
        'sheet drain unbounded': ('Plugin.cs', 'while (unlockSheetBatch.Count < 64 && unlockSheets.TryDequeue(', 'while (unlockSheets.TryDequeue(', 'U2'),
        'queued send never dispatched': ('Plugin.cs', DISPATCH, '', 'U3'),
        'queued send to the rotation': ('Plugin.cs', '_ = SyncAutomaticallyAsync([changed]);', '_ = SyncAutomaticallyAsync([NextAutomaticScope()]);', 'U3'),
        'dispatch while in flight': ('Plugin.cs', [(DISPATCH, ''), ('        if (!configuration.AutomaticSync) return;\n', '        if (!configuration.AutomaticSync) return;\n' + DISPATCH)], 'U3'),
        'withheld not retried': ('Plugin.cs', '                    RequeueUnlockedCollectibles(DateTime.UtcNow);\n', '                    { }\n', 'U4'),
        'not started not retried': ('Plugin.cs', 'if (background && scopes?.Contains(CollectibleSnapshotPolicy.Resource) == true) RequeueUnlockedCollectibles(DateTime.UtcNow);', '', 'U4'),
        'retries forever': ('Plugin.cs', ' || collectibleUnlockRetries >= UnlockUploadSchedule.Retries) return;', ') return;', 'U5'),
        'retries after the read': ('Plugin.cs', 'if (collectibleCaptureRevision == Volatile.Read(ref unlockRevision) || ', 'if (', 'U5'),
        'failure not retried': ('PluginUploadRetries.cs', '        else if (resource == CollectibleSnapshotPolicy.Resource) eventSends.Requeue(resource, now, wait);\n', '', 'U6'),
        'reset keeps the sends': ('Plugin.cs', 'inventoryUploads.Reset(); eventSends.Restart();', 'inventoryUploads.Reset();', 'U7'),
        'reset keeps Sync now': ('Plugin.cs', 'collectibleUnlockRetries = 0; syncNowQueued = false;', 'collectibleUnlockRetries = 0;', 'U7'),
        'Sync now refused again': ('Plugin.cs', '                        syncNowQueued = true;\n', '', 'Q1'),
        'every sync queued': ('Plugin.cs', '                    if (force && mode == SyncRequestMode.Manual) {\n                        syncNowQueued = true;',
                              '                    if (true) {\n                        syncNowQueued = true;', 'Q1'),
        'queue not journaled': ('Plugin.cs', '                        JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Sections, JournalEvent.Queued));\n', '', 'Q1'),
        'queued message hidden': ('Plugin.cs', 'throw new SyncNotStartedException(SyncSectionReport.Queued);', 'throw new SyncNotStartedException("Sync now is queued.");', 'Q1'),
        'queued never runs': ('Plugin.cs', '            _ = SyncAsync(queued: true);\n', '', 'Q2'),
        'queued runs during a sync': ('Plugin.cs', 'if (syncNowQueued && !syncInFlight) {', 'if (syncNowQueued) {', 'Q2'),
        'queued only with automatic sync': ('Plugin.cs', [(RUN_QUEUED, ''), ('        if (!configuration.AutomaticSync) return;\n', '        if (!configuration.AutomaticSync) return;\n' + RUN_QUEUED)], 'Q2'),
        'queued runs twice': ('Plugin.cs', '            syncNowQueued = false;\n            JournalAdd(new JournalEntry(now, SyncCategory.Sections, JournalEvent.Started));',
                              '            JournalAdd(new JournalEntry(now, SyncCategory.Sections, JournalEvent.Started));', 'Q2'),
        'private refresh twice': ('Plugin.cs', 'force && mode == SyncRequestMode.Manual && !queued) {', 'force && mode == SyncRequestMode.Manual) {', 'Q3'),
        'no finish time': ('Plugin.cs', STAMP, '                if (!background) settingsMessage = SyncSectionReport.Message(sectionReport, submitted > 0);', 'Q4'),
        'always says sent': ('Plugin.cs', 'SyncSectionReport.Message(sectionReport, submitted > 0), submitted > 0, DateTime.Now);', 'SyncSectionReport.Message(sectionReport, submitted > 0), true, DateTime.Now);', 'Q4'),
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
    print(f'Unlock send wiring PASS: 16 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
