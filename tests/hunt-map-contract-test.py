"""Testing map actions are bounded presentation, not gameplay automation."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
p=(root/'src/Core/Plugin.cs').read_text(encoding='utf-8')
m=(root/'src/Hunts/HuntMapRequests.cs').read_text(encoding='utf-8')
assert m.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_HUNT_MAP_TESTS')
assert 'public bool AutomaticallyShowHuntMap { get; set; }' in p
loop=p.split('private void PollWebsiteRequests(DateTime now)',1)[1].split('private bool HuntMapPermitted',1)[0]
# Hunt sync hotfix (2026-12-05): the poll also waits for Site contact after an outage.
assert '!huntMapPollInFlight && ContactReady(SyncCategory.HuntMap) && huntMapPoll.TryBegin(now, HuntFocusActive(now))' in loop
assert '!itemLinkPollInFlight' in loop and 'websiteItemPoll.TryBegin(now, HuntFocusActive(now))' in loop
assert 'await' not in loop # unrelated item/PF cannot serialize Hunt behind it
assert 'PollHuntMapRequestAsync' in loop and 'PollItemLinkRequestsAsync' in loop
assert 'WebsiteLinksEnabled && HasPairedSession' in loop
assert 'HuntReceivingEnabled' in loop
hunt=p.split('private bool HuntMapPermitted',1)[1].split('private bool PartyFinderLinksPermitted',1)[0]
assert 'EnableItemLinkRequests' not in hunt and 'AutomaticSync' not in hunt and 'ShareHuntRoutingLocation' not in hunt
assert 'CapturePermit(SyncRequestMode.Personal)' in hunt and 'HuntMapTransport.Deadline(permit.Cancellation, context.Token)' in hunt
assert 'HuntMapTransport.Deadline(cancellation, CancellationToken.None, r.ExpiresAtUtc, commandClock.UtcNow)' in hunt
assert 'HuntMapTransport.ReadAsync(response.Content, cancellation)' in hunt
assert 'BodyTimeoutSeconds = 10' in m and 'RequestTimeoutSeconds = 15' in m and 'deadline.CancelAfter' in m
assert 'stream.ReadAsync(bytes.AsMemory(length), token)' in m
assert 'HuntMapPolicy.Admit' in hunt and 'PermitIsCurrent(permit)' in hunt
assert 'personalHttp.SendAsync' in hunt and 'HttpStatusCode.OK' in hunt and 'HuntMapPolicy.Consumed' in hunt
assert 'websiteItemPoll' not in hunt and 'huntMapPoll.Backoff' in hunt # independent lane denial
assert 'huntMapPoll.TryBegin' not in hunt and 'AddSeconds(HuntFocusActive' not in hunt # no second deadline
assert 'huntMapPollInFlight = true' in hunt and 'finally' in hunt and 'huntMapPollInFlight = false' in hunt
assert 'new { capability = context.Capability }' in hunt
assert 'capability = r.Capability' in hunt and 'HuntMapPolicy.TryPoll(json' in hunt
assert 'huntMapNegotiation.LegacyEmpty' in hunt and 'huntMapNegotiation.Unsupported' in hunt
assert 'GetExcelSheet<Lumina.Excel.Sheets.Map>' in hunt and 'TerritoryType.RowId == r.TerritoryId' in hunt
assert 'OpenMapWithMapLink(new MapLinkPayload(r.TerritoryId, r.MapId, r.MapX, r.MapY))' in hunt
for forbidden in ['FireCallback','Teleport(', 'TeleportTo','TargetManager','SendAction','unsafe','TrustAll','ServerCertificateCustomValidationCallback']:
    assert forbidden not in hunt+m,forbidden
assert 'plugin.ClearHuntMapRequests()' in p.split('private void ResetSessionContext()',1)[1].split('private void RefreshSessionContext()',1)[0]
assert 'observedHuntMapGuidance != configuration.AutomaticallyShowHuntMap' in p
assert 'huntMapCancellation.Cancel(); huntMapCancellation.Dispose();' in p.split('public void Dispose()',1)[1]
assert 'RequestConfigurationSave' not in hunt and 'claimToken' not in hunt.split('log.Debug',1)[1].split('private async Task',1)[0]
assert 'Revision is opaque' in m and 'new authorized request ID' in m
print('Hunt map Testing/source/consent/transport/lifecycle/API boundaries PASS')

focus=(root/'src/Hunts/HuntFocus.cs').read_text(encoding='utf-8')
assert focus.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_HUNT_MAP_TESTS')
assert 'time - now > TimeSpan.FromSeconds(30)' in focus and 'expiresAtUtc > now' in focus
assert 'separatelyPermitted && Supported' in focus and 'HuntMapPolicy.Exact(focus' in focus
assert 'JsonDocument' in focus and 'keys.Add(field.Name)' in focus
assert 'RequestConfigurationSave' not in focus and 'Configuration' not in focus and 'MapX' not in focus
assert 'request.Headers.Add(HuntFocusState.Header, HuntFocusState.Contract)' in p
assert 'HuntFocusEligible() && personalAccepted.Contains("hunt_bills")' in p
assert 'PersonalEnabled("hunt_bills") && HasPairedSession && activeOwnedState is not null' in p
assert 'nextHuntFocusPresenceUtc = nextRetainerPresenceUtc' in p
# Hunt sync hotfix (2026-12-05): Hunt uploads have their own in-flight lane, which also takes priority.
assert 'if (presenceInFlight || personalInFlight || huntInFlight || now < nextHuntFocusPresenceUtc)' in p
tick=p.split('private void TickHuntFocus',1)[1].split('private void ClearTravelPending',1)[0]
assert 'SendCurrentRetainerPresence' in tick and 'Capture' not in tick and 'travelLocal' not in tick
assert 'huntFocus.Clear(); nextHuntFocusPresenceUtc = DateTime.MinValue;' in p
public_ui=(root/'src/Ui/PluginPublicUi.cs').read_text(encoding='utf-8')
assert 'private void DrawHuntProgress()' in public_ui and 'Native' not in public_ui.split('private void DrawHuntProgress()',1)[1]
assert 'huntFocusActiveDiagnostic = HuntFocusActive(now)' in p # Existing managed focus signal remains, not a public privacy mirror.
assert 'HuntMapTransport.Deadline(deadline.Token, CancellationToken.None)' in p
assert 'SyncResponsePolicy.ReadBoundedAsync(response.Content, 131_072, responseCancellation)' in p
print('Hunt V2/focus source/priority/independent permission/ephemeral privacy/compatibility boundaries PASS')

clock=(root/'src/Sync/WebsiteCommandPollClock.cs').read_text(encoding='utf-8')
trace=(root/'src/Sync/WebsiteCommandTrace.cs').read_text(encoding='utf-8')
assert 'focused ? 1 : 5' in clock and 'focused && !retry' in clock
assert 'Stopwatch.GetElapsedTime' in trace and 'CultureInfo.InvariantCulture' in trace
assert 'PollDispatched' in hunt and 'Hunt command timing' in hunt
for forbidden in ['Capture', 'RequestConfigurationSave', 'HttpClient', 'File.', 'claimToken']:
    assert forbidden not in clock+trace,forbidden
assert 'if (diagnostics.Count > 40)' in p # unchanged retention cap
print('Command-only independent deadline/finite focus/backoff/numeric local timing boundaries PASS')
issuer=(root/'src/Sync/WebsiteResponseClock.cs').read_text(encoding='utf-8')
assert 'TimeSpan.FromSeconds(30)' in issuer and 'AddSeconds(1).Add(headerRoundTrip)' in issuer
assert 'Stopwatch.GetElapsedTime' in issuer and 'ServerCertificate' not in issuer
assert 'response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) == permit.Origin' in p
assert 'HuntMapPolicy.TryPoll(json, commandClock.UtcNow' in hunt
assert 'HuntMapPolicy.Valid(r, commandClock.UtcNow)' in hunt
assert 'Stopwatch.GetElapsedTime(observed) < remaining' in focus
assert 'ClearHuntMapRequests(); websiteItemPoll.Reset()' not in p
assert 'if (!commandClock.Unexpired(request.ExpiresAtUtc)) return false;' in p
assert 'request => ConsumeItemLinkRequestAsync(permit, request\n#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n                    , commandClock' in p
print('Exact-origin bounded issuer timeline/parser/consume/presentation/monotonic focus boundaries PASS')

awareness=(root/'src/Hunts/PluginHuntAwareness.cs').read_text(encoding='utf-8')
assert awareness.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n')  # both builds since Stable 1.0.31.23
assert 'var exact = BeginAwareHunt(r, commandClock)' in hunt and 'exact is not null ? OpenExactHuntFlag(r, exact)' in hunt
assert 'HuntMapPolicy.Consumed(' in hunt and 'if (action is not null && parsed is null) return;' in hunt
assert '!huntDeferSupported' in awareness and 'HuntReceivingEnabled' in awareness
assert 'inFlight: marketConditions[ConditionFlag.InFlight]' in awareness
assert 'running.Running) huntDefer.SawUp(target)' in awareness and 'ObserveWaitingBRanks(waiting)' in awareness
assert 'foreach (var target in huntDefer.Waiting(worldId, now))' in awareness
assert 'watchedFatePoll.WatchedIds(stamp)' in awareness and 'watchedFates.UnionWith(watchIds)' in awareness
assert 'siteWatches.Select(id => DescribeWatchedFate(id, territory, map))' in awareness
assert 'fateAlerts.ObserveLocal(' in awareness and 'fateAlerts.ObserveSite(' in awareness
assert awareness.count('watchedFateNotifications.AddNotification') == 1
assert 'PrintTrackedFateAlert' not in (root/'src/Fates/PluginWatchedFates.cs').read_text(encoding='utf-8')
assert 'watchedFateNotifications.AddNotification' in awareness
assert 'else if (fate.Location is { } point' in awareness and 'point.MapX, point.MapY' in awareness
assert 'Silent = true' in awareness and 'if (configuration.TrackedFateAlertSound) UIGlobals.PlayChatSoundEffect(1);' in awareness
assert 'AlertChatType(configuration.TrackedFateChatTab)' in awareness
assert 'configuration.UseSonarChatMessages' in awareness.split('private void ReadSonarChat',1)[1].split('private bool TryReadSonarChat',1)[0]
for forbidden in ['HttpClient', 'SendAsync', 'SendChat', 'GetIpc', 'unsafe', 'WriteAll']:
    assert forbidden not in awareness, forbidden
print('Testing awareness wiring PASS: current claimed Hunt, local exact flags and tracked alerts, quiet opt-in Sonar, no observation transport.')

map_flag=(root/'src/Travel/MapFlagRequests.cs').read_text(encoding='utf-8')
map_plugin=(root/'src/Travel/PluginMapFlags.cs').read_text(encoding='utf-8')
# Map flags ship in Testing and Stable (1.0.31.17+); only the separate Testing identity differs.
assert map_flag.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_HUNT_MAP_TESTS\n')
assert map_plugin.startswith('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n')
authority_src=(root/'src/Account/PermissionAuthority.cs').read_text(encoding='utf-8')
assert authority_src.count('#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        , "mapFlags"\n#endif') == 2
public_ui_src=(root/'src/Ui/PluginPublicUi.cs').read_text(encoding='utf-8')
# 0.0.127 (design v9.1 section 3.3): the setting is in the Settings page's Map group, labelled "Map flags from Gillions".
assert '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        SettingsGroup("Map");' in public_ui_src
assert 'MapFlagPolicy.PollBody(PluginVersion, itemLinksAllowed, pfAllowed, mapFlagsAllowed)' in p
assert 'await ProcessMapFlagAsync(permit, pollDocument.RootElement, commandClock)' in p
assert 'server:game-sync:receive:map-flag:v1' in map_flag and 'Map flags from Gillions' in map_flag
assert 'MapFlagCatalogValid(flag)' in map_plugin.split('using var request =',1)[0]
assert 'MapFlagPermitted(permit)' in map_plugin.split('pending = personalHttp.SendAsync',1)[0]
assert 'framework.RunOnFrameworkThread(() => {' in map_plugin
assert 'new MapLinkPayload(r.TerritoryId, r.MapId, r.MapX, r.MapY)' in map_plugin
# 0.0.127 (design v9.1 section 6.2): one chat line style, with the Gillions tag.
assert 'chatGui.Print($"{r.Label} marked on your map.", "Gillions");' in map_plugin
assert 'MobHuntTarget' not in map_plugin and 'Telepo' not in map_plugin and 'unsafe' not in map_plugin
assert 'attempts.TryBegin(request.RequestId)' in map_flag and 'lock (gate)' in m
assert 'EnableMapFlagRequests { get; set; } = true' in p
permissions=(root/'src/Account/PluginPermissions.cs').read_text()
assert '|| MapFlagsEnabled' in permissions and 'requestLifetime.InvalidateItemLinks()' in permissions
print('Testing and Stable map flags use the existing website lane, shared attempt memory, pre-consume catalog gate and public framework map API.')
