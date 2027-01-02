using System.Text;
using System.Text.Json;
using GillionsGameSync;

// A game event queues its
// section within seconds (UnlockUploadSchedule, EventSendSchedule), and every section's read, send and skip is a journal line
// (SectionJournal, SectionJournalThinning, UnlockJournal, JournalSection) with fixed names only.
internal static class UnlockSendTests {
    internal static void Run() {
        var checks = 0;
        void Check(bool ok, string why) { checks++; if (!ok) throw new Exception("Unlock send: " + why); }
        var t0 = new DateTime(2026, 12, 22, 21, 40, 0, DateTimeKind.Utc);

        // 1. The schedule: 2 s settle, at most one send per 10 s, never later than 10 s after the first unsent unlock.
        Check(UnlockUploadSchedule.Settle == TimeSpan.FromSeconds(2) && UnlockUploadSchedule.Window == TimeSpan.FromSeconds(10)
            && UnlockUploadSchedule.Retries == 6, "settle 2 s, window 10 s, 6 retries");
        Check(InventoryUploadSchedule.Window == TimeSpan.FromSeconds(3), "the inventory window stays 3 s (shared ChangeUploadSchedule)");
        var one = new UnlockUploadSchedule();
        Check(!one.TryDispatch(t0), "no unlock, no send");
        one.Changed(t0, UnlockUploadSchedule.Settle);
        Check(!one.TryDispatch(t0.AddSeconds(1.9)) && one.TryDispatch(t0.AddSeconds(2)), "one learned book goes out 2 s later, not on the rotation's turn");
        Check(!one.TryDispatch(t0.AddSeconds(60)), "one unlock, one send");
        // A quest reward or a card pack: an unlock every 500 ms for 30 s, checked on 100 ms framework ticks.
        var burst = new UnlockUploadSchedule(); var sends = new List<DateTime>(); var firstUnsent = DateTime.MaxValue; var worst = TimeSpan.Zero;
        for (var ms = 0; ms <= 45000; ms += 100) {
            var now = t0.AddMilliseconds(ms);
            if (ms <= 30000 && ms % 500 == 0) { burst.Changed(now, UnlockUploadSchedule.Settle); if (firstUnsent == DateTime.MaxValue) firstUnsent = now; }
            if (burst.TryDispatch(now)) { sends.Add(now); if (now - firstUnsent > worst) worst = now - firstUnsent; firstUnsent = DateTime.MaxValue; }
        }
        Check(sends.Zip(sends.Skip(1)).All(pair => pair.Second - pair.First >= UnlockUploadSchedule.Window), "at most one Collections send per 10 s");
        Check(worst <= UnlockUploadSchedule.Window + TimeSpan.FromMilliseconds(100), "no unlock waits longer than 10 s (" + worst + ")");
        Check(sends.Count is >= 3 and <= 5 && sends[^1] >= t0.AddSeconds(30), "61 unlocks in 30 s are about 4 sends, the last after the final unlock (" + sends.Count + ")");
        // A steady stream waits for the whole window, never less: the first send is 10 s after the first unlock.
        Check(sends.Count > 0 && sends[0] == t0.AddSeconds(10), "a steady stream sends first at 10 s, not sooner (" + (sends.Count > 0 ? (sends[0] - t0).ToString() : "none") + ")");
        // A send that could not go out is tried again after the settle time.
        var retry = new UnlockUploadSchedule();
        retry.Changed(t0, UnlockUploadSchedule.Settle);
        Check(retry.TryDispatch(t0.AddSeconds(2)), "first try");
        retry.Requeue(t0.AddSeconds(3), UnlockUploadSchedule.Settle);
        Check(!retry.TryDispatch(t0.AddSeconds(4.9)) && retry.TryDispatch(t0.AddSeconds(5)), "a withheld send is tried again 2 s later");
        retry.Reset();
        Check(!retry.TryDispatch(t0.AddHours(1)), "a session reset drops a pending send");

        // 2. Journal lines, one per section status, fixed names only.
        string Line(in JournalEntry entry) {
            var buffer = new System.Buffers.ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer)) Journal.Write(writer, entry);
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        SyncSectionStatus Status(string resource, SyncSectionOutcome outcome, string reason = "", SyncSectionList[]? lists = null, int? http = null, string code = "") =>
            new(resource, outcome, reason, lists ?? [], http, code, t0, null);
        var sent = SectionJournal.Entry(Status("collectibles", SyncSectionOutcome.Sent), false, 41, false, t0);
        Check(Line(sent) == """{"t":"2026-12-22T21:40:00.000Z","c":"sections","e":"sent","ms":41,"res":"collectibles"}""", "sent: " + Line(sent));
        var unchanged = SectionJournal.Entry(Status("collectibles", SyncSectionOutcome.Unchanged), false, 38, false, t0);
        Check(Line(unchanged) == """{"t":"2026-12-22T21:40:00.000Z","c":"sections","e":"unchanged","ms":38,"res":"collectibles"}""", "unchanged: " + Line(unchanged));
        var notDue = SectionJournal.Entry(Status("collectibles", SyncSectionOutcome.Unchanged), true, 5, false, t0);
        Check(Line(notDue) == """{"t":"2026-12-22T21:40:00.000Z","c":"sections","e":"notdue","res":"collectibles"}""", "notdue has no read time: " + Line(notDue));
        var held = SectionJournal.Entry(Status("collectibles", SyncSectionOutcome.Sent, SyncSectionReport.ListsNotReady,
            [new("portraitConditions", "BannerCondition", 123), new("titleIds", "TitleList", null)]), false, 52, true, t0);
        Check(Line(held) == """{"t":"2026-12-22T21:40:00.000Z","c":"sections","e":"sent","ms":52,"res":"collectibles","why":"lists_not_ready","lists":["portraitConditions","titleIds"],"src":["BannerCondition","TitleList"],"manual":true}""",
            "a send without two lists names the lists and their sources, never the row: " + Line(held));
        var refused = SectionJournal.Entry(Status("inventory", SyncSectionOutcome.Skipped, SyncSectionReport.SiteRefused, null, 409, "CHARACTER_NOT_LINKED"), false, 12, false, t0);
        Check(Line(refused) == """{"t":"2026-12-22T21:40:00.000Z","c":"sections","e":"skipped","ms":12,"status":409,"code":"CHARACTER_NOT_LINKED","res":"inventory","why":"site_refused"}""",
            "a refusal keeps the HTTP status and the Site's code: " + Line(refused));
        var stale = SectionJournal.Entry(Status("collectibles", SyncSectionOutcome.Skipped, SyncSectionReport.ChangedDuringRead), false, null, false, t0);
        Check(Line(stale) == """{"t":"2026-12-22T21:40:00.000Z","c":"sections","e":"skipped","res":"collectibles","why":"changed_during_read"}""", "changed during the read: " + Line(stale));
        // Anything that is not a fixed name is dropped: a name, an id, a number, spaces, a URL.
        var hostile = new JournalEntry(t0, SyncCategory.Sections, JournalEvent.Skipped) {
            Route = new JournalSection("Fixture Adventurer", "Fixture World", ["8135", "Master Carpenter: Demimateria", "https://x"], ["row 17", "a b"], false) };
        Check(Line(hostile) == """{"t":"2026-12-22T21:40:00.000Z","c":"sections","e":"skipped","res":"other"}""", "hostile values never reach the journal: " + Line(hostile));
        var many = new JournalEntry(t0, SyncCategory.Sections, JournalEvent.Sent) {
            Route = new JournalSection("collectibles", "", [.. Enumerable.Range(0, 40).Select(i => "list" + new string((char)('a' + i % 26), 2))], [], false) };
        Check(JsonDocument.Parse(Line(many)).RootElement.GetProperty("lists").GetArrayLength() == Journal.SectionListsMax, "at most 32 list keys");

        // 3. What a background turn keeps: Sync now everything; a repeat of the same section, step and reason is folded.
        JournalEntry? Kept(SectionJournalThinning thin, in JournalEntry entry, bool manual, DateTime at) => thin.Next(entry, manual, at);
        var thin = new SectionJournalThinning();
        Check(Kept(thin, notDue, false, t0) is not null, "the first line for a section is kept");
        Check(Kept(thin, notDue, false, t0.AddSeconds(30)) is null, "a notdue repeat inside 30 minutes is folded");
        Check(Kept(thin, unchanged, false, t0.AddSeconds(60)) is not null, "the first unchanged after notdue is kept");
        Check(Kept(thin, notDue, false, t0.AddSeconds(90)) is null, "notdue and unchanged alternating are each thinned on their own");
        Check(Kept(thin, unchanged, false, t0.AddSeconds(120)) is null, "an unchanged repeat inside 30 minutes is folded");
        Check(Kept(thin, notDue, true, t0.AddSeconds(150)) is not null, "Sync now keeps every line");
        Check(Kept(thin, notDue, false, t0.AddMinutes(29)) is null, "still folded at 29 minutes");
        var again = Kept(thin, notDue, false, t0.AddMinutes(30).AddSeconds(150));
        Check(again is not null && Line(again.Value).Contains("\"rep\":1,") is false && Line(again.Value).EndsWith("\"rep\":1}"),
            "a Sync now line restarts the count; the 29-minute repeat is counted on the next kept line: " + (again is null ? "dropped" : Line(again.Value)));
        Check(Kept(thin, notDue, false, t0.AddMinutes(30).AddSeconds(180)) is null, "folded again");
        Check(Kept(thin, notDue, false, t0.AddMinutes(62)) is null, "28 minutes later: still folded");
        var counted = Kept(thin, notDue, false, t0.AddMinutes(63));
        Check(counted is not null && Line(counted.Value).EndsWith("\"rep\":2}"), "the next kept line carries the count: " + (counted is null ? "dropped" : Line(counted.Value)));
        Check(Kept(thin, stale, false, t0.AddMinutes(21)) is not null && Kept(thin, stale, false, t0.AddMinutes(31)) is not null && Kept(thin, stale, false, t0.AddMinutes(31).AddSeconds(30)) is null,
            "a skip with a reason is kept, then thinned inside 10 minutes");
        Check(Kept(thin, sent, false, t0) is not null && Kept(thin, sent, false, t0.AddSeconds(119)) is null && Kept(thin, sent, false, t0.AddSeconds(120)) is not null,
            "sends thin inside 2 minutes");
        Check(Kept(thin, unchanged, false, t0.AddMinutes(-5)) is not null, "a clock moved backwards keeps the line");
        Check(SectionJournalThinning.SendRepeat == TimeSpan.FromMinutes(2) && SectionJournalThinning.SkipRepeat == TimeSpan.FromMinutes(10)
            && SectionJournalThinning.Repeat == TimeSpan.FromMinutes(30), "the thinning windows");
        var unchangedWithout = SectionJournal.Entry(Status("collectibles", SyncSectionOutcome.Unchanged, SyncSectionReport.ListsNotReady, [new("titleIds", "TitleList", null)]), false, 30, false, t0);
        Check(Kept(thin, unchangedWithout, false, t0.AddMinutes(-4)) is not null, "a new reason is kept");
        thin.Clear();
        Check(Kept(thin, notDue, false, t0.AddMinutes(-4)) is not null, "a character change starts afresh");
        // The thinning keeps at most 256 keys; the 257th distinct key starts afresh, so an older key is kept again.
        var capped = new SectionJournalThinning();
        SyncSectionStatus Key(int i) => Status("section_" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture), SyncSectionOutcome.Sent);
        var firstKey = SectionJournal.Entry(Key(0), false, 20, false, t0);
        Check(Kept(capped, firstKey, false, t0) is not null && Kept(capped, firstKey, false, t0.AddSeconds(1)) is null, "a repeated send folds");
        for (var i = 1; i < 256; i++) Kept(capped, SectionJournal.Entry(Key(i), false, 20, false, t0), false, t0);
        Check(Kept(capped, firstKey, false, t0.AddSeconds(2)) is null, "256 keys are all remembered");
        Check(Kept(capped, SectionJournal.Entry(Key(256), false, 20, false, t0), false, t0.AddSeconds(3)) is not null
            && Kept(capped, firstKey, false, t0.AddSeconds(4)) is not null, "the 257th key clears the thinning: memory stays bounded");

        // 4. A worst-case day of background lines fits the budget: 12 sections (the rotation has 10), a turn every 30 s (each
        // section read on its turn, notdue the rest), inventory and currencies each sending every 3 s all day, a skip every 30 s.
        var day = new SectionJournalThinning(); long bytes = 0; var lines = 0;
        string[] sections = [.. Enumerable.Range(0, 12).Select(i => "section_" + (char)('a' + i))];
        for (var second = 0; second < 86400; second += 3) {
            var at = t0.AddSeconds(second);
            void Add(in JournalEntry entry) { if (day.Next(entry, false, at) is { } kept) { bytes += Encoding.UTF8.GetByteCount(Line(kept)) + 1; lines++; } }
            Add(SectionJournal.Entry(Status("inventory", SyncSectionOutcome.Sent), false, 20, false, at));
            Add(SectionJournal.Entry(Status("currencies", SyncSectionOutcome.Sent), false, 20, false, at));
            if (second % 30 != 0) continue;
            var turn = second / 30 % sections.Length;
            for (var i = 0; i < sections.Length; i++)
                Add(SectionJournal.Entry(Status(sections[i], SyncSectionOutcome.Unchanged), i != turn, 25, false, at));
            Add(SectionJournal.Entry(Status("collectibles", SyncSectionOutcome.Skipped, SyncSectionReport.ChangedDuringRead), false, 25, false, at));
        }
        Check(bytes <= SectionJournalThinning.DayBudget, $"a worst-case day of section lines is {bytes} bytes in {lines} lines, over {SectionJournalThinning.DayBudget}");
        Check(SectionJournalThinning.DayBudget * 3 <= SyncJournal.MaximumBytes, "the day budget is at most a third of one journal file");
        Console.WriteLine($"Unlock send: a worst-case day of section lines is {bytes} bytes in {lines} lines.");

        // 5. The event sends: a baseline, the settle, a section of its own each, the login quiet time, one send after it.
        Check(Activator.CreateInstance(typeof(EventSendSchedule)) is EventSendSchedule, "public parameterless constructor (GapBaselineTests creates the field)");
        var events = new EventSendSchedule();
        events.Observe(t0, "collectibles", 5); events.Observe(t0, "character", 1); events.Observe(t0, "unknown_section", 1);
        Check(events.Due(t0.AddSeconds(5)) is null, "the first value seen is a baseline, not a send");
        events.Observe(t0.AddSeconds(10), "collectibles", 6);
        Check(events.Due(t0.AddSeconds(11.9)) is null && events.Due(t0.AddSeconds(12)) == "collectibles" && events.Due(t0.AddSeconds(30)) is null, "a mount goes out 2 s later, once");
        events.Observe(t0.AddSeconds(40), "character", 2); events.Observe(t0.AddSeconds(40), "collectibles", 7);
        Check(events.Due(t0.AddSeconds(42)) == "collectibles" && events.Due(t0.AddSeconds(42)) == "character" && events.Due(t0.AddSeconds(42)) is null,
            "two sections changed: each sends once, Collections first");
        events.Observe(t0.AddSeconds(50), "unknown_section", 2);
        Check(events.Due(t0.AddSeconds(60)) is null, "a section with no event of its own is never queued");
        events.Restart();
        Check(events.Quiet(t0.AddMinutes(4)) && events.Quiet(t0.AddHours(4)), "after a restart, quiet until the character is in the world, however long that takes");
        var login = t0.AddMinutes(5); // a 30 s loading screen: the first frame in the world
        for (var i = 0; i < 40; i++) { events.Observe(login.AddSeconds(i * 0.25), "collectibles", 100 + i); events.Observe(login.AddSeconds(i * 0.25), "quest_journal", i); }
        Check(events.Quiet(login.AddSeconds(14.9)) && events.Due(login.AddSeconds(14.9)) is null, "the login fill raises no send during the quiet time");
        var afterQuiet = new List<string>();
        for (var ms = 15000; ms <= 60000; ms += 100) if (events.Due(login.AddMilliseconds(ms)) is { } due) afterQuiet.Add(due);
        Check(afterQuiet.SequenceEqual(["collectibles", "quest_journal"]), "the login fill is one send per section, after the quiet time: " + string.Join(",", afterQuiet));
        events.Restart();
        events.Observe(login.AddMinutes(1), "character", 50);
        Check(events.Quiet(login.AddMinutes(1).AddSeconds(14)) && !events.Quiet(login.AddMinutes(1).AddSeconds(-30)), "a wall clock moved backwards ends the quiet time");
        Check(events.Due(login.AddMinutes(1).AddSeconds(15)) is null && events.Due(login.AddMinutes(1).AddSeconds(17)) == "character", "a change in the first frame after a restart is the one send, 2 s after the quiet time");
        events.Requeue("collectibles", login.AddMinutes(2), UnlockUploadSchedule.Settle);
        Check(events.Due(login.AddMinutes(2).AddSeconds(2)) == "collectibles", "a withheld send is tried again");
        events.Requeue("unknown_section", login.AddMinutes(3), UnlockUploadSchedule.Settle);
        Check(events.Due(login.AddMinutes(4)) is null, "an unknown section cannot be requeued");
        Check(EventSendSchedule.LoginQuiet == TimeSpan.FromSeconds(15)
            && EventSendSchedule.Resources.SequenceEqual(["collectibles", "character", "reputation", "quest_journal", "currencies", "achievements"]), "the quiet time and the sections with an event");

        // #1968: the frame loop's own order. The list is sent once when the window has loaded it and once per achievement earned after
        // that; a list already loaded when the plugin starts goes out after the quiet time.
        foreach (var openedAt in new[] { 0, 5, 60 }) {
            var list = new EventSendSchedule(); list.Restart();
            long revision = 0; var wereLoaded = false; var went = new List<string>();
            for (var ms = 0; ms <= 300000; ms += 100) {
                var at = t0.AddMilliseconds(ms);
                if (ms == 200000) revision++; // an achievement is earned
                list.Observe(at, "achievements", revision);
                var loaded = ms >= openedAt * 1000;
                if (loaded && !wereLoaded) revision++;
                wereLoaded = loaded;
                if (list.Due(at) is { } due) { went.Add(due + " " + (ms / 1000d).ToString("0", System.Globalization.CultureInfo.InvariantCulture)); list.Sent(due); }
            }
            Check(went.SequenceEqual(["achievements " + Math.Max(17, openedAt + 2), "achievements 202"]), $"the list, loaded {openedAt} s after the login: " + string.Join(",", went));
        }

        // Automatic sync off: no Observe and no Due, only InWorld on every frame. The quiet time still ends 15 s after the first one.
        var off = new EventSendSchedule();
        off.Observe(t0, "currencies", 1);
        off.Restart();
        Check(off.Quiet(t0.AddDays(1)), "a restart alone never ends the quiet time");
        var world = t0.AddMinutes(5);
        for (var ms = 0; ms <= 14900; ms += 100) off.InWorld(world.AddMilliseconds(ms));
        Check(off.Quiet(world.AddSeconds(14.9)) && !off.Quiet(world.AddSeconds(15)), "automatic sync off: quiet for 15 s from the first frame in the world, not from the last");
        for (var ms = 15000; ms <= 16000; ms += 100) off.InWorld(world.AddMilliseconds(ms));
        Check(!off.Quiet(world.AddSeconds(16)) && !off.Quiet(world.AddHours(1)), "automatic sync off: Sync now 16 s after the login reads the scrips");
        Check(off.Due(world.AddHours(1)) is null, "automatic sync off: the frames alone queue no send");
        off.Restart(); off.InWorld(world.AddHours(2));
        Check(off.Quiet(world.AddHours(2).AddSeconds(14)) && !off.Quiet(world.AddHours(2).AddSeconds(15)), "automatic sync off: a character change waits again");

        // #1884: a section to send once when the quiet time ends, although no event raised it (the currencies with their scrips).
        List<string> Sends(EventSendSchedule schedule, DateTime from, double seconds, bool automatic, long revision = 1, double automaticFrom = 0) {
            var sends = new List<string>();
            for (var ms = 0; ms <= seconds * 1000; ms += 100) {
                var at = from.AddMilliseconds(ms);
                schedule.InWorld(at, "currencies");
                if (!automatic || ms < automaticFrom * 1000) continue;
                schedule.Observe(at, "currencies", revision + (ms >= 5000 ? 1 : 0));
                if (schedule.Due(at) is { } due) sends.Add($"{due} {ms / 1000d:0.0}");
            }
            return sends;
        }
        var after = new EventSendSchedule();
        after.Observe(t0, "currencies", 1);
        after.Restart();
        var outs = Sends(after, world, 600, true);
        Check(outs.SequenceEqual(["currencies 17.0"]), "the currencies go out once, 2 s after the quiet time, with a change during the login folded in: " + string.Join(",", outs));
        after.Restart();
        outs = Sends(after, world.AddHours(1), 600, true, 2);
        Check(outs.SequenceEqual(["currencies 17.0"]), "the next character: once again: " + string.Join(",", outs));
        var switchedOn = new EventSendSchedule();
        switchedOn.Restart();
        outs = Sends(switchedOn, world, 600, true, automaticFrom: 300);
        Check(outs.SequenceEqual(["currencies 302.0"]), "automatic sync off at the login and on later: once, then: " + string.Join(",", outs));
        var stays = new EventSendSchedule();
        stays.Restart();
        Check(Sends(stays, world, 600, false).Count == 0 && !stays.Quiet(world.AddSeconds(15)), "automatic sync off: nothing goes out by itself");

        // #1847: automatic sync off and Sync now pressed during the quiet time: the section it sent incomplete goes out once more, whole.
        // press: seconds after the login. gone: what each send does (true: it went out), the last one repeated.
        List<string> LeftOut(EventSendSchedule schedule, DateTime from, double[] press, params bool[] gone) {
            var sends = new List<string>();
            for (var ms = 0; ms <= 600_000; ms += 100) {
                var at = from.AddMilliseconds(ms);
                schedule.InWorld(at, "currencies");
                foreach (var second in press)
                    if (ms == (int)(second * 1000)) {
                        if (schedule.Quiet(at)) schedule.LeftOut("currencies");
                        schedule.Sent("currencies"); // the Sync now itself went out, without the scrips
                    }
                if (schedule.DueLeftOut(at) is not { } due) continue;
                sends.Add($"{due} {ms / 1000d:0.0}");
                if (gone[Math.Min(sends.Count, gone.Length) - 1]) schedule.Sent(due); else schedule.NotSent(due, at, UnlockUploadSchedule.Settle);
            }
            return sends;
        }
        EventSendSchedule LoggedIn() { var schedule = new EventSendSchedule(); schedule.Observe(t0, "currencies", 1); schedule.Restart(); return schedule; }
        outs = LeftOut(LoggedIn(), world, [5], true);
        Check(outs.SequenceEqual(["currencies 17.0"]), "Sync now 5 s after the login: the scrips follow once, 2 s after the quiet time: " + string.Join(",", outs));
        outs = LeftOut(LoggedIn(), world, [3, 8, 14.9], true);
        Check(outs.SequenceEqual(["currencies 17.0"]), "Sync now three times: still one send: " + string.Join(",", outs));
        outs = LeftOut(LoggedIn(), world, [], true);
        Check(outs.Count == 0, "no Sync now: nothing goes out by itself: " + string.Join(",", outs));
        outs = LeftOut(LoggedIn(), world, [15, 40], true);
        Check(outs.Count == 0, "Sync now after the quiet time sent the scrips itself: nothing follows: " + string.Join(",", outs));
        outs = LeftOut(LoggedIn(), world, [5], false, false, true);
        Check(outs.Count == 3 && outs[0] == "currencies 17.0", "a send that could not go out is tried again until it does: " + string.Join(",", outs));
        outs = LeftOut(LoggedIn(), world, [5], false);
        Check(outs.Count == 1 + UnlockUploadSchedule.Retries, "a send that never goes out is given up after the usual tries: " + string.Join(",", outs));
        var between = LoggedIn();
        between.InWorld(world); between.LeftOut("currencies"); between.Restart();
        outs = LeftOut(between, world.AddHours(1), [], true);
        Check(outs.Count == 0, "a character change drops it: nothing of the first character's press goes out for the second: " + string.Join(",", outs));
        var turnedOn = LoggedIn();
        turnedOn.InWorld(world); turnedOn.LeftOut("currencies"); turnedOn.Sent("currencies");
        Check(turnedOn.Due(world.AddSeconds(15)) is null && turnedOn.Due(world.AddSeconds(17)) == "currencies", "automatic sync turned on in between: its own send");
        turnedOn.Sent("currencies"); turnedOn.Requeue("currencies", world.AddMinutes(1), UnlockUploadSchedule.Settle);
        Check(turnedOn.DueLeftOut(world.AddMinutes(2)) is null, "and that send completed the Sync now");
        var others = LoggedIn();
        others.InWorld(world); others.Observe(world, "character", 1); others.Observe(world, "character", 2); others.LeftOut("unknown_section");
        string? unasked;
        try { unasked = others.DueLeftOut(world.AddMinutes(1)); } catch (KeyNotFoundException) { unasked = "looked up a section that has no send"; }
        Check(unasked is null, "no other section goes out that way, nor one without a send of its own: " + unasked);
        others.LeftOut("currencies");
        Check(others.DueLeftOut(world.AddMinutes(1)) is null && others.DueLeftOut(world.AddMinutes(1).AddSeconds(2)) == "currencies"
            && others.DueLeftOut(world.AddMinutes(2)) is null, "only the section left out");

        var unknown = new EventSendSchedule();
        unknown.Restart(); unknown.InWorld(world, "unknown_section");
        Check(unknown.Due(world.AddMinutes(1)) is null, "a section with no send of its own is not queued after the login");

        // 6. The unlock journal: which sheets raised the event, never a row id; the login fill as one line; 30 lines a minute.
        var unlocks = new UnlockJournal();
        Check(unlocks.Drain(t0, false, []).Count == 0, "no event, no line");
        Check(unlocks.Drain(t0, true, ["Mount", "Quest", "Mount"]).Count == 0 && unlocks.Drain(t0, true, ["SecretRecipeBook"]).Count == 0, "quiet: counted, not written");
        var fill = unlocks.Drain(t0.AddSeconds(15), false, []);
        Check(fill.Count == 1 && Line(fill[0]) == """{"t":"2026-12-22T21:40:15.000Z","c":"sections","e":"unlock","res":"unlocks","why":"login","src":["Mount","Quest","SecretRecipeBook"],"rep":3}""",
            "the login fill: " + (fill.Count == 1 ? Line(fill[0]) : fill.Count + " lines"));
        var book = unlocks.Drain(t0.AddSeconds(20), false, ["SecretRecipeBook"]);
        Check(book.Count == 1 && Line(book[0]) == """{"t":"2026-12-22T21:40:20.000Z","c":"sections","e":"unlock","res":"unlocks","src":["SecretRecipeBook"]}""", "a book: " + (book.Count == 1 ? Line(book[0]) : book.Count + " lines"));
        var flood = unlocks.Drain(t0.AddSeconds(21), false, [.. Enumerable.Repeat("Mount", 40)]);
        Check(flood.Count == UnlockJournal.PerMinute - 1, "at most 30 lines a minute: " + flood.Count);
        var nextMinute = unlocks.Drain(t0.AddSeconds(81), false, ["Mount"]);
        Check(nextMinute.Count == 1 && Line(nextMinute[0]).Contains("\"rep\":11"), "the next line counts the folded ones: " + (nextMinute.Count == 1 ? Line(nextMinute[0]) : nextMinute.Count + " lines"));
        // The quiet time remembers the first 32 sheet names that arrive, not the first 32 in order.
        var crowd = new UnlockJournal();
        string[] late = [.. Enumerable.Range(0, 40).Reverse().Select(i => "Sheet" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture))];
        Check(crowd.Drain(t0, true, late).Count == 0, "quiet: 40 sheet names counted");
        var crowdFill = crowd.Drain(t0.AddSeconds(15), false, []);
        Check(crowdFill.Count == 1 && crowdFill[0].Route is JournalSection { Sources: var kept } && kept.Length == Journal.SectionListsMax
            && kept[0] == "Sheet08" && kept[^1] == "Sheet39" && crowdFill[0].Route is JournalSection { Repeats: 39 },
            "the quiet time keeps the first 32 names that arrived (Sheet08-Sheet39), and counts all 40");
        var hostileSheet = unlocks.Drain(t0.AddSeconds(200), false, ["Mount\"id\":8135"]);
        Check(hostileSheet.Count == 1 && !Line(hostileSheet[0]).Contains("8135"), "a sheet name that is not a plain name never reaches the journal: " + Line(hostileSheet[0]));
        Console.WriteLine($"Unlock send tests passed: {checks} checks.");
    }
}
