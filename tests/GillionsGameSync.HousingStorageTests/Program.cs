using GillionsGameSync;

// Testing 0.0.129.3 (Forgejo #1350 items 1-5): the housing storage diagnostics policy. Each check is named; a failure prints its name.
var passed = 0;
var failed = new List<string>();
void Check(bool condition, string name) { if (condition) passed++; else failed.Add(name); }

string[] names = ["HousingExteriorAppearance", "HousingExteriorPlacedItems", "HousingExteriorStoreroom", "HousingExteriorStoreroom2",
    "HousingInteriorAppearance", "HousingInteriorPlacedItems1", "HousingInteriorStoreroom1", "HousingInteriorStoreroom11",
    "Inventory1", "SaddleBag1", "RetainerPage1", "ArmoryMainHand", "Crystals", "Currency"];
string[] Reads(HousingWhere where, bool permission, string own = "none") => [.. names.Where(name => HousingStoragePolicy.ReadsContainer(where, permission, own, name))];

// No house: nothing is read, and the read is "not at a house".
Check(Reads(HousingWhere.None, true).Length == 0 && Reads(HousingWhere.None, false).Length == 0, "no house: no container is read");
Check(HousingRead.Nowhere is { Where: HousingWhere.None, Own: "none", Permission: false, House: null, Containers.Length: 0, Error: null }, "no house: the nowhere read is empty");
Check(HousingStoragePolicy.Line(HousingRead.Nowhere) == "Gillions housing storage: not at a house.", "no house: line");
Check(!HousingStoragePolicy.HasHouse(0) && !HousingStoragePolicy.HasHouse(ulong.MaxValue) && HousingStoragePolicy.HasHouse(1), "no house: 0 and all-ones are no house id");
Check(HousingStoragePolicy.HouseToken(new byte[32], 0) is null && HousingStoragePolicy.HouseToken(new byte[32], ulong.MaxValue) is null, "no house: no token");
Check(HousingStoragePolicy.Own(0, [("fc", 0), ("personal", 0)]) == "none", "no house: own none even if an owned id is also 0");

// Not inside: outside at a plot reads only the exterior containers; the workshop reads none.
Check(Reads(HousingWhere.Outside, true).SequenceEqual(["HousingExteriorAppearance", "HousingExteriorPlacedItems", "HousingExteriorStoreroom", "HousingExteriorStoreroom2"]),
    "not inside: outside reads the exterior containers only");
Check(Reads(HousingWhere.Workshop, true).Length == 0, "not inside: the workshop reads no container");
Check(Reads(HousingWhere.Inside, true).Length == 8 && Reads(HousingWhere.Inside, true).All(name => name.StartsWith("Housing", StringComparison.Ordinal)),
    "inside: every Housing container and nothing else (no bags, saddlebags, retainers, armoury, crystals, currency)");
// No permission (someone else's house): nothing is read, inside or out.
Check(Reads(HousingWhere.Inside, false).Length == 0 && Reads(HousingWhere.Outside, false).Length == 0, "no permission: no container is read");
// 0.0.129.5 (PP 12-13): the owner check showed no permission in the character's own yard. Outside an own estate the yard is
// read on ownership; inside, the permission is still needed; someone else's house (own "none") still reads nothing.
string[] exterior = ["HousingExteriorAppearance", "HousingExteriorPlacedItems", "HousingExteriorStoreroom", "HousingExteriorStoreroom2"];
foreach (var word in HousingStoragePolicy.OwnWords)
    Check(Reads(HousingWhere.Outside, false, word).SequenceEqual(exterior), "own yard: outside own " + word + " reads the exterior containers without permission");
Check(Reads(HousingWhere.Inside, false, "personal").Length == 0, "own yard: inside an own house without permission still reads nothing");
Check(Reads(HousingWhere.Workshop, false, "fc").Length == 0 && Reads(HousingWhere.None, false, "personal").Length == 0, "own yard: the workshop and nowhere read nothing");
Check(Reads(HousingWhere.Outside, false, "other").Length == 0 && Reads(HousingWhere.Outside, false, "").Length == 0 && Reads(HousingWhere.Outside, false, "Personal").Length == 0,
    "own yard: only an exact estate word counts as own");
Check(Reads(HousingWhere.Inside, true, "personal").Length == 8, "own yard: inside with permission is unchanged");

// 0.0.129.5: a container the client does not hold is listed as absent, never as not loaded or empty.
var absent = HousingStoragePolicy.Absent("HousingExteriorStoreroom");
Check(absent is { Absent: true, Loaded: false, Size: 0, Used: 0, Known: 0, Items.Length: 0 }, "absent: no counts or items");
Check(HousingStoragePolicy.Line(absent) == "Gillions housing storage: HousingExteriorStoreroom absent (the game holds no such container here).", "absent: line");
Check(!HousingStoragePolicy.Container("HousingExteriorStoreroom", false, 0, [], _ => true).Absent, "absent: a read container is never absent");

// Storeroom not opened: an unloaded container has no counts and is never "empty".
var unloaded = HousingStoragePolicy.Container("HousingInteriorStoreroom1", false, 175, [(5061u, 1)], _ => true);
Check(unloaded is { Loaded: false, Size: 0, Used: 0, Known: 0, Items.Length: 0 }, "not opened: an unloaded container carries no counts or items");
Check(HousingStoragePolicy.Line(unloaded) == "Gillions housing storage: HousingInteriorStoreroom1 not loaded.", "not opened: line says not loaded, not empty");
var empty = HousingStoragePolicy.Container("HousingInteriorStoreroom1", true, 175, [(0u, 0), (0u, 0)], _ => true);
Check(empty is { Loaded: true, Size: 175, Used: 0 } && HousingStoragePolicy.Line(empty) == "Gillions housing storage: HousingInteriorStoreroom1 loaded, 0 of 175 slots used (0 item rows).",
    "opened and empty: loaded with 0 used is a real empty");

// What a slot holds: used slots need an item id and a positive quantity; Known counts Item rows; the sample is 5 distinct ids.
(uint, int)[] slots = [(10, 1), (0, 3), (11, 0), (12, 1), (12, 1), (13, 2), (14, 1), (15, 1), (16, 1), (999999, 1)];
var full = HousingStoragePolicy.Container("HousingInteriorStoreroom2", true, 175, slots, id => id < 1000);
Check(full is { Loaded: true, Size: 175, Used: 8, Known: 7 }, "slots: used and known counts");
Check(full.Items.SequenceEqual([10u, 12u, 13u, 14u, 15u]), "slots: a sample of 5 distinct item ids in slot order");
Check(HousingStoragePolicy.Container("HousingInteriorStoreroom2", true, -4, [], _ => true).Size == 0, "slots: a negative size reads as 0");

// Own estate: the first of chamber, apartment, personal, fc, shared whose id equals the house.
(string, ulong)[] owned = [("chamber", 7), ("apartment", 8), ("personal", 9), ("fc", 10), ("shared", 11), ("shared", 12)];
Check(HousingStoragePolicy.Own(10, owned) == "fc" && HousingStoragePolicy.Own(9, owned) == "personal" && HousingStoragePolicy.Own(7, owned) == "chamber"
    && HousingStoragePolicy.Own(8, owned) == "apartment" && HousingStoragePolicy.Own(12, owned) == "shared", "own: each estate is told apart");
Check(HousingStoragePolicy.Own(99, owned) == "none", "own: someone else's house is none");
Check(HousingStoragePolicy.Own(10, [("fc", 10), ("personal", 10)]) == "personal", "own: personal is tried before fc");
Check(HousingStoragePolicy.Own(10, [("other", 10)]) == "none", "own: an unknown word never matches");

// The house token: 8 hex, the same within a session, different across sessions, and never the id.
var key1 = HousingStoragePolicy.NewSessionKey(); var key2 = HousingStoragePolicy.NewSessionKey();
var t1 = HousingStoragePolicy.HouseToken(key1, 0x0123_0456_0007_0089);
Check(t1 is { Length: 8 } && t1.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'), "token: 8 lower hex");
Check(t1 == HousingStoragePolicy.HouseToken(key1, 0x0123_0456_0007_0089), "token: the same house gives the same token in a session");
Check(t1 != HousingStoragePolicy.HouseToken(key2, 0x0123_0456_0007_0089), "token: a new session gives a new token");
Check(t1 != HousingStoragePolicy.HouseToken(key1, 0x0123_0456_0007_008A), "token: another house gives another token");
Check(key1.Length == 32 && !key1.SequenceEqual(key2), "token: the session key is 32 random bytes");

// The change gate.
HousingRead Inside(string? house, params HousingContainerRead[] containers) => new(HousingWhere.Inside, "fc", true, false, false, house, containers);
var gate = new HousingLogGate();
var a = HousingStoragePolicy.Container("HousingInteriorStoreroom1", false, 0, [], _ => true);
var b = HousingStoragePolicy.Container("HousingInteriorStoreroom2", true, 175, [(5u, 1)], _ => true);
var first = gate.Changed(Inside("aaaaaaaa", a, b));
Check(first.House && first.Containers.Length == 2, "gate: the first read logs the house and every container");
var again = gate.Changed(Inside("aaaaaaaa", a, b));
Check(!again.House && again.Containers.Length == 0, "gate: an unchanged read logs nothing");
var a2 = HousingStoragePolicy.Container("HousingInteriorStoreroom1", true, 175, [(6u, 1)], _ => true);
var opened = gate.Changed(Inside("aaaaaaaa", a2, b));
Check(!opened.House && opened.Containers.Length == 1 && opened.Containers[0] == a2, "gate: opening the storeroom logs only the container that loaded");
var left = gate.Changed(HousingRead.Nowhere);
Check(left.House && left.Containers.Length == 0, "gate: leaving logs the house line once");
var back = gate.Changed(Inside("aaaaaaaa", a2, b));
Check(back.House && back.Containers.Length == 2, "gate: coming back logs every container again");
var other = gate.Changed(Inside("bbbbbbbb", a2, b));
Check(other.House && other.Containers.Length == 2, "gate: another house logs every container again");
gate.Reset();
Check(gate.Changed(Inside("bbbbbbbb", a2, b)) is { House: true, Containers.Length: 2 }, "gate: logout forgets everything");
var absentGate = new HousingLogGate();
var notLoaded = HousingStoragePolicy.Container("HousingExteriorStoreroom", false, 0, [], _ => true);
Check(absentGate.Changed(Inside("cccccccc", absent)).Containers.Length == 1 && absentGate.Changed(Inside("cccccccc", absent)).Containers.Length == 0
    && absentGate.Changed(Inside("cccccccc", notLoaded)).Containers.Length == 1, "gate: absent is logged once, and absent to not loaded is a change");
var failedRead = HousingRead.Failed(new InvalidOperationException("ward 12 plot 3 secret"));
Check(failedRead is { Error: "InvalidOperationException", Where: HousingWhere.None, Containers.Length: 0 }, "failed: the type name only, no message");
Check(HousingStoragePolicy.Line(failedRead) == "Gillions housing storage: read failed (InvalidOperationException); nothing kept.", "failed: line");
Check(gate.Changed(failedRead).House, "gate: a failed read is logged");

// The diagnostic line never carries anything but fixed words, counts and the token.
var line = HousingStoragePolicy.Line(new HousingRead(HousingWhere.Inside, "chamber", true, false, true, "0a1b2c3d", [a, b]));
Check(line == "Gillions housing storage: inside, house 0a1b2c3d, own chamber, permission yes, room, 2 containers read.", "line: inside");

Console.WriteLine($"Housing storage policy: {passed} passed, {failed.Count} failed.");
foreach (var name in failed) Console.WriteLine($"FAILED: {name}");
return failed.Count == 0 ? 0 : 1;
