"""Testing 0.0.129.0 (PP 12-10): the gc_missions upload wiring; no network or player state.

The policy (payload, Site intake rules, the shape refusal and the upload gate) is proven in
tests/GillionsGameSync.GcMissionsTests and the section report in tests/GillionsGameSync.ItemLinkTests. This checks the
wiring in the Plugin sources those fixtures cannot reach.
"""
from pathlib import Path
import re

r = Path(__file__).resolve().parents[1]
def read(name): return next((r / 'src').rglob(name), r / name).read_text(encoding='utf-8').replace('\r\n', '\n')
plugin, retries, gc, report, collector = read('Plugin.cs'), read('PluginUploadRetries.cs'), read('PluginGcMissions.cs'), read('SyncSectionReport.cs'), read('DirectGameSnapshotCollector.cs')
local, policy = read('GcMissionsLocal.cs'), read('GcMissions.cs')

# 1. Both builds since Stable 1.0.31.23 (PP 12-12): the scope is appended to SyncScopes in Testing and Stable alike.
testing = '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n'
scopes = re.search(r'#if GILLIONS_TEST_BUILD \|\| GILLIONS_PUBLIC_BUILD\n(?:    //[^\n]*\n)*    private static readonly string\[\] TestingOnlySyncScopes = \[GcMissionsPolicy\.Resource\];\n'
                   r'#else\n    private static readonly string\[\] TestingOnlySyncScopes = \[\];\n#endif\n'
                   r'    private static readonly string\[\] SyncScopes = \["inventory", "currencies", "achievements", "collectibles", "character", '
                   r'"quest_journal", "reputation", "shared_fates", "glamour_plates", \.\. TestingOnlySyncScopes\];\n', plugin)
assert scopes, 'SyncScopes must be the nine ordinary scopes plus TestingOnlySyncScopes, declared just before it'
assert plugin.count('TestingOnlySyncScopes') == 3
assert 'GcMissionsPolicy.Resource' in collector.split('if (selected.Contains(GcMissionsPolicy.Resource))', 1)[1].split('#endif', 1)[0]
assert gc.startswith(testing) and gc.rstrip().endswith('#endif')

# 2. On change: a kept capture queues the upload; the tick sends it after the character-refusal gate, like every dispatch.
assert gc.count('if (kept) QueueGcMissionsUpload();') == 1
assert 'nextGcMissionsUploadUtc = DateTime.UtcNow.AddMilliseconds(250);' in gc.split('private void QueueGcMissionsUpload()', 1)[1].split('}', 2)[0] + '}'
assert 'configuration.AutomaticSync && !string.IsNullOrWhiteSpace(configuration.DeviceToken)' in gc.split('private void QueueGcMissionsUpload()', 1)[1].split('\n    }', 1)[0]
tick = plugin.split('private void UpdateOwnedState()', 1)[1].split('private void QueueRetainerUpload(', 1)[0]
dispatch = tick.index('_ = SyncAutomaticallyAsync([GcMissionsPolicy.Resource]);')
assert tick.index('if (syncInFlight || characterRefusals.Waiting(now)) return;') < dispatch
assert tick.index('if (!ContactReady(SyncCategory.Retainer)) return;') < dispatch
assert 'nextGcMissionsUploadUtc = DateTime.MaxValue;\n            _ = SyncAutomaticallyAsync([GcMissionsPolicy.Resource]);' in tick
assert 'nextGcMissionsUploadUtc = DateTime.MaxValue;' in plugin.split('private void ClearTransientState()', 1)[1].split('\n    }\n', 1)[0]

# 3. A shape refusal is never retried: the gate runs before any other check and before the request; the refusal records
#    the revision and schedules no retry; transport failures keep the ordinary retry.
loop = plugin.split('foreach (var snapshot in preparedSnapshots) {', 1)[1].split('foreach (var events in captured.GilEvents.Chunk(200))', 1)[0]
gate = loop.index('!await GcMissionsUploadAllowedAsync(captured.Permit, semanticRevision, parks)')
assert gate < loop.index('await OrdinaryReadyAsync(') < loop.index('SnapshotRequest("/api/game-sync/sync"')
assert 'snapshot.ResourceType == GcMissionsPolicy.Resource && !await GcMissionsUploadAllowedAsync' in loop
assert loop[gate:].split('}', 1)[0].count('parked.Add(snapshot.ResourceType);\n                    continue;') == 1
allowed = gc.split('private Task<bool> GcMissionsUploadAllowedAsync(', 1)[1].split('\n    // ', 1)[0]
assert 'RequirePermit(permit);' in allowed and 'if (gcMissionsUploads.Allows(revision)) return true;' in allowed
assert 'parks[GcMissionsPolicy.Resource] = new(400, GcMissionsPolicy.RefusalCode, Waiting: false);' in allowed
failed = retries.split('retry.Failed(clock, revision, error);', 1)[1].split('RecordDiagnostic(', 1)[0]
assert ('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n'
        '            // 0.0.129.0: a GC missions shape refusal holds this payload for the session and schedules no retry.\n'
        '            if (resource == GcMissionsPolicy.Resource && GcMissionsPolicy.ShapeRefused(error.Status, error.Code)) gcMissionsUploads.Refuse(revision);\n'
        '            else\n#endif\n'
        '            ScheduleOrdinaryRetry(resource, retry.Remaining(clock, revision));\n') in failed
assert 'else if (resource == GcMissionsPolicy.Resource) nextGcMissionsUploadUtc = now.Add(wait);' in retries.split('private void ScheduleOrdinaryRetry(', 1)[1]

# 4. The Site's sync_status_v1 refuses a report with a section outside its list, so only those sections are sent.
site = ['inventory', 'currencies', 'achievements', 'collectibles', 'character', 'quest_journal', 'reputation', 'shared_fates',
        'glamour_plates', 'gil_ledger', 'retainer_ventures']
listed = re.findall(r'"(\w+)"', report.split('private static readonly HashSet<string> SiteStatusSections = new(StringComparer.Ordinal) {', 1)[1].split('};', 1)[0])
assert listed == site, listed
assert 'sections = statuses.Where(status => SiteStatusSections.Contains(status.Resource)).Select(status => new {' in report
assert 'if (sendSectionReport && sectionReport is not null && !SyncSectionReport.OnlyLocalSections(sectionReport))' in plugin

# 5. 0.0.129.0 (PP 12-12): the Timers popup's rows. They are read from the same values the dump just read (the addon is
#    live, framework thread, exact runtime only), kept through the store like an agent read and reported through their own
#    log gate, which every popup setup and every logout resets. The read is inside the dump's catch, so it never breaks the
#    window, and a refused layout is reported, never kept.
dump = local.split('private unsafe void Dump(AddonArgs args) {', 1)[1].split('\n    }\n', 1)[0]
assert 'TakePopup(count, values);' in dump, 'the dump must read the popup rows from its values'
assert dump.index('if (!client.IsLoggedIn || !Compatible()) return;') < dump.index('reportValues(count, tokens);') < dump.index('TakePopup(count, values);')
assert dump.index('TakePopup(count, values);') < dump.index('} catch (Exception error) when (error is not OutOfMemoryException) {')
assert local.count('TakePopup(') == 2 and local.count('GcTimersPopup.Read(') == 1
take = local.split('private void TakePopup(int count, GcAtkValue[] values) {', 1)[1].split('\n    }\n', 1)[0]
assert take.index('if (contentId == 0) return;') < take.index('read = GcTimersPopup.Read(count, values);')
assert 'read = GcMissionsRead.Failed(error) with { Popup = true };' in take
assert 'var kept = capture is not null && GcMissionsStore.Offer(contentId, capture);' in take
assert 'if (popupGate.Logs(GcMissionsWindow.Timers, GcMissionsMoment.Open, read, kept)) report(GcMissionsWindow.Timers, GcMissionsMoment.Open, read, kept);' in take
assert 'if (kind == AddonEvent.PostSetup) { logGate.Reset(); valuesGate.Reset(); popupGate.Reset(); }' in local
assert 'popupGate.Reset();' in local.split('private void OnLogout(int _, int __) {', 1)[1].split('\n    }\n', 1)[0]
assert 'read.Popup, read.Popup ? [.. slots.Select(slot => slot.ClassJobId ?? 0)] : null,' in gc

# 6. 0.0.129.1 (PP 12-12): turned-in supply and provisioning rows. The popup capture goes through the day's rows (GcMissionsDay),
#    whose file is in the plugin's own config folder; agent reads stay as they were.
assert 'var capture = day.Take(contentId, read, DateTime.UtcNow);' in take, 'the popup capture must carry the day rows'
assert local.count('day.Take(') == 1 and local.count('GcMissionsPolicy.Build(read, DateTime.UtcNow)') == 1, 'only the popup read goes through the day rows'
assert 'day = new GcMissionsDay(string.IsNullOrEmpty(configDirectory) ? null : Path.Combine(configDirectory, GcMissionsDay.FileName));' in local, 'the day file must be in the config folder'
assert 'ReportGcMissions, ReportGcAddon, ReportGcValues,\n            pluginInterface.GetPluginConfigDirectory());' in plugin, 'the plugin must pass its config folder'
assert 'internal const string FileName = "gc-missions-today.json";' in policy, 'the day file name'
assert 'File.Move(temporary, path, overwrite: true);' in policy and 'File.WriteAllBytes(temporary, buffer.ToArray());' in policy and 'File.WriteAllBytes(path' not in policy, 'the day file must be written by rename'
assert 'hqBonus = slot.Bonus, turnedIn = slot.TurnedIn,' in policy, 'the payload must send the star bonus as hqBonus (the Site contract) and turned in'
assert 'uint[] done = [.. supplyDone.Concat(provisioningDone).Select(slot => slot.ItemId)];' in gc and 'GcMissionSlot[] supplyDone = [.. (capture?.Supply ?? []).Where(slot => slot.TurnedIn == true)];' in gc \
    and 'GcMissionSlot[] provisioningDone = [.. (capture?.Provisioning ?? []).Where(slot => slot.TurnedIn == true)];' in gc, 'the sync log must name the turned-in rows of both sections'

# 7. 0.0.129.1 (PP 12-12): a gc_missions send Gillions answered is journaled: accepted after the commit, refused with the
#    Site's status and code (the section's park). A held payload sends nothing and writes nothing.
send = plugin.split('foreach (var snapshot in preparedSnapshots) {', 1)[1].split('foreach (var events in captured.GilEvents.Chunk(200)) {', 1)[0]
refused = send.split('if (!await OrdinaryResponseAcceptedAsync(response, captured.Permit, snapshot.ResourceType, semanticRevision, parks)) {', 1)[1].split('continue;', 1)[0]
assert 'if (snapshot.ResourceType == GcMissionsPolicy.Resource && parks.GetValueOrDefault(GcMissionsPolicy.Resource) is { Waiting: false } gcRefusal)' in refused \
    and 'JournalGcUpload(snapshot.PayloadUtf8, gcRefusal.HttpStatus, gcRefusal.Code)' in refused, 'a refused gc_missions send must be journaled with its status and code'
committed = send.split('await CommitAsync(captured.Permit, state => {', 1)[1].split('});', 1)[0]
assert 'if (snapshot.ResourceType == GcMissionsPolicy.Resource) JournalGcUpload(snapshot.PayloadUtf8, null, null);' in committed, 'an accepted gc_missions send must be journaled after the commit'
assert send.count('JournalGcUpload(') == 2, 'only the two answered outcomes are journaled'
assert 'read.Supply.Concat(read.Provisioning).Count(slot => slot.Bonus == true) is var starred and > 2' in gc \
    and '? $" Star bonus on {starred} rows (usually 2); sent as read." : "");' in gc, 'more than 2 star bonus rows must be named in the line'

print('GC missions upload wiring PASS: scope in both builds, on-change queue after the refusal gate, no retry of a shape refusal, '
      'Site status limited to its 11 sections, the Timers popup rows read inside the dump and kept like an agent read, '
      'the popup capture carrying the day rows from the config folder.')
