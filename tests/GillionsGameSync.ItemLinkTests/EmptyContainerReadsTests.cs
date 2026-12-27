using GillionsGameSync;

// Forgejo #1781: synthetic container states through the real rules, the real Assemble and the real read times. The first two
// sequences have the timings of a sync log in which all pages were loaded and empty from the login until the bag was opened.
internal static class EmptyContainerReadsTests {
    private const ulong A = 11, B = 22;

    // One player's game and plugin: the pages as the game has them now, the window, the clock and each character's kept copies.
    private sealed class Game {
        internal readonly Dictionary<string, InventoryContainerObservation> KeptA = new(StringComparer.Ordinal), KeptB = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, DateTime> TimesA = new(StringComparer.Ordinal), TimesB = new(StringComparer.Ordinal);
        internal SaddlebagEmptyReads Watch = new();
        internal ulong Character;
        internal bool Window, Loading;
        internal long Now = 1_000_000;
        internal int Requests;
        internal readonly InventoryRow[]?[] Pages = new InventoryRow[]?[4];

        internal void Set(params InventoryRow[]?[] pages) { for (var i = 0; i < 4; i++) Pages[i] = i < pages.Length ? pages[i] : []; }
        internal void All(InventoryRow[]? page) { for (var i = 0; i < 4; i++) Pages[i] = page; }
        // Frames of 100 ms.
        internal void Run(long milliseconds) {
            for (var end = Now + milliseconds; Now < end;) {
                Now += 100;
                if (Watch.Observe(Character, Window, Pages.Select(page => page is null || Loading ? ContainerState.NotLoaded : page.Length == 0 ? ContainerState.Empty : ContainerState.Items).ToArray(), Now)) Requests++;
            }
        }
        internal void Login(ulong character, InventoryRow[]? page) { Character = 0; Window = false; Run(300); Character = character; All(page); Run(300); }
        private DateTime At => DateTime.UnixEpoch.AddYears(56).AddMilliseconds(Now);
        internal InventoryAssembly Upload() {
            var at = At;
            var reads = InventoryObservationPolicy.RequiredLocations.Select(location => new ContainerRead(location, true, location == "EquippedItems" ? [Row(1, location)] : [])).ToList();
            for (var i = 0; i < 4; i++) {
                var location = InventoryObservationPolicy.CarriedLocations[i];
                reads.Add(new(location, Pages[i] is not null, Pages[i]?.Select(row => row with { Location = location }).ToArray() ?? []));
            }
            var (kept, times) = Character == A ? (KeptA, TimesA) : (KeptB, TimesB);
            reads = Watch.Apply(reads, Character);
            var assembled = InventoryObservationPolicy.Assemble(reads, kept, at)!;
            CarriedReadTimePolicy.Record(reads, kept, times, at);
            return assembled;
        }
    }

    private static InventoryRow Row(uint item, string location = "") => new(item, 5, 0, 0, location, InventoryObservationPolicy.NativeSource);

    internal static void Run() {
        var checks = 0;
        void Check(bool value, string why) { checks++; if (!value) throw new Exception("Empty containers: " + why); }
        string[] pages = InventoryObservationPolicy.CarriedLocations;
        int Bag(InventoryAssembly sent) => sent.Items.Count(row => pages.Contains(row.Location, StringComparer.Ordinal));
        bool Is(string[] locations, params string[] expected) => locations.Where(location => pages.Contains(location, StringComparer.Ordinal)).SequenceEqual(expected, StringComparer.Ordinal);
        InventoryRow[] one = [Row(100)], two = [Row(200), Row(201)];

        Check(new SaddlebagEmptyReads().Apply([new("Inventory2", true, []), new("SaddleBag1", false, []), new("SaddleBag2", true, [])], A) is [{ Loaded: true }, { Loaded: false }, { Loaded: false }],
            "only a saddlebag page is changed, other empty containers are left as they are");

        // A: loaded and empty from the login; the first upload 8 s later; opened after 3.5 minutes, items on all four pages.
        var game = new Game();
        game.Login(A, []);
        game.Run(8000);
        var sent = game.Upload();
        Check(Is(sent.UnobservedLocations, pages) && Is(sent.ObservedLocations) && Is(sent.CarriedLocations) && game.KeptA.Count == 0,
            "a login without opening the bag, nothing kept: never read, not empty, and nothing is kept");
        game.Run(206_000);
        game.All(null); game.Run(300); game.Window = true; game.All(two); game.Run(200);
        sent = game.Upload();
        Check(Is(sent.ObservedLocations, pages) && Bag(sent) == 8 && game.KeptA.Count == 4, "opened with items: read at once, without waiting for the second");
        game.Run(3000); game.Window = false; game.Run(5000);
        Check(game.Requests == 0, "pages with items ask for no extra upload");

        // The next login of A without opening: the kept copy is sent and stays, with its read time.
        var readAt = game.TimesA["SaddleBag1"];
        game.Login(A, []);
        game.Run(60_000);
        sent = game.Upload();
        Check(Is(sent.CarriedLocations, pages) && Is(sent.ObservedLocations) && Bag(sent) == 8 && !sent.StoreChanged, "a login without opening the bag: the kept copy is sent");
        Check(game.KeptA["PremiumSaddleBag2"].Items.Count == 2 && game.TimesA["SaddleBag1"] == readAt, "and neither the kept copy nor its read time changes");

        // B: loaded and empty after the switch, opened 27 s later: page 1 has an item, the other three are really empty.
        game.Login(B, []);
        game.Run(2000);
        sent = game.Upload();
        Check(Is(sent.UnobservedLocations, pages) && Bag(sent) == 0 && game.KeptB.Count == 0 && game.KeptA["SaddleBag1"].Items.Count == 2, "a second character: nothing of the first, never read, the first one's copy stays");
        game.Run(25_000);
        game.All(null); game.Run(200); game.Window = true; game.Set(one, [], [], []); game.Run(500);
        sent = game.Upload();
        Check(Is(sent.ObservedLocations, "SaddleBag1") && Is(sent.UnobservedLocations, pages[1..]) && game.Requests == 0, "just opened: the page with an item is read, an empty one not yet");
        game.Run(1000);
        Check(game.Requests == 1, "once the empty pages count, one upload is asked for");
        sent = game.Upload();
        Check(Is(sent.ObservedLocations, pages) && Bag(sent) == 1 && game.KeptB["PremiumSaddleBag2"].Items.Count == 0, "opened and really empty: empty is sent and kept");
        game.Window = false; game.Run(60_000);
        sent = game.Upload();
        Check(Is(sent.ObservedLocations, pages) && game.Requests == 1, "after closing the window the empty pages still count, and no more uploads are asked for");

        // The game unloads the pages within a session; loaded and empty again is no proof until the bag is opened again.
        game.All(null); game.Run(5000); game.All([]); game.Run(60_000);
        sent = game.Upload();
        Check(Is(sent.CarriedLocations, pages) && Bag(sent) == 1, "unloaded and loaded again without opening: the kept copy, page 1 with its item");

        // Back to A: its copy, not B's.
        game.Login(A, []); game.Run(3000);
        Check(Bag(game.Upload()) == 8, "back to the first character: its own kept copy");

        // Emptied by the player while the window is open, then closed; the change may come just after the closing.
        foreach (var (closeFirst, name) in new[] { (false, "emptied, then closed"), (true, "closed, the change just after") }) {
            var player = new Game();
            player.Login(A, []);
            player.All(null); player.Run(200); player.Window = true; player.All(one); player.Run(400);
            player.Upload();
            if (closeFirst) { player.Window = false; player.Run(1000); }
            player.All([]); player.Run(100); player.Window = false; player.Run(4000);
            sent = player.Upload();
            Check(Is(sent.ObservedLocations, pages) && Bag(sent) == 0 && player.KeptA["SaddleBag1"].Items.Count == 0, name + ": empty is sent");
        }
        // Items that vanish while the window is closed were not taken out by the player.
        var gone = new Game();
        gone.Login(A, []);
        gone.All(null); gone.Run(200); gone.Window = true; gone.All(one); gone.Run(3000); gone.Upload(); gone.Window = false; gone.Run(10_000);
        gone.All([]); gone.Run(5000);
        Check(Is(gone.Upload().CarriedLocations, pages) && gone.KeptA["SaddleBag1"].Items.Count == 1, "items gone while the window was closed: the kept copy stays");

        // A logout before the read: the kept copy is still the old one, and it is right after the next opening.
        foreach (var takenOut in new[] { false, true }) {
            var early = new Game();
            early.Login(A, []);
            early.All(null); early.Run(200); early.Window = true; early.All(one); early.Run(2000); early.Upload();
            if (takenOut) { early.All([]); early.Run(1500); } else { early.Login(A, []); early.All(null); early.Run(200); early.Window = true; early.All([]); early.Run(1500); }
            Check(early.Requests == 1, "an upload is asked for once the pages count as empty");
            early.Login(A, []); early.Run(8000);
            sent = early.Upload();
            Check(Is(sent.CarriedLocations, pages) && Bag(sent) == 4, $"logged out before it (taken out: {takenOut}): the old copy until the next opening");
            early.All(null); early.Run(200); early.Window = true; early.All([]); early.Run(1500);
            Check(early.Requests == 2 && Bag(early.Upload()) == 0 && early.KeptA["SaddleBag1"].Items.Count == 0, "the next opening asks again and sends empty");
        }
        // The last item taken out and put back, or moved to another page, then a logout before the next read: it doesn't disappear.
        foreach (var moved in new[] { false, true }) {
            var item = new Game();
            item.Login(A, []);
            item.All(null); item.Run(200); item.Window = true; item.Set(one, [], [], []); item.Run(2000); item.Upload();
            if (moved) { item.Set([], one, [], []); item.Run(1500); }
            else { item.Set([], [], [], []); item.Run(1500); item.Set(one, [], [], []); item.Run(300); }
            item.Login(A, []); item.Run(3000);
            Check(Bag(item.Upload()) == 1, $"the last item {(moved ? "moved to another page" : "taken out and put back")}, no read before the logout: it is still sent");
        }

        // The game clears a page while it still says "loaded", and unloads it or shows a loading screen only some frames later.
        // A read in between sends the kept copy.
        foreach (var (closed, clearedFor, loading) in new[] { (0, 100, false), (1000, 100, false), (0, 800, false), (0, 800, true), (1000, 0, true), (0, 0, true) }) {
            var travel = new Game();
            travel.Login(A, []);
            travel.All(null); travel.Run(200); travel.Window = true; travel.All(two); travel.Run(2000); travel.Upload();
            if (closed > 0) { travel.Window = false; travel.Run(closed); }
            if (clearedFor > 0) { travel.All([]); travel.Run(clearedFor); Check(Bag(travel.Upload()) == 8, "a read while it is empty for less than a second"); }
            if (loading) { travel.Loading = true; travel.Run(100); travel.All([]); } else travel.All(null);
            travel.Run(3000); travel.Window = false; travel.Loading = false; travel.All([]); travel.Run(3000);
            sent = travel.Upload();
            Check(Is(sent.CarriedLocations, pages) && Bag(sent) == 8 && travel.KeptA["SaddleBag1"].Items.Count == 2,
                $"loaded and empty for {clearedFor} ms before {(loading ? "a loading screen" : "the unload")}, window closed {closed} ms before: the kept copy stays");
        }
        // Empty, one item back for a moment, empty again: the second starts over. A read before the next frame counts nothing.
        var back = new Game();
        back.Login(A, []);
        back.All(null); back.Run(200); back.Window = true; back.All(two); back.Run(2000); back.Upload();
        back.All([]);
        Check(Bag(back.Upload()) == 8, "empty for a read, not yet seen by the watch");
        back.Run(700); back.All(one); back.Run(100); back.All([]); back.Run(700);
        Check(Bag(back.Upload()) == 8, "empty twice for less than a second");
        back.Run(400);
        Check(back.Requests == 1 && Bag(back.Upload()) == 0, "after a full second it counts, and an upload is asked for");
        // It counts, then an item comes back and the game clears the page: that is a new start.
        back.All(one); back.Run(300); back.Upload(); back.Window = false; back.Run(5000); back.All([]); back.Run(5000);
        Check(Bag(back.Upload()) == 4, "items again after it counted: nothing is left of the old proof");

        // The window open over a page that isn't loaded, or for less than a second, proves nothing.
        var slow = new Game();
        slow.Login(A, []);
        slow.All(null); slow.Window = true; slow.Run(5000); slow.All([]); slow.Run(500);
        Check(Is(slow.Upload().UnobservedLocations, pages), "a slow answer: the second starts when the page is loaded, not when the window opens");
        slow.Window = false; slow.Run(200); slow.Window = true; slow.Run(700);
        Check(Is(slow.Upload().UnobservedLocations, pages), "two short looks don't add up to a second");
        slow.Run(400);
        Check(Is(slow.Upload().ObservedLocations, pages), "a full second does");

        // The plugin loaded again in the middle of a session: with items in the page, with a really empty one, with the window open.
        var again = new Game();
        again.Login(A, []);
        again.All(null); again.Run(200); again.Window = true; again.Set(one, [], [], []); again.Run(2000); again.Upload(); again.Window = false; again.Run(5000);
        again.Watch = new(); again.Run(1000);
        sent = again.Upload();
        Check(Is(sent.ObservedLocations, "SaddleBag1") && Is(sent.CarriedLocations, pages[1..]) && Bag(sent) == 1, "after a plugin reload: items are read, empty pages are sent from the kept copy, which is empty");
        again.Window = true; again.Run(1200);
        Check(Is(again.Upload().ObservedLocations, pages), "and opening the bag proves the empty pages again");

        // Proven empty on one character, then a switch: nothing is proven on the other.
        var other = new Game();
        other.Login(A, []);
        other.Window = true; other.Run(2000);
        Check(Is(other.Upload().ObservedLocations, pages), "an empty bag, opened: empty is sent");
        other.Login(B, []); other.Run(5000);
        Check(Is(other.Upload().UnobservedLocations, pages) && other.KeptB.Count == 0, "then another character with pages not yet arrived: never read");

        // No character, or another one than the watch has seen, never counts.
        var watch = new SaddlebagEmptyReads();
        ContainerState[] empty = [ContainerState.Empty, ContainerState.Empty, ContainerState.Empty, ContainerState.Empty];
        for (long at = 0; at <= 3000; at += 100) watch.Observe(0, true, empty, at);
        Check(!watch.EmptyCounts(0, "SaddleBag1"), "no character: nothing counts");
        for (long at = 4000; at <= 6000; at += 100) watch.Observe(A, true, empty, at);
        Check(watch.EmptyCounts(A, "SaddleBag1") && !watch.EmptyCounts(B, "SaddleBag1") && !watch.EmptyCounts(A, "Inventory1"), "only the watched character's saddlebag pages");

        // Kept copies from before: an empty one may be a page that hadn't arrived, one with items is real.
        var kept = new Dictionary<string, InventoryContainerObservation>(StringComparer.Ordinal) {
            ["SaddleBag1"] = new() { Items = [new() { ItemId = 5, Quantity = 1 }] }, ["SaddleBag2"] = new(), ["PremiumSaddleBag1"] = new() { Items = null! }, ["PremiumSaddleBag2"] = null! };
        var times = pages.ToDictionary(page => page, _ => DateTime.UnixEpoch, StringComparer.Ordinal);
        Check(KeptSaddlebagPolicy.DropUnprovenEmpties(kept, times) && kept.Keys.SequenceEqual(["SaddleBag1"]) && times.Keys.SequenceEqual(["SaddleBag1"]), "an old empty copy and its read time are dropped, a copy with items stays");
        Check(!KeptSaddlebagPolicy.DropUnprovenEmpties(kept, times) && kept.Count == 1, "a second time there is nothing to drop");

        // Retainers: the game's own list says whether the part holds anything.
        var retainers = new RetainerEmptyReads();
        Check(!retainers.Counts("7", RetainerPart.Bags, true, true), "called, the pages still empty although the list counts items: not read");
        Check(retainers.Counts("7", RetainerPart.Bags, false, true) && retainers.Counts("7", RetainerPart.Bags, true, true), "arrived, then emptied by the player: empty counts");
        Check(!retainers.Counts("7", RetainerPart.Listings, true, true) && !retainers.Counts("7", RetainerPart.Gil, true, true) && !retainers.Counts("7", RetainerPart.Gear, true, true), "each part by its own evidence");
        Check(!retainers.Counts("8", RetainerPart.Bags, true, true), "another retainer starts over");
        Check(retainers.Counts("8", RetainerPart.Bags, true, false), "a retainer the list says is empty: empty counts at once");
        retainers.Counts("8", RetainerPart.Bags, false, true); retainers.Bind("8");
        Check(retainers.Counts("8", RetainerPart.Bags, true, true), "the same retainer still active: nothing starts over");
        retainers.Bind(null);
        Check(!retainers.Counts("8", RetainerPart.Bags, true, true), "the same retainer called again starts over");
        Check(RetainerEmptyReads.BagsMayBeFilled(3, true, true) && RetainerEmptyReads.BagsMayBeFilled(3, false, false), "the list counts items: an entirely empty read may not have arrived");
        Check(RetainerEmptyReads.BagsMayBeFilled(0, true, false), "no item counted but the worn gear isn't there either (only crystals): may not have arrived");
        Check(!RetainerEmptyReads.BagsMayBeFilled(0, true, true) && !RetainerEmptyReads.BagsMayBeFilled(0, false, false), "no item counted, the gear there or no class yet: empty");
        Console.WriteLine($"Empty container reads PASS: {checks}; synthetic states, no native collection.");
    }
}
