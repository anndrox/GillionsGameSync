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
assert 'drawPairing,new(460,520),new(400,300),OpensAt.CenterFirstTime);' in windows
assert 'MinimumSize=minimum' in windows and 'Size=size;' in windows
assert 'Reconnect requests new authorization; saved history is not erased.' in ui
assert 'NoSavedSettings' not in windows and 'NoResize' not in windows and 'NoScrollbar' not in windows
assert 'hunts.Flags = locked() ? hunts.Flags | ImGuiWindowFlags.NoMove' in windows
assert 'huntWindow.Observe(requestedOpen,hunts.IsOpen' in windows
assert not re.search(r'SetWindowFocus|SetNextWindowFocus|SetKeyboardFocus',windows+ui)
# #1666: a place is set only as a window opens: the update window every time, the main and the welcome window
# without a saved place.
assert 'SetNextWindowPos' not in ui and 'SetWindowPos' not in ui
assert windows.count('SetNextWindowPos')==1 and windows.count('SetWindowPos')==1
opening=windows.replace('\r\n','\n').split('public override void PreDraw() {\n',1)[1]
assert opening.lstrip().startswith('if(!placing) return;\n            placing=false;')
assert 'opensAt==OpensAt.CenterEveryTime ? ImGuiCond.Always : ImGuiCond.FirstUseEver,new Vector2(0.5f,0.5f)' in opening
assert windows.count(',OpensAt.CenterFirstTime);')==2 and windows.count(',OpensAt.CenterEveryTime);')==1
assert not re.search(r'MapLink|OpenMap|SyncAsync|GetExcelSheet|PlayerState|ContentId|ReadLocal|Request\(',draw)
# 0.0.127 (design v9.1 section 7), the new boundary, recorded deliberately: an overlay row click opens the map, but only
# through QueueUiAction (ClickHuntRow, defined before the overlay draw), never from the draw itself.
assert draw.count('QueueUiAction(()=>ClickHuntRow(target,map,name,fateId));') == 1
click=ui.replace('\r\n','\n').split('private void ClickHuntRow(',1)[1].split('\n    }\n',1)[0]
assert ui.index('private void ClickHuntRow(') < ui.index('private void DrawHuntProgress()')
assert not re.search(r'MapLink|OpenMap',click) and 'ClickHuntTarget(targetId,mapId,name,fateId);' in click
# #1668 (owner 12-24): Settings holds only what concerns privacy: Skip FATE targets, Map flags, FATE alerts (Off, On, On with
# sound) and Sonar. The overlay button is on the Hunts page; the overlay's lock icon keeps Lock position; alerts go to Echo.
settings=ui.replace('\r\n','\n').split('    private void DrawSettingsPage() {',1)[1].split('    // ---- Support page',1)[0]
assert re.findall(r'ImGui\.Checkbox\(([^,]+),',settings)==['"Skip FATE targets"','MapFlagPolicy.Label','"Use Sonar\'s chat messages"']
assert settings.count('ImGui.RadioButton(SettingsChoices.AlertLabels[choice], alerts == choice)')==1
# The menu's gold rule is drawn below both lines of text beside the coin, so it never crosses the version.
nav=ui.replace('\r\n','\n').split('float coin=28*s;',1)[1].split('NavItem(GillionsPage.Hunts,active);',1)[0]
assert 'ImGui.SetCursorScreenPos(start);\n        ImGui.Dummy(new Vector2(coin,Math.Max(coin,2*ImGui.GetTextLineHeight())+3*s));\n        var rule=ImGui.GetCursorScreenPos();' in nav
assert '(configuration.TrackedFateAlerts, configuration.TrackedFateAlertSound) = SettingsChoices.FateAlerts(picked, configuration.TrackedFateAlertSound);' in settings
assert not re.search(r'ShowHuntProgress|LockHuntProgressPosition|TrackedFateChatTab|ImGui\.Combo|Alert sound|Chat channel|Hunt overlay|Show overlay',settings)
assert 'Asks Gillions every few seconds for places you picked there, and tells it when one has arrived.' in settings
assert "Asks Gillions about every 30 seconds which FATEs you watch and which of them are up. The Hunts page asks this too while it's open." in settings
assert "Reads Sonar's chat messages and can tell Gillions that a hunt target is up, without sending the messages." in settings
button=ui.replace('\r\n','\n').split('    private void DrawHuntOverlayButton() {',1)[1].split('\n    }\n',1)[0]
press=ui.replace('\r\n','\n').split('    private void PressHuntOverlayButton(SettingsChoices.Overlay state, string label) {',1)[1].split('\n    }\n',1)[0]
assert 'SettingsChoices.OverlayState(configuration.ShowHuntProgress, huntProgress.Suppressed)' in button
assert 'string? line = SettingsChoices.OverlayLine(state);' in button and 'ImGui.TextUnformatted(line);' in button
assert 'string[] buttons = SettingsChoices.OverlayButtons(state);' in button and 'if (!ImGui.Button(label)) continue;' in button
assert 'QueueUiAction(() => PressHuntOverlayButton(state, label));' in button
assert 'internal bool Suppressed => suppressed;' in (root/'src/Ui/PublicExperience.cs').read_text(encoding='utf-8')
assert 'if (show && state == SettingsChoices.Overlay.Off) {\n            configuration.ShowHuntProgress = true; huntOverlayOpenPending = true; RequestConfigurationSave();' in press
assert '} else if (show) {\n            huntProgress.Open();' in press
assert '} else {\n            configuration.ShowHuntProgress = false; RequestConfigurationSave();' in press
assert 'NoteHuntOverlayChoice(show);' in press
assert 'if (plugin.huntOverlayOpenPending) { plugin.huntOverlayOpenPending = false; if (show) plugin.huntProgress.Open(); }' in plugin
assert plugin.index('plugin.huntProgress.Update(show,') < plugin.index('if (plugin.huntOverlayOpenPending)')
assert 'configuration.LockHuntProgressPosition = !configuration.LockHuntProgressPosition' in plugin
assert 'if (configuration.TrackedFateChatTab != SettingsChoices.EchoChatTab) {' in plugin
targets=(root/'src/Hunts/PluginHuntsPage.cs').read_text(encoding='utf-8').replace('\r\n','\n')
assert 'Section("Targets", summary, tooltip: tip);\n        DrawHuntOverlayButton();\n        if (!known' in targets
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
