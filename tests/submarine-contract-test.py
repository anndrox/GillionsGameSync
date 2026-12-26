"""Source boundaries complement managed fixtures and actual SDK compilation."""
from pathlib import Path
import re

root = Path(__file__).resolve().parents[1]
native = (root / "src/Retainers/SubmarineLocalView.cs").read_text(encoding="utf-8")
model = (root / "src/Retainers/SubmarineVoyages.cs").read_text(encoding="utf-8")
plugin = (root / "src/Core/Plugin.cs").read_text(encoding="utf-8")
assert native.startswith("#if GILLIONS_TEST_BUILD")
assert model.startswith("#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_SUBMARINE_TESTS")
assert "lifecycle.RegisterListener" in native and "lifecycle.UnregisterListener" in native
assert "framework.Update" not in native
assert not re.search(r"HttpClient|SendAsync|HookFrom|ReceiveEvent|FireCallback|RequestData|Dispatch|Repair\(|Recall\(|FreeCompanyId", native)
assert 'transportCharacter == contentId' in native, 'Private transport must match the observed current character.'
for guard in ["!policy.RetentionEnabled", "!framework.IsInFrameworkUpdateThread", "!client.IsLoggedIn",
              "!player->IsLoaded", "housing->CurrentTerritory !=", "WorkshopTerritory->IsLoaded()", "!args.Addon.IsVisible",
              "sub->Parent !=", "sub->RegisterTime == 0", "results->IsAgentActive()", "results->AddonId == args.Addon.Id"]:
    assert guard in native, guard
assert "ItemHQPrimary" in native and "ItemHQAdditional" in native and "row.Point" in native
assert "sector-aggregate-mismatch" in native and "if (result->ItemReturnListCount > 10)" in native
event = native.split("private unsafe void OnAddon", 1)[1].split("private unsafe SubmarineResult? Results", 1)[0]
assert event.count("Snapshot(workshop,") == 1, "Snapshot must be normalized once per slot/event."
assert "ObserveSnapshot(" not in event and event.count("changed |= policy.ObserveSnapshots(snapshots)") == 1
assert event.count("batchPolicy.ObserveSnapshots(snapshots)") == 1, 'Transport batch is managed data already read, not a second native capture.'
assert event.index("planning->SelectedPoints") < event.index("Snapshot(workshop,") < event.index("ObserveSnapshots(snapshots)")
assert event.count("persist();") == 1 and 'if (changed) { export = ""; personalExport = ""; persist(); }' in event
assert "No verified loaded submarine slots" in event and native.count("Publish(policy.WaitingStatus)") == 2
assert "UtcObservation(row.FirstObservedAtUtc)" in model and "UtcObservation(row.ResultsObservedAtUtc.Value)" in model
assert "VoyageBuild = inFlight ? snapshot.Build : null" in model
assert "candidate.ResultTimeBuild ??=" in model
assert "MaximumRecords = 400" in model and "MaximumRetainedBytes = 4 * 1024 * 1024" in model
assert not re.search(r"RemoveAt|RemoveRange|Clear\(\)|TakeLast", model)
assert "departureAtUtc = (DateTime?)null" in model
assert "ContributionConsentAtResult" in model and '"local-only-no-server-contract"' in model
assert "submarineLocal.Dispose();" in plugin and "configuration.SubmarineVoyages ??= new();" in plugin
print("Submarine testing-only, read-only event, loaded-state, bounded persistence and no-upload source contracts passed.")
