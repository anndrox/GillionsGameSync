using GillionsGameSync;

// #1967: the Hunt lane on Gillions' time: a PC clock from 10 minutes behind to 10 minutes ahead uploads, and no sample reaches
// the site from its future, twice or stale.
// Synthetic clocks only. Each case throws with its own name.
internal static class HuntClockTests {
    private static readonly uint[] KeyItems = [2001361,2001700,2001701,2001702,2001362,2001703,2002113,2002114,2002115,2002116,2002628,
        2002629,2002630,2002631,2003090,2003091,2003092,2003093,2003509,2003510,2003511,2003512];
    private static readonly HuntBillItemState[] Domains = KeyItems.Select((item, i) => new HuntBillItemState((byte)i, item, "absent_confirmed")).ToArray();
    private static readonly DateTime Server0 = new(2026, 12, 16, 10, 42, 12, DateTimeKind.Utc);

    private static HuntBillItemSnapshot Sample(DateTime observed) =>
        new(Guid.NewGuid().ToString("N"), observed, "2026.11.25.0000.0000", "0.0.129.6", "7.57.0.9480", Domains);

    internal sealed record LaneRun(int Sends, int Distinct, double MinAgeAtSite, double MaxAgeAtSite);

    // The lane for `minutes`: a read every 3 s and 100 ms ticks on the plugin's clock, presence every 15 s, Site answers in 50 ms.
    private static LaneRun Lane(double ahead, double minutes = 10) {
        long ms = 0;
        var clock = new GillionsClock(() => TimeSpan.FromMilliseconds(ms), () => Server0.AddMilliseconds(ms).AddSeconds(ahead));
        var split = new HuntSplitUpload();
        var revision = new HuntUploadRevision(1, 1, 1);
        HuntBillItemSnapshot? latest = null;
        var sent = new List<DateTime>();
        double minAge = double.MaxValue, maxAge = double.MinValue;
        for (; ms <= (long)(minutes * 60_000); ms += 100) {
            var server = Server0.AddMilliseconds(ms);
            if (ms % 15_000 == 100) clock.Observe(SiteTime.FromDate(new(server.Ticks - server.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero)),
                clock.Elapsed - TimeSpan.FromMilliseconds(50), clock.Elapsed);
            if (!clock.Settled) continue; // ContactReady
            var now = clock.UtcNow;
            if (latest is null || ms % 3000 == 0) latest = Sample(now);
            if (split.Prepare(revision, latest, now, ms, () => []) is not { } preparation) continue;
            sent.Add(preparation.Key.ObservedAtUtc);
            var atSite = (server.AddMilliseconds(50) - preparation.Key.ObservedAtUtc).TotalSeconds; // Site's age of the sample
            minAge = Math.Min(minAge, atSite); maxAge = Math.Max(maxAge, atSite);
            split.Acknowledge(preparation, ms);
        }
        return new(sent.Count, sent.Distinct().Count(), minAge, maxAge);
    }

    internal static void Run(Action<bool, string> check) {
        // HH1: 2, 5 and 60 s and 10 minutes, ahead and behind: the same uploads as a right clock.
        var right = Lane(0);
        foreach (var ahead in new[] { 0.0, 2, -2, 3.58, 5, -5, 60, -60, 600, -600 }) {
            var run = Lane(ahead);
            check(run.Sends >= 30 && run.Sends == right.Sends, $"HH1 ahead {ahead}: {run.Sends} Hunt uploads in 10 minutes, a right clock {right.Sends}");
            check(run.Distinct == run.Sends, $"HH1 ahead {ahead}: a sample was sent twice ({run.Sends} sends, {run.Distinct} samples)");
            check(run.MinAgeAtSite >= 0, $"HH1 ahead {ahead}: a sample reached Site from its future ({run.MinAgeAtSite:F2} s)");
            check(run.MaxAgeAtSite < 15 - 2, $"HH1 ahead {ahead}: a sample was sent stale ({run.MaxAgeAtSite:F2} s old)");
        }

        // HH3: a prepared sample that ages past UploadFresh (13 s) before it can go is dropped, never sent stale.
        var split = new HuntSplitUpload();
        var revision = new HuntUploadRevision(1, 1, 1);
        var first = Server0;
        check(split.Prepare(revision, Sample(first), first, 0, () => []) is not null, "HH3: the first preparation");
        var late = first.AddSeconds(14);
        var released = split.Prepare(revision, Sample(late.AddSeconds(-1)), late, 14_000, () => []);
        check(released is not null && released.Key.ObservedAtUtc != first, "HH3: the 14 s old pinned sample was sent stale instead of dropped");

        // HH4: while fresh, the prepared sample is the one sent (the same body and nonce), not the newest read.
        split = new HuntSplitUpload();
        var kept = split.Prepare(revision, Sample(first), first, 0, () => [])!;
        var again = split.Prepare(revision, Sample(first.AddSeconds(3)), first.AddSeconds(4), 4_000, () => []);
        check(ReferenceEquals(kept, again), $"HH4: {again?.Key.ObservedAtUtc:O} was sent, not the prepared sample");
    }
}
