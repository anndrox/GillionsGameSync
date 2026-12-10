"""Testing 0.0.129.0 (PP 12-10): the gc_missions upload wiring; no network or player state.

The policy (payload, Site intake rules, the shape refusal and the upload gate) is proven in
tests/GillionsGameSync.GcMissionsTests and the section report in tests/GillionsGameSync.ItemLinkTests. This checks the
wiring in the Plugin sources those fixtures cannot reach.
"""
from pathlib import Path
import re

r = Path(__file__).resolve().parents[1]
def read(name): return (r / name).read_text(encoding='utf-8').replace('\r\n', '\n')
plugin, retries, gc, report, collector = read('Plugin.cs'), read('PluginUploadRetries.cs'), read('PluginGcMissions.cs'), read('SyncSectionReport.cs'), read('DirectGameSnapshotCollector.cs')

# 1. Testing only: the scope is appended to SyncScopes in the Testing build, and the Stable/Public list is unchanged.
testing = '#if GILLIONS_TEST_BUILD\n'
scopes = re.search(r'#if GILLIONS_TEST_BUILD\n(?:    //[^\n]*\n)*    private static readonly string\[\] TestingOnlySyncScopes = \[GcMissionsPolicy\.Resource\];\n'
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
assert ('#if GILLIONS_TEST_BUILD\n'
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

print('GC missions upload wiring PASS: Testing-only scope, on-change queue after the refusal gate, no retry of a shape refusal, '
      'Site status limited to its 11 sections.')
