using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using GillionsGameSync;

// PP 12-24 (REVIEW-3 4): the read and the measure get the same made-up memory, and the key changes exactly when the sent data
// changes, for all three parts. Each "READ COPY" block below is the read's own text from DirectGameSnapshotCollector.cs, with "->"
// written as "." for the made-up memory; tests/login-load-wiring-test.py checks that the copies equal the reads, so a change to a
// read fails until its copy here changes too. The memory-to-key steps (Plates, Fate, Bag below) are the probes' copy loops.
internal static class LoginLoadReadModelTests {
    private static int passed, failed;
    private static void Check(bool pass, string why) { if (pass) passed++; else { failed++; Console.WriteLine("FAIL login load read model: " + why); } }

    // ---- made-up memory, in the game's field names
    private sealed class FakePlate { public uint[] ItemIds = new uint[12]; public byte[] Stain0Ids = new byte[12]; public byte[] Stain1Ids = new byte[12]; }
    private sealed class FakeMirage { public FakePlate[] GlamourPlates = Enumerable.Range(0, 20).Select(_ => new FakePlate()).ToArray(); public bool GlamourPlatesLoaded = true; }
    private struct FakeZone { public uint TerritoryTypeId; public byte CurrentRank, MaxRank; public ushort FateProgress, NeededFates; }
    private struct FakeTab { public byte TabIndex; public FakeZone[] ZoneArray; public readonly Span<FakeZone> Zones => ZoneArray; }
    private sealed class FakeFateAgent { public FakeTab[] TabArray = []; public Span<FakeTab> Tabs => TabArray; }
    private sealed class InventoryItem {
        [Flags] public enum ItemFlags { None = 0, HighQuality = 1 }
        public uint ItemId; public int Quantity; public bool IsSymbolic; public ItemFlags Flags;
    }
    private enum InventoryType { SaddleBag1, EquippedItems }
    private sealed class FakeContainer { public bool IsLoaded = true; public InventoryItem[] Items = null!; public int Size => Items?.Length ?? 0; }
    private sealed record SharedFateRead(SharedFateTabProgress[] Tabs);
    private static string LastAttemptDiagnostic = "";

    // ---- the reads, copied
    private static object[]? ReadPlates(FakeMirage? manager) {
        // READ COPY BEGIN plates
        if (manager == null) return null;
        var result = new List<object>();
        for (var plateIndex = 0; plateIndex < 20; plateIndex++) {
            var plate = manager.GlamourPlates[plateIndex];
            var slots = new List<object>();
            for (var slotIndex = 0; slotIndex < 12; slotIndex++) {
                var itemId = plate.ItemIds[slotIndex];
                if (itemId == 0) continue;
                slots.Add(new { slot = slotIndex, itemId, stain0Id = plate.Stain0Ids[slotIndex], stain1Id = plate.Stain1Ids[slotIndex] });
            }
            if (slots.Count > 0) result.Add(new { plate = plateIndex + 1, slots = slots.ToArray() });
        }
        // MirageManager can remain allocated after the dresser has unloaded
        // its plate data. An empty array in that state is not evidence that
        // the player deliberately cleared every plate. Omit the resource so
        // Gillions retains the last positively loaded snapshot instead.
        return result.Count > 0 ? result.ToArray() : null;
        // READ COPY END plates
    }

    private static SharedFateRead? ReadFates(FakeFateAgent agent) {
        // READ COPY BEGIN fates
        var nativeTabs = new List<IReadOnlyCollection<SharedFateZoneProgress>>();
        var tabDiagnostics = new List<string>();
        var position = 0;
        foreach (ref var tab in agent.Tabs) {
            var zoneEntries = new List<SharedFateZoneProgress>();
            var zeroTerritories = 0;
            var zeroMaximumRanks = 0;
            var outOfRangeMaximumRanks = 0;
            var nonCanonicalMaximumRanks = 0;
            var ranksAboveMaximum = 0;
            var unavailableRequirements = 0;
            var progressAboveRequirement = 0;
            foreach (ref var zone in tab.Zones) {
                if (zone.TerritoryTypeId == 0) {
                    zeroTerritories++;
                    continue;
                }
                var maximumRank = ProgressionSnapshotPolicy.NormalizeSharedFateMaximumRank(position, zone.MaxRank);
                zoneEntries.Add(new SharedFateZoneProgress(zone.TerritoryTypeId, zone.CurrentRank, maximumRank, zone.FateProgress, zone.NeededFates));
                if (zone.MaxRank == 0) zeroMaximumRanks++;
                if (zone.MaxRank > ProgressionSnapshotPolicy.SharedFateMaximumAcceptedRank) outOfRangeMaximumRanks++;
                if (zone.MaxRank != maximumRank) nonCanonicalMaximumRanks++;
                if (zone.CurrentRank > maximumRank) ranksAboveMaximum++;
                if (zone.NeededFates == 0 && zone.CurrentRank != maximumRank) unavailableRequirements++;
                if (zone.NeededFates > 0 && zone.FateProgress > zone.NeededFates) progressAboveRequirement++;
            }
            nativeTabs.Add(zoneEntries);
            tabDiagnostics.Add($"position={position},nativeIndex={tab.TabIndex},populated={zoneEntries.Count},zeroTerritory={zeroTerritories},zeroMaxRank={zeroMaximumRanks},outOfRangeMaxRank={outOfRangeMaximumRanks},nonCanonicalMaxRank={nonCanonicalMaximumRanks},rankAboveMax={ranksAboveMaximum},neededUnavailable={unavailableRequirements},progressAboveNeeded={progressAboveRequirement}");
            position++;
        }
        // FateProgressTab.TabIndex is a UI-facing native value. The API
        // contract is zero-based, while the fixed array already supplies
        // the authoritative display order for its three tabs.
        var tabs = ProgressionSnapshotPolicy.BuildCompleteSharedFateSnapshot(nativeTabs);
        LastAttemptDiagnostic = tabs is null
            ? $"Shared FATE omitted: incomplete native state ({string.Join("; ", tabDiagnostics)})."
            : $"Shared FATE complete: tabs={tabs.Length},zones={tabs.Sum(tab => tab.Zones.Length)} ({string.Join("; ", tabDiagnostics)}).";
        return tabs is null ? null : new SharedFateRead(tabs);
        // READ COPY END fates
    }

    private static (InventoryRow Row, int Slot)[]? ReadPage(FakeContainer container) {
        if (!Loaded(container)) return null;
        var rowSlots = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var containerType = InventoryType.SaddleBag1;
        var location = containerType.ToString();
        var rows = new List<InventoryRow>();
        for (var index = 0; index < container.Size; index++) {
            var (include, value) = ReadRow(container, index, containerType, location, rowSlots);
            if (include) rows.Add(value);
        }
        return rows.Select(row => (row, rowSlots[row])).ToArray();
    }

    private static (bool, InventoryRow) ReadRow(FakeContainer container, int index, InventoryType containerType, string location, Dictionary<object, int> rowSlots) {
        // READ COPY BEGIN bag row
        var item = container.Items[index];
        if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) return (false, null!);
        var highQuality = (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0;
        var row = new InventoryRow(item.ItemId, highQuality ? 0 : item.Quantity, highQuality ? item.Quantity : 0,
            containerType == InventoryType.EquippedItems ? item.Quantity : 0, location, InventoryObservationPolicy.NativeSource);
        rowSlots[row] = index;
        return (true, row);
        // READ COPY END bag row
    }

    private static bool Loaded(FakeContainer container) =>
        // READ COPY BEGIN bag loaded
        container != null && container.IsLoaded && container.Items != null && container.Size > 0;
        // READ COPY END bag loaded

    // ---- the measure's side: the probes' copy loops, then LoginLoadKeys
    private static LoginPartKey Plates(FakeMirage? manager) {
        if (manager == null) return LoginPartKey.Nothing;
        Span<uint> itemIds = stackalloc uint[LoginLoadKeys.Plates * LoginLoadKeys.PlateSlots];
        Span<byte> stain0 = stackalloc byte[LoginLoadKeys.Plates * LoginLoadKeys.PlateSlots];
        Span<byte> stain1 = stackalloc byte[LoginLoadKeys.Plates * LoginLoadKeys.PlateSlots];
        for (var plateIndex = 0; plateIndex < LoginLoadKeys.Plates; plateIndex++) {
            var plate = manager.GlamourPlates[plateIndex];
            for (var slotIndex = 0; slotIndex < LoginLoadKeys.PlateSlots; slotIndex++) {
                var at = plateIndex * LoginLoadKeys.PlateSlots + slotIndex;
                itemIds[at] = plate.ItemIds[slotIndex];
                stain0[at] = plate.Stain0Ids[slotIndex];
                stain1[at] = plate.Stain1Ids[slotIndex];
            }
        }
        return LoginLoadKeys.PlatesKey(itemIds, stain0, stain1);
    }

    private static bool Fate(FakeFateAgent agent, LoginPartKey[] keys) {
        var memory = new List<FateZoneRaw[]>();
        foreach (ref var tab in agent.Tabs) {
            var zones = tab.Zones;
            var copy = new FateZoneRaw[zones.Length];
            for (var i = 0; i < zones.Length; i++) {
                ref var zone = ref zones[i];
                copy[i] = new FateZoneRaw(zone.TerritoryTypeId, zone.CurrentRank, zone.MaxRank, zone.FateProgress, zone.NeededFates);
            }
            memory.Add(copy);
        }
        return LoginLoadKeys.FateKeys(memory, memory.Count, keys);
    }

    private static LoginPartKey Bag(FakeContainer container) {
        if (!Loaded(container)) return LoginLoadKeys.BagKey(false, []);
        Span<BagSlotRaw> slots = new BagSlotRaw[container.Size];
        for (var index = 0; index < container.Size; index++) {
            var item = container.Items![index];
            slots[index] = new BagSlotRaw(item.ItemId, item.Quantity, item.IsSymbolic, (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0);
        }
        return LoginLoadKeys.BagKey(true, slots);
    }

    private static string Sent(object? value) => value is null ? "null" : JsonSerializer.Serialize(value, value.GetType());

    // ---- made-up memory and its changes
    private static FakeMirage RandomPlates(Random r) {
        var m = new FakeMirage();
        foreach (var plate in m.GlamourPlates)
            for (var s = 0; s < 12; s++) {
                plate.ItemIds[s] = r.Next(3) == 0 ? (uint)r.Next(1, 4) : 0;
                plate.Stain0Ids[s] = (byte)r.Next(3); plate.Stain1Ids[s] = (byte)r.Next(3);
            }
        if (r.Next(5) == 0) foreach (var plate in m.GlamourPlates) Array.Clear(plate.ItemIds);
        return m;
    }

    private static FakeMirage Copy(FakeMirage m) {
        var c = new FakeMirage { GlamourPlatesLoaded = m.GlamourPlatesLoaded };
        for (var p = 0; p < 20; p++) {
            m.GlamourPlates[p].ItemIds.CopyTo(c.GlamourPlates[p].ItemIds, 0);
            m.GlamourPlates[p].Stain0Ids.CopyTo(c.GlamourPlates[p].Stain0Ids, 0);
            m.GlamourPlates[p].Stain1Ids.CopyTo(c.GlamourPlates[p].Stain1Ids, 0);
        }
        return c;
    }

    private static void ChangePlates(Random r, FakeMirage m) {
        var plate = m.GlamourPlates[r.Next(20)]; var s = r.Next(12);
        switch (r.Next(6)) {
            case 0: plate.ItemIds[s] = (uint)r.Next(0, 4); break;
            case 1: plate.Stain0Ids[s] = (byte)r.Next(3); break;
            case 2: plate.Stain1Ids[s] = (byte)r.Next(3); break;
            case 3: m.GlamourPlatesLoaded = !m.GlamourPlatesLoaded; break;
            case 4: { var o = m.GlamourPlates[r.Next(20)]; (plate.ItemIds[s], o.ItemIds[s]) = (o.ItemIds[s], plate.ItemIds[s]); break; }
            default: foreach (var p in m.GlamourPlates) Array.Clear(p.ItemIds); break;
        }
    }

    // Seven zone slots per tab: six zones with their own territory and one left at territory 0 now and then, so a complete set
    // is common and the read's leaving-out is exercised.
    private static FakeFateAgent RandomFates(Random r) {
        var a = new FakeFateAgent { TabArray = new FakeTab[3] };
        for (var t = 0; t < 3; t++) {
            var zones = new FakeZone[7];
            for (var z = 0; z < 7; z++) {
                var maximum = (byte)(t == 2 ? 4 : 3);
                var rank = (byte)r.Next(1, maximum + 1);
                zones[z] = new FakeZone { TerritoryTypeId = z == 6 && r.Next(3) > 0 ? 0u : (uint)(100 + t * 10 + z), CurrentRank = rank,
                    MaxRank = (byte)r.Next(0, 9), NeededFates = rank == maximum ? (ushort)0 : (ushort)r.Next(1, 4) };
                zones[z].FateProgress = (ushort)r.Next(0, zones[z].NeededFates + 1);
            }
            a.TabArray[t] = new FakeTab { TabIndex = (byte)(t + 1), ZoneArray = zones };
        }
        return a;
    }

    private static FakeFateAgent Copy(FakeFateAgent a) => new() {
        TabArray = a.TabArray.Select(tab => new FakeTab { TabIndex = tab.TabIndex, ZoneArray = (FakeZone[])tab.ZoneArray.Clone() }).ToArray() };

    private static void ChangeFates(Random r, FakeFateAgent a) {
        ref var zone = ref a.TabArray[r.Next(3)].ZoneArray[r.Next(7)];
        switch (r.Next(7)) {
            case 0: zone.TerritoryTypeId = r.Next(2) == 0 ? 0 : (uint)r.Next(100, 130); break;
            case 1: zone.CurrentRank = (byte)r.Next(0, 6); break;
            case 2: zone.MaxRank = (byte)r.Next(0, 200); break;
            case 3: zone.FateProgress = (ushort)r.Next(0, 5); break;
            case 4: zone.NeededFates = (ushort)r.Next(0, 5); break;
            case 5: { var t = r.Next(3); a.TabArray[t].TabIndex = (byte)r.Next(0, 5); break; }
            default: { var t = r.Next(3); var x = r.Next(7); var y = r.Next(7); var zs = a.TabArray[t].ZoneArray; (zs[x], zs[y]) = (zs[y], zs[x]); break; }
        }
    }

    private static FakeContainer RandomPage(Random r) {
        if (r.Next(8) == 0) return new FakeContainer { IsLoaded = r.Next(2) == 0, Items = r.Next(2) == 0 ? null! : [] };
        var items = new InventoryItem[r.Next(1, 8)];
        for (var i = 0; i < items.Length; i++) items[i] = RandomItem(r);
        return new FakeContainer { IsLoaded = r.Next(6) > 0, Items = items };
    }

    private static InventoryItem RandomItem(Random r) => new() {
        ItemId = r.Next(3) == 0 ? 0 : (uint)r.Next(1, 4), Quantity = r.Next(-1, 3), IsSymbolic = r.Next(6) == 0,
        Flags = r.Next(3) == 0 ? InventoryItem.ItemFlags.HighQuality : InventoryItem.ItemFlags.None };

    private static FakeContainer Copy(FakeContainer c) => new() { IsLoaded = c.IsLoaded, Items = c.Items?.Select(i => new InventoryItem {
        ItemId = i.ItemId, Quantity = i.Quantity, IsSymbolic = i.IsSymbolic, Flags = i.Flags }).ToArray()! };

    private static void ChangePage(Random r, FakeContainer c) {
        if (c.Items is null || c.Items.Length == 0 || r.Next(10) == 0) { c.IsLoaded = !c.IsLoaded; return; }
        var item = c.Items[r.Next(c.Items.Length)];
        switch (r.Next(6)) {
            case 0: item.ItemId = (uint)r.Next(0, 4); break;
            case 1: item.Quantity = r.Next(-1, 3); break;
            case 2: item.IsSymbolic = !item.IsSymbolic; break;
            case 3: item.Flags ^= InventoryItem.ItemFlags.HighQuality; break;
            case 4: { var x = r.Next(c.Items.Length); var y = r.Next(c.Items.Length); (c.Items[x], c.Items[y]) = (c.Items[y], c.Items[x]); break; }
            default: foreach (var i in c.Items) i.ItemId = 0; break;
        }
    }

    internal static void Run() {
        passed = failed = 0;
        const int rounds = 3000;
        var r = new Random(20261225);

        // Plates: the key changes exactly when what Read sends changes; nothing sent is "nothing", never data.
        int platesSame = 0, platesChanged = 0, platesBad = 0, platesEmptyBad = 0;
        for (var round = 0; round < rounds; round++) {
            var before = RandomPlates(r); var after = Copy(before); ChangePlates(r, after);
            var sentSame = Sent(ReadPlates(before)) == Sent(ReadPlates(after));
            var keySame = Plates(before) == Plates(after);
            if (sentSame != keySame) platesBad++;
            if (sentSame) platesSame++; else platesChanged++;
            if ((ReadPlates(after) is null) != (Plates(after) == LoginPartKey.Nothing)) platesEmptyBad++;
        }
        Check(platesBad == 0 && platesSame > 100 && platesChanged > 100, $"plates: key and sent data change together ({platesBad} wrong of {rounds}; {platesSame} same, {platesChanged} changed)");
        Check(platesEmptyBad == 0, $"plates: nothing sent exactly when the key is nothing ({platesEmptyBad} wrong)");
        Check(Plates(null) == LoginPartKey.Nothing && ReadPlates(null) is null, "plates: no manager, nothing");

        // Plates as facts: the game's flag off with the plates still in memory is "equal" (REVIEW-3 S1); the dyes of an empty slot don't count.
        var a = RandomPlates(new Random(7)); a.GlamourPlates[0].ItemIds[0] = 1;
        var b = Copy(a); b.GlamourPlatesLoaded = false;
        var m = Switch(Plates(a), Plates(b));
        Check(m.AtStart == LoginLikeness.Equal, "plates: A's plates in memory with the flag off: equal");
        var dyed = Copy(a); var emptySlot = Array.IndexOf(dyed.GlamourPlates[0].ItemIds, 0u, 1);
        if (emptySlot < 0) { dyed.GlamourPlates[0].ItemIds[11] = 0; a.GlamourPlates[0].ItemIds[11] = 0; emptySlot = 11; }
        dyed.GlamourPlates[0].Stain0Ids[emptySlot] ^= 7;
        Check(Plates(dyed) == Plates(a) && Sent(ReadPlates(dyed)) == Sent(ReadPlates(a)), "plates: the dye of a slot without an item counts for neither");
        var other = Copy(a); other.GlamourPlates[0].ItemIds[0] = 2;
        Check(Switch(Plates(a), Plates(other)).AtStart == LoginLikeness.Different, "plates: other sendable data: different");
        var none = new FakeMirage();
        Check(Switch(Plates(a), Plates(none)).AtStart == LoginLikeness.Empty, "plates: nothing sendable: empty");

        // Plates: the same lone item in another slot or on another plate is other sent data, so the key differs.
        FakeMirage Lone(int plateIndex, int slotIndex) { var lone = new FakeMirage(); lone.GlamourPlates[plateIndex].ItemIds[slotIndex] = 1; return lone; }
        var lone00 = Lone(0, 0); var lone01 = Lone(0, 1); var lone10 = Lone(1, 0);
        Check(Sent(ReadPlates(lone00)) != Sent(ReadPlates(lone01)) && Plates(lone00) != Plates(lone01)
            && Sent(ReadPlates(lone00)) != Sent(ReadPlates(lone10)) && Plates(lone00) != Plates(lone10),
            "plates: one item moved to another slot or plate: other key");

        // Shared FATEs: whether the set is sent is the read's own answer; with a set sent before and after, each tab's key changes
        // exactly when that tab's sent zones change.
        int fatesBad = 0, fatesSetBad = 0, fatesBoth = 0, fatesSame = 0, fatesChanged = 0, fatesTabBad = 0;
        for (var round = 0; round < rounds; round++) {
            var before = RandomFates(r); var after = Copy(before); ChangeFates(r, after);
            var kb = new LoginPartKey[3]; var ka = new LoginPartKey[3];
            var sb = Fate(before, kb); var sa = Fate(after, ka);
            var rb = ReadFates(before); var ra = ReadFates(after);
            if (sb != rb is not null || sa != ra is not null) fatesSetBad++;
            if (rb is null || ra is null) continue;
            fatesBoth++;
            var sentSame = Sent(rb) == Sent(ra);
            if (sentSame != kb.SequenceEqual(ka)) fatesBad++;
            if (sentSame) fatesSame++; else fatesChanged++;
            for (var t = 0; t < 3; t++) if ((Sent(rb.Tabs[t].Zones) == Sent(ra.Tabs[t].Zones)) != (kb[t] == ka[t])) fatesTabBad++;
        }
        Check(fatesSetBad == 0, $"Shared FATEs: 'the set would be sent' is the read's answer ({fatesSetBad} wrong)");
        Check(fatesBad == 0 && fatesTabBad == 0 && fatesSame > 100 && fatesChanged > 100,
            $"Shared FATEs: keys and sent tabs change together ({fatesBad} sets, {fatesTabBad} tabs wrong; {fatesBoth} sent twice, {fatesSame} same, {fatesChanged} changed)");
        // At most 200 random sets to find one the read sends; none found is a failure with its own text, never an endless loop.
        var fa = RandomFates(new Random(3)); var fk = new LoginPartKey[3];
        var tries = 1;
        while (!Fate(fa, fk) && tries < 200) { fa = RandomFates(r); tries++; }
        Check(Fate(fa, fk) && ReadFates(fa) is not null, $"Shared FATEs: a set the read sends is found and sendable ({tries} of 200 tries)");
        var fz = Copy(fa); fz.TabArray[0].ZoneArray[6].TerritoryTypeId = 0; var fz2 = Copy(fz); fz2.TabArray[0].ZoneArray[6].CurrentRank ^= 3;
        var k1 = new LoginPartKey[3]; var k2 = new LoginPartKey[3]; Fate(fz, k1); Fate(fz2, k2);
        Check(k1[0] == k2[0], "Shared FATEs: a zone with territory 0 counts for nothing");
        var fm = Copy(fa); fm.TabArray[1].ZoneArray[0].MaxRank ^= 5; Fate(fm, k2);
        Check(fk[1] == k2[1] && Sent(ReadFates(fa)) == Sent(ReadFates(fm)), "Shared FATEs: the game's highest rank counts for neither");
        var fd = Copy(fa); fd.TabArray[2].ZoneArray[0].FateProgress = (ushort)(fd.TabArray[2].ZoneArray[0].FateProgress == 0 ? 1 : 0);
        fd.TabArray[2].ZoneArray[0].NeededFates = 3; fd.TabArray[2].ZoneArray[0].CurrentRank = 1; Fate(fd, k2);
        Check(Switch(fk[2], k2[2]).AtStart == LoginLikeness.Different && Switch(fk[2], fk[2]).AtStart == LoginLikeness.Equal, "Shared FATEs: other progress different, the same equal");
        var empty = new FakeFateAgent { TabArray = [new FakeTab { ZoneArray = new FakeZone[7] }, new FakeTab { ZoneArray = new FakeZone[7] }, new FakeTab { ZoneArray = new FakeZone[7] }] };
        Check(!Fate(empty, k2) && k2.All(k => k == LoginPartKey.Nothing) && ReadFates(empty) is null && Switch(fk[0], k2[0]).AtStart == LoginLikeness.Empty,
            "Shared FATEs: no zone: nothing sent, every tab empty");

        // Saddlebag pages: not loaded (the stored copy is sent), loaded and empty (sent as empty), or the rows with their slots.
        int bagsBad = 0, bagsKindBad = 0, bagsSame = 0, bagsChanged = 0;
        for (var round = 0; round < rounds; round++) {
            var before = RandomPage(r); var after = Copy(before); ChangePage(r, after);
            var sentSame = Sent(ReadPage(before)?.Select(x => new { x.Row, x.Slot })) == Sent(ReadPage(after)?.Select(x => new { x.Row, x.Slot }));
            if (sentSame != (Bag(before) == Bag(after))) bagsBad++;
            if (sentSame) bagsSame++; else bagsChanged++;
            var read = ReadPage(after); var key = Bag(after);
            var kindRight = read is null ? key == LoginPartKey.Nothing : read.Length == 0 ? key == LoginPartKey.SentEmpty : key.HasData;
            if (!kindRight) bagsKindBad++;
        }
        Check(bagsBad == 0 && bagsSame > 100 && bagsChanged > 100, $"saddlebags: key and sent page change together ({bagsBad} wrong; {bagsSame} same, {bagsChanged} changed)");
        Check(bagsKindBad == 0, $"saddlebags: not loaded, loaded empty and rows each have their own key ({bagsKindBad} wrong)");
        var page = new FakeContainer { Items = [new() { ItemId = 5, Quantity = 2 }] };
        var notLoaded = new FakeContainer { IsLoaded = false, Items = [new() { ItemId = 5, Quantity = 2 }] };
        var loadedEmpty = new FakeContainer { Items = [new() { ItemId = 0 }, new() { ItemId = 9, IsSymbolic = true, Quantity = 1 }] };
        Check(Switch(Bag(page), Bag(Copy(page))).AtStart == LoginLikeness.Equal, "saddlebags: the same rows: equal");
        Check(Switch(Bag(page), Bag(new FakeContainer { Items = [new() { ItemId = 5, Quantity = 3 }] })).AtStart == LoginLikeness.Different, "saddlebags: other rows: different");
        Check(Switch(Bag(page), Bag(notLoaded)).AtStart == LoginLikeness.Empty && Switch(Bag(page), Bag(loadedEmpty)).AtStart == LoginLikeness.LoadedEmpty,
            "saddlebags: not loaded and loaded empty are told apart");
        Check(Switch(Bag(loadedEmpty), Bag(loadedEmpty)).AtStart == LoginLikeness.LoadedEmpty, "saddlebags: two empty pages are not equal");
        var slot0 = new FakeContainer { Items = [new() { ItemId = 5, Quantity = 2 }, new() { ItemId = 0 }] };
        var slot1 = new FakeContainer { Items = [new() { ItemId = 0 }, new() { ItemId = 5, Quantity = 2 }] };
        Check(Sent(ReadPage(slot0)?.Select(x => new { x.Row, x.Slot })) != Sent(ReadPage(slot1)?.Select(x => new { x.Row, x.Slot })) && Bag(slot0) != Bag(slot1),
            "saddlebags: one item moved to another slot: other key");

        Console.WriteLine($"Login load read model: {passed} checks passed, {failed} failed ({rounds} changes per part).");
        if (failed > 0) throw new Exception($"Login load read model: {failed} checks failed");
    }

    // A login on A with the first key, then a switch to B whose first frame has the second.
    private static LoginLoadMeasure Switch(LoginPartKey onA, LoginPartKey onB) {
        var m = new LoginLoadMeasure();
        m.Observe(0, false, LoginPartKey.Nothing); m.Observe(0x1111, false, onA); m.Observe(0, false, onA); m.Observe(0x2222, false, onB);
        return m;
    }
}
