"""Channel isolation/source correspondence; no network or player state."""
from hashlib import sha256
from pathlib import Path
import re
import subprocess

r=Path(__file__).resolve().parents[1]
public='43a86941f8f8e60c583c961b1502345df76c7e64'
# PublicHealth is covered by the owner-directed status correction and its own tests.
def outside_status(text):
    head, rest = text.split('internal sealed record PublicHealth(', 1)
    return head + rest.split('\n}\n', 1)[1]

def hunt_progress_state(text):
    declaration = 'internal sealed class HuntProgressState {'
    assert text.count(declaration) == 1
    start = text.index(declaration)
    end = text.index('\n}\n', start) + len('\n}\n')
    return text[start:end]
experience=(r/'src/Ui/PublicExperience.cs').read_bytes().replace(b'\r\n',b'\n').decode('utf-8')
accepted=subprocess.check_output(['git','show',public+':PublicExperience.cs'],cwd=r).replace(b'\r\n',b'\n').decode('utf-8')
# Require review for any further change to the LF-normalized class text.
# Only substitute the frozen baseline after verifying the approved replacement.
reviewed_hunt_state = hunt_progress_state(experience)
# #1668 r3 (PC review 12-26, Plugin lane read the class difference c03b60d9 to 026b56b6): the only change is a read-only
# getter, internal bool Suppressed => suppressed, with its comment; the Hunts page reads it to say the overlay is
# closed until the next zone. No field, state change or behaviour in the class changes.
assert sha256(reviewed_hunt_state.encode('utf-8')).hexdigest() == (
    '026b56b6c85d5a13780d7eb3da111184360f853cd43c0bb96c728860a509c630'
), 'HuntProgressState changed; review the exact class and update its pin.'
experience = experience.replace(reviewed_hunt_state, hunt_progress_state(accepted), 1)
# The existing bill NPC identifier is carried only in the local display model.
npc_name_id = '    internal uint NpcNameId { get; init; }\n'
assert experience.count(npc_name_id) == 1
experience = experience.replace(npc_name_id, '')
# 0.0.127 (design v9.1 sections 2 and 7): the overlay's row model gains the target behind each row, one row per target
# (HuntProgressMerge) and the hold-still rule (HuntRowHold). Presentation only: reverse exactly these two additions.
row_target = experience[experience.index('    // 0.0.127 (design v9.1 section 2): the target behind the row'):experience.index('    internal string Bills { get; init; } = "";\n') + len('    internal string Bills { get; init; } = "";\n')]
assert experience.count(row_target) == 1 and row_target.count('\n') == 7
experience = experience.replace(row_target, '')
row_merge = experience[experience.index('\n// 0.0.127 (design v9.1 sections 2 and 7): one overlay row per target.'):experience.index('internal sealed record HuntProgressSnapshot(')]
assert experience.count(row_merge) == 1 and 'internal sealed class HuntRowHold<T> where T : class {' in row_merge and 'internal static class HuntProgressMerge {' in row_merge
experience = experience.replace(row_merge, '')
# Owner-approved with the per-list Collections send (Partner, 2026-11-17): the window also shows the Sync now results
# that name sections ("not ready", "paused"), in the exact shape SyncSectionReport.Message builds. Only that one switch arm
# differs from the accepted file outside the PublicHealth record.
sync_result_arm="        _ when SyncSectionReport.IsMessage(value) => value,\n"
assert experience.count(sync_result_arm)==1
experience=experience.replace(sync_result_arm,'')
# PP 12-22 (the owner's learned book): a Sync now pressed during another sync is queued with a visible line, and its result
# says when it finished. Exactly these two arms, each reading only SyncSectionReport's fixed shapes.
# PC review 12-24 findings 2 and 8 and PC audit 12-24 finding 5 (PP 12-24): the queued line names the loading screen it waits for and
# changes when the sync starts; the refusals of a sync that never started are shown; the chat command answers with the window's line.
# Exactly these lines, each a fixed text or SyncNowQueue's fixed lines; reversed to the PP 12-22 arm below.
queue_arms=("        // PC review 12-24 findings 2 and 8: the queued line names a loading screen it waits for, and changes when the sync starts;\n"
            "        // a Sync now refused by a loading screen says so.\n"
            "        SyncNowQueue.WaitingForSync or SyncNowQueue.WaitingForLoadingScreen or SyncNowQueue.StartedLine\n"
            "            or \"Wait for the loading screen to finish, then sync again.\" => value,\n"
            "        // PC audit 12-24 finding 5: the other two refusals of a sync that never started are shown too.\n"
            "        \"A sync is already in progress. Please wait.\" or \"Pair and log into a character before syncing.\" => value,\n")
assert experience.count(queue_arms)==1
experience=experience.replace(queue_arms,"        SyncSectionReport.Queued => value,\n")
chat_line=("    // PC audit 12-24 finding 5: /gillionssync sync answers in chat with the line the window shows, or says it didn't finish.\n"
           "    internal const string ChatFallback = \"Sync now did not complete. Please try again.\";\n"
           "    internal static string ChatLine(string value) => ActionMessage(value) is { Length: > 0 } shown ? shown : ChatFallback;\n")
assert experience.count(chat_line)==1
experience=experience.replace(chat_line,'')
sync_now_arms=("        // PP 12-22: a Sync now pressed during another sync is queued, and its result says when it finished.\n"
               "        SyncSectionReport.Queued => value,\n"
               "        _ when SyncSectionReport.TryUnstamp(value, out var message)\n"
               "            && (message is \"Sync completed.\" or \"Your supported data is already current.\" || SyncSectionReport.IsMessage(message)) => value,\n")
assert experience.count(sync_now_arms)==1
experience=experience.replace(sync_now_arms,'')
assert 'SyncSectionReport' not in outside_status(experience)
# Disconnect may report either confirmed Site revocation or a local-only clear.
for line in [
    '    internal const string Disconnected = "Disconnected. Saved history remains on this PC.";\n',
    '    internal const string DisconnectedLocally = "Disconnected on this PC. Gillions could not confirm revocation. Disconnect this device in Gillions settings.";\n',
]:
    assert experience.count(line) == 1
    experience = experience.replace(line, '')
# An interrupted pairing says so; one fixed line.
assert experience.count(' or PluginWindowModel.PairingInterrupted') == 1
experience = experience.replace(' or PluginWindowModel.PairingInterrupted', '')
experience = experience.replace('or Disconnected or DisconnectedLocally', 'or "Disconnected. Saved history remains on this PC."')
assert outside_status(experience) == outside_status(accepted)
hunt=(r/'src/Hunts/HuntBillLocalView.cs').read_text(encoding='utf-8').replace('    internal bool Reading => ReadEnabled;\n','')
# Hunt sync hotfix P4 (PP 2026-12-05): the consent floor re-stamps unchanged bills through one pass-through property.
restamp = '    internal DateTime RestampBelowUtc { get => policy.RestampBelowUtc; set => policy.RestampBelowUtc = value; }\n'
assert hunt.count(restamp) == 1
hunt = hunt.replace(restamp, '')
hunt=hunt[:hunt.index('    internal HuntBillItemSnapshot? CurrentCoverage')] + hunt[hunt.index('    internal DateTime? CoverageObservedAtUtc'):]
# The framework guard logs failed background reads after the existing cleanup.
hunt_fault = '''        } catch (Exception) {
            itemCoverage.Clear();
            Publish("Hunt read/save failed; history preserved. New data may be memory-only. No live correctness claim.");
            if (!force) throw;
        }'''
assert hunt.count(hunt_fault) == 1
hunt = hunt.replace(hunt_fault, '        } catch (Exception) { itemCoverage.Clear(); Publish("Hunt read/save failed; history preserved. New data may be memory-only. No live correctness claim."); }')
# Stale Hunt bills Fix B (2026-11-27): after the read's Observe, the current complete Key Items snapshot marks ended
# bill types (HuntBillRetentionPolicy.MarkEnded). The collector's reads are otherwise unchanged.
hunt_mark_ended = '''            // After this read's bills: a type this complete snapshot confirms ended starts fresh on its next held bill.
            if (policy.MarkEnded(characterKey, itemCoverage.Current(characterKey, now, Stopwatch.GetTimestamp()))) persist();
'''
assert hunt.count(hunt_mark_ended) == 1
hunt = hunt.replace(hunt_mark_ended, '')
# Lost kills (0.0.126, PP 12-07; Reviewer design PASS with B1): kills read after the lease lapses are held in memory under an
# explicit ON decision (HuntBills.cs). The collector keeps reading while held, saves held reads that join the store, and passes
# the hold through; how it reads the game is unchanged. Each addition is removed exactly once before the comparison.
for held_line in ['    internal Func<string?> SiteRetentionCustody { set => policy.SiteRetentionCustody = value; }',
                  '    internal bool HoldAdmitted => policy.HoldAdmitted;',
                  '    internal string? HeldExport(string key) => policy.HeldExport(key);',
                  '    internal void DropHeldIfEnded() => policy.DropHeldIfEnded();',
                  '        if (policy.FlushHeld()) SemanticRevision++; // 0.0.126: held reads joined the store (saved by Flushed); upload now',
                  '    // 0.0.126: a lapsed lease whose explicit ON decision still holds keeps reading, so its kills are held in memory.']:
    held_line += chr(10)
    assert hunt.count(held_line) == 1, held_line
    hunt = hunt.replace(held_line, '')
for held_new, held_old in [('policy.RetentionEnabled || policy.HoldAdmitted || ProgressRequested;', 'policy.RetentionEnabled || ProgressRequested;'),
                           ('policy = new(store) { Flushed = () => { export = ""; persist(); } }; // 0.0.126: held reads that join the store are saved',
                            'policy = new(store);')]:
    assert hunt.count(held_new) == 1, held_new
    hunt = hunt.replace(held_new, held_old)
# The Hunts tab projects the same admitted observations without changing how they are read.
# Reverse its presentation-only additions before comparing the rest of the collector.
hunt=hunt[:hunt.index('    internal HuntTabBills TabBills')] + '    internal void ClearProgress() => Progress = HuntProgressSnapshot.Unavailable;\n' + hunt[hunt.index('    private bool ReadEnabled'):]

hunt=hunt.replace('private void ClearLiveBaseline() { ClearProgress();',
    'private void ClearLiveBaseline() { Progress = HuntProgressSnapshot.Unavailable;')
hunt=hunt.replace('itemCoverage.Clear(); ClearProgress();', 'itemCoverage.Clear(); Progress = HuntProgressSnapshot.Unavailable;')
hunt=hunt.replace('        ClearProgress();\n        LastDiagnostic', '        Progress = HuntProgressSnapshot.Unavailable;\n        LastDiagnostic')
accepted_hunt=subprocess.check_output(['git','show',public+':HuntBillLocalView.cs'],cwd=r).decode().replace('\r\n','\n')
for old_status in ['Private TEST sync is controlled separately in the main window.', 'Private TEST sync status is in the main window.']:
    accepted_hunt=accepted_hunt.replace(old_status,'Private sync requires separate permission.')
progress_end='\n#if GILLIONS_TEST_BUILD\n    private void Draw()'
def without_tab_projection(text):
    head,rest=text.split('    private void PublishProgress(',1)
    projection,tail=rest.split(progress_end,1)
    start,rows=projection.split('        var rows = new List<HuntProgressRow>();',1)
    territory_lookup=rows[rows.index('        foreach (var bill in observations)'):rows.index('            if (targetTerritory == 0) complete = false;')]
    return head+start+territory_lookup+progress_end+tail
assert without_tab_projection(hunt).replace('NativeCompatibility.SupportsRuntime(NativeFamily.Hunt, GameVersion())',
                    'PersonalObservationCompatibility.Supports(GameVersion(), typeof(MobHunt).Assembly.GetName().Version?.ToString())')==without_tab_projection(accepted_hunt)
# 0.0.127 (design v9.1 section 3, owner-approved build 2026-12-07): one Gillions window with a page nav replaces Main and
# Settings, and the Hunt overlay fits its rows (owner ruling B). The window file is rewritten and reviewed whole
# (Reviewer 1), so it is pinned by its LF-normalized hash instead of the 43a86941 projection; any change needs review.
# #1666 (owner 12-24, Plugin lane read the difference f9ef3013 to 7f53db57): one more Surface window, the update
# window, added once by AddUpdateNotes with ShowUpdateNotes and CloseUpdateNotes; Dispose removes it with the others.
# #1666, after 0.0.129.8 (7f53db57 to 62693929): the update window opens in the center of the game screen every time, the main
# and the welcome window only without a saved place; the Hunt overlay is unchanged (tests/GillionsGameSync.WindowPlacementTests).
windows=(r/'src/Ui/PublicGameSyncUi.cs').read_bytes().replace(b'\r\n',b'\n')
assert sha256(windows).hexdigest()=='62693929fc33afd090263ae36ea1222df1407d4a2644d6fe4613272bb7cd1233', \
    'PublicGameSyncUi.cs changed; review the window file and update its pin.'
ui=(r/'src/Ui/PluginPublicUi.cs').read_text(encoding='utf-8')
# "Window placement and resizing follow Dalamud... shorter windows scroll" is removed by design v9.1 section 3.3.
for phrase in ['Reconnect Game Sync','You already have a saved pairing.']:
    assert phrase in ui
assert 'shorter windows scroll' not in ui
plugin=(r/'src/Core/Plugin.cs').read_text(encoding='utf-8')
pair=plugin.split('private async Task PairAsync()',1)[1].split('private ',1)[0]
assert pair.index('!NativeProduct.RequestOrigin(origin)') < pair.index('pairingInFlight = true;')
# PC audit 12-24 finding 2: a working pairing is kept until Gillions accepts the new code (a wrong, used or expired code, or a failed
# connection, leaves it); only the accepted answer replaces it, and the new generation resets the session context.
assert 'configuration.PairingRequired = true;' not in pair and 'ResetSessionContext(' not in pair and 'ActiveSession = null' not in pair
accepted=pair.split('var session = PairedSession.Create(',1)[1]
assert accepted.index('RequirePermit(permit);') < accepted.index('configuration.ActiveSession = session; configuration.PairingRequired = false;') < accepted.index('RefreshSessionContext();')
permit=plugin.split('private bool PermitIsCurrent(',1)[1].split('private ',1)[0]
assert 'NativeProduct.RequestOrigin(permit.Origin)' in permit
assert 'configuration.PairingRequired, configuration.DeviceId, configuration.DeviceToken, NativeProduct.RequestOrigin)' in plugin
# Hunt sync hotfix (PP 2026-12-05): Gillions calls use a pooled client that drops stale keep-alive connections;
# like the Party Finder client it never follows redirects or keeps cookies.
assert '    private readonly HttpClient http = GillionsHttp.CreateClient();' in plugin
reliability=(r/'src/Sync/SyncReliability.cs').read_text(encoding='utf-8')
assert 'AllowAutoRedirect = false, UseCookies = false,' in reliability
assert 'private readonly HttpClient http = new' not in plugin
for name in ['Request(string path','SnapshotRequest(string path']:
    body=plugin.split(name,1)[1].split('private ',1)[0]
    assert body.index('NativeProduct.RequestOrigin(permit.Origin)') < body.index('new HttpRequestMessage')
assert (r/'src/Contributions/PartyFinderContributionCore.cs').read_text().find('AllowAutoRedirect = false')>=0
# Every device-authenticated send uses the same destination check just before dispatch.
for name in ['Plugin.cs', 'PluginAppearance.cs', 'PluginDesynthesis.cs', 'PluginHuntSplit.cs', 'PluginWatchedFates.cs', 'DeviceRevocation.cs']:
    source=next((r / 'src').rglob(name), r / name).read_text(encoding='utf-8')
    sends=list(re.finditer(r'\.SendAsync\(request,',source))
    last_send=0
    for send in sends:
        preceding=source[max(last_send,send.start()-1400):send.start()]
        assert ('RequireDispatch(request, permit)' in preceding
            or 'NativeProduct.CanDispatch(permit.Origin, request.RequestUri)' in preceding
            or 'NativeProduct.CanDispatch(origin, request.RequestUri)' in preceding
            or '#else\n            pending = http' in preceding),name
        last_send=send.end()
pack=(r/'scripts/package.ps1').read_text()
assert "if ($Channel -eq 'testing') { $allowedRepositories += '/anndrox/GillionsGameSync-Testing' }" in pack
assert "$PublicBaseUrl -cne 'https://test.gillions.app'" in pack
# The historical Testing feed stays frozen. The Stable feed advances only with an
# owner-authorized Stable release: it must stay a Stable-only entry pointing at its
# own immutable GitHub release asset with a recorded checksum.
name='data/GillionsGameSyncTesting.json'
assert (r/name).read_bytes().replace(b'\r\n',b'\n')==subprocess.check_output(['git','show',public+':'+name],cwd=r).replace(b'\r\n',b'\n')
import json
stable=json.loads((r/'data/GillionsGameSync.json').read_text(encoding='utf-8'))
assert len(stable)==1 and stable[0]['InternalName']=='GillionsGameSync' and stable[0]['RepoUrl']=='https://github.com/anndrox/GillionsGameSync'
version=stable[0]['AssemblyVersion']
project=(r/'GillionsGameSync.csproj').read_text(encoding='utf-8')
assert re.search(r'<Version>(\d+\.\d+\.\d+\.\d+)</Version>',project).group(1)==version,'Stable feed version must equal the Public project version'
asset=f'https://github.com/anndrox/GillionsGameSync/releases/download/v{version}/GillionsGameSync-{version}.zip'
assert all(stable[0][field]==asset for field in ['DownloadLink','DownloadLinkInstall','DownloadLinkUpdate','DownloadLinkTesting'])
# Same key set and fixed identity values as the published 1.0.31.2 Stable entry (bbbafcc).
assert sorted(stable[0])==['AcceptsFeedback','ApplicableVersion','AssemblyVersion','Author','CanUnloadAsync','DalamudApiLevel','Description',
    'DownloadCount','DownloadLink','DownloadLinkInstall','DownloadLinkTesting','DownloadLinkUpdate','IconUrl','InternalName','LastUpdate',
    'LoadPriority','LoadRequiredState','LoadSync','Name','Punchline','RepoUrl','Tags']
assert {k:stable[0][k] for k in ['Author','Name','Description','Punchline','IconUrl','DalamudApiLevel','Tags','ApplicableVersion']}=={
    'Author':'Gillions','Name':'Gillions Game Sync',
    'Description':'Opt-in character synchronization for Gillions with read-only Retainer observations. Never automates gameplay or sends Square Enix credentials.',
    'Punchline':'Opt-in account sync for your Gillions profile.',
    'IconUrl':'https://raw.githubusercontent.com/anndrox/GillionsGameSync/main/assets/GillionsGameSync-icon-v4.png',
    'DalamudApiLevel':15,'Tags':['inventory','collection','utility'],'ApplicableVersion':'any'}
assert re.fullmatch(r'[0-9a-f]{64}  '+re.escape(f'GillionsGameSync-{version}.zip'),(r/f'data/releases/v{version}.sha256').read_text().strip())
print('Testing distribution source PASS: accepted UI and Hunt boundaries; approved Hunt qualification and status copy; pairing/permit/build/redirect fences; historical Testing feed unchanged; Stable feed is a Stable-only immutable release entry.')
