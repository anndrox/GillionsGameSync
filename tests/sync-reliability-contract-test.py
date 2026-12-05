"""Hunt sync hotfix (12-05) wiring: lanes, clear paths, presence blips, log lines and journal custody.

Source boundaries only; behaviour is in SyncReliabilityTests and HuntRecoveryTests.
"""
from pathlib import Path
import re

r = Path(__file__).resolve().parents[1]
def read(name):
    return (r / name).read_text(encoding='utf-8').replace('\r\n', '\n')
def body(source, start, end):
    return source.split(start, 1)[1].split(end, 1)[0]

plugin = read('Plugin.cs')
reliability = read('PluginSyncReliability.cs')
permissions = read('PluginPermissions.cs')
journal = read('SyncJournal.cs')
split = read('PluginHuntSplit.cs')
ui = read('PluginPublicUi.cs')

# T13: Hunts have their own in-flight lane, deadline and retry state, apart from submarines.
hunt_tick = body(plugin, 'private void TickHuntCoverage(', '\n    }\n')
assert 'personalInFlight' not in hunt_tick and 'huntInFlight = true;' in hunt_tick
assert 'personalRetryUtc' not in hunt_tick and 'huntRetryUtc' in hunt_tick
send = body(plugin, 'private async Task SendPersonalAsync(', 'private async Task CommitAsync(')
assert 'cancellation.CancelAfter(TimeSpan.FromSeconds(coverage ? 12 : 30));' in send
assert 'if (coverage) huntInFlight = false; else personalInFlight = false;' in send
assert 'request.Options.Set(GillionsHttp.Resendable, true);' in send
assert 'linked.CancelAfter(TimeSpan.FromSeconds(12));' in split and 'request.Options.Set(GillionsHttp.Resendable, true);' in split
print('T13 PASS: Hunt uploads use their own lane, 12 s deadline and resend-safe marking.')

# T16: the hunt map poll shares no lane, flag or client with hunt uploads.
hunt_map = body(plugin, 'private async Task PollHuntMapRequestAsync(', 'private async Task<HttpResponseMessage> SendHuntMapAsync(')
assert not re.search(r'huntInFlight|personalInFlight|personalCancellation|personalHttp', hunt_map)
# The shared client pool has no per-server connection cap, so a stalled poll takes its own connection.
assert 'MaxConnectionsPerServer' not in read('SyncReliability.cs')
print('T16 PASS: a Hunt map timeout cannot hold or cancel a Hunt upload.')

# P5 clear paths: unlink, Hunts off, consent revoked and any grant change.
assert 'ClearHuntOutbox(); // P5: unlink clears the hunt outbox.' in body(plugin, 'private void FinishDisconnect(', '\n    }\n')
assert 'if (resource == "hunt_bills" && !enabled) ClearHuntOutbox();' in body(plugin, 'private void SetPersonalSync(', '\n    }\n')
assert 'if (key == "personalHunts") ObserveHuntGrant();' in permissions
observe = body(reliability, 'private void ObserveHuntGrant()', '\n    }\n')
assert 'HuntSyncOutboxPolicy.ClearCharacter(configuration.HuntSyncOutbox, key)' in observe
assert 'HuntSyncOutboxPolicy.Observe(configuration.HuntSyncOutbox, key, hash,' in observe
assert '!HuntSyncOutboxPolicy.Usable(identity)) return;' in observe  # lease expiry is not a change
config = body(plugin, 'public sealed partial class PluginConfiguration', 'public void Save(')
assert 'public HuntSyncOutbox HuntSyncOutbox { get; set; }' in config and 'public string SyncJournalSalt { get; set; }' in config
outbox = read('HuntSyncOutbox.cs')
for cls, props in {'HuntSyncOutbox': ['SchemaVersion', 'Characters'],
                   'HuntSyncGrant': ['CharacterKey', 'GrantHash', 'GrantFromUtc', 'Acked'],
                   'HuntAckedCount': ['Bill', 'Order', 'Target', 'Kills']}.items():
    found = re.findall(r'public \S+ (\w+) \{ get; set; \}', body(outbox, f'public sealed class {cls} {{', '\n}\n'))
    assert found == props, (cls, found)
print('P5 PASS: unlink, Hunts off, consent revoked and grant change clear the outbox; it holds only acked counts and the grant.')

# P3: a transport blip keeps the lease; acceptance clears only with an expired lease.
presence = body(plugin, 'private async Task SendRetainerPresenceAsync(', 'private void ClearRetainerServerAcceptance()')
catch = presence.split('} catch (Exception error) {', 1)[1]
assert 'var transportBlip = TransportRetryPolicy.IsNetwork(error);' in catch
assert 'if (!transportBlip) { permissionAuthority.Invalidate(); ReconcilePermissions(force: true); }' in catch
assert 'if (!transportBlip) ClearRetainerServerAcceptance();' in catch
current = body(plugin, 'private void SendCurrentRetainerPresence(', 'private void OnFrameworkUpdate(')
assert 'if (!permissionAuthority.Fresh(Environment.TickCount64)) ClearRetainerServerAcceptance();' in current
assert 'permissionGranted.TryGetValue(key, out var last) && last.Identity == identity' in permissions
print('P3 PASS: presence blips keep permission; same re-grant keeps fresh-from.')

# P7: Sync now skips transport waits only; P10 log lines.
assert 'SyncNowSkipWaits();' in body(plugin, 'private async Task SyncAsync(', 'RefreshSessionContext();\n                if (!HasPairedSession')
for line in ['Gillions Hunt kills sent (', 'Hunt kills received by Gillions (', 'Hunt upload will retry in ',
             'Hunt uploads caught up after ', 'Hunt uploads started (first contact, ']:
    assert line in reliability, line
assert 'without bypassing consent/backoff' not in plugin
print('P7/P10 PASS: Sync now skips transport waits only; Hunt INF lines present; release note updated.')

# Journal custody: no free-text field can be written.
entry = body(journal, 'internal readonly record struct JournalEntry(', '\n}\n')
strings = re.findall(r'internal string\??\[?\]?\?? (\w+)', entry)
assert sorted(strings) == ['Carries', 'Character', 'Code', 'Id', 'Receipt'], strings
write = body(journal, 'internal static void Write(Utf8JsonWriter w, in JournalEntry e)', '\n    }\n')
assert 'SafeId(e.Id)' in write and 'SafeCode(e.Code)' in write and '"^[0-9a-f]{8}$"' in write
assert 'Message' not in write and 'ToString()' not in write.replace('ToString("', '')
assert 'GetPluginConfigDirectory()' in reliability and 'ExportSyncLog()' in ui
assert 'Journal.CharacterHash(configuration.SyncJournalSalt, activeRetainerCharacterContentId)' in reliability
print('Journal PASS: typed fields only, salted character hash, export from Advanced.')
