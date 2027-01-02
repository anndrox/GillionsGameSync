using GillionsGameSync;

// #1967: the plugin's one clock against a simulated server, PC clock and stopwatch. Nothing here waits or reads a real clock.
internal static class SiteClockTests {
    private static readonly DateTime Start = new(2027, 1, 2, 10, 0, 0, 250, DateTimeKind.Utc);
    internal static readonly double[] Offsets = [0, 2, -2, 3.58, 5, -5, 60, -60, 600, -600, 9 * 3600, -9 * 3600];

    // True time runs; the PC's stopwatch runs a little fast or slow against it, and its Windows clock is off and can be moved.
    private sealed class World(double ahead, double stopwatchPpm = 0, bool exact = false) {
        internal double True, Ahead = ahead, StopwatchLost;
        internal DateTime Server => Start.AddSeconds(True);
        internal TimeSpan Elapsed => TimeSpan.FromSeconds((True - StopwatchLost) * (1 + stopwatchPpm / 1e6));
        internal DateTime Wall => Server.AddSeconds(Ahead);
        internal GillionsClock Clock() => new(() => Elapsed, () => Wall);
        // Date as HTTP has it: whole seconds, taken somewhere on the way; or X-Gillions-Time with its milliseconds.
        internal ClockChange Ask(GillionsClock clock, double there = .04, double back = .04, double proxyAhead = 0) {
            var sent = clock.Elapsed; True += there;
            var per = exact ? TimeSpan.TicksPerMillisecond : TimeSpan.TicksPerSecond;
            var named = Server.AddSeconds(proxyAhead); named = named.AddTicks(-(named.Ticks % per));
            True += back;
            return clock.Observe(exact ? new(named, TimeSpan.Zero) : SiteTime.FromDate(named), sent, clock.Elapsed);
        }
    }

    internal static void Run(Action<bool, string> check) {
        // SC1: whatever the PC's clock says, after the first answer a time is never later than Gillions' clock and at most the
        // rounding of Date, the round trip and a little drift behind it. Six hours, an answer every 15 s.
        foreach (var exact in new[] { false, true }) foreach (var ahead in Offsets) foreach (var ppm in new double[] { 0, 100, -100 }) {
            var random = new Random(7);
            var world = new World(ahead, ppm, exact);
            var clock = world.Clock();
            check(!clock.Settled && clock.PcAheadSeconds is null, $"SC1 ahead {ahead}: settled before any answer");
            double most = double.MinValue, least = double.MaxValue;
            for (var i = 0; i < 1440; i++) {
                var change = world.Ask(clock, .01 + random.NextDouble() * .2, .01 + random.NextDouble() * .2);
                check(clock.Settled && change.First == (i == 0), $"SC1 ahead {ahead}: answer {i} first {change.First}");
                check(i == 0 || !change.WasAhead, $"SC1 ahead {ahead}, {ppm} ppm: the settled clock was ahead at answer {i}");
                for (var step = 0; step < 5; step++) {
                    world.True += 2.9 + random.NextDouble() * .1;
                    var behind = (world.Server - clock.UtcNow).TotalSeconds;
                    most = Math.Max(most, behind); least = Math.Min(least, behind);
                }
                check(!clock.Jumped(), $"SC1 ahead {ahead}, {ppm} ppm: a steady clock counted as moved");
            }
            check(least >= 0, $"SC1 ahead {ahead}, {ppm} ppm: a time was {-least:F3} s in Gillions' future");
            check(most < (exact ? .5 : 1.5), $"SC1 ahead {ahead}, {ppm} ppm: a time was {most:F3} s behind Gillions, exact {exact}");
            check(Math.Abs(clock.PcAheadSeconds!.Value - ahead) < 1.5, $"SC1 ahead {ahead}: measured {clock.PcAheadSeconds:F2}");
            check(clock.UtcNow.Kind == DateTimeKind.Utc, "SC1: the time is not UTC");
        }

        // SC2: Windows' clock is moved while the plugin runs: the time given doesn't move, uploads wait, the next answer settles it.
        foreach (var moved in Offsets.Where(offset => Math.Abs(offset) > 2)) {
            var world = new World(0);
            var clock = world.Clock();
            world.Ask(clock); world.True += 1; check(!clock.Jumped(), "SC2: setup");
            var (before, at) = (clock.UtcNow, world.True);
            world.Ahead = moved; world.True += 1;
            var after = clock.UtcNow;
            check(Math.Abs((after - before).TotalSeconds - (world.True - at)) < .01, $"SC2 moved {moved}: the time given moved with Windows by {(after - before).TotalSeconds:F2} s");
            check(clock.Jumped() && !clock.Settled, $"SC2 moved {moved}: not noticed");
            check(!clock.Jumped(), $"SC2 moved {moved}: counted twice");
            var change = world.Ask(clock);
            check(clock.Settled && change is { First: true, WasAhead: false } && change.Step.Duration() < TimeSpan.FromSeconds(1.2),
                $"SC2 moved {moved}: the answer moved a right time by {change.Step.TotalSeconds:F2} s");
            check(clock.UtcNow <= world.Server, $"SC2 moved {moved}: in Gillions' future");
        }

        // SC3: the PC sleeps two hours. A stopwatch that kept running needs nothing; one that stood still leaves the time behind, never
        // ahead, and nothing counts as settled until the next answer.
        {
            var world = new World(5); var clock = world.Clock();
            world.Ask(clock); clock.Jumped();
            world.True += 7200;
            check(!clock.Jumped() && clock.Settled && clock.UtcNow <= world.Server, "SC3: a stopwatch that ran through the sleep");
            world.True += 7200; world.StopwatchLost += 7200;
            check(clock.Jumped() && !clock.Settled && clock.UtcNow < world.Server, "SC3: a stopwatch that stood still was trusted");
            var change = world.Ask(clock);
            check(clock.Settled && change.Step > TimeSpan.FromSeconds(7100) && clock.UtcNow <= world.Server
                && world.Server - clock.UtcNow < TimeSpan.FromSeconds(1.5), $"SC3: after the sleep {(world.Server - clock.UtcNow).TotalSeconds:F2} s behind");
        }

        // SC4: an answer that took over 30 s (or arrived after a sleep) proves nothing; one without Date leaves the PC's time.
        {
            var world = new World(60); var clock = world.Clock();
            check(world.Ask(clock, 20, 11) == default && !clock.Settled, "SC4: an answer of 31 s was used");
            check(world.Ask(clock, 10, 10).WasAhead && clock.Settled && clock.UtcNow <= world.Server, "SC4: an answer of 20 s was not used");
            world = new World(60); clock = world.Clock();
            var change = clock.Observe(null, clock.Elapsed, clock.Elapsed);
            check(clock.Settled && change is { First: true, WasAhead: false } && change.Step == TimeSpan.Zero && clock.UtcNow == world.Wall, "SC4: no Date");
            check(world.Ask(clock).WasAhead && clock.UtcNow <= world.Server, "SC4: a Date after one without");
        }

        // SC5: a right clock is never taken for a wrong one (that would start the session over), and 1.5 s ahead always is.
        {
            var random = new Random(3); var wrong = 0; var missed = 0;
            for (var i = 0; i < 4000; i++) {
                var right = new World(0) { True = random.NextDouble() * 50 };
                if (right.Ask(right.Clock(), random.NextDouble() * .2, random.NextDouble() * .2).WasAhead) wrong++;
                var fast = new World(1.5) { True = random.NextDouble() * 50 };
                if (!fast.Ask(fast.Clock(), random.NextDouble() * .2, random.NextDouble() * .2).WasAhead) missed++;
            }
            check(wrong == 0, $"SC5: {wrong} right clocks counted as ahead");
            check(missed == 0, $"SC5: {missed} clocks 1.5 s ahead were missed");
        }

        // SC8: a proxy whose clock differs a little, or a server clock set back a little, never starts the session over.
        {
            var world = new World(0); var clock = world.Clock(); world.Ask(clock, proxyAhead: .9);
            var exact = new SiteTime(world.Server, TimeSpan.Zero);
            var change = clock.Observe(exact, clock.Elapsed - TimeSpan.FromMilliseconds(40), clock.Elapsed);
            check(!change.WasAhead && clock.UtcNow <= world.Server, "SC8: from a proxy's Date to the site's own time");
            change = clock.Observe(exact with { Utc = exact.Utc.AddSeconds(-.8) }, clock.Elapsed, clock.Elapsed);
            check(!change.WasAhead && clock.UtcNow <= world.Server.AddSeconds(-.8), "SC8: a server clock set back 0.8 s");
        }

        // SC9: which time an answer names.
        {
            SiteTime? Read(string? own, bool date, string origin = "https://gillions.app", string? second = null) {
                using var answer = new HttpResponseMessage { RequestMessage = new(HttpMethod.Post, "https://gillions.app/api/game-sync/presence") };
                if (own is not null) answer.Headers.TryAddWithoutValidation(SiteTime.Header, second is null ? [own] : new[] { own, second });
                if (date) answer.Headers.Date = new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero);
                return SiteTime.Read(answer, origin);
            }
            const string Own = "2027-01-02T00:08:12.345Z";
            var exact = new SiteTime(new DateTime(2027, 1, 2, 0, 8, 12, 345, DateTimeKind.Utc), TimeSpan.Zero);
            var fallback = new SiteTime(new DateTime(2027, 1, 2, 9, 0, 0, DateTimeKind.Utc), TimeSpan.FromSeconds(1));
            check(Read(Own, true) == exact && Read(Own, false) == exact && Read(Own, true)!.Value.Utc.Kind == DateTimeKind.Utc, "SC9: the site's own time comes first");
            foreach (var bad in new[] { "", "now", "2027-01-02T00:08:12Z", "2027-01-02T00:08:12.345+01:00", "2027-01-02 00:08:12.345Z", "1798848492345", "2027-13-02T00:08:12.345Z" })
                check(Read(bad, true) == fallback && Read(bad, false) is null, $"SC9: '{bad}' was taken for a time");
            check(Read(Own, true, second: Own) == fallback, "SC9: two times");
            check(Read(null, true) == fallback && Read(null, false) is null, "SC9: Date alone, or nothing");
            check(Read(Own, true, "https://test.gillions.app") is null, "SC9: another address");
        }

        // SC6: kept times. What was recorded before the first answer moves by the measured difference; an older time never moves, so an
        // old observation never looks new; a time from the future (an older version on a fast PC) becomes now.
        foreach (var ahead in Offsets) {
            var world = new World(ahead); var clock = world.Clock();
            var old = clock.UtcNow.AddHours(-20);
            world.True += 3; var (early, earlyTrue) = (clock.UtcNow, world.Server);
            world.True += 4; var (later, laterTrue) = (clock.UtcNow, world.Server);
            var change = world.Ask(clock) with { Kept = new HashSet<DateTime> { old.AddHours(-1) } };
            var now = clock.UtcNow;
            DateTime Fixed(DateTime value) => ClockRepair.Time(value, change, now);
            check(Fixed(old) == old || Fixed(old) == now && old > now, $"SC6 ahead {ahead}: an old time moved from {old:O} to {Fixed(old):O}");
            foreach (var (kept, really) in new[] { (early, earlyTrue), (later, laterTrue) }) {
                var off = (really - Fixed(kept)).TotalSeconds;
                check(off is >= 0 and < 1.5, $"SC6 ahead {ahead}: a time from before the answer is {off:F2} s behind what it was");
            }
            check(Fixed(later) - Fixed(early) == later - early, $"SC6 ahead {ahead}: the distance between two times changed");
            check(Fixed(now.AddHours(3)) == now, $"SC6 ahead {ahead}: a time from the future stayed");
            check(Fixed(DateTime.MinValue) == DateTime.MinValue && Fixed(DateTime.MaxValue) == DateTime.MaxValue, "SC6: a fixed value moved");
            check(ClockRepair.Time((DateTime?)null, change, now) is null, "SC6: nothing became a time");
            // The next answers move nothing that was recorded since.
            world.True += 15; var since = clock.UtcNow; world.True += 1;
            var next = world.Ask(clock) with { Kept = change.Kept };
            check(ClockRepair.Time(since, next, clock.UtcNow) == since, $"SC6 ahead {ahead}: a settled time moved");
        }
        // SC6, a restart: the session before kept right times, and this start begins earlier than the last of them. They stay, whatever
        // the difference, the break and the wait for the answer; a read of this session still moves, also one between two of them.
        foreach (var (behind, pause, wait) in new[] { (120.0, 100.0, 40.0), (300, 240, 90), (600, 540, 90), (300, 5, 20), (32400, 3600, 15), (-60, 5, 20), (-600, 5, 20) }) {
            var world = new World(-behind);
            var kept = new[] { 0.0, 10, 30, 60, 120, 300, 600 }.Select(ago => world.Server.AddSeconds(-pause - ago)).ToHashSet();
            var clock = world.Clock();
            world.True += wait - 5; var (read, really) = (clock.UtcNow, world.Server); world.True += 5;
            var answer = world.Ask(clock); var change = answer with { Kept = kept };
            foreach (var at in kept) {
                var after = ClockRepair.Time(at, change, clock.UtcNow);
                check(after == at, $"SC6 restart, PC {behind} s behind: a kept time from {(world.Server - at).TotalSeconds:F0} s ago looks {(world.Server - after).TotalSeconds:F0} s old");
                check(ClockRepair.Time(at, answer, clock.UtcNow) == at, "SC6 restart: a time moved though the kept times are not known");
            }
            var off = (really - ClockRepair.Time(read, change, clock.UtcNow)).TotalSeconds;
            check(off is >= 0 and < 1.5, $"SC6 restart, PC {behind} s behind: this session's read is {off:F2} s behind what it was");
        }

        // SC7: after the clock went back, every wait planned on the earlier time ends at once, wherever our own objects hold it; times that
        // passed, "never" and what is excepted stay.
        {
            var now = Start; var far = now.AddMinutes(10);
            var kept = new Waits { Next = far };
            var root = new Waits { Next = far, Maybe = far, Passed = now.AddMinutes(-1), Never = DateTime.MaxValue, Inner = new() { Next = far }, Kept = kept };
            root.Inner.Inner = root; // a circle
            StaticWaits.Next = far;
            var ended = ClockRepair.EndWaits(now, [root, typeof(StaticWaits)], kept);
            check(ended == 4 && root.Next == now && root.Maybe == now && root.Inner.Next == now && StaticWaits.Next == now, $"SC7: {ended} waits ended");
            check(root.Passed == now.AddMinutes(-1) && root.Never == DateTime.MaxValue && kept.Next == far, "SC7: another time changed");
        }
    }

    private sealed class Waits { internal DateTime Next, Passed, Never; internal DateTime? Maybe; internal Waits? Inner, Kept; }
    private static class StaticWaits { internal static DateTime Next; }
}
