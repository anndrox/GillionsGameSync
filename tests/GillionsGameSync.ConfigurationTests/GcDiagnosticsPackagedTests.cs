using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Plugin.Services;

// Stable 1.0.31.22 (Reviewer 1, PP 12-12): the GC missions window and Timers-values traces are diagnostics.
// Stable writes neither (no Dalamud log line, no diagnostic line, no journal entry) unless diagnostic recording
// is on; Testing always records. Recording on in Stable must write both, so the gate is not simply closed.
// Recording on: 4 log calls (RecordDiagnostic logs its own "[Gillions diagnostics]" line, then each report its line)
// and 2 diagnostic lines (R1 12-12).
internal static class GcDiagnosticsPackagedTests {
    internal static void Run(Assembly assembly, bool testingProduct) {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var pluginType = assembly.GetType("GillionsGameSync.Plugin", true)!;
        var addon = pluginType.GetMethod("ReportGcAddon", instance)!;
        var values = pluginType.GetMethod("ReportGcValues", instance)!;
        var count = 0;
        void Check(bool value, string name) { count++; if (!value) throw new Exception("Packaged GC diagnostics: " + name); }

        (int logCalls, int lines) Report(bool recording) {
            var plugin = RuntimeHelpers.GetUninitializedObject(pluginType);
            var log = DispatchProxy.Create<IPluginLog, CollectibleServiceProxy>();
            ((CollectibleServiceProxy)(object)log).Handler = (_, _) => null;
            var diagnostics = new List<string>();
            pluginType.GetField("log", instance)!.SetValue(plugin, log);
            pluginType.GetField("diagnostics", instance)!.SetValue(plugin, diagnostics);
            pluginType.GetField("diagnosticsLock", instance)!.SetValue(plugin, new object());
            pluginType.GetField("diagnosticRecordingUntilUtc", instance)!
                .SetValue(plugin, recording ? DateTime.MaxValue : DateTime.MinValue);
            addon.Invoke(plugin, ["GrandCompanySupplyList", "setup"]);
            values.Invoke(plugin, [2, new[] { "n:1", "i:5111" }]);
            return (((CollectibleServiceProxy)(object)log).Calls, diagnostics.Count);
        }

        var byDefault = Report(recording: false);
        if (testingProduct)
            Check(byDefault == (4, 2), "Testing logs and records both GC traces");
        else
            Check(byDefault == (0, 0), "Stable writes neither GC trace while diagnostic recording is off");
        Check(Report(recording: true) == (4, 2), "both GC traces are written while diagnostic recording is on");
        Console.WriteLine($"GC diagnostics packaged tests passed: {count}.");
    }
}
