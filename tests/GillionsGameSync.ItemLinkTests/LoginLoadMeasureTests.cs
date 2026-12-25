using System;
using System.Collections.Generic;
using System.Linq;
using GillionsGameSync;

// Testing 0.0.129.8 (PP 12-24 ruling): the login load measure only measures. These checks run its facts through the sequences the
// two readers used for the guard (the PC's cases F1-F5, A, B, A, a relog, a plugin load, the equal pair) and pin the fixed names.
// Nothing in the plugin reads these facts back: tests/login-load-wiring-test.py pins that the reads and sends are 1.0.31.25's.
internal static class LoginLoadMeasureTests {
    private const ulong A = 0x1111, B = 0x2222, K1 = 101, K2 = 202, K3 = 303;

    internal static void Run() {
        var failed = 0; var passed = 0;
        void Check(bool pass, string why) { if (pass) passed++; else { failed++; Console.WriteLine("FAIL login load measure: " + why); } }

        // Plugin loaded while logged in: no previous login seen, so "unknown"; an empty part is "empty".
        var m = new LoginLoadMeasure();
        m.Observe(A, false, K1);
        Check(m.Start == LoginStart.PluginLoad && m.AtStart == LoginLikeness.Unknown, "plugin load: start and unknown");
        m = new LoginLoadMeasure(); m.Observe(A, false, null);
        Check(m.Start == LoginStart.PluginLoad && m.AtStart == LoginLikeness.Empty, "plugin load: an empty part is empty");

        // Plugin started logged out: the first login has no previous login.
        m = new LoginLoadMeasure(); m.Observe(0, false, null); m.Observe(A, false, K1);
        Check(m.Start == LoginStart.First && m.AtStart == LoginLikeness.Unknown, "first login after a start logged out");

        // A switch: equal, different, empty; an empty part is never "equal" (PP 12-24).
        m = Login(A, K1); m.Observe(0, false, K1); m.Observe(B, false, K1);
        Check(m.Start == LoginStart.Switch && m.AtStart == LoginLikeness.Equal, "switch: the previous character's data is equal");
        m = Login(A, K1); m.Observe(0, false, null); m.Observe(B, false, K2);
        Check(m.Start == LoginStart.Switch && m.AtStart == LoginLikeness.Different, "switch: different data is different");
        m = Login(A, null); m.Observe(0, false, null); m.Observe(B, false, null);
        Check(m.AtStart == LoginLikeness.Empty, "both empty: empty, not equal");
        m = Login(A, null); m.Observe(B, false, K2);
        Check(m.AtStart == LoginLikeness.Different, "the previous character left nothing: different");
        m = Login(A, K1); m.Observe(B, false, null);
        Check(m.AtStart == LoginLikeness.Empty, "data, then nothing for the next character: empty");

        // The previous character's data is what it last had on screen; what arrives while logged out is not counted as its.
        m = Login(A, K1); m.Observe(0, false, K2); m.Observe(0, false, K3); m.Observe(B, false, K1);
        Check(m.AtStart == LoginLikeness.Equal, "logged-out frames do not change what A left");

        // A relog: the same character again.
        m = Login(A, K1); m.Observe(0, false, K1); m.Observe(A, false, K1);
        Check(m.Start == LoginStart.Relog && m.AtStart == LoginLikeness.Equal, "relog: start relog, equal");

        // The first change in a login, and after how many openings.
        m = Login(A, K1);
        Check(m.Observe(A, false, K2) && m.Changed && m.OpeningsBeforeChange == 0, "a change before any opening");
        Check(!m.Observe(A, false, K3), "only the first change of a login is reported");
        m = Login(A, K1); m.Observe(A, true, K1);
        Check(m.Observe(A, true, K2) && m.OpeningsBeforeChange == 1, "a change after the first opening");
        m = Login(A, K1); m.Observe(A, true, K1); m.Observe(A, false, K1); m.Observe(A, true, K1);
        Check(m.Observe(A, false, K2) && m.OpeningsBeforeChange == 2, "a change after a later opening");
        m = new LoginLoadMeasure(); m.Observe(0, false, null); m.Observe(A, true, K1);
        Check(m.Observe(A, true, K2) && m.OpeningsBeforeChange == 0, "a window open at the first frame is not an opening seen");
        m = Login(A, K1); m.Observe(A, false, K2); m.Observe(0, false, K2); m.Observe(B, false, K2);
        Check(!m.Changed && m.Observe(B, false, K3) && m.OpeningsBeforeChange == 0, "a new login starts the change count again");
        m = Login(A, null);
        Check(m.Observe(A, false, K1) && m.Now == LoginLikeness.Unknown, "data appearing is a change; no previous login: unknown");

        // The PC's cases and A, B, A, now as facts.
        // F2 relog of B after A: B's data, then the same again.
        m = Login(A, K1); m.Observe(0, false, null); m.Observe(B, false, K1); m.Observe(B, true, K1);
        Check(m.Observe(B, true, K2) && m.Now == LoginLikeness.Different && m.OpeningsBeforeChange == 1, "F2: B's own data arrives after B's opening");
        m.Observe(0, false, K2); m.Observe(B, false, K2);
        Check(m.Start == LoginStart.Relog && m.AtStart == LoginLikeness.Equal, "F2: B's relog finds B's data: equal");
        // F2 plugin reload on B with A's data in memory: unknown, and the change after the opening is measured.
        m = new LoginLoadMeasure(); m.Observe(B, false, K1); m.Observe(B, true, K1);
        Check(m.AtStart == LoginLikeness.Unknown && m.Observe(B, true, K2) && m.OpeningsBeforeChange == 1 && m.Now == LoginLikeness.Unknown,
            "F2 reload: unknown at the start, change after the first opening");
        // F4 data arriving while logged out, then B.
        m = Login(A, null); m.Observe(0, false, K1); m.Observe(B, false, K1);
        Check(m.AtStart == LoginLikeness.Different, "F4: data that arrived logged out is not A's last state");
        // F5 A, B, A: A finds B's data, then its own.
        m = Login(A, K1); m.Observe(0, false, K1); m.Observe(B, false, K1); m.Observe(B, true, K1); m.Observe(B, true, K2);
        m.Observe(0, false, K2); m.Observe(A, false, K2);
        Check(m.Start == LoginStart.Switch && m.AtStart == LoginLikeness.Equal, "A, B, A: A finds B's data, equal to B's");
        m.Observe(A, true, K2);
        Check(m.Observe(A, true, K1) && m.Now == LoginLikeness.Different && m.OpeningsBeforeChange == 1, "A, B, A: A's own data after A's opening");
        // The equal pair: a tab finished (or not started) on both stays equal and never changes.
        m = Login(A, K3); m.Observe(0, false, K3); m.Observe(B, false, K3); m.Observe(B, true, K3); m.Observe(B, false, K3);
        Check(m.AtStart == LoginLikeness.Equal && !m.Changed && m.Now == LoginLikeness.Equal, "equal pair: equal, unchanged, after an opening");

        // The fixed names: one start word on, one likeness word on per part, every name in the journal's list, none twice.
        var names = NativeLoginLoads.Names().ToArray();
        Check(names.Length == names.Distinct().Count() && names.Length == 4 + 3 + 8 * 9, $"{names.Length} distinct names");
        Check(names.All(Journal.LoginFlagNames.Contains) && Journal.LoginFlagNames.Count == 15 + names.Length, "Journal.LoginFlagNames is the 15 loaded flags and the measure's names");
        Check(names.All(name => name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')), "names are lower-case words only");
        var start = NativeLoginLoads.StartFlags();
        Check(start.Count(f => f.Name.StartsWith("login_", StringComparison.Ordinal) && f.On) <= 1, "at most one login start word on");
        foreach (var part in new[] { "plates", "fate_tab1", "fate_tab2", "fate_tab3", "saddlebag1", "saddlebag2", "premiumsaddlebag1", "premiumsaddlebag2" })
            Check(start.Count(f => f.Name.StartsWith(part + "_start_", StringComparison.Ordinal) && f.On) == 1, part + ": one start word on");

        // The tabs of one window: which changed in the same frame, after how many openings, and every tab's state now.
        var tabs = new[] { Login(A, K1), Login(A, K1), Login(A, K1) };
        foreach (var tab in tabs) { tab.Observe(0, false, K1); tab.Observe(B, false, K1); tab.Observe(B, true, K1); }
        var changed = new[] { tabs[0].Observe(B, true, K2), tabs[1].Observe(B, true, K3), tabs[2].Observe(B, true, K1) };
        var flags = NativeLoginLoads.ChangeFlags(NativeLoginLoads.FateTabNames, tabs, changed).ToDictionary(f => f.Name, f => f.On);
        Check(flags["fate_tab1_changed"] && flags["fate_tab2_changed"] && !flags["fate_tab3_changed"], "tabs 1 and 2 changed together, tab 3 not");
        Check(flags["change_after_first_opening"] && !flags["change_before_opening"] && !flags["change_after_later_opening"], "after the first opening");
        Check(flags["login_switch"] && flags["fate_tab1_now_different"] && flags["fate_tab3_now_equal"], "switch; tab 1 different now, tab 3 still equal");
        Check(flags.Keys.All(Journal.LoginFlagNames.Contains), "change names are in the journal's list");
        var later = new[] { Login(A, K1) }; later[0].Observe(A, true, K1); later[0].Observe(A, false, K1); later[0].Observe(A, true, K1);
        var plates = NativeLoginLoads.ChangeFlags(["plates"], later, [later[0].Observe(A, true, K2)]).ToDictionary(f => f.Name, f => f.On);
        Check(plates["change_after_later_opening"] && plates["plates_changed"], "plates: after a later opening");

        Console.WriteLine($"Login load measure: {passed} checks passed, {failed} failed.");
        if (failed > 0) throw new Exception($"Login load measure: {failed} checks failed");
    }

    private static LoginLoadMeasure Login(ulong character, ulong? key) {
        var m = new LoginLoadMeasure();
        m.Observe(0, false, null);
        m.Observe(character, false, key);
        return m;
    }
}
