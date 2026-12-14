#if GILLIONS_TEST_BUILD || GILLIONS_HOUSING_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace GillionsGameSync;

// Testing 0.0.129.3 (Forgejo #1350 items 1-5, owner 12-12 "Test build first"): housing storage diagnostics. Read-only and
// local only: what the client holds for the house the character is at goes to the sync log (Support > Export sync log)
// and the diagnostics, never to the Site. No world, ward, plot, room or apartment number, house name or item text is
// kept or written; a house is an 8-hex token keyed by a random per-session key that is never stored. This file has no
// game or Dalamud types, so the test project compiles it as it is (GILLIONS_HOUSING_TESTS).

// Where the character is, from HousingManager's current housing territory.
internal enum HousingWhere { None, Outside, Inside, Workshop }

// One housing inventory container as read. A container the client hasn't loaded is Loaded=false with no counts: it is
// never reported as empty. Known is how many used slots hold an Item sheet row; Items is a sample of their item ids.
// Absent (0.0.129.5): the client holds no such container here at all (a null container), which is not "not loaded".
internal sealed record HousingContainerRead(string Name, bool Loaded, int Size, int Used, int Known, uint[] Items, bool Absent = false);

// One read of the house the character is at. Own is which of the character's own estates this house is (fixed words),
// or "none" (someone else's, or not known). House is the session token, null when there is no house id.
internal sealed record HousingRead(HousingWhere Where, string Own, bool Permission, bool Apartment, bool Room, string? House,
    HousingContainerRead[] Containers, string? Error = null) {
    internal static readonly HousingRead Nowhere = new(HousingWhere.None, "none", false, false, false, null, []);
    internal static HousingRead Failed(Exception error) => Nowhere with { Error = error.GetType().Name };
}

internal static class HousingStoragePolicy {
    internal const int SampleItems = 5;
    internal const string ContainerPrefix = "Housing";
    internal const string ExteriorPrefix = "HousingExterior";
    // The estate words, in the order they are tried. "none" when the house is none of the character's own.
    internal static readonly string[] OwnWords = ["chamber", "apartment", "personal", "fc", "shared"];

    internal static string WhereText(HousingWhere where) => where switch {
        HousingWhere.Outside => "outside", HousingWhere.Inside => "inside", HousingWhere.Workshop => "workshop", _ => "none",
    };

    // Which containers a read looks at. Nowhere and the workshop: none (no house storage is in reach; a container left over
    // from an earlier house must not be read as this one). Outside at a plot: the exterior containers. Inside: all of them.
    // A house the character has no permission on: none (item 3, someone else's furniture is not read), except outside one of
    // the character's own estates (0.0.129.5, PP 12-13): the owner check showed the client reports no permission in the
    // character's own yard, so the yard of an own house is read on ownership. Inside still needs the permission.
    internal static bool ReadsContainer(HousingWhere where, bool permission, string own, string name) =>
        name.StartsWith(ContainerPrefix, StringComparison.Ordinal) && where switch {
            HousingWhere.Inside => permission,
            HousingWhere.Outside => (permission || OwnWords.Contains(own, StringComparer.Ordinal)) && name.StartsWith(ExteriorPrefix, StringComparison.Ordinal),
            _ => false,
        };

    // A valid house id: the client uses 0 and all-ones for "no house".
    internal static bool HasHouse(ulong id) => id is not 0 and not ulong.MaxValue;

    // The first of the character's own estates (in OwnWords order) whose id equals this house, else "none".
    // owned holds one id per OwnWords entry; "shared" may list more than one (shared estates 0 and 1).
    internal static string Own(ulong house, IReadOnlyList<(string Word, ulong Id)> owned) {
        if (!HasHouse(house)) return "none";
        foreach (var word in OwnWords)
            foreach (var (ownWord, id) in owned)
                if (ownWord == word && HasHouse(id) && id == house) return word;
        return "none";
    }

    // The house token: HMAC-SHA256 of the house id under a key made at plugin start and held only in memory, first 8 hex.
    // A house id holds the world, ward and plot (a small space a plain hash could be searched across), so it is keyed;
    // the key is never written, so a token can't be turned back into a house or matched across sessions.
    internal static string? HouseToken(byte[] sessionKey, ulong house) =>
        HasHouse(house) ? Convert.ToHexStringLower(HMACSHA256.HashData(sessionKey, BitConverter.GetBytes(house)))[..8] : null;

    internal static byte[] NewSessionKey() => RandomNumberGenerator.GetBytes(32);

    // One container from its slots (item id and quantity per slot). A used slot has an item id and a positive quantity.
    // 0.0.129.5: a container the client does not hold (null), listed so the log shows it rather than skipping it.
    internal static HousingContainerRead Absent(string name) => new(name, false, 0, 0, 0, [], true);

    internal static HousingContainerRead Container(string name, bool loaded, int size, IEnumerable<(uint ItemId, int Quantity)> slots, Func<uint, bool> isItem) {
        if (!loaded) return new(name, false, 0, 0, 0, []);
        var used = 0; var known = 0;
        var sample = new List<uint>(SampleItems);
        foreach (var (itemId, quantity) in slots) {
            if (itemId == 0 || quantity <= 0) continue;
            used++;
            if (isItem(itemId)) known++;
            if (sample.Count < SampleItems && !sample.Contains(itemId)) sample.Add(itemId);
        }
        return new(name, true, Math.Max(0, size), used, known, [.. sample]);
    }

    internal static string Line(HousingRead read) => read.Error is { } error
        ? $"Gillions housing storage: read failed ({error}); nothing kept."
        : read.Where == HousingWhere.None ? "Gillions housing storage: not at a house."
        : $"Gillions housing storage: {WhereText(read.Where)}, house {read.House ?? "none"}, own {read.Own}, permission {(read.Permission ? "yes" : "no")}"
          + (read.Apartment ? ", apartment" : "") + (read.Room ? ", room" : "") + $", {read.Containers.Length} containers read.";

    internal static string Line(HousingContainerRead container) => container.Absent
        ? $"Gillions housing storage: {container.Name} absent (the game holds no such container here)."
        : container.Loaded
        ? $"Gillions housing storage: {container.Name} loaded, {container.Used} of {container.Size} slots used ({container.Known} item rows)."
        : $"Gillions housing storage: {container.Name} not loaded.";
}

// Logs a read only when it changed: the house facts once per change, each container once per change of its counts.
// Leaving a house (or logging out) forgets the containers, so coming back logs them again.
internal sealed class HousingLogGate {
    private string? house;
    private readonly Dictionary<string, string> containers = new(StringComparer.Ordinal);

    internal (bool House, HousingContainerRead[] Containers) Changed(HousingRead read) {
        var houseKey = $"{read.Where}|{read.Own}|{read.Permission}|{read.Apartment}|{read.Room}|{read.House}|{read.Error}";
        var houseChanged = houseKey != house;
        if (houseChanged) { house = houseKey; containers.Clear(); }
        var changed = new List<HousingContainerRead>();
        foreach (var container in read.Containers) {
            var key = $"{container.Absent}|{container.Loaded}|{container.Size}|{container.Used}|{container.Known}|{string.Join(',', container.Items)}";
            if (containers.TryGetValue(container.Name, out var last) && last == key) continue;
            containers[container.Name] = key;
            changed.Add(container);
        }
        return (houseChanged, [.. changed]);
    }

    internal void Reset() { house = null; containers.Clear(); }
}
#endif
