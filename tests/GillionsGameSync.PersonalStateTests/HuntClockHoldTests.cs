using GillionsGameSync;

// 0.0.129.6 (owner 12-16, cause confirmed; PP 12-19): the Hunt lane holds the PREPARED sample for the PC clock
// (HuntSplitUpload.PrepareHeld with the real ClockSkew), so a new read every 3 s no longer restarts the wait.
// Synthetic clocks only. Each case throws with its own name.
internal static class HuntClockHoldTests {
    private static readonly uint[] KeyItems = [2001361,2001700,2001701,2001702,2001362,2001703,2002113,2002114,2002115,2002116,2002628,
        2002629,2002630,2002631,2003090,2003091,2003092,2003093,2003509,2003510,2003511,2003512];
    private static readonly HuntBillItemState[] Domains = KeyItems.Select((item, i) => new HuntBillItemState((byte)i, item, "absent_confirmed")).ToArray();
    private static readonly DateTime Server0 = new(2026, 12, 16, 10, 42, 12, DateTimeKind.Utc);

    private static HuntBillItemSnapshot Sample(DateTime observed) =>
        new(Guid.NewGuid().ToString("N"), observed, "2026.11.25.0000.0000", "0.0.129.6", "7.57.0.9480", Domains);

    // Eight presence Date headers (whole seconds) at a PC `ahead` seconds fast, as Plugin.cs observes them.
    private static ClockSkew Skew(double ahead) {
        var random = new Random(19);
        var skew = new ClockSkew();
        var server = Server0.AddMinutes(-3);
        for (var i = 0; i < 8; i++) {
            server = server.AddSeconds(15 + random.NextDouble());
            var date = new DateTimeOffset(server.Ticks - server.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
            skew.Observe(server.AddSeconds(ahead + random.NextDouble() * 0.08), date);
        }
        return skew;
    }

    internal sealed record LaneRun(int Sends, int HeldTicks, int Distinct, double MinAgeAtSite, double MaxAgeAtSite, double MinWait, double MaxWait);

    // The 0.0.129.6 lane for `minutes`: a read every 3 s (PC clock), 100 ms ticks, Site answers in 50 ms and acknowledges.
    internal static LaneRun Lane(double ahead, double minutes = 10) {
        var skew = Skew(ahead);
        var split = new HuntSplitUpload();
        var revision = new HuntUploadRevision(1, 1, 1);
        HuntBillItemSnapshot? latest = null;
        var sent = new List<DateTime>();
        int held = 0;
        double minAge = double.MaxValue, maxAge = double.MinValue, minWait = double.MaxValue, maxWait = double.MinValue;
        for (long ms = 0; ms <= (long)(minutes * 60_000); ms += 100) {
            var server = Server0.AddMilliseconds(ms);
            var pc = server.AddSeconds(ahead);
            if (ms % 3000 == 0) latest = Sample(pc);
            var preparation = split.PrepareHeld(revision, latest!, pc, ms, () => [], observed => skew.Hold(observed, pc), out var wait);
            if (wait) { held++; continue; }
            if (preparation is null) continue;
            sent.Add(preparation.Key.ObservedAtUtc);
            var atSite = (server.AddMilliseconds(50) - preparation.Key.ObservedAtUtc).TotalSeconds; // Site's age of the sample
            minAge = Math.Min(minAge, atSite); maxAge = Math.Max(maxAge, atSite);
            var waited = (pc - preparation.Key.ObservedAtUtc).TotalSeconds;
            minWait = Math.Min(minWait, waited); maxWait = Math.Max(maxWait, waited);
            split.Acknowledge(preparation, ms);
        }
        return new(sent.Count, held, sent.Distinct().Count(), minAge, maxAge, minWait, maxWait);
    }

    internal static void Run(Action<bool, string> check) {
        // HH1: every offset (a renewal every 10 s plus the hold: at least one send per 20 s) from 3 s behind to 5 s ahead uploads, never from Site's future, never stale, no sample twice.
        foreach (var ahead in new[] { 0.0, -3.0, 2.5, 2.75, 3.0, 3.58, 5.0 }) {
            var run = Lane(ahead);
            check(run.Sends >= 30, $"HH1 ahead {ahead}: {run.Sends} Hunt uploads in 10 minutes (0.0.129.5 sent none from about 2.5 s ahead)");
            check(run.Distinct == run.Sends, $"HH1 ahead {ahead}: a sample was sent twice ({run.Sends} sends, {run.Distinct} samples)");
            check(run.MinAgeAtSite >= 0, $"HH1 ahead {ahead}: a sample reached Site from its future ({run.MinAgeAtSite:F2} s)");
            check(run.MaxWait < 15 - 2, $"HH1 ahead {ahead}: a sample was sent stale ({run.MaxWait:F2} s old)");
            // 0 s ahead may still hold a little: HTTP Date has whole seconds, so the offset errs high by under a second.
            if (ahead >= 2.5) check(run.HeldTicks > 0, $"HH1 ahead {ahead}: never held");
            if (ahead < 0) check(run.HeldTicks == 0, $"HH1 ahead {ahead}: a PC clock behind Site was held");
        }
        // HH2: 6 s ahead is past the 5 s clamp: each upload waits exactly the clamp plus 0.25 s, so Site still sees it from
        // its future (refused there, as before), and the clock is named (TooFarAheadSeconds; the notice shows at 2 s).
        var past = Lane(6);
        check(past.Sends >= 30 && past.MinWait >= 5.25 && past.MaxWait < 5.25 + 0.15,
            $"HH2 ahead 6: waits {past.MinWait:F2}-{past.MaxWait:F2} s, {past.Sends} sends (the clamp is 5 s + 0.25 s)");
        check(past.MaxAgeAtSite < 0, $"HH2 ahead 6: Site saw a sample {past.MaxAgeAtSite:F2} s old; past the clamp it stays in Site's future");
        check(Skew(6).TooFarAheadSeconds == 6 && Skew(4.5).TooFarAheadSeconds is null, "HH2: the 5 s clamp line names 6 s and not 4.5 s");
        var notice = new HuntClockNotice();
        check(notice.Update(Skew(6).AheadSeconds, true, 0) == HuntClockChange.Started && notice.Showing, "HH2 ahead 6: the notice shows");

        // HH3: a pinned preparation that ages past UploadFresh (13 s) while held is dropped, never sent stale.
        var split = new HuntSplitUpload();
        var revision = new HuntUploadRevision(1, 1, 1);
        var first = Server0;
        var pinned = split.PrepareHeld(revision, Sample(first), first, 0, () => [], _ => TimeSpan.FromSeconds(1), out var held0);
        check(pinned is null && held0, "HH3: the first preparation is held");
        HuntSplitPreparation? released = null;
        for (var second = 3; second <= 12; second += 3) {
            var now = first.AddSeconds(second);
            released = split.PrepareHeld(revision, Sample(now), now, second * 1000L, () => [], _ => TimeSpan.FromSeconds(1), out var stillHeld);
            check(released is null && stillHeld, $"HH3: held at {second} s");
        }
        var late = first.AddSeconds(14);
        released = split.PrepareHeld(revision, Sample(late.AddSeconds(-1)), late, 14_000, () => [], _ => TimeSpan.Zero, out var heldLate);
        check(!heldLate && released is not null, "HH3: released once the clock allows");
        check(released!.Key.ObservedAtUtc != first, "HH3: the 14 s old pinned sample was sent stale instead of dropped");
        check(late - released.Key.ObservedAtUtc < TimeSpan.FromSeconds(13), "HH3: the released sample is fresh");

        // HH4: while fresh, the held preparation is the one released (the same body and nonce), not the newest read.
        split = new HuntSplitUpload();
        var start = Server0;
        var kept = split.Prepare(revision, Sample(start), start, 0, () => [])!;
        split.Acknowledge(kept, 0);
        var renewal = split.PrepareHeld(revision, Sample(start.AddSeconds(10)), start.AddSeconds(10), 10_000, () => [],
            observed => observed.AddSeconds(3.83) > start.AddSeconds(10) ? TimeSpan.FromSeconds(1) : TimeSpan.Zero, out var heldRenewal);
        check(renewal is null && heldRenewal, "HH4: the renewal is held");
        var at = start.AddSeconds(14);
        var out1 = split.PrepareHeld(revision, Sample(start.AddSeconds(13)), at, 14_000, () => [],
            observed => observed.AddSeconds(3.83) > at ? TimeSpan.FromSeconds(1) : TimeSpan.Zero, out var heldOut);
        check(!heldOut && out1 is not null && out1.Key.ObservedAtUtc == start.AddSeconds(10),
            $"HH4: released {out1?.Key.ObservedAtUtc:O}, not the pinned 10 s sample (the newest read restarts the wait)");
    }
}
