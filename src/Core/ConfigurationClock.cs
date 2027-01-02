using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// #1967: the kept times after an answer settled or moved the clock (ClockRepair.Time). Every DateTime in the settings is
// either here or named as not ours in ConfigurationClockTests: times from the game's server (a venture's end) never move.
public sealed partial class PluginConfiguration {
    // Every time RepairTimes knows, as the settings were loaded: none of them is from this session.
    internal HashSet<DateTime> TimesAtStart() {
        OwnedCharacters ??= new(StringComparer.Ordinal); CoverageGap ??= new(); HuntBills ??= new(); // an older version's settings
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        SubmarineVoyages ??= new();
#endif
#if GILLIONS_TEST_BUILD
        DashboardFacts ??= new();
#endif
        HashSet<DateTime> times = [];
        RepairTimes(new() { List = times }, DateTime.MaxValue);
        return times;
    }

    internal void RepairTimes(ClockChange change, DateTime now) {
        LastSyncUtc = ClockRepair.Time(LastSyncUtc, change, now);
        ClockRepair.Times(PendingGilLedgerEvents, change, now);
        ClockRepair.Times(PendingRetainerGilReceipts, change, now);
        ClockRepair.Times(PendingRetainerGilDeposits, change, now);
        ClockRepair.Times(PendingRetainerSales, change, now);
        foreach (var state in OwnedCharacters.Values) state.RepairTimes(change, now);
        foreach (var state in RetainerVentureStates.Values.Append(RetainerVentureState)) ClockRepair.Times(state, change, now);
        CoverageGap.StartedAtUtc = ClockRepair.Time(CoverageGap.StartedAtUtc, change, now);
        CoverageGap.ResumedAtUtc = ClockRepair.Time(CoverageGap.ResumedAtUtc, change, now);
        foreach (var grant in HuntSyncOutbox.Characters) grant.GrantFromUtc = ClockRepair.Time(grant.GrantFromUtc, change, now);
        foreach (var character in HuntBills.Characters)
            ClockRepair.Each(character.Bills, bill => bill with { ObservedAtUtc = ClockRepair.Time(bill.ObservedAtUtc, change, now) });
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        foreach (var current in SubmarineVoyages.Current.Where(row => row.Snapshot is not null))
            current.Snapshot = current.Snapshot with { ObservedAtUtc = ClockRepair.Time(current.Snapshot.ObservedAtUtc, change, now) };
        foreach (var voyage in SubmarineVoyages.Voyages) {
            voyage.FirstObservedAtUtc = ClockRepair.Time(voyage.FirstObservedAtUtc, change, now);
            voyage.ResultsObservedAtUtc = ClockRepair.Time(voyage.ResultsObservedAtUtc, change, now);
        }
#endif
#if GILLIONS_TEST_BUILD
        foreach (var character in DashboardFacts.Characters)
            ClockRepair.Each(character.Observations, row => row with { ObservedAtUtc = ClockRepair.Time(row.ObservedAtUtc, change, now) });
#endif
    }
}

public sealed partial class OwnedCharacterState {
    internal void RepairTimes(ClockChange change, DateTime now) {
        LastSyncUtc = ClockRepair.Time(LastSyncUtc, change, now);
        ClockRepair.Times(PendingGilLedgerEvents, change, now);
        ClockRepair.Times(PendingRetainerGilReceipts, change, now);
        ClockRepair.Times(PendingRetainerGilDeposits, change, now);
        ClockRepair.Times(PendingRetainerSales, change, now);
        foreach (var container in InventoryContainers.Values) container.ObservedAtUtc = ClockRepair.Time(container.ObservedAtUtc, change, now);
        foreach (var location in InventoryContainerReadTimes.Keys.ToArray())
            InventoryContainerReadTimes[location] = ClockRepair.Time(InventoryContainerReadTimes[location], change, now);
        ClockRepair.Times(RetainerState, change, now);
    }
}

internal static partial class ClockRepair {
    internal static void Times(System.Collections.Generic.List<GilLedgerEvent>? rows, ClockChange change, DateTime now) =>
        Each(rows, row => row with { OccurredAtUtc = Time(row.OccurredAtUtc, change, now) });
    internal static void Times(System.Collections.Generic.List<PendingRetainerSale>? rows, ClockChange change, DateTime now) =>
        Each(rows, row => row with { OccurredAtUtc = Time(row.OccurredAtUtc, change, now) });

    internal static void Times(RetainerVentureLocalState? state, ClockChange change, DateTime now) {
        if (state is null) return;
        RetainerObservationEvidence Evidence(RetainerObservationEvidence value) => value with {
            LastObservedAtUtc = Time(value.LastObservedAtUtc, change, now), LastChangedAtUtc = Time(value.LastChangedAtUtc, change, now),
            Coverage = [.. value.Coverage.Select(row => row with {
                LastObservedAtUtc = Time(row.LastObservedAtUtc, change, now), LastChangedAtUtc = Time(row.LastChangedAtUtc, change, now) })],
        };
        RetainerInventoryCountObservation? Count(RetainerInventoryCountObservation? value) =>
            value is null ? null : value with { ObservedAtUtc = Time(value.ObservedAtUtc, change, now) };
        state.RosterObservation = Evidence(state.RosterObservation);
        foreach (var retainer in state.Retainers) {
            retainer.ProfileObservation = Evidence(retainer.ProfileObservation);
            retainer.Equipment.Observation = Evidence(retainer.Equipment.Observation);
            retainer.Stats.Observation = Evidence(retainer.Stats.Observation);
            Each(retainer.Gil, row => row with { Observation = Evidence(row.Observation) });
            retainer.Venture.Observation = Evidence(retainer.Venture.Observation);
            // When a venture ends is the game's own time; only when we read its start is ours.
            if (retainer.Venture.Assignment is { BeginAt: { } begin } assignment)
                retainer.Venture.Assignment = assignment with { BeginAt = begin with { ObservedAtUtc = Time(begin.ObservedAtUtc, change, now) } };
        }
        foreach (var source in state.InventorySources) {
            source.Observation = Evidence(source.Observation);
            Each(source.Containers, row => row with { Observation = Evidence(row.Observation) });
            source.UsedSlots = Count(source.UsedSlots); source.MaximumSlots = Count(source.MaximumSlots);
        }
        Each(state.PendingResultEvents, row => row with { ObservedAtUtc = Time(row.ObservedAtUtc, change, now) });
    }
}
