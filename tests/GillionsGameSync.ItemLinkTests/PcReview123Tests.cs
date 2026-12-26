using GillionsGameSync;

// PC review of PR 123 (2026-12-24, handoffs/plugin/pc-review-123-20261224/REPORT.md): each fix is checked with its parts joined,
// the way Plugin.cs uses them, so a part that passes alone but disagrees with another fails here. Plugin.cs's own use of these
// parts is pinned by tests/unlock-send-wiring-contract-test.py.
internal static class PcReview123Tests {
    internal static void Run() {
        var checks = 0;
        void Check(bool ok, string why) { checks++; if (!ok) throw new Exception("PC review 123: " + why); }
        string Shown(string message) => PublicConnectionPresentation.ActionMessage(message);
        var t0 = new DateTime(2026, 12, 24, 13, 0, 0, DateTimeKind.Utc);

        // Findings 1, 2 and 8: the Sync now button, the queue and the window's line together, through one queued press.
        var queue = new SyncNowQueue();
        PluginWindowModel Window(bool busy, bool paired = true, bool loggedIn = true) =>
            PluginWindowModel.Create(paired, false, loggedIn, true, busy, false, false, "", queue.Queued);
        var idle = Window(busy: false);
        Check(idle.CanSync && idle.SyncTooltip(true) is null, "idle: Sync now is on, with no tooltip");
        var running = Window(busy: true);
        Check(running.CanSync, "finding 1: Sync now is on while a sync runs, so pressing it can queue it");
        Check(running.SyncTooltip(true) == "A sync is running. Press to send again as soon as it finishes.", "while a sync runs the tooltip says what a press does");
        queue.Press(); // what SyncAsync does for Sync now while a sync is in flight
        var queued = Window(busy: true);
        Check(!queued.CanSync && queued.SyncTooltip(true) == "Sync now is already queued: it sends when the current sync finishes.",
            "once a press is queued, Sync now is off and says why");
        Check(Shown(SyncNowQueue.Line(betweenAreas: false)) == SyncSectionReport.Queued, "the queued line is shown in the window");
        Check(!queue.Ready(syncInFlight: true, betweenAreas: false), "the queued press waits for the running sync");
        Check(!queue.Ready(syncInFlight: false, betweenAreas: true) && queue.Queued, "finding 2: a loading screen keeps the press queued");
        Check(Shown(SyncNowQueue.Line(betweenAreas: true)) == "Sync now is queued: sending when the loading screen ends.",
            "finding 2: the window shows that it waits for the loading screen");
        Check(!Window(busy: false).CanSync, "still queued after the sync ended: Sync now stays off");
        Check(queue.Ready(syncInFlight: false, betweenAreas: false), "after the loading screen the queued press starts");
        queue.Clear(); // what SyncAsync does once the queued sync holds the sync
        // PC review of f1faae27, finding 7: a press dropped at a logout takes its line with it; any other line stays.
        foreach (var line in new[] { SyncNowQueue.WaitingForSync, SyncNowQueue.WaitingForLoadingScreen }) {
            var dropped = new SyncNowQueue(); dropped.Press();
            Check(dropped.Drop(line) == "" && !dropped.Queued, "finding 7: a dropped press clears its line: " + line);
        }
        var notMine = new SyncNowQueue(); notMine.Press();
        Check(notMine.Drop("Sync completed.") == "Sync completed." && !notMine.Queued, "finding 7: another line stays when the press is dropped");
        Check(new SyncNowQueue().Drop(SyncNowQueue.WaitingForSync) == SyncNowQueue.WaitingForSync && new SyncNowQueue().Drop(null) == "",
            "finding 7: with nothing queued the line is not touched (and none stays none)");
        Check(Shown(SyncNowQueue.StartedLine) == "Sync now has started: sending now." && SyncNowQueue.StartedLine != SyncSectionReport.Queued,
            "finding 8: the line changes when the queued sync starts, and the window shows it");
        Check(Window(busy: true).CanSync && !queue.Ready(false, false), "the queued press is used once; Sync now can be pressed again");
        Check(Shown("Wait for the loading screen to finish, then sync again.") == "Wait for the loading screen to finish, then sync again.",
            "finding 2: a Sync now refused by a loading screen is shown, not dropped");
        var unpaired = Window(busy: true, paired: false);
        Check(!unpaired.CanSync && unpaired.SyncTooltip(false) == "Connect to Gillions before syncing.", "not paired: off, with its reason");
        var loggedOut = Window(busy: false, loggedIn: false);
        Check(!loggedOut.CanSync && loggedOut.SyncTooltip(true) == "Log into a character before syncing.", "logged out: off, with its reason");

        // Finding 3: every event section, not only Collections, is tried again when its sync sent nothing, a limited number of
        // times; a rotation turn that sent nothing queues nothing; the login quiet time and the 10 s gap delay a send, never drop it.
        foreach (var resource in EventSendSchedule.Resources) {
            var events = new EventSendSchedule();
            events.Observe(t0, resource, 1);
            events.Observe(t0.AddSeconds(1), resource, 2);
            var at = t0.AddSeconds(3);
            Check(events.Due(at) == resource && events.Waiting(resource), resource + ": the event send is handed out");
            var tries = 0;
            for (var i = 0; i < 20; i++) {
                at = at.AddSeconds(1);
                if (!events.NotSent(resource, at, UnlockUploadSchedule.Settle)) break;
                tries++;
                Check(events.Due(at.AddSeconds(1.9)) is null, resource + ": the retry waits the settle time");
                at = at.AddSeconds(2);
                Check(events.Due(at) == resource, resource + ": a send that went nothing out is tried again (try " + tries + ")");
            }
            Check(tries == UnlockUploadSchedule.Retries && !events.Waiting(resource), resource + ": at most 6 tries, then the rotation (" + tries + ")");
            Check(events.Due(at.AddMinutes(10)) is null, resource + ": nothing more after the last try");
            Check(!events.NotSent(resource, at.AddMinutes(11), UnlockUploadSchedule.Settle), resource + ": a rotation turn that sent nothing queues nothing");
            events.Observe(at.AddMinutes(12), resource, 3);
            Check(events.Due(at.AddMinutes(12).AddSeconds(2)) == resource && events.NotSent(resource, at.AddMinutes(12).AddSeconds(3), UnlockUploadSchedule.Settle),
                resource + ": a new event gets its tries again");
            Check(events.Due(at.AddMinutes(12).AddSeconds(5)) == resource, resource + ": and is tried again");
            events.Sent(resource);
            Check(!events.Waiting(resource) && !events.NotSent(resource, at.AddMinutes(13), UnlockUploadSchedule.Settle), resource + ": once sent, nothing waits");
            // The three paths in Plugin.cs pass a settle (loading screen, changed during the read) or the failure delay.
            events.Observe(at.AddMinutes(14), resource, 4);
            var failedAt = at.AddMinutes(14).AddSeconds(2);
            Check(events.Due(failedAt) == resource && events.NotSent(resource, failedAt, TimeSpan.FromSeconds(15)), resource + ": a failed connection is tried again");
            Check(events.Due(failedAt.AddSeconds(14)) is null && events.Due(failedAt.AddSeconds(15)) == resource, resource + ": on the failure delay");
            // PP 12-24 rule: held back by the login quiet time, then sent.
            events.Restart();
            events.Observe(at.AddMinutes(20), resource, 5);
            events.Observe(at.AddMinutes(20).AddSeconds(1), resource, 6);
            var sentAfterQuiet = false;
            for (var ms = 0; ms <= 40000; ms += 100) if (events.Due(at.AddMinutes(20).AddMilliseconds(ms)) == resource) { sentAfterQuiet = true; break; }
            Check(sentAfterQuiet, resource + ": an event during the login quiet time is sent after it");
        }
        // The 10 s gap: a second event right after a send waits for the gap, then goes out.
        var gap = new EventSendSchedule();
        gap.Observe(t0, "character", 1); gap.Observe(t0.AddSeconds(1), "character", 2);
        Check(gap.Due(t0.AddSeconds(3)) == "character", "first level-up sent");
        gap.Sent("character");
        gap.Observe(t0.AddSeconds(4), "character", 3);
        Check(gap.Due(t0.AddSeconds(12.9)) is null && gap.Due(t0.AddSeconds(13)) == "character", "a second level-up waits the 10 s gap, then goes out");

        // Finding 6: only an unlock of a kind Collections holds starts a Collections read; unknown kinds still do.
        foreach (var sheet in new[] { "Quest", "Action", "Trait", "Recipe", "CraftAction", "GeneralAction", "InstanceContent", "ContentFinderCondition", "PublicContent", "HowTo", "NotebookDivision" })
            Check(!EventSendSchedule.CountsForCollections(sheet), sheet + " does not start a Collections read");
        foreach (var sheet in new[] { "Mount", "Companion", "SecretRecipeBook", "BannerCondition", "BannerBg", "Orchestrion", "TripleTriadCard", "Emote", "Item", "AetherCurrent", "Adventure", "SomethingNew" })
            Check(EventSendSchedule.CountsForCollections(sheet), sheet + " starts a Collections read");
        Check(EventSendSchedule.CountsForCollections(null), "an unlock of unknown type starts a Collections read");

        // Findings 4 and 5: a player who never opens Acquired Titles. Collections is read with the titles list waiting for its window,
        // a portrait list reads shorter three times 10 minutes apart and is accepted; the window's line for the held-back list.
        const string version = "2026.11.25.0000.0000", character = "100";
        long[] whole = [156, 185, 767], early = [156, 185];
        var kept = PortraitShrinkGuard.AfterAccepted(null, version, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object>(StringComparer.Ordinal) { ["portraitConditions"] = whole }));
        CollectibleCapture Read(long[] conditions, bool conditionRowMissing = false) => CollectibleSnapshotPolicy.Capture(() => 100, new { name = "Fixture" }, [
            new("mounts", () => new long[] { 7 }),
            new("portraitConditions", () => conditionRowMissing ? throw new CollectibleSourceUnavailableException("BannerCondition", 767) : conditions),
            new("titleIds", () => throw new CollectibleSourceUnavailableException("TitleList")),
        ]);
        var session = new PortraitShrinkSession();
        PortraitShrinkResult Guard(CollectibleCapture capture, DateTime at) =>
            PortraitShrinkGuard.Apply(capture.Payload!, kept, character, version, PortraitShrinkGuard.EveryListLoaded(capture.Withheld), at, session);
        var first = Read(early);
        Check(first.Withheld.SequenceEqual(["collectibles.titleIds:NotLoaded:TitleList:"]), "the titles list is left out until its window is opened");
        var held = Guard(first, t0);
        Check(held.Withheld.Length == 1 && held.AcceptedShorter.Length == 0, "the first shorter read is held");
        var statuses = SyncSectionReport.Build(["collectibles"], new HashSet<string>(StringComparer.Ordinal) { "collectibles" }, [.. first.Withheld, .. held.Withheld],
            new Dictionary<string, SyncSectionPark>(), t0, new Dictionary<string, DateTime>());
        var message = SyncSectionReport.Message(statuses, anySent: true);
        Check(message == "Collections were sent without titles (not ready yet). Gillions keeps your longer list of portrait conditions: this read was shorter. "
            + SyncSectionReport.TitlesStep, "finding 5: its own sentence, no \"Try again in a moment.\": " + message);
        Check(Shown(message) == message && Shown(SyncSectionReport.Stamped(message, true, new DateTime(2026, 12, 24, 14, 0, 0))) != "", "finding 5: the window shows it");
        Check(Guard(Read(early), t0.AddMinutes(10)).AcceptedShorter.Length == 0, "the second counted read is held");
        var third = Guard(Read(early), t0.AddMinutes(20));
        Check(third.AcceptedShorter.SequenceEqual(["portraitConditions"]), "finding 4: with only the titles list left out, the third read is accepted");
        session = new PortraitShrinkSession();
        Check(Guard(Read(early), t0).AcceptedShorter.Length == 0 && Guard(Read(early, conditionRowMissing: false), t0.AddMinutes(10)).AcceptedShorter.Length == 0, "a fresh session counts again");
        var notLoaded = Read(whole, conditionRowMissing: true);
        Check(!PortraitShrinkGuard.EveryListLoaded(notLoaded.Withheld), "a portrait list that isn't loaded still means not every list is loaded");
        Check(!PortraitShrinkGuard.EveryListLoaded(["collectibles.cards:NotLoaded:TripleTriadCard:12"]) && !PortraitShrinkGuard.EveryListLoaded(["collectibles:NotLoaded"])
            && PortraitShrinkGuard.EveryListLoaded(["inventory:NotLoaded"]) && PortraitShrinkGuard.EveryListLoaded([]),
            "any other Collections list left out still blocks; other sections don't");
        Check(!PortraitShrinkGuard.EveryListLoaded(["collectibles.titleIds:NotLoaded:Other:"]), "only the titles window's own source is excused");
        var mixed = SyncSectionReport.Message(SyncSectionReport.Build(["collectibles"], new HashSet<string>(StringComparer.Ordinal) { "collectibles" },
            ["collectibles.portraitFrames:NotLoaded:BannerFrame:3", PortraitShrinkGuard.Withheld("portraitConditions")],
            new Dictionary<string, SyncSectionPark>(), t0, new Dictionary<string, DateTime>()), true);
        Check(mixed == "Collections were sent without portrait frames (not ready yet). Try again in a moment. Gillions keeps your longer list of portrait conditions: this read was shorter."
            && Shown(mixed) == mixed, "a list not ready still asks to try again; the held-back one keeps its own sentence: " + mixed);

        // PC audit 12-24 finding 1: a saved "off" without the block code is shown with its button; during a block the block says why.
        var off = PluginWindowModel.Create(true, false, true, false, false, false, false, "");
        Check(off.Warning == PluginWindowModel.AutomaticOff, "finding 1: automatic sync off is shown: " + off.Warning);
        Check(PluginWindowModel.Create(true, false, true, true, false, false, false, "").Warning is null, "automatic sync on: nothing to show");
        var blocked = PluginWindowModel.Create(true, false, true, false, false, false, false, "TRIAL_EXPIRED");
        Check(blocked.Warning == "Your Gillions trial has ended. Check your account on the website. " + PluginWindowModel.ActiveAgainPressSync,
            "during a block only the block is shown, with what to do once the account is active again (Stable 1.0.31.25): " + blocked.Warning);
        Check(PluginWindowModel.Create(false, true, false, false, false, false, false, "").Warning?.Contains(PluginWindowModel.AutomaticOff) != true,
            "not paired: the off line waits for a pairing");

        // PC audit 12-24 finding 5: /gillionssync sync answers in chat with the window's line, or says it didn't finish.
        foreach (var line in new[] { SyncSectionReport.Queued, SyncNowQueue.WaitingForLoadingScreen, "Sync completed.", "Pair and log into a character before syncing.",
                     "A sync is already in progress. Please wait.", "Wait for the loading screen to finish, then sync again.", "Your Gillions trial has ended.",
                     SyncSectionReport.Stamped("Sync completed.", true, new DateTime(2026, 12, 24, 14, 5, 0)) })
            Check(PublicConnectionPresentation.ChatLine(line) == line && Shown(line) == line, "finding 5: the chat and the window show " + line);
        foreach (var hidden in new[] { "", "Gillions rejected the request (HTTP 500).", "System.Net.Http.HttpRequestException: secret" })
            Check(PublicConnectionPresentation.ChatLine(hidden) == PublicConnectionPresentation.ChatFallback, "finding 5: an unlisted text never reaches chat: " + hidden);
        Console.WriteLine($"PC review 123 tests passed: {checks} checks.");
    }
}
