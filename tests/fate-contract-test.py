"""Read-only FATE source boundaries; no live-game or performance claim."""
from pathlib import Path
import re

root = Path(__file__).resolve().parents[1]
native = (root / 'src/Fates/FateLocalView.cs').read_text(encoding='utf-8')
model = (root / 'src/Fates/FateObservations.cs').read_text(encoding='utf-8')
transport = (root / 'src/Fates/FateTransport.cs').read_text(encoding='utf-8')
plugin = (root / 'src/Core/Plugin.cs').read_text(encoding='utf-8')
assert native.startswith('#if GILLIONS_TEST_BUILD')
assert model.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_FATE_TESTS')
assert transport.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_FATE_TESTS')
code = re.sub(r'//[^\n]*', '', native).replace('definition.Value.Name.ExtractText()', '').replace('.PlaceName.ValueNullable?.Name.ExtractText()', '')
assert not re.search(r'unsafe|->|\.Address|HomeWorld|LocalPlayer|ObjectTable|TimeRemaining|ExtractText|GetIpc|SendAsync|HttpClient|FireCallback|ReceiveEvent|WriteAll|SavePluginConfig', code)
assert 'private readonly IFateTable table;' in native
assert not re.search(r'private .*\bIFate\b', native)
assert 'player.CurrentWorld' in native and 'world.Value.IsPublic' in native
assert 'TerritoryUse.Overworld' in native and 'ContentFinderCondition.RowId!=0' in native
for flag in ['BetweenAreas','BetweenAreas51','LoggingOut','ReadyingVisitOtherWorld','WaitingToVisitOtherWorld','BoundByDuty','BoundByDuty56','BoundByDuty95']:
    assert f'ConditionFlag.{flag}' in native
for event, handler in [('Login','Invalidate'),('Logout','Logout'),('ZoneInit','Zone'),('TerritoryChanged','Changed'),('InstanceChanged','Changed'),('MapIdChanged','Changed')]:
    assert f'client.{event}+={handler}' in native and f'client.{event}-={handler}' in native
tick = native.split('internal void Tick',1)[1].split('internal string Diagnostic',1)[0]
assert tick.index('monotonic<nextRead') < tick.index('before=Context()') < tick.index('count=table.Length')
assert tick.index('!FatePolicy.Compatible(source)') < tick.index('count=table.Length')
assert 'bool collect = measuring && settled == before && settleEpoch == state.Epoch;' in tick
assert tick.index('if (!collect) return;') < tick.index('state.Observe(')
assert 'var after=Context()' in tick and 'epoch!=state.Epoch || count!=table.Length' in tick
assert 'count is <0 or >FatePolicy.MaximumRows' in tick and 'i<count' in tick
assert 'definition.Value.EurekaFate!=0' in tick
assert 'nextRead=' not in native.split('private void Invalidate()',1)[1].split('internal void ClearAuthorization',1)[0]
assert 'nextRead=' not in native.split('private void ResetMeasurements()',1)[1].split('private void Draw()',1)[0]
assert 'Start local measurement session' not in native and 'Stop local measurement session' not in native
assert 'internal void SetAuthorized(bool authorized)' in native and 'state.ForgetObservations()' in native
assert 'fateLocal.SetAuthorized(HasPairedSession' in plugin
assert 'else if(fateLocal.ContextReady && fateSender.Take' in plugin
assert '&& fateLocal.ContextReady && FatePolicy.Compatible(source)' not in plugin
assert 'measuring=true' not in native.split('internal FateLocalView',1)[1].split('private string GameVersion',1)[0]
assert 'fateLocal.Tick(now)' in plugin and 'fateLocal.Dispose()' in plugin and 'plugin.fateLocal.ClearAuthorization()' in plugin
config = plugin.split('public sealed partial class PluginConfiguration',1)[1]
assert not re.search(r'public .*Fate(Observation|Prepared|Admission)',config)
# #1479: SkipHuntFateTargets is a Hunt route preference (it leaves FATE-linked bill targets out of the
# route); it reads no FATE, and only the hunt route report names it. Any other FATE-named setting still fails here.
assert set(re.findall(r'public bool (\w*Fate\w*)',config)) == {'TrackedFateAlerts', 'TrackedFateAlertSound', 'SkipHuntFateTargets'}
assert not re.search(r'SendAsync|new HttpClient',native)
assert not re.search(r'new FateAdmission|FateTransportPolicy.Request',native)
sender = (root / 'src/Fates/FateSenderState.cs').read_text(encoding='utf-8')
discovery = (root / 'src/Fates/FateDiscovery.cs').read_text(encoding='utf-8')
assert 'plugin.TickFateSender(at)' in plugin and 'fateSender.Dispose()' in plugin
assert 'SyncRequestMode.Manual' in plugin.split('private void TickFateSender',1)[1].split('private MarketContributionSession',1)[0]
assert 'personalHttp.SendAsync' in plugin.split('private async Task<HttpResponseMessage> DispatchFateAsync',1)[1].split('private async Task DiscoverFateAsync',1)[0]
assert 'clock+10000' in sender and 'clock+5000' in sender
assert 'batch.OldestObservation<=consentAfter' in sender
discovery_caller = plugin.split('private async Task DiscoverFateAsync',1)[1].split('private async Task ContributeFateAsync',1)[0]
assert discovery_caller.index('serverDelay=response.Headers.RetryAfter') < discovery_caller.index('SyncResponsePolicy.ReadAsync')
assert 'FateRequestCurrent(permit,binding,epoch,deadline.Token)' not in discovery_caller
assert 'FateRequestCurrent(permit,binding,epoch,feature)' in discovery_caller
assert 'DiscoveryFailed(Environment.TickCount64,serverDelay)' in discovery_caller
contribute_caller = plugin.split('private async Task ContributeFateAsync',1)[1].split('private MarketContributionSession',1)[0]
assert 'FateTransportPolicy.Response(responseStatus,receipt,code:code)' in contribute_caller
assert 'FateTransportPolicy.Response(responseStatus,false,FateTransportPolicy.TransportFailure(error))' in contribute_caller
assert 'inFlightId!=batch.BatchId' in sender and 'if(grant is not null) discoveryFailures=0' in sender
assert not re.search(r'WriteAll|SavePluginConfig|File\.|IPlayerState|IObjectTable|IFateTable',sender+discovery)
assert 'body=(byte[])bytes.Clone()' in model and 'internal byte[] CopyBody()' in model
assert 'timedOccurrences.Count < 128' in model and 'costs.Count == 240' in model
assert not re.search(r'WriteAll|SavePluginConfig|File\.',model+transport)
# #1884: the sync log gets one line for each FATE upload and each location upload Gillions accepted, and for no other: after
# the receipt is checked, with a count and nothing else of what was sent.
FATE_LINE = 'JournalAdd(Journal.Upload(SiteClock.UtcNow,SyncCategory.Fate,accepted));'
TRAVEL_LINE = 'JournalAdd(Journal.Upload(SiteClock.UtcNow, SyncCategory.Travel, 1));'
JOURNAL_UPLOAD = ('internal static JournalEntry Upload(DateTime now, SyncCategory category, int count) => '
                  'new(now, category, JournalEvent.Acked) { Queue = Math.Max(0, count) };')


def upload_lines(text, journal):
    fate = text.split('private async Task ContributeFateAsync', 1)[1].split('private MarketContributionSession', 1)[0]
    counted = ('            if(receipt) {\n                using var r=JsonDocument.Parse(text); accepted=r.RootElement.GetProperty("acceptedCount").GetInt32();\n'
               '                ' + FATE_LINE + '\n            }\n')
    receipt = '                throw new InvalidOperationException("Invalid travel receipt.");\n            ' + TRAVEL_LINE + '\n'
    return (counted in fate and receipt in text and text.count('Journal.Upload(') == 2 and journal.count(JOURNAL_UPLOAD) == 1)


journal_source = (root / 'src/Sync/SyncJournal.cs').read_text(encoding='utf-8')
assert upload_lines(plugin, journal_source)
for before, after in [(FATE_LINE, ''), (TRAVEL_LINE, ''), ('SyncCategory.Fate,accepted', 'SyncCategory.Fate,batch.BatchId'),
                      ('            if(receipt) {\n', '            {\n'),
                      ('                throw new InvalidOperationException("Invalid travel receipt.");\n            ' + TRAVEL_LINE,
                       '                { ' + TRAVEL_LINE + ' throw new InvalidOperationException("Invalid travel receipt."); }')]:
    assert plugin.count(before) == 1 and not upload_lines(plugin.replace(before, after), journal_source), 'fault not caught: ' + before
assert not upload_lines(plugin, journal_source.replace('Queue = Math.Max(0, count) }', 'Queue = Math.Max(0, count), Character = "x" }'))
print('FATE source boundaries PASS: typed public API; independent bounded reads; lifecycle invalidation; RAM-only sender; exact Site policy; no Stable or sender setting expansion.')
