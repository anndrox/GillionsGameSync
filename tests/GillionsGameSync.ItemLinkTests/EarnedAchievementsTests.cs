using System.Linq;
using System.Text;
using GillionsGameSync;

internal static class EarnedAchievementsTests {
    internal static int Run() {
        var passed = 0;
        void check(bool ok, string name) { if (!ok) throw new Exception("Earned achievements: " + name); passed++; }

        // What Gillions offers.
        check(EarnedAchievementsPolicy.SiteAccepts("{\"ok\":true,\"achievementsAddedContract\":\"achievements_added_v1\"}"), "a site that names the contract");
        foreach (var answer in new[] { "{\"ok\":true}", "{\"achievementsAddedContract\":\"achievements_added_v2\"}", "{\"achievementsAddedContract\":1}",
                     "{\"syncStatusContract\":\"achievements_added_v1\"}", "[]", "", "not json" })
            check(!EarnedAchievementsPolicy.SiteAccepts(answer), "no contract: " + answer);

        // What is kept, sent and taken off.
        List<uint> kept = [];
        check(EarnedAchievementsPolicy.Keep(kept, 1234) && EarnedAchievementsPolicy.Keep(kept, 1235) && !EarnedAchievementsPolicy.Keep(kept, 1234)
            && !EarnedAchievementsPolicy.Keep(kept, 0) && !EarnedAchievementsPolicy.Keep(kept, uint.MaxValue) && kept.SequenceEqual([1234u, 1235u]), "each id once");
        check(Encoding.UTF8.GetString(EarnedAchievementsPolicy.Payload("Test Name", "Omega", [.. kept]))
            == "{\"character\":{\"name\":\"Test Name\",\"world\":\"Omega\"},\"contract\":\"achievements_added_v1\",\"ids\":[1234,1235]}", "exactly the agreed shape");
        uint[] sending = [.. kept];
        EarnedAchievementsPolicy.Keep(kept, 77); // earned while the request is on its way
        check(EarnedAchievementsPolicy.Acknowledge(kept, sending) == 2 && kept.SequenceEqual([77u]), "one earned meanwhile stays");
        foreach (var bad in new uint[][] { [], [0], [5, 5], [uint.MaxValue], [.. Enumerable.Range(1, 201).Select(id => (uint)id)] }) {
            var refused = false;
            try { EarnedAchievementsPolicy.Payload("Test Name", "Omega", bad); } catch (InvalidOperationException) { refused = true; }
            check(refused, "never sent: " + bad.Length + " ids");
        }
        check(EarnedAchievementsPolicy.Payload("Test Name", "Omega", [.. Enumerable.Range(1, 200).Select(id => (uint)id)]).Length > 0, "200 in one send");
        var full = Enumerable.Range(1, EarnedAchievementsPolicy.MaxKept).Select(id => (uint)id).ToList();
        check(!EarnedAchievementsPolicy.Keep(full, 20000) && full.Count == EarnedAchievementsPolicy.MaxKept, "never more than the limit");

        check(!new SectionNames().Site.Contains(EarnedAchievementsPolicy.Resource) && SyncSectionReport.Name(EarnedAchievementsPolicy.Resource) == "New achievements",
            "a name for the window, and never in the report Gillions would refuse");

        // When a send starts.
        var t = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        DateTime At(double seconds) => t.AddSeconds(seconds);
        var schedule = new EarnedAchievementSchedule();
        check(!schedule.Due(At(0), false), "nothing kept: nothing sent");
        schedule.Earned(At(0)); schedule.Earned(At(1.5));
        check(!schedule.Due(At(1.9), true) && schedule.Due(At(2), true) && !schedule.Due(At(3), false), "two earned together: one send, 2 s after the first");
        schedule.Retry(At(3), TimeSpan.FromSeconds(60), true);
        check(!schedule.Due(At(62), true) && schedule.Due(At(63), true), "a failed send waits its time");
        schedule.At(At(600)); schedule.Retry(At(64), TimeSpan.FromSeconds(2), true); schedule.Earned(At(65));
        check(!schedule.Due(At(599), true) && schedule.Due(At(600), true), "a refusal's wait is not cut short by a retry or a new achievement");
        check(new EarnedAchievementSchedule().Due(At(0), true), "kept from an earlier session: as soon as Gillions takes them");
        schedule.At(At(9000)); schedule.Earned(At(700)); schedule.Reset();
        check(schedule.Due(At(701), true), "another character does not inherit the wait");
        schedule.Earned(At(800)); // Gillions doesn't take them yet
        check(Enumerable.Range(0, 1000).All(i => !schedule.Due(At(800 + i), false)) && schedule.Due(At(1800), true), "an older Gillions: kept, never sent, then sent");
        return passed;
    }

    private sealed class SectionNames {
        internal readonly HashSet<string> Site = (HashSet<string>)typeof(SyncSectionReport).GetField("SiteStatusSections",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    }
}
