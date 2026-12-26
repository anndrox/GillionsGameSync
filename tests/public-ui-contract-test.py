"""Public presentation/lifecycle boundaries; not live UI or consent proof."""
from pathlib import Path
import re
root=Path(__file__).resolve().parents[1]
ui=(root/'src/Ui/PluginPublicUi.cs').read_text(encoding='utf-8')
windows=(root/'src/Ui/PublicGameSyncUi.cs').read_text(encoding='utf-8')
plugin=(root/'src/Core/Plugin.cs').read_text(encoding='utf-8')
hunt=(root/'src/Hunts/HuntBillLocalView.cs').read_text(encoding='utf-8')
main=ui.split('private void DrawMainPublic()',1)[1].split('private void DrawPairingPublic()',1)[0]
draw=ui.split('private void DrawHuntProgress()',1)[1]
assert 'BeginTabBar' not in main and 'BeginTabItem' not in main
# 0.0.127 (design v9.1 section 3): one Gillions window with a page nav replaces Main and the Settings tabs.
assert 'BeginTabBar' not in ui and 'BeginTabItem' not in ui and all('NavItem(GillionsPage.'+page+',active);' in ui for page in ['Hunts','Status','Settings','Support'])
assert all(s in windows for s in ['WindowSystem','ImGuiCond.FirstUseEver','NoFocusOnAppearing','NoNavFocus','NoNavInputs','RespectCloseHotkey=false'])
assert 'DisableFadeInFadeOut=true' in windows and 'override void OnClose' not in windows
assert 'AlwaysAutoResize' not in windows
assert 'drawHunts,new(300,180),new(220,60)' in windows
assert 'drawMain,new(600,460),new(520,340)' in windows
assert 'drawSettings' not in windows
assert 'drawPairing,new(460,520),new(400,300)' in windows
assert 'MinimumSize=minimum' in windows and 'Size=size;' in windows
assert 'Reconnect requests new authorization; saved history is not erased.' in ui
assert 'NoSavedSettings' not in windows and 'NoResize' not in windows and 'NoScrollbar' not in windows
assert 'hunts.Flags = locked() ? hunts.Flags | ImGuiWindowFlags.NoMove' in windows
assert 'huntWindow.Observe(requestedOpen,hunts.IsOpen' in windows
assert not re.search(r'SetNextWindowPos|SetWindowFocus|SetNextWindowFocus|SetKeyboardFocus',windows+ui)
assert not re.search(r'MapLink|OpenMap|SyncAsync|GetExcelSheet|PlayerState|ContentId|ReadLocal|Request\(',draw)
# 0.0.127 (design v9.1 section 7), the new boundary, recorded deliberately: an overlay row click opens the map, but only
# through QueueUiAction (ClickHuntRow, defined before the overlay draw), never from the draw itself.
assert draw.count('QueueUiAction(()=>ClickHuntRow(target,map,name,fateId));') == 1
click=ui.replace('\r\n','\n').split('private void ClickHuntRow(',1)[1].split('\n    }\n',1)[0]
assert ui.index('private void ClickHuntRow(') < ui.index('private void DrawHuntProgress()')
assert not re.search(r'MapLink|OpenMap',click) and 'ClickHuntTarget(targetId,mapId,name,fateId);' in click
assert 'configuration.ShowHuntProgress=show' in ui and 'configuration.LockHuntProgressPosition=locked' in ui
assert not re.search(r'configuration\.(Contribute|Enable.*Contribution|SyncPersonal|ShareHuntRouting|AutomaticallyShowHuntMap)\w*\s*=',ui)
assert 'PrivacyUrl' in ui and '+"/gillions-sync"' in ui
assert 'publicUi.ShowPage(GillionsPage.Settings)' in plugin and 'publicUi.ShowPairing()' in ui
assert 'PublicConnectionPresentation.PairingUrl(uiServerAddress)' in ui and '"Next pairing destination"' in ui
assert 'Use default pairing destination' in ui and 'DrawActionFeedback(pairing:true)' in ui
assert 'PublicConnectionPresentation.PairingOrigin(uiServerAddress); uiPairingCode' in plugin
fate_view=(root/'src/Fates/FateLocalView.cs').read_text()
assert 'PRIVATE FATE Testing diagnostics' in fate_view and 'reveal your presence' in fate_view
assert 'Copy PRIVATE FATE diagnostics' in fate_view
assert 'private void DrawDiagnostics' not in plugin
assert 'uiState.Model.Warning' in main
progress=hunt.split('private void PublishProgress(',1)[1].split('#if GILLIONS_TEST_BUILD\n    private void Draw()',1)[0]
assert 'store.Characters' not in progress and 'policy.Prepare' not in progress
assert 'bool complete = false' in progress # item coverage does not prove current order/reset
assert 'No current Hunt targets could be verified from this read. Bill state is unknown.' in progress
assert 'target.MapId > 0' in progress and 'target.PlaceNameId > 0' in progress
# 0.0.126 (lost kills): reads also continue while kills are held in memory under an explicit ON decision whose lease
# has lapsed (HuntBills.cs HoldAdmitted); nothing is read without retention, that decision, or the progress view.
assert 'ReadEnabled => policy.RetentionEnabled || policy.HoldAdmitted || ProgressRequested' in hunt
page=(root/'src/Hunts/PluginHuntsPage.cs').read_text(encoding='utf-8').replace('\r\n','\n')
hunts_tab = page.split('private void DrawHuntsPage() {', 1)[1].split('\n    }\n', 1)[0]
assert 'fateLocal.RequestHunts();' in hunts_tab and 'RequestWatchedFateMarkers();' in hunts_tab
assert 'Volatile.Write(ref huntTabRequestedUntil, Environment.TickCount64 + 1000)' in hunts_tab
assert re.search(r'huntLocal\.ProgressRequested = configuration\.ShowHuntProgress\s*\|\| Environment\.TickCount64 < Volatile\.Read\(ref huntTabRequestedUntil\)', plugin)
assert 'CoveragePayload(string key, DateTime now) => policy.RetentionEnabled' in hunt
assert plugin.count('fateLocal.Tick(now)')==1 and plugin.count('plugin.TickFateSender(at)')==1
permission=(root/'src/Account/PluginPermissions.cs').read_text()
apply=permission.split('private bool ApplyPermissions(',1)[1].split('private void ReconcilePermissions(',1)[0]
assert apply.index('ReconcilePermissions(force: true)') < apply.index('permissionAuthority.Apply(')
assert apply.count('ReconcilePermissions(force: true)') == 2
assert 'PersonalSyncPolicy.Withdraw(configuration.PersonalSync, owner, resource)' in permission
assert 'RecordContributionDenial("partyFinderContribution", enrollmentGeneration, authorizationGeneration,' in plugin
assert 'RecordContributionDenial("marketContribution", generation, authorization,' in plugin
assert 'FATE_POLICY_OFF' not in ui and 'PublicHealth.FateState(' in ui
assert 'ImGui.TextUnformatted("Data provided by"); ImGui.SameLine();' in ui
assert 'if(ImGui.SmallButton("xivpf.com")) Util.OpenLink("https://xivpf.com")' in ui
assert 'ImGui.Button("Data provided by xivpf.com")' not in ui
assert 'commands.AddHandler("/gillionsfates",new CommandInfo((_,_)=>Show())' in (root/'src/Fates/FateLocalView.cs').read_text()
print('Public UI/source boundaries PASS: local presentation, one existing reader/lifecycle, safe support, no hidden policy expansion or game writes.')
