using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

// #1967: every time in the saved settings of the built plugin, found by its type and not from a list: each one is either moved by
// RepairTimes as a time of ours, or named here as a time of the game's server, which never moves.
internal static class ConfigurationClockPackagedTests {
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
    // The game's server gives these: when a venture began and ends, and when a timer starts again.
    private static readonly string[] Game = ["BeginAt.Value", "CompleteAtUtc", "NextAtUtc"];

    internal static void Run(Assembly assembly, bool testing) {
        static void Check(bool condition, string failure) { if (!condition) throw new Exception("Kept times: " + failure); }
        Type TypeOf(string name) => assembly.GetType("GillionsGameSync." + name, true)!;
        var (configType, changeType) = (TypeOf("PluginConfiguration"), TypeOf("ClockChange"));
        var repair = configType.GetMethod("RepairTimes", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var now = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        SortedDictionary<string, DateTime> After(DateTime kept, TimeSpan step, bool first, out SortedDictionary<string, DateTime> before) {
            var config = Fill(configType, kept, assembly, 0)!;
            before = new(StringComparer.Ordinal); Collect(config, "", before, assembly, []);
            repair.Invoke(config, [Activator.CreateInstance(changeType, first, now - step - TimeSpan.FromSeconds(30), step, step < TimeSpan.Zero), now]);
            var after = new SortedDictionary<string, DateTime>(StringComparer.Ordinal); Collect(config, "", after, assembly, []);
            return after;
        }
        static bool OfGame(string path) => Game.Any(path.EndsWith);

        foreach (var seconds in new[] { -600, -60, -5, -2, 2, 5, 60, 600 }) {
            var step = TimeSpan.FromSeconds(seconds); // what the answer moves the clock by: -600 for a PC 10 minutes ahead
            var early = now - step - TimeSpan.FromSeconds(10); // recorded 10 s before the answer, by the clock of then
            var after = After(early, step, true, out var before);
            Check(before.Count >= (testing ? 36 : 35) && before.Values.All(value => value == early), $"the filled settings hold {before.Count} times:\n{string.Join('\n', before.Keys)}");
            Check(before.Keys.Any(OfGame), "no time of the game's server was found");
            foreach (var (path, value) in after)
                Check(value == (OfGame(path) ? early : now.AddSeconds(-10)), $"{path} became {value:O} at {seconds} s; a new time needs a place in RepairTimes, or its name here");
            // Older than this session: never moved, so an old read never looks new.
            var old = now.AddDays(-3);
            foreach (var (path, value) in After(old, step, true, out _)) Check(value == old, $"{path}: a three day old time became {value:O} at {seconds} s");
            // From Gillions' future, kept by an older version on a fast PC: now, also when the clock was settled.
            foreach (var first in new[] { true, false })
                foreach (var (path, value) in After(now.AddDays(1), step, first, out _))
                    Check(value == (OfGame(path) ? now.AddDays(1) : now), $"{path}: a time from the future became {value:O}");
        }
        // Empty settings, and settings with nothing in any list.
        repair.Invoke(Activator.CreateInstance(configType), [Activator.CreateInstance(changeType, true, now, TimeSpan.FromSeconds(5), false), now]);
        Console.WriteLine($"Kept times ({(testing ? "Testing" : "Stable")}): every one is moved with the clock, or belongs to the game.");
    }

    private static object? Fill(Type type, DateTime time, Assembly own, int depth) {
        if (depth > 12) throw new Exception("Kept times: settings that hold themselves: " + type);
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(DateTime)) return time;
        if (type == typeof(string)) return "1";
        if (type.IsArray) { var array = Array.CreateInstance(type.GetElementType()!, 1); array.SetValue(Fill(type.GetElementType()!, time, own, depth + 1), 0); return array; }
        if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type)) {
            var of = type.GetGenericArguments();
            if (of.Length == 2) {
                var map = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(of))!;
                map.Add(Fill(of[0], time, own, depth + 1)!, Fill(of[1], time, own, depth + 1)); return map;
            }
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(of))!; list.Add(Fill(of[0], time, own, depth + 1));
            return type.IsAssignableFrom(list.GetType()) ? list : Activator.CreateInstance(type, list);
        }
        if (type.Assembly != own || type.IsEnum) return type.IsValueType ? Activator.CreateInstance(type) : null;
        var item = RuntimeHelpers.GetUninitializedObject(type);
        for (var at = type; at is not null && at.Assembly == own; at = at.BaseType)
            foreach (var field in at.GetFields(Fields)) field.SetValue(item, Fill(field.FieldType, time, own, depth + 1));
        return item;
    }

    private static void Collect(object? item, string path, IDictionary<string, DateTime> found, Assembly own, HashSet<object> seen) {
        if (item is DateTime time) { found.Add(path, time); return; }
        if (item is null or string || item.GetType() is { IsPrimitive: true }) return;
        if (item is IDictionary map) { foreach (DictionaryEntry entry in map) Collect(entry.Value, path + "[]", found, own, seen); return; }
        if (item is IEnumerable rows) { foreach (var row in rows) Collect(row, path + "[]", found, own, seen); return; }
        if (item.GetType().Assembly != own || item.GetType().IsEnum) return;
        for (var at = item.GetType(); at is not null && at.Assembly == own; at = at.BaseType)
            foreach (var field in at.GetFields(Fields))
                Collect(field.GetValue(item), (path.Length == 0 ? "" : path + ".") + (field.Name.StartsWith('<') ? field.Name[1..field.Name.IndexOf('>')] : field.Name), found, own, seen);
    }
}
