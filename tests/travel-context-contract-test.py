"""Testing-only travel custody/read/send boundaries, not live correctness proof."""
from pathlib import Path
import re
root=Path(__file__).resolve().parents[1]
source=(root/'src/Travel/TravelContextLocalView.cs').read_text(encoding='utf-8')
model=(root/'src/Travel/TravelContext.cs').read_text(encoding='utf-8')
plugin=(root/'src/Core/Plugin.cs').read_text(encoding='utf-8')
assert source.startswith('#if GILLIONS_TEST_BUILD')
assert model.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_TRAVEL_TESTS')
assert not re.search(r'SendAsync|HttpClient|UpdateAetheryteList\(|GetTeleportCost\(|Teleport\(|TeleportTo|FireCallback|ReceiveEvent|GetIpc|\.Refresh\(',source)
assert 'objects.LocalPlayer' in source and 'foreach (var' not in source.split('internal void Tick',1)[1].split('private void Unavailable',1)[0]
assert 'IAetheryteList' in source and not re.search(r'private .*IAetheryteList',source)
assert 'state.Begin(now)' in source and source.index('!NativeCompatibility.SupportsRuntime(NativeFamily.Travel,') < source.index('var character = player.ContentId')
assert 'client.MapIdChanged += Changed' in source and 'client.MapIdChanged -= Changed' in source
assert 'agent->AetheryteList != &telepo->TeleportList' in source and 'agent->AddonId != addon->Id' in source
assert 'agent->AetheryteCount != count' in source and 'IsAetheryteUnlocked' in source
assert 'value.IsSharedHouse || value.IsApartment' in source and 'value.Ward != 0 || value.Plot != 0' in source
assert 'map.Value.TerritoryType.RowId != territory' in source and 'MapUtil.WorldToMap' in source
assert 'data.GetExcelSheet' not in source.split('private void Draw()',1)[1]
assert 'TravelPolicy.Round(coordinates.X)' in source and 'Actual final charged cost UNSUPPORTED' in source
transport=(root/'src/Travel/TravelSync.cs').read_text(encoding='utf-8')
assert transport.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_TRAVEL_TESTS')
assert 'TravelObservation? latest;' in model and 'List<TravelObservation>' not in model
clear=model.split('internal void Clear()',1)[1].split('internal void Invalidate',1)[0]
assert 'nextReadUtc' not in clear
assert 'private void Logout' in source and 'state.Clear(); Reset();' in source
assert 'Math.Min(5,destinations.Length)' in source and 'label.Length>80' in source
assert 'PlaceName.Value.Name.ExtractText()' in source
assert 'public bool ShareHuntRoutingLocation { get; set; }' in plugin
assert 'plugin.travelLocal.Tick(at)' in plugin and 'travelLocal.Dispose()' in plugin
assert 'plugin.travelLocal.SetEnabled(plugin.TravelEnabled)' in (root/'src/Account/PluginPermissions.cs').read_text()
ui=(root/'src/Ui/PluginPublicUi.cs').read_text(encoding='utf-8')
assert 'configuration.ShareHuntRoutingLocation=' not in ui
assert 'travelLocal.Invalidated += ClearTravelPending' in plugin
reset = plugin.split('private void ResetSessionContext()', 1)[1].split('private void RefreshSessionContext()', 1)[0]
assert 'travelAccepted = false; travelBinding = "";' in reset and 'plugin.ClearTravelPending();' in reset and 'plugin.travelLocal.ClearSession();' in reset
assert 'personalHttp.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token)' in plugin
send=plugin.split('private async Task SendTravelAsync',1)[1].split('private bool PersonalEnabled',1)[0]
assert 'RequireDispatch(request, permit)' in send and '!TravelAdmitted()' in send and '!prepared.Fresh(SiteClock.UtcNow)' in send
assert 'X-Gillions-Personal-Resource' in send and 'X-Gillions-Personal-Capability' in send
assert 'status is not (200 or 201)' in send and 'ReadPersonalUploadFailureAsync' in send
# #1806: a location refused only for its time waits the short, growing steps; the line on the Hunts page says why.
assert 'retryableRefusal: LocationUploadPresentation.Passing(error)\n                        || error is GillionsHttpException { Status: 400, ServerCode: "INVALID_PERSONAL_BODY" });' in send.replace('\r\n','\n')
assert 'lastTravelUploadStatus = LocationUploadPresentation.Refusal(error);' in send
assert 'local.CurrentWorld.RowId' in source and 'CurrentWorldId = currentWorldId' in source
assert 'RequestConfigurationSave' not in send and 'RecordDiagnostic(' not in send
assert 'Save' not in transport and 'List<TravelPrepared>' not in transport and 'CancelAfter' in transport
assert 'AllowAutoRedirect = false' in (root/'src/Contributions/PartyFinderContributionCore.cs').read_text(encoding='utf-8')
config=plugin.split('public sealed partial class PluginConfiguration',1)[1]
assert not re.search(r'public .*Travel(Observation|Context|Destination)',config)
assert 'travel_context' not in (root/'src/Sync/PersonalSync.cs').read_text(encoding='utf-8')
assert re.search(r'Resources = \["hunt_bills", "submarine_personal"\]',(root/'src/Sync/PersonalSync.cs').read_text(encoding='utf-8'))
assert not re.search(r'WriteAllText|SavePluginConfig|\bFile\.|\blogger\b|\blog\.',source+model+transport)
print('Travel source boundaries PASS: separate gated HTTPS transport; no persisted travel/history/game requests/radar/private housing; other resources unchanged.')
