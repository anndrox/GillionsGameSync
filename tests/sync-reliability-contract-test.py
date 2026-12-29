"""Hunt sync hotfix wiring: lanes, clear paths, presence blips, log lines and journal custody.

Source boundaries only; behaviour is in SyncReliabilityTests and HuntRecoveryTests.
"""
from pathlib import Path
import re

r = Path(__file__).resolve().parents[1]
def read(name):
    return next((r / 'src').rglob(name), r / name).read_text(encoding='utf-8').replace('\r\n', '\n')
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

# 0.0.129.6: the Hunt lane holds the PREPARED sample for the PC clock, through PrepareHeld, and
# says so (HuntClockNotice). The 0.0.129.5 order (the hold on the newest read, before Prepare) must not come back.
split_tick = body(split, 'private bool TickHuntSplitHeld(', '\n    }\n')
assert 'observed => siteClock.Hold(observed, now), out var held);' in split_tick, 'TickHuntSplit holds through PrepareHeld'
assert 'if (held) { huntClock.Held(clock); return true; }' in split_tick, 'a held upload drives the clock notice'


def f1_wiring(split):
    """Only a clock hold keeps the 15 s count; past the clamp the notice is held (refused)."""
    tick = body(split, 'private bool TickHuntSplitHeld(', '\n    }\n')
    return ('    private void TickHuntSplit(DateTime now) {\n        if (!TickHuntSplitHeld(now)) huntClock.Released();\n    }' in split
            and tick.count('return true;') == 1 and 'return;' not in tick
            and 'huntClock.Update(ahead, HuntSplitEnabled, clock, HuntClockRefused)' in split
            and 'private bool HuntClockRefused => siteClock.TooFarAheadSeconds is not null;' in split
            and 'huntClock.LastSentUtc?.ToLocalTime(), HuntClockRefused) : null;' in split)


assert f1_wiring(split), 'clock notice wiring'
for label, before, after in [
        ('the count is never released', 'if (!TickHuntSplitHeld(now)) huntClock.Released();', 'TickHuntSplitHeld(now);'),
        ('a non-clock return counts as held', 'if (preparation is null) return false;', 'if (preparation is null) return true;'),
        ('past the clamp not passed to the notice', 'huntClock.Update(ahead, HuntSplitEnabled, clock, HuntClockRefused)', 'huntClock.Update(ahead, HuntSplitEnabled, clock)'),
        ('past the clamp not in the text', 'huntClock.LastSentUtc?.ToLocalTime(), HuntClockRefused) : null;', 'huntClock.LastSentUtc?.ToLocalTime()) : null;')]:
    assert split.count(before) == 1, label
    assert not f1_wiring(split.replace(before, after)), 'clock notice wiring mutant survived: ' + label
assert 'siteClock.Hold(sample' not in split and 'huntSplitUpload.Prepare(' not in split_tick, 'no hold on the newest read'
assert split_tick.index('PrepareHeld(') < split_tick.index('personalPacer.CanSend('), 'the pacer counts only a released upload'
assert 'huntClock.Sent(DateTime.UtcNow);' in split and 'huntClock.Clear();' in split
assert 'TickHuntClock(now, clock);' in reliability and 'JournalEvent.ClockHeld' in split
print('0.0.129.6 PASS: Hunt uploads hold the prepared sample and say when they wait for the PC clock.')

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

# A burst of actions becomes a ledger row each only when every balance in it is noted: an inventory event asks for it, and the
# next frame reads it inside the Gil ledger's own guard, never the event itself.
raw = body(plugin, 'private void OnInventoryChangedRaw(', '\n    }\n')
assert 'gilLedgerDirty = gilStepDue = true;' in raw and 'ReadGil' not in raw
note = '''        if (gilStepDue) {
            gilStepDue = false;
            Observe("Gil ledger", now, static (plugin, at) => plugin.gilBurst.Note(plugin.lastObservedGil, NativeInventoryCollector.ReadGil(), at));
        }
        if (now >= nextGilLedgerPollUtc || (gilLedgerDirty'''
assert plugin.count(note) == 1
# The messages since the last row are taken before the burst is cleared; they decide whether the one row names a cause and shows a
# number of pieces (#1615).
counted = '''        var separate = SeparateGilChanges(lastObservedGil.Value);
        var logsSinceRow = gilBurst.SinceLastRow(recentGilLedgerLogs); // before the burst is cleared
        lastObservedGil = currentGil;
        gilBurst.Clear(DateTime.UtcNow);
'''
assert plugin.count(counted) == 1 and plugin.count('GilLedgerCause.Single(delta, recent, recentChatSale, logsSinceRow);') == 1
assert 'GilLedgerCause.Classify(' not in plugin
# Each message that names a cause is also kept when it arrives (the market board's second one, 735, wasn't).
named = body(read('GilLedgerCause.cs'), 'internal static string? NamedKind(', '_ => null')
kept = body(plugin, 'message.LogMessageId is not (', ')')
assert (named_ids := {int(n) for n in re.findall(r'\b\d+\b', named)}) >= {734, 735} and named_ids <= (kept_ids := {int(n) for n in kept.split(' or ')})
# Entering or leaving a sanctuary (732, 733) is not kept: as the newest message it would hide a teleport's own.
assert not kept_ids & {732, 733}
# Testing only: the sync log counts the messages that came with a Gil change, once per flush and before the burst is cleared.
messages = '''        if (!gilLedgerDirty || DateTime.UtcNow < nextGilLedgerFlushUtc) return;
        gilLedgerDirty = false;
        var delta = currentGil.Value - lastObservedGil.Value;
#if GILLIONS_TEST_BUILD
        // Forgejo #1615: whether one teleport or one market purchase writes one message or two shows in the sync log only.
        if (gilBurst.MessageCounts(recentGilLedgerLogs) is { } counts)
            JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Gil, JournalEvent.GilNotes) { Route = new JournalGilNotes(counts.Changes, counts.Teleports, counts.Purchases) });
#endif
        var separate = '''
assert plugin.count(messages) == 1 and plugin.count('JournalEvent.GilNotes') == 1

# P3: a transport blip keeps the lease; acceptance clears only with an expired lease.
presence = body(plugin, 'private async Task SendRetainerPresenceAsync(', 'private void ClearRetainerServerAcceptance()')
catch = presence.split('} catch (Exception error) {', 1)[1]
assert 'var transportBlip = TransportRetryPolicy.IsNetwork(error);' in catch
assert 'if (!transportBlip) { permissionAuthority.Invalidate(TransportRetryPolicy.ServerError(error)); ReconcilePermissions(force: true); }' in catch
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
assert sorted(strings) == ['Carries', 'Character', 'Code', 'ErrorType', 'Feature', 'Id', 'Receipt'], strings
write = body(journal, 'internal static void Write(Utf8JsonWriter w, in JournalEntry e)', '\n    }\n')
assert 'SafeId(e.Id)' in write and 'SafeCode(e.Code)' in write and '"^[0-9a-f]{8}$"' in write
# Release B: a registry component name and an exception type name, each written only through its filter.
assert 'SafeFeature(e.Feature)' in write and 'SafeErrorType(e.ErrorType)' in write
assert 'e.Feature' not in write.replace('SafeFeature(e.Feature)', '') and 'e.ErrorType' not in write.replace('SafeErrorType(e.ErrorType)', '')
assert 'Message' not in write and 'ToString()' not in write.replace('ToString("', '')
assert 'GetPluginConfigDirectory()' in reliability and 'ExportSyncLog()' in ui
assert 'Journal.CharacterHash(configuration.SyncJournalSalt, activeRetainerCharacterContentId)' in reliability
print('Journal PASS: typed fields only, salted character hash, export from Advanced.')

END = '\n    }\n'

# Release A point 3 (plugin half): the dot reads a cached level each frame; text only on hover. 0.0.127 (design v9.1
# section 3): the header dot is page-header pill 1, on every page: its dot is the worse of the connection word's colour
# and HealthLevel, and the health tooltip is built only while pill 1 is hovered.
dot = body(ui, 'private void DrawPageHeader(', END)
assert 'int health=HasPairedSession ? (int)HealthLevel : 0;' in dot and 'int pill1Level=Math.Max(wordLevel,health);' in dot
assert dot.count('HealthTooltip()') == 1 and 'health.' not in dot
hover = dot.split('if(pill1.Hovered) {', 1)[1].split('if(pill2Hit.Hovered)', 1)[0]
assert 'HealthTooltip()' in hover
assert 'DrawPageHeader(page);' in ui and 'DrawHealthDot' not in ui and 'DrawBranding' not in ui
tick = body(reliability, 'private void TickReliability(DateTime now)', END)
assert 'healthLevel = (int)health.Level(contact, behind, clock, siteClock.TooFarAheadSeconds);' in tick
failed = body(reliability, 'private SyncFailureKind SyncFailed(', END)
assert 'health.Refused(category, (error as GillionsHttpException)?.ServerCode);' in failed and 'TransportRetryPolicy.FailureEvent(error)' in failed
assert 'health.Accepted(category);' in body(reliability, 'private void SyncSucceeded(', END)
assert 'ClearSyncHealth();' in body(plugin, 'private void FinishDisconnect(', END)
print('Health dot PASS: cached level per frame, tooltip built only on hover, refusals red, cleared on unlink.')

# Release A point 7: one self-check per session, after the first presence (again once contact returns).
assert 'ReportSelfCheck(true, null, (int)Stopwatch.GetElapsedTime(permissionRequestStarted).TotalMilliseconds);' in presence
# 0.0.129.4: the self-check after this presence's permissions, so its private Hunts/Submarines are real.
assert presence.index('var permissionsAccepted = ApplyPermissions(') < presence.index('ReportSelfCheck(true, null,')
# 0.0.129.4 (saddlebags #1349): an accepted inventory send writes its location names (Testing only, after the receipt).
accepted = plugin[plugin.index('state.LastPayloadHashes[snapshot.ResourceType] = snapshot.PayloadHash;'):plugin.index('submitted++;')]
inv = accepted[accepted.index('#if GILLIONS_TEST_BUILD\n                    // 0.0.129.4'):]
assert inv.index('JournalEvent.InventoryLocations') < inv.index('#endif')
assert 'snapshot.ResourceType == "inventory" && Journal.InventoryLocations(snapshot.PayloadUtf8)' in inv
assert 'carriedLocations' in journal and 'w.WriteStringValue(SafeLocationName(name))' in journal and 'names.Take(LocationsMax)' in journal
assert 'ReportSelfCheck(false, error, null);' in catch
assert 'loginJournalPending = true; selfCheckState = 0; }' in plugin
report = body(reliability, 'private void ReportSelfCheck(', END)
assert 'if (selfCheckState == 2 || selfCheckState == 1 && contactOk != true) return;' in report
assert 'log.Information("{Line}", facts.Line());' in report and 'JournalEvent.SelfCheck) { Check = facts }' in report
assert 'lastSelfCheck ?? SelfCheckNow(null, null, null)' in body(reliability, 'private void ExportSyncLog(', END)
facts = body(journal, 'internal sealed record SelfCheckFacts(', '\n}\n')
parameters = facts.split(') {', 1)[0]
assert re.findall(r'(string\??|string\[\]|\(string Name, bool On\)\[\]) (\w+)', parameters) == [
    ('string', 'Plugin'), ('string', 'Channel'), ('string?', 'Game'), ('string[]', 'Supported'), ('string?', 'Dalamud'), ('(string Name, bool On)[]', 'Private')]
print('Self-check PASS: once per session after the first presence; typed facts only; export header carries it.')

# Any Gillions JSON answer is contact; only no answer or a non-Gillions page is lost.
assert 'if (TransportRetryPolicy.SiteAnswer(error)) ContactProven(now);' in failed
assert 'ContactProven(now);' in body(reliability, 'private void SyncSucceeded(', END)
proven = body(reliability, 'private void ContactProven(long now)', END)
assert 'contact.Succeed(now)' in proven and 'ClearTransportWaits()' in proven
reader = read('SyncTransportPolicy.cs')
assert 'if (code == SiteRefusalPolicy.UpstreamUnavailable) siteJson = false;' in reader and reader.count('SiteAnswer = siteJson') == 2
assert 'SiteAnswer: true }) {' in reader  # only a Gillions 4xx parks a category
# Every switch to off drops pending counts; a lease lapse keeps them.
assert 'if (key == "personalHunts") DropHuntOutboxAtOff(identity);' in permissions
drop = body(reliability, 'private void DropHuntOutboxAtOff(string identity)', END)
assert 'identity.StartsWith("unavailable", StringComparison.Ordinal) || PersonalEnabled("hunt_bills")) return;' in drop
assert 'HuntSyncOutboxPolicy.ClearCharacter(' in drop and 'RequestConfigurationSave();' in drop
# Health condition: a category switched off by permission never colours the dot.
assert 'if (!PersonalEnabled(resource)) ForgetSyncCategory(' in permissions and 'if (key == "huntRoutingLocation" && !TravelEnabled) ForgetSyncCategory(SyncCategory.Travel);' in permissions
# P5 condition: acked counts are applied on the framework thread and saved through the ordered writer.
ack = body(reliability, 'private void HuntAcknowledged(', END)
assert 'RequestConfigurationSave()' in ack and 'Save()' not in ack.replace('RequestConfigurationSave()', '')
assert send.index('await framework.RunOnFrameworkThread(() => {', send.index('var receipt = await')) < send.index('HuntAcknowledged(uploadId')
assert split.index('await framework.RunOnFrameworkThread(() => {', split.index('Invalid Hunt receipt')) < split.index('HuntAcknowledged(uploadId')
# Every frame notices a local consent change, lease or no
# lease; the change ends the kept grant, forces the transition and drops pending hunt counts when off.
reconcile = body(permissions, 'private void ReconcilePermissions(bool force = false) {', 'foreach (var key in PermissionAuthority.Keys)')
assert reconcile.index('NoteLocalConsent();') < reconcile.index('if (!force && now < nextPermissionMaintenanceUtc) return;')
changed = body(permissions, 'private void LocalConsentChanged(string key, int consent) {', 'private void ReconcilePermission(')
assert 'permissionGranted.Remove(key);' in changed and 'permissionTransitions.Remove(key);' in changed and 'ClearHuntOutbox();' in changed
# 0.0.126.1 consent: under an explicit Site decision for Hunts, the box and the local flag are not consent and keep
# the floor; only Hunts, only an explicit decision, and before anything is removed. Legacy decisions keep the rule (T7b).
skip = '        if (key == "personalHunts" && permissionAuthority.KnownIdentity(key)?.StartsWith("explicit:", StringComparison.Ordinal) == true) return;'
assert changed.count(skip) == 1 and changed.index(skip) < changed.index('permissionGranted.Remove(key);')
assert 'NoteLocalConsent();' in body(plugin, 'private void SetPersonalSync(string resource, bool enabled) {', 'RequestConfigurationSave();')
# Slow uplink: "not current" never climbs the long schedule on either path.
assert 'huntSplitRetry.NotCurrent(clock);' in split and 'retryableRefusal' not in split
assert 'TransportRetryPolicy.NotCurrentWait(tries)' in body(reliability, 'private TimeSpan HuntRetryDelay(', 'private void LogHuntRetry(')
# Site SITE_BUSY: a Gillions 5xx/429 with Retry-After <= 60 s takes the short steps on both paths, ahead of the old schedules.
delay = body(reliability, 'private TimeSpan HuntRetryDelay(', 'private void LogHuntRetry(')
assert delay.index('if (TransportRetryPolicy.ShortServerWait(error)) {') < delay.index('} else if (kind is SyncFailureKind.Transport) {')
assert 'TransportRetryPolicy.ShortServerWaitDelay(huntFailures, serverWait)' in delay
resource = body(read('SyncTransportPolicy.cs'), 'internal void Failed(long now, object revision, Exception error, bool retryableRefusal = false) {', 'internal bool TransportWait')
assert resource.index('if (TransportRetryPolicy.ShortServerWait(error)) {') < resource.index('var existing = Math.Min(300_000, 5000L << Math.Min(failures, 6)) / 1000d;')
assert resource.index('refusedRevision = revision;') < resource.index('if (TransportRetryPolicy.ShortServerWait(error)) {')
# Nit: a hunt-map poll is contact only after its body validates.
poll = body(plugin, 'var commandClock = CommandResponseClock(response, permit, headerRoundTrip);', '#if GILLIONS_TEST_BUILD')
assert poll.index('if (!valid) {') < poll.rindex('SyncSucceeded(SyncCategory.HuntMap)')
# A re-sampled refusal journals "retry", never "dropped", and never colours the dot red.
failed = body(reliability, 'private SyncFailureKind SyncFailed(', 'private void SyncSucceeded(')
assert 'var dropped = TransportRetryPolicy.FailureEvent(error) == JournalEvent.Dropped;' in failed
assert 'if (dropped) health.Refused(' in failed and 'dropped ? JournalEvent.Dropped : JournalEvent.Retry' in failed
# 0.0.126.1 item 1: a valid item-link poll answer is contact and clears Item links behind, only after the
# status and the ok field are checked (the behaviour is replayed in tests/item-link-poll-test.py).
itempoll = body(plugin, 'private async Task PollItemLinkRequestsAsync() {', 'private void BackoffItemLinkPoll(')
assert itempoll.count('SyncSucceeded(SyncCategory.ItemLink)') == 1
assert itempoll.index('await EnsureSuccessfulResponse(pollResponse, permit.Cancellation);') < itempoll.index('if (response?.Ok != true) throw') < itempoll.index('SyncSucceeded(SyncCategory.ItemLink)') < itempoll.index('if (response.Request is null) return;')
assert 'await CommitAsync(permit, _ => { itemLinkBackoff.Clear(); SyncSucceeded(SyncCategory.ItemLink); });' in itempoll
print('Review fixes PASS: Gillions answers are contact; off drops pending counts; off categories stay green; acks save on the framework thread.')
