using System.Reflection;
using Dalamud.Configuration;
using Newtonsoft.Json.Linq;

// PC review 12-24 (r2), PP 12-24: an account is active again only after a plugin or PC restart, so the block and its record must survive
// Dalamud's real save and load of the real PluginConfiguration. A configuration 1.0.31.24 saved during a block has no record
// and loads as "was off". tests/GillionsGameSync.PairingTests runs the real block and unblock code across a restart.
internal static class BlockRecordRestartTests {
    internal static void Run(Assembly assembly, string directory) {
        Directory.CreateDirectory(directory);
        var type = assembly.GetType("GillionsGameSync.PluginConfiguration", true)!;
        var serialize = typeof(PluginConfigurations).GetMethod("SerializeConfig", BindingFlags.Static | BindingFlags.NonPublic)!;
        var storage = new PluginConfigurations(directory);
        var load = typeof(PluginConfigurations).GetMethod("LoadForType")!.MakeGenericMethod(type);
        var product = assembly.GetName().Name!;
        var path = storage.GetConfigFile(product).FullName;
        int checks = 0;
        void Check(bool ok, string message) { checks++; if (!ok) throw new Exception("Block record restart: " + message); }
        object Get(object value, string name) => type.GetProperty(name)!.GetValue(value)!;
        var record = type.GetProperty("SyncBlockedAutomaticWasOn");
        Check(record is not null && record.PropertyType == typeof(bool) && record.CanWrite && record.GetMethod!.IsPublic && record.SetMethod!.IsPublic,
            "SyncBlockedAutomaticWasOn is a public bool Dalamud saves");
        Check(!(bool)record!.GetValue(Activator.CreateInstance(type))!, "a new configuration has no record");
        foreach (var code in new[] { "TRIAL_EXPIRED", "ACCOUNT_DISABLED" })
            foreach (var wasOn in new[] { true, false }) {
                var value = Activator.CreateInstance(type)!;
                type.GetProperty("AutomaticSync")!.SetValue(value, false);
                type.GetProperty("SyncBlockedCode")!.SetValue(value, code);
                type.GetProperty("SyncBlockedMessage")!.SetValue(value, "Blocked.");
                record.SetValue(value, wasOn);
                File.WriteAllText(path, (string)serialize.Invoke(null, [value])!);
                var loaded = load.Invoke(storage, [product])!;
                Check(!(bool)Get(loaded, "AutomaticSync") && (string)Get(loaded, "SyncBlockedCode") == code && (string)Get(loaded, "SyncBlockedMessage") == "Blocked."
                    && (bool)Get(loaded, "SyncBlockedAutomaticWasOn") == wasOn, $"{code}, automatic sync {(wasOn ? "on" : "off")} before the block: saved and loaded unchanged");
                if (wasOn) {
                    var old = JObject.Parse(File.ReadAllText(path));
                    Check(old.Remove("SyncBlockedAutomaticWasOn"), "the saved file names the record");
                    File.WriteAllText(path, old.ToString());
                    var older = load.Invoke(storage, [product])!;
                    Check((string)Get(older, "SyncBlockedCode") == code && !(bool)Get(older, "AutomaticSync") && !(bool)Get(older, "SyncBlockedAutomaticWasOn"),
                        $"{code}: a block 1.0.31.24 saved without a record loads as off");
                }
            }
        File.Delete(path); // this run's own file
        Console.WriteLine($"Block record restart PASS ({product}): {checks} checks.");
    }
}
