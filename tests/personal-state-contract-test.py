"""Read-only/source boundaries complement managed tests and SDK compilation."""
from pathlib import Path
import re
import json

root = Path(__file__).resolve().parents[1]
hunt = (root / "src/Hunts/HuntBillLocalView.cs").read_text(encoding="utf-8")
sub = (root / "src/Retainers/SubmarineLocalView.cs").read_text(encoding="utf-8")
plugin = (root / "src/Core/Plugin.cs").read_text(encoding="utf-8")
assert sub.startswith("#if GILLIONS_TEST_BUILD")
assert '#if GILLIONS_TEST_BUILD\n    private void Draw()' in hunt
for text in (hunt, sub):
    assert "framework.Update" not in text
    assert not re.search(r"HttpClient|SendAsync|RequestData|HookFrom|FireCallback|ReceiveEvent|GetIpcSubscriber|ObjectTable", text)
    event = text.split("private unsafe void OnAddon" if text is sub else "internal unsafe void Tick", 1)[1]
    assert event.index("NativeCompatibility.SupportsRuntime(NativeFamily.Submarine," if text is sub else "NativeCompatibility.SupportsRuntime(NativeFamily.Hunt,") < event.index("PlayerState.Instance()" if text is sub else "CurrentCharacterKey()")
    assert "!framework.IsInFrameworkUpdateThread" in event
    assert "ReadEnabled" in event if text is hunt else "policy.RetentionEnabled" in event
    assert "client.Logout -= OnLogout" in text
    assert "PRIVATE" in text and "no upload" in text.lower()
assert "nextReadUtc" in sub and "AddSeconds(1)" in sub
assert "RegisterListener" not in hunt and "args.Addon" not in hunt
tick = hunt.split("internal unsafe void Tick", 1)[1]
assert tick.index("schedule.TryBegin") < tick.index("NativeCompatibility.SupportsRuntime(NativeFamily.Hunt,") < tick.index("InventoryManager.Instance()")
assert "InventoryType.KeyItems" in hunt and "!keyItems->IsLoaded" in hunt
assert "keyItems->Size is < 1 or > 256" in hunt and "item.Quantity > 0" in hunt
assert "presentItems.Contains(type.EventItem.RowId)" in hunt and "HuntObservationAdmission.CanUseBillCache" in hunt
assert "huntLocal.Tick(now);" in plugin
# Release B: Hunt observation runs through the breaker gate, still before the paired/logged-in return.
assert plugin.index("plugin.TickHuntObservation(at), false)") < plugin.index("if (!HasPairedSession || activeOwnedState is null || !clientState.IsLoggedIn) return;")
assert "ObtainedFlags" in hunt and "GetObtainedHuntOrderRowId(index)" in hunt
assert "CurrentKills[index].Counts" in hunt and "CatalogTargets" in hunt
assert "hunt->GetKillCount(index, t.TargetIndex)" in hunt and "!c.Valid(catalog[n].RequiredKills)" in hunt
assert "GetAvailableHuntOrderRowId(index)" in hunt
assert "chat.LogMessage += OnProgressMessage" in hunt and "chat.LogMessage -= OnProgressMessage" in hunt
progress = hunt.split("private void OnProgressMessage",1)[1].split("private void OnTerritoryChanged",1)[0]
assert "!ReadEnabled" in progress and "!framework.IsInFrameworkUpdateThread" in progress
# 0.0.126 (lost kills): reads also continue while kills are held in memory under an explicit ON decision whose lease
# has lapsed (HuntBills.cs HoldAdmitted); nothing is read without retention, that decision, or the progress view.
assert 'private bool ReadEnabled => policy.RetentionEnabled || policy.HoldAdmitted || ProgressRequested' in hunt
assert 'CoveragePayload(string key, DateTime now) => policy.RetentionEnabled' in hunt
assert 'schedule.TryBegin(now, ReadEnabled, force)' in hunt
assert "message.LogMessageId != HuntProgressMessage.LogId" in progress and "message.ParameterCount != 4" in progress
assert all(f"TryGetIntParameter({n}," in progress for n in (1,2,3))
assert not re.search("TryGetStringParameter|SourceEntity|TargetEntity|FormatLogMessage|ChatMessage|PreventOriginal|Address", progress)
assert "session.Apply(observation" in hunt and "session.Record(nativeObservation)" in hunt
assert "raw=" in hunt and "accessor=" in hunt and "retained-before=" in hunt
assert "orders.HasRow(orderId)" in hunt and "catalog.HasRow(row.Target.RowId)" in hunt
assert "presentation = new(id =>" in hunt and "sheet.GetRow(id).Singular.ExtractText()" in hunt
assert "b.Targets.OrderBy(t => t.TargetIndex).Select(presentation.TargetLine)" in hunt
draw = hunt.split("private void Draw()", 1)[1]
assert "GetExcelSheet" not in draw and "presentation.TargetLine" not in draw
assert "ImGui.PushTextWrapPos(0)" in draw and "ImGui.PopTextWrapPos()" in draw
assert "foreach (var row in state.Rows) ImGui.TextUnformatted(row)" in draw
assert "!session.MayReadFinal(index, now)" in hunt and "session.CanObserveFinal(observation)" in hunt
assert "corroborated ? HuntObservationAdmission.KeyItemEvidence : null" in hunt
assert "session.Reset()" in hunt and "session.Bind(characterKey)" in hunt
for event in ("client.TerritoryChanged", "conditions.ConditionChange"):
    assert event + " +=" in hunt and event + " -=" in hunt
assert "if (value && flag is ConditionFlag.BetweenAreas or ConditionFlag.BetweenAreas51) ClearLiveBaseline()" in hunt
assert "state.Plugin.TickPersonalSync(at, prompt: state.HuntChanged)" in plugin
manual = plugin.split("private async Task SyncAsync",1)[1].split("var snapshots = captured.Snapshots",1)[0]
assert "PersonalEnabled(\"hunt_bills\")" in manual and "huntLocal.Tick(DateTime.UtcNow, force: true)" in manual
assert "TickPersonalSync(DateTime.UtcNow, prompt: true)" in manual
# Hunt sync hotfix (2026-12-05): Hunt coverage gives up at 12 s (Site refuses older samples); others keep 30 s.
assert "cancellation.CancelAfter(TimeSpan.FromSeconds(coverage ? 12 : 30))" in plugin
disposition = plugin.split("var disposition = PersonalSyncPolicy.Disposition",1)[1].split("RequestConfigurationSave();",1)[0]
assert "featureToken.IsCancellationRequested" in disposition and "permit.Cancellation.IsCancellationRequested" in disposition
assert "token.IsCancellationRequested" not in disposition
assert "characterAssociation =" in (root / "src/Hunts/HuntBills.cs").read_text()
assert "IsSubmarineExplorationUnlocked" in sub and "IsSubmarineExplorationExplored" in sub
assert sub.index("planning->AddonId == args.Addon.Id") < sub.index("HousingManager.IsSubmarineExplorationUnlocked")
assert "huntLocal.Dispose();" in plugin
assert 'SyncScopes = ["inventory"' in plugin
scopes = plugin.split('SyncScopes = [', 1)[1].split('];', 1)[0]
assert 'hunt_bills' not in scopes and 'submarine_personal' not in scopes
assert 'public bool SyncPersonalHunts { get; set; }' in plugin
assert 'public bool SyncPersonalSubmarines { get; set; }' in plugin
assert 'X-Gillions-Personal-Contract' in plugin and 'personalHttp.SendAsync' in plugin
assert '!NativeProduct.TransportOrigin(permit.Origin)' in plugin
assert 'PersonalEnabled(prepared.Resource)' in plugin and 'token.ThrowIfCancellationRequested()' in plugin
assert 'var durable = FlushConfigurationSave(force: true);' in plugin
assert 'await durable.ConfigureAwait(false)' in plugin
assert '!force && !savePolicy.ShouldSave(now, ignoreBackoff:' in plugin
# PP 12-14 (#1349): unload saves any pending change, timestamp-only checkpoints included.
unload = plugin.split('Unload drains the latest checkpoint', 1)[1].split('disposed = true;', 1)[0]
assert 'FlushConfigurationSave(force: savePolicy.ShouldSaveAtUnload(), urgent: true)' in unload
assert 'public bool ShouldSaveAtUnload() => durable || freshness;' in (root / "src/Sync/ObservationMaintenance.cs").read_text(encoding="utf-8")
assert plugin.count('configurationWriter.Enqueue(() => snapshot.Save(pluginInterface))') == 1
assert plugin.index('var terminal = PersonalSyncPolicy.TerminalStatus') < plugin.index('var receipt = await PersonalSyncPolicy.ReadReceiptAsync')
assert 'PersonalSyncPolicy.Owner(configuration.ActiveSession.Generation, HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId))' in plugin
assert 'transportCharacter == contentId' in sub and 'new SubmarineVoyageRetention { LocalRetentionEnabled = true }' in sub
model = (root / "src/Retainers/SubmarineVoyages.cs").read_text()
community = model.split("internal string PrepareExport()", 1)[1]
assert "LocalWorkshopKey" not in community and "workshopScope" not in community
assert "submarine-personal-v1" in model and "positive-observations-only" in model
assert "MaximumSnapshotBytes = 4096" in model
# The verify step that writes each fixture (the submarine file is written beside retained-fixture.json).
WRITERS = {
    "personal-state/hunt-bills-v1.json": ("PersonalState", "personal-state/hunt-bills-v1.json"),
    "submarine-policy/submarine-personal-v1.json": ("Submarine", "submarine-policy/retained-fixture.json"),
}
for example, fixture, array in [
    ("hunt-bills-v1.json", "personal-state/hunt-bills-v1.json", "bills"),
    ("submarine-personal-v1.json", "submarine-policy/submarine-personal-v1.json", "slots"),
]:
    document = json.loads((root / "docs/examples" / example).read_text())
    if not (root / "artifacts/verification" / fixture).is_file():  # PP 12-26: a red test names its cause
        maker = WRITERS[fixture]
        raise SystemExit("personal-state contract: artifacts/verification/" + fixture + " is missing. scripts/verify.ps1 writes it first "
                         "with: dotnet run --project tests/GillionsGameSync." + maker[0] + "Tests/GillionsGameSync." + maker[0]
                         + "Tests.csproj -c Release -- --fixture artifacts/verification/" + maker[1])
    actual = json.loads((root / "artifacts/verification" / fixture).read_text())
    assert set(document) == set(actual), example
    assert set(document[array][0]) == set(actual[array][0]), example
    assert document["uploadState"] == "local-only-no-server-contract"
    assert document[array][0]["gameVersion"] == "synthetic-game"
    if array == "slots":
        for field in ["orderedSectorIds", "plannedSectorIds", "unlockedSectorIds", "exploredSectorIds"]:
            assert actual[array][0][field] is None or isinstance(actual[array][0][field], list), field
print("Hunt/submarine Testing-only, independent opt-ins, exact-patch, bounded observation, isolated authenticated personal transport boundaries passed.")
