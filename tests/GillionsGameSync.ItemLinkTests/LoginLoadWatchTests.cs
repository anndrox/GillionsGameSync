using GillionsGameSync;

// PP 12-24 (PC audit 3): glamour plates and Shared FATEs count only once the game loaded them for this character in this login.
// "Stale is fine, another character's plates never." The sequences, not only the flags.
internal static class LoginLoadWatchTests {
    private const ulong A = 0x1111, B = 0x2222;
    private const ulong PlatesA = 0xA1, PlatesA2 = 0xA2, PlatesB = 0xB1;

    internal static void Run() {
        var checks = 0;
        void Check(bool value, string why) { checks++; if (!value) throw new Exception("Login load watch: " + why); }
        var settle = LoginLoadWatch.SettleMilliseconds;

        // Plates: A loads them in this login (not loaded, then loaded).
        var w = new LoginLoadWatch();
        Check(!w.Fresh(PlatesA), "never observed: nothing counts");
        w.Observe(A, false, null, 0);
        Check(!w.Fresh(null), "nothing to read never counts");
        w.Observe(A, true, null, 10);
        w.Observe(A, true, PlatesA, 400);
        Check(w.Fresh(PlatesA), "A: plates that appear after this login's start are A's");
        Check(!w.Fresh(PlatesB), "a read that differs from what the watch saw last does not count");
        w.Observe(A, true, PlatesA2, 900);
        Check(w.Fresh(PlatesA2), "A edits a plate: still A's");

        // A loaded, switch to B without opening; Loaded staying true across the switch (the same bytes still in memory).
        w.Observe(0, false, PlatesA2, 1000);
        Check(!w.Fresh(PlatesA2), "logged out: nothing counts");
        w.Observe(B, true, PlatesA2, 1100);
        Check(!w.Fresh(PlatesA2), "B: A's plates still in memory at B's first frame do not count");
        for (var t = 1200; t <= 60000; t += 700) w.Observe(B, true, PlatesA2, t);
        Check(!w.Fresh(PlatesA2), "B never opens them, request flag left on: A's plates never count for B, however long");

        // Then B opens the plates: the request flag drops and rises again; the old set is still there at the rise, and the
        // server answers slowly (PP 12-24): A's set never counts for B by time.
        w.Observe(B, false, PlatesA2, 61000);
        w.Observe(B, true, PlatesA2, 61100);
        Check(!w.Fresh(PlatesA2), "B: not at the moment of the request; the old set may still be there");
        for (var t = 61200; t <= 61100 + 3 * settle; t += 500) w.Observe(B, true, PlatesA2, t);
        Check(!w.Fresh(PlatesA2), "B, slow answer: A's set still in memory with the request on never counts for B, however long");
        Check(w.State.Contains("previous character's=yes"), "the diagnostic says the data is the previous character's");
        Check(w.HoldsPrevious && !w.IsFresh, "the login flags say: the previous character's set, not fresh");
        w.Observe(B, true, PlatesB, 61400);
        Check(w.Fresh(PlatesB), "B: the set that replaced it after the request is B's");
        Check(!w.HoldsPrevious && w.IsFresh, "the login flags say: fresh, not the previous character's");
        Check(!w.Fresh(PlatesA2), "B: A's key never counts again");

        // A's set gone and back for B (a zone change): still A's set, never B's.
        var back = new LoginLoadWatch();
        back.Observe(A, false, null, 0);
        back.Observe(A, false, PlatesA, 10);
        back.Observe(B, false, PlatesA, 20);
        back.Observe(B, false, null, 30);
        back.Observe(B, false, PlatesA, 40);
        Check(!back.Fresh(PlatesA), "B: the previous character's set reappearing never counts");
        back.Observe(B, true, PlatesA, 50);
        back.Observe(B, true, PlatesB, 60);
        Check(back.Fresh(PlatesB), "B, fast answer: B's own set counts as soon as it replaces A's");

        // A to B through a logged-out frame: A's set gone and back for B still never counts.
        var viaLogout = new LoginLoadWatch();
        viaLogout.Observe(A, false, null, 0);
        viaLogout.Observe(A, false, PlatesA, 10);
        viaLogout.Observe(0, false, PlatesA, 20);
        viaLogout.Observe(B, false, PlatesA, 30);
        viaLogout.Observe(B, false, null, 40);
        viaLogout.Observe(B, false, PlatesA, 50);
        Check(!viaLogout.Fresh(PlatesA), "through a logout: the previous character's set reappearing never counts");

        // Data that changed while logged out, after a switch: not A's last set, but nothing vouches for it either; no time rule.
        var logoutChange = new LoginLoadWatch();
        logoutChange.Observe(A, false, PlatesA, 0);
        logoutChange.Observe(0, false, PlatesA, 10);
        logoutChange.Observe(0, false, PlatesA2, 20);
        logoutChange.Observe(B, false, PlatesA2, 30);
        logoutChange.Observe(B, true, PlatesA2, 40);
        logoutChange.Observe(B, true, PlatesA2, 40 + 2 * settle);
        Check(!logoutChange.Fresh(PlatesA2), "after a switch, time never vouches for data, even data that changed while logged out");

        // Direct switch B to A with no logged-out frame in between.
        w.Observe(A, true, PlatesB, 70000);
        Check(!w.Fresh(PlatesB), "a character change without a logout frame also starts over");

        // A loaded, log out and back in to A: the same plates, but nothing proves they were loaded again.
        var relog = new LoginLoadWatch();
        relog.Observe(A, false, null, 0);
        relog.Observe(A, false, PlatesA, 100);
        Check(relog.Fresh(PlatesA), "relog: A loaded once");
        relog.Observe(0, false, PlatesA, 200);
        Check(!relog.HoldsPrevious, "logged out: the login flags never say the previous character's");
        relog.Observe(A, false, PlatesA, 300);
        relog.Observe(A, false, PlatesA, 310);
        Check(relog.Fresh(PlatesA), "relog to A, nobody in between: the set A had when it was fresh is A's again (PP 12-24)");
        relog.Observe(A, false, null, 400);
        relog.Observe(A, false, PlatesA, 500);
        Check(relog.Fresh(PlatesA), "relog to A: a load in this login (gone, then back) counts");
        // The relog rule needs the same character, nobody in between, its own fresh set, and that exact set.
        var relogOther = new LoginLoadWatch();
        relogOther.Observe(A, false, null, 0);
        relogOther.Observe(A, false, PlatesA, 10);
        relogOther.Observe(0, false, PlatesA, 20);
        relogOther.Observe(B, false, PlatesA, 30);
        relogOther.Observe(0, false, PlatesA, 40);
        relogOther.Observe(A, false, PlatesA, 50);
        relogOther.Observe(A, false, PlatesA, 60);
        Check(relogOther.Fresh(PlatesA), "back to A after B, who never opened them: A's own set counts again at once (PC finding 5)");
        var relogStale = new LoginLoadWatch();
        relogStale.Observe(A, false, PlatesA, 0);
        relogStale.Observe(A, false, PlatesA, 10);
        Check(!relogStale.Fresh(PlatesA), "fixture: A never had a fresh set");
        relogStale.Observe(0, false, PlatesA, 20);
        relogStale.Observe(A, false, PlatesA, 30);
        relogStale.Observe(A, false, PlatesA, 40);
        Check(!relogStale.Fresh(PlatesA), "relog to A: a set that was not fresh when A left is not made fresh by the relog");
        var relogChanged = new LoginLoadWatch();
        relogChanged.Observe(A, false, null, 0);
        relogChanged.Observe(A, false, PlatesA, 10);
        relogChanged.Observe(0, false, PlatesA, 20);
        relogChanged.Observe(0, false, PlatesA2, 30);
        relogChanged.Observe(A, false, PlatesA2, 40);
        relogChanged.Observe(A, false, PlatesA2, 50);
        Check(!relogChanged.Fresh(PlatesA2), "relog to A: a set other than the one A had when fresh is not reused");

        // A plugin update in the middle of a login, plates already loaded.
        var update = new LoginLoadWatch();
        update.Observe(A, false, PlatesA, 0);
        Check(!update.Fresh(PlatesA), "plugin start mid-login: plates already there do not count");
        update.Observe(A, false, PlatesA, 5000);
        Check(!update.Fresh(PlatesA), "plugin start mid-login: time alone proves nothing");
        update.Observe(A, true, PlatesA, 6000);
        update.Observe(A, true, PlatesA, 6000 + settle - 1);
        Check(!update.Fresh(PlatesA), "reopened: the same set just before the game's answer is due does not count");
        update.Observe(A, true, PlatesA, 6000 + settle);
        Check(update.Fresh(PlatesA), "reopened: the same set once the answer is due is A's (the game answered with the same plates)");
        Check(settle >= 10000, "the time rule waits at least 10 s");
        var updateOn = new LoginLoadWatch();
        updateOn.Observe(A, true, PlatesA, 0);
        for (var t = 100; t <= 30000; t += 900) updateOn.Observe(A, true, PlatesA, t);
        Check(!updateOn.Fresh(PlatesA), "plugin start with the window already open: no opening seen, never counts");

        // PP 12-24: A switches to B, then the plugin restarts (an update). B is the first character of this plugin run and A's
        // plates are still in memory: they never count for B without an opening the watch saw.
        var restart = new LoginLoadWatch();
        restart.Observe(B, true, PlatesA, 0);
        for (var t = 100; t <= 3 * settle; t += 700) restart.Observe(B, true, PlatesA, t);
        Check(!restart.Fresh(PlatesA), "restart after a switch: the window open at the plugin start never counts, however long");
        restart.Observe(B, false, PlatesA, 40000);
        for (var t = 40100; t <= 40000 + 3 * settle; t += 700) restart.Observe(B, false, PlatesA, t);
        Check(!restart.Fresh(PlatesA), "restart after a switch: closed and never reopened: A's plates never count for B");
        restart.Observe(B, true, PlatesA, 80000);
        restart.Observe(B, true, PlatesA, 80000 + settle - 1);
        Check(!restart.Fresh(PlatesA), "restart after a switch: opened, before the settle time: not yet");
        restart.Observe(B, true, PlatesB, 80500 + settle - 1);
        Check(restart.Fresh(PlatesB), "restart after a switch: B's own set replacing the old one after the opening counts");

        // Plates gone again (a zone change clears them): no longer fresh until they come back.
        var gone = new LoginLoadWatch();
        gone.Observe(A, false, null, 0);
        gone.Observe(A, false, PlatesA, 10);
        gone.Observe(A, false, null, 20);
        Check(!gone.Fresh(PlatesA) && !gone.Fresh(null), "plates gone: the last set no longer counts");
        gone.Observe(A, false, PlatesA, 30);
        Check(gone.Fresh(PlatesA), "plates back in this login: they count");

        // No rise: a change of set while present does not count (stale is fine).
        var noRise = new LoginLoadWatch();
        noRise.Observe(B, false, PlatesA, 0);
        noRise.Observe(B, false, PlatesB, 100);
        Check(!noRise.Fresh(PlatesB), "a set that changes without a request or a load does not count");

        // Logged out the whole time: never.
        var off = new LoginLoadWatch();
        off.Observe(0, false, null, 0);
        off.Observe(0, true, PlatesA, 10);
        off.Observe(0, true, PlatesB, 20);
        Check(!off.Fresh(PlatesA) && !off.Fresh(PlatesB), "no character: nothing counts");

        // Shared FATEs: the window opening is the signal. Complete tabs at the moment it opens may still be A's.
        const ulong TabsA = 0xF1, TabsB = 0xF2;
        var fates = new LoginLoadWatch();
        fates.Observe(B, false, TabsA, 0);
        fates.Observe(B, true, TabsA, 100);
        Check(!fates.Fresh(TabsA), "FATEs: not at the moment the window opens");
        fates.Observe(B, true, TabsB, 300);
        Check(fates.Fresh(TabsB), "FATEs: the tabs that replaced them after the opening are B's");
        fates.Observe(B, false, TabsB, 2000);
        Check(fates.Fresh(TabsB), "FATEs: closing the window keeps B's tabs counted");
        var fatesSame = new LoginLoadWatch();
        fatesSame.Observe(A, false, TabsA, 0);
        fatesSame.Observe(A, true, TabsA, 10);
        fatesSame.Observe(A, false, TabsA, 200);
        fatesSame.Observe(A, false, TabsA, 10 + settle - 1);
        Check(!fatesSame.Fresh(TabsA), "FATEs: before the settle time after the opening: not yet");
        fatesSame.Observe(A, false, TabsA, 10 + settle);
        Check(fatesSame.Fresh(TabsA), "FATEs: the settle time after an opening the watch saw, closed or open, with the tabs loaded: A's (PP 12-24)");
        fatesSame.Observe(A, false, null, 15000);
        fatesSame.Observe(A, false, TabsA, 15001);
        fatesSame.Observe(A, false, null, 15002);
        fatesSame.Observe(A, true, TabsA, 20000);
        fatesSame.Observe(A, true, TabsA, 20000 + settle);
        Check(fatesSame.Fresh(TabsA), "FATEs: the window open past the settle time with the same tabs: they are A's");
        // Two characters with the same Shared FATE progress: B stays stale (fine), it never counts A's by time.
        fatesSame.Observe(B, false, TabsA, 30000);
        fatesSame.Observe(B, true, TabsA, 30100);
        fatesSame.Observe(B, true, TabsA, 30100 + 2 * settle);
        Check(!fatesSame.Fresh(TabsA), "FATEs: B's tabs equal to A's never count by time after a switch");
        var relogTime = new LoginLoadWatch();
        relogTime.Observe(A, false, PlatesA, 0);
        relogTime.Observe(0, false, PlatesA, 10);
        relogTime.Observe(A, false, PlatesA, 20);
        relogTime.Observe(A, true, PlatesA, 30);
        relogTime.Observe(A, true, PlatesA, 30 + settle);
        Check(relogTime.Fresh(PlatesA), "relog to the same character: no other character's data in memory, so time counts");
        Check(!relogTime.HoldsPrevious, "relog to the same character: the login flags never say the previous character's");

        // Diagnostics: no content id, no data.
        var state = w.State;
        Check(!state.Contains("1111") && !state.Contains("2222") && !state.Contains("4369") && !state.Contains("8738"), "the state line never shows a content id");
        Check(new LoginLoadWatch().State == "not observed" && off.State == "logged out", "state words before observing and while logged out");
        Check(fates.State == "signal=off, rose=yes, data=present, previous character's=no, fresh=yes", $"state line: {fates.State}");

        // Saddlebags (PC finding 1): each container has a watch like the plates; the saddlebag window is the signal. A bag that
        // equals this character's own stored copy is taken too (nothing new for Gillions).
        const ulong BagA = 0x5A, BagB = 0x5B;
        InventoryRow Row(uint item, int nq, int hq) => new(item, nq, hq, 0, "SaddleBag1", InventoryObservationPolicy.NativeSource);
        var ownStore = new InventoryContainerObservation { Items = [new() { ItemId = 1, Quantity = 2 }, new() { ItemId = 3, HqQuantity = 1 }] };
        Check(NativeLoginLoads.SameAsStored([Row(1, 2, 0), Row(3, 0, 1)], ownStore), "the rows equal the stored copy");
        Check(!NativeLoginLoads.SameAsStored([Row(3, 0, 1), Row(1, 2, 0)], ownStore) && !NativeLoginLoads.SameAsStored([Row(1, 2, 0)], ownStore)
              && !NativeLoginLoads.SameAsStored([Row(1, 3, 0), Row(3, 0, 1)], ownStore) && !NativeLoginLoads.SameAsStored([Row(1, 2, 0), Row(3, 1, 0)], ownStore)
              && !NativeLoginLoads.SameAsStored([Row(1, 2, 0), Row(4, 0, 1)], ownStore) && !NativeLoginLoads.SameAsStored([], null)
              && !NativeLoginLoads.SameAsStored([Row(1, 2, 0), Row(3, 0, 1)], null), "order, count, quantity, HQ and item all count; no store, no match");
        Check(NativeLoginLoads.SameAsStored([], new InventoryContainerObservation()), "an empty bag equals an empty stored copy");
        // A held saddlebag is read as not loaded: the store keeps B's own copy and nothing of A's is sent; B's first real load
        // replaces the carried copy of that container as a whole (what is already stored wrong for someone).
        var store = new Dictionary<string, InventoryContainerObservation>(StringComparer.Ordinal) {
            ["SaddleBag1"] = new() { ObservedAtUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), Items = [new() { ItemId = 777, Quantity = 5 }] },
        };
        List<ContainerRead> Reads(bool bagLoaded, params InventoryRow[] bag) {
            var list = InventoryObservationPolicy.RequiredLocations.Select(location => new ContainerRead(location, true,
                location == "Inventory1" ? [new InventoryRow(5, 1, 0, 0, location, InventoryObservationPolicy.NativeSource)] : [])).ToList();
            list.Add(new("SaddleBag1", bagLoaded, bag));
            return list;
        }
        var at = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var heldRead = InventoryObservationPolicy.Assemble(Reads(false), store, at)!;
        Check(heldRead.CarriedLocations.SequenceEqual(["SaddleBag1"]) && heldRead.Items.Any(item => item.ItemId == 777) && !heldRead.StoreChanged,
            "held: sent as the carried copy already stored, the store unchanged");
        var real = InventoryObservationPolicy.Assemble(Reads(true, Row(888, 3, 0), Row(889, 0, 1)), store, at)!;
        Check(real.StoreChanged && store["SaddleBag1"].Items.Select(item => item.ItemId).SequenceEqual([888u, 889u]) && store["SaddleBag1"].ObservedAtUtc == at
              && !real.Items.Any(item => item.ItemId == 777), "the first real load replaces the stored copy of that container as a whole");

        // Withheld entries and the window's sentences.
        Check(NativeLoginLoads.Withheld("glamour_plates") == "glamour_plates:NotLoaded:LoginLoad", "withheld entry shape");
        Check(NativeLoginLoads.IsLoginLoad("shared_fates:NotLoaded:LoginLoad") && !NativeLoginLoads.IsLoginLoad("shared_fates:NotLoaded"), "only the watch's entry is a login load");
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        var none = new Dictionary<string, SyncSectionPark>();
        var lastSent = new Dictionary<string, DateTime>();
        string[] sections = ["glamour_plates", "shared_fates", "currencies"];
        var both = SyncSectionReport.Build(sections, new HashSet<string> { "currencies" },
            [NativeLoginLoads.Withheld("glamour_plates"), NativeLoginLoads.Withheld("shared_fates")], none, now, lastSent);
        Check(both.Where(s => s.Resource != "currencies").All(s => s.Outcome == SyncSectionOutcome.Skipped && s.Reason == SyncSectionReport.NotOpened && s.LoginLoad),
            "a watch withhold is skipped with the reason Gillions already knows (not_opened), marked for the window");
        var site = System.Text.Json.JsonSerializer.Serialize(SyncSectionReport.SiteStatus(new { name = "n", world = "w" }, both));
        Check(site.Contains("\"reason\":\"not_opened\"") && !site.Contains("LoginLoad") && !site.Contains("loginLoad"), "the status Gillions receives keeps its fixed codes and fields");
        var message = SyncSectionReport.Message(both, anySent: true);
        Check(message == SyncSectionReport.PlatesStep + " " + SyncSectionReport.SharedFatesStep, $"both sentences, plates first: {message}");
        Check(SyncSectionReport.IsMessage(message), "the window shows the message");
        var plates = SyncSectionReport.Build(sections, new HashSet<string>(), [NativeLoginLoads.Withheld("glamour_plates")], none, now, lastSent);
        Check(SyncSectionReport.Message(plates, anySent: false) == "Open your glamour plates once after logging in to update them.", "plates only: the PP's sentence");
        var fateOnly = SyncSectionReport.Build(sections, new HashSet<string>(), [NativeLoginLoads.Withheld("shared_fates")], none, now, lastSent);
        Check(SyncSectionReport.Message(fateOnly, anySent: false) == "Open the Shared FATE window and each of its tabs once after logging in to update it.", "Shared FATEs only: the PP's sentence");
        Check(SyncSectionReport.IsMessage(SyncSectionReport.Message(plates, false)) && SyncSectionReport.IsMessage(SyncSectionReport.Message(fateOnly, false)), "each alone is shown");
        var plain = SyncSectionReport.Build(sections, new HashSet<string> { "currencies" }, ["glamour_plates:NotLoaded", "shared_fates:NotLoaded"], none, now, lastSent);
        Check(plain.All(s => !s.LoginLoad) && SyncSectionReport.Message(plain, anySent: true) == "Sync completed.", "an ordinary not-loaded skip asks nothing, as before");
        var withTitles = SyncSectionReport.Build(["glamour_plates", "achievements"], new HashSet<string>(), [NativeLoginLoads.Withheld("glamour_plates"), "achievements:NotLoaded"], none, now, lastSent);
        var titlesMessage = SyncSectionReport.Message(withTitles, anySent: false);
        Check(titlesMessage == SyncSectionReport.AchievementsStep + " " + SyncSectionReport.PlatesStep && SyncSectionReport.IsMessage(titlesMessage), $"after the Achievements step: {titlesMessage}");
        Check(!SyncSectionReport.IsMessage(SyncSectionReport.SharedFatesStep + " " + SyncSectionReport.PlatesStep), "the window keeps the fixed order");
        var names = NativeLoginLoads.Flags().Select(flag => flag.Name).ToArray();
        Check(names.SequenceEqual(["plates_previous_character", "plates_fresh", "fate_tab1_previous_character", "fate_tab1_fresh", "fate_tab2_previous_character",
            "fate_tab2_fresh", "fate_tab3_previous_character", "fate_tab3_fresh", "saddlebag1_previous_character", "saddlebag2_previous_character",
            "premiumsaddlebag1_previous_character", "premiumsaddlebag2_previous_character", "saddlebags_held"]), "the watch's login flag names: " + string.Join(", ", names));
        Check(names.All(Journal.LoginFlagNames.Contains), "every watch flag is a name the sync log writes");
        var changeNames = NativeLoginLoads.FateChangeFlags([true, false, true], [1, null, 3]);
        Check(changeNames.SequenceEqual([("fate_tab1_changed", true), ("fate_tab1_filled", true), ("fate_tab2_changed", false), ("fate_tab2_filled", false),
            ("fate_tab3_changed", true), ("fate_tab3_filled", true)]) && changeNames.All(flag => Journal.LoginFlagNames.Contains(flag.Name)),
            "the first FATE change says which tabs changed together and which have data");
        Check(!new LoginLoadWatch().HoldsPrevious && !off.HoldsPrevious, "never observed or logged out: not the previous character's");
        // The shared watches' values (only this test drives them): plates fresh for A, tab 1 holding A's tab for B, a saddlebag held.
        NativeLoginLoads.Plates.Observe(A, false, null, 0);
        NativeLoginLoads.Plates.Observe(A, false, PlatesA, 10);
        NativeLoginLoads.FateTabWatches[0].Observe(A, false, 0xF1, 0);
        NativeLoginLoads.FateTabWatches[0].Observe(B, false, 0xF1, 10);
        NativeLoginLoads.FateTabWatches[0].Observe(B, false, 0xF1, 20);
        NativeLoginLoads.SaddlebagWatches[1].Observe(A, false, BagA, 0);
        NativeLoginLoads.SaddlebagWatches[1].Observe(B, false, BagA, 10);
        NativeLoginLoads.SaddlebagWatches[1].Observe(B, false, BagA, 20);
        Check(!NativeLoginLoads.AcceptSaddlebag("SaddleBag2", BagA, [Row(9, 1, 0)], null) && NativeLoginLoads.SaddlebagsHeld, "B: A's bag is held back");
        var flagValues = NativeLoginLoads.Flags().ToDictionary(flag => flag.Name, flag => flag.On);
        Check(!flagValues["plates_previous_character"] && flagValues["plates_fresh"] && flagValues["fate_tab1_previous_character"] && !flagValues["fate_tab1_fresh"]
              && !flagValues["fate_tab2_previous_character"] && flagValues["saddlebag2_previous_character"] && !flagValues["saddlebag1_previous_character"]
              && flagValues["saddlebags_held"], "the watch's login flag values: " + string.Join(", ", NativeLoginLoads.Flags()));
        Check(NativeLoginLoads.AcceptSaddlebag("SaddleBag2", BagA, [Row(9, 1, 0)], new() { Items = [new() { ItemId = 9, Quantity = 1 }] }) && !NativeLoginLoads.SaddlebagsHeld,
            "B: the same bag equal to B's own stored copy is taken, and nothing is held");
        Check(NativeLoginLoads.Describe().StartsWith("Login load watch: glamour plates ", StringComparison.Ordinal) && NativeLoginLoads.Describe().Contains("; saddlebags "), "the diagnostic line");
        PcReviewCases(Check, settle, BagB);
        Console.WriteLine($"Login load watch: {checks} checks passed.");
    }

    // The PC's review of f1faae27 (12-24), findings 1-5, and the single-character reload the PP asked for. Each case failed on
    // f1faae27 (scratch/plugin-01298-login-cases-before-*/login-cases-before.txt) and must hold here.
    private static void PcReviewCases(Action<bool, string> Check, long settle, ulong BagB) {
        const ulong KA = 0xA1, KB = 0xB1;
        // F2, relog: A, B, B again; A's plates still in memory. B opens the window, the answer is slow: never B's.
        var relog = new LoginLoadWatch();
        relog.Observe(A, false, null, 0); relog.Observe(A, false, KA, 10);
        relog.Observe(0, false, KA, 20); relog.Observe(B, false, KA, 30); relog.Observe(B, false, KA, 40);
        relog.Observe(0, false, KA, 50); relog.Observe(B, false, KA, 60);
        relog.Observe(B, true, KA, 100);
        for (var t = 200L; t <= 100 + 3 * settle; t += 700) relog.Observe(B, true, KA, t);
        Check(!relog.Fresh(KA) && relog.HoldsPrevious, "F2 relog: A's plates never count for B after B's relog, however long the window is open");
        relog.Observe(B, false, null, 40000); relog.Observe(B, false, KA, 40010);
        Check(!relog.Fresh(KA), "F2 relog: A's plates gone and back never count for B");
        relog.Observe(B, true, KB, 40100);
        Check(relog.Fresh(KB), "F2 relog: B's own plates count once they replace A's");
        // F2, reload on B after a switch: A is in this PC's settings; A's plates in memory; slow answer: never B's.
        var reload = new LoginLoadWatch { OtherKnownOnThisPc = id => id == B };
        reload.Observe(B, false, KA, 0); reload.Observe(B, true, KA, 100);
        for (var t = 200L; t <= 100 + 3 * settle; t += 700) reload.Observe(B, true, KA, t);
        Check(!reload.Fresh(KA), "F2 reload: with another character known on this PC, data of unknown owner never counts by time");
        reload.Observe(B, true, KB, 40000);
        Check(reload.Fresh(KB), "F2 reload: B's own answer after the opening counts");
        // The single-character reload (PP 12-24): nobody else known; opening is enough, without the contents changing.
        var single = new LoginLoadWatch { OtherKnownOnThisPc = _ => false };
        single.Observe(A, false, KA, 0); single.Observe(A, true, KA, 100); single.Observe(A, false, KA, 300);
        single.Observe(A, false, KA, 100 + settle - 1);
        Check(!single.Fresh(KA), "one character, reload: not before the settle time");
        single.Observe(A, false, KA, 100 + settle);
        Check(single.Fresh(KA), "one character, reload: opened once (closed again), the same contents count after the settle time");
        // F3: one watch per tab; B's first tab loading never makes A's other two count.
        var tabs = new[] { new LoginLoadWatch(), new LoginLoadWatch(), new LoginLoadWatch() };
        void Tabs(ulong who, bool shown, ulong? t1, ulong? t2, ulong? t3, long at) {
            tabs[0].Observe(who, shown, t1, at); tabs[1].Observe(who, shown, t2, at); tabs[2].Observe(who, shown, t3, at);
        }
        Tabs(A, false, null, null, null, 0); Tabs(A, false, 1, 2, 3, 10);
        Tabs(0, false, 1, 2, 3, 20); Tabs(B, false, 1, 2, 3, 30); Tabs(B, true, 1, 2, 3, 40); Tabs(B, true, 9, 2, 3, 50);
        Check(tabs[0].Fresh(9) && !tabs[1].Fresh(2) && !tabs[2].Fresh(3), "F3: B's first tab counts, A's other two do not");
        Check(!SharedFates(tabs, [9, 2, 3]), "F3: the set is not sent while two tabs are A's");
        Tabs(B, true, 9, 8, 7, 60);
        Check(SharedFates(tabs, [9, 8, 7]), "F3: once every tab is B's, the set counts");
        Check(!SharedFates(tabs, [null, null, null]), "F3: no tab with data: nothing counts");
        // F4: A's plates arrive after A's logout, then gone and back during B's login: A's, never B's.
        var late = new LoginLoadWatch();
        late.Observe(A, false, null, 0); late.Observe(0, false, null, 10); late.Observe(0, false, KA, 20);
        late.Observe(B, false, KA, 30); late.Observe(B, false, null, 40); late.Observe(B, false, KA, 50);
        Check(!late.Fresh(KA), "F4: plates that arrived after A's logout are A's, never B's");
        late.Observe(0, false, KA, 60); late.Observe(A, false, KA, 70); late.Observe(A, true, KA, 80); late.Observe(A, true, KA, 80 + settle);
        Check(late.Fresh(KA), "F4: back on A, A's late answer counts once A opens the window (the settle time)");
        // F5: A (plates loaded), B without opening, A again: A's own plates count at once.
        var back = new LoginLoadWatch();
        back.Observe(A, false, null, 0); back.Observe(A, false, KA, 10);
        back.Observe(0, false, KA, 20); back.Observe(B, false, KA, 30); back.Observe(B, false, KA, 40);
        back.Observe(0, false, KA, 50); back.Observe(A, false, KA, 60); back.Observe(A, false, KA, 70);
        Check(back.Fresh(KA), "F5: A's own plates count again at once");
        // F5 where A never had them counted (a reload on A, then B, then A): opening is enough, as with one character.
        var backReload = new LoginLoadWatch { OtherKnownOnThisPc = _ => true };
        backReload.Observe(A, false, KA, 0); backReload.Observe(0, false, KA, 10); backReload.Observe(B, false, KA, 20); backReload.Observe(B, false, KA, 30);
        Check(!backReload.Fresh(KA), "F5 fixture: B never takes them");
        backReload.Observe(0, false, KA, 40); backReload.Observe(A, false, KA, 50); backReload.Observe(A, true, KA, 60);
        backReload.Observe(A, true, KA, 60 + settle - 1);
        Check(!backReload.Fresh(KA), "F5: A opens them: not before the settle time");
        backReload.Observe(A, true, KA, 60 + settle);
        Check(backReload.Fresh(KA), "F5: A opens them: what A left in memory counts for A after the settle time");
        // F1: saddlebags. A's bag changed after its last read, never read, or a reload on B: none counts for B.
        var bag = new LoginLoadWatch();
        bag.Observe(A, false, null, 0); bag.Observe(A, true, 0x51, 10); bag.Observe(A, true, 0x52, 20); // A changes the bag
        bag.Observe(0, false, 0x52, 30); bag.Observe(B, false, 0x52, 40); bag.Observe(B, true, 0x52, 50);
        for (var t = 100L; t <= 50 + 3 * settle; t += 700) bag.Observe(B, true, 0x52, t);
        Check(!bag.Fresh(0x52) && !NativeLoginLoads.SameAsStored([new InventoryRow(5, 1, 0, 0, "SaddleBag1", InventoryObservationPolicy.NativeSource)], null),
            "F1: A's bag, changed after any read, never counts for B");
        var bagReload = new LoginLoadWatch { OtherKnownOnThisPc = _ => true };
        bagReload.Observe(B, false, 0x52, 0); bagReload.Observe(B, true, 0x52, 10);
        for (var t = 100L; t <= 10 + 3 * settle; t += 700) bagReload.Observe(B, true, 0x52, t);
        Check(!bagReload.Fresh(0x52), "F1: after a reload on B (A known on this PC), the bag in memory never counts by time");
        bagReload.Observe(B, true, BagB, 40000);
        Check(bagReload.Fresh(BagB), "F1: B's own bag after B opens the saddlebag counts");
        var bagSingle = new LoginLoadWatch { OtherKnownOnThisPc = _ => false };
        bagSingle.Observe(A, false, 0x51, 0); bagSingle.Observe(A, true, 0x51, 10); bagSingle.Observe(A, true, 0x51, 10 + settle);
        Check(bagSingle.Fresh(0x51), "one character, reload: opening the saddlebag is enough, without the contents changing");
        var bagLoad = new LoginLoadWatch();
        bagLoad.Observe(B, false, null, 0); bagLoad.Observe(B, true, 0x53, 10);
        Check(bagLoad.Fresh(0x53), "a saddlebag loaded in this login (not loaded, then loaded) counts");
        // Bounds: a forgotten owner never counts by time where another character is known.
        var bounded = new LoginLoadWatch { OtherKnownOnThisPc = _ => true };
        bounded.Observe(A, false, null, 0);
        for (var i = 0UL; i <= LoginLoadWatch.KeysMax; i++) { bounded.Observe(A, false, 0x1000 + i, 10); bounded.Observe(A, false, null, 11); }
        bounded.Observe(A, false, 0x1000, 12); bounded.Observe(0, false, 0x1000, 13); bounded.Observe(B, false, 0x1000, 14); bounded.Observe(B, true, 0x1000, 15);
        bounded.Observe(B, true, 0x1000, 15 + 2 * settle);
        Check(!bounded.Fresh(0x1000), "past the key bound: A's data never counts for B");
    }

    private static bool SharedFates(LoginLoadWatch[] tabs, ulong?[] keys) {
        for (var i = 0; i < tabs.Length; i++) NativeLoginLoads.FateTabWatches[i] = tabs[i];
        return NativeLoginLoads.SharedFatesFresh(keys);
    }
}
