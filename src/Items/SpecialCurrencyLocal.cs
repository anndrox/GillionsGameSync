#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

// Forgejo #1847: reads the game's own currency lists (CurrencyManager). Read-only: field and list reads on the framework
// thread; no game function that takes an item is called and nothing is changed. Runs only on the exact runtimes the GC
// missions read admits; on any other runtime the lists are not touched, the currencies sent are the ones of the Currency
// container as before, and the upload says that the others were not read. Outside the native fingerprint sets: the rows go up
// through ordinary sync, which Gillions admits by exact client version.
internal static class SpecialCurrencyLocal {
    // The game's item category "Currency".
    internal const uint CurrencyCategory = 100;

    // Framework thread only. currencies: the rows of the Currency container, read just before. settled: this character's login
    // is over (EventSendSchedule's quiet time); before that the lists may still be arriving, or still be the last character's.
    internal static unsafe SpecialCurrencyRead Read(IDataManager data, CurrencyRow[] currencies, bool settled) {
        if (!data.GameData.Repositories.TryGetValue("ffxiv", out var game) || !SpecialCurrencyCompatibility.SupportsRuntime(game.Version))
            return SpecialCurrencyPolicy.Unread(currencies, "runtime");
        if (!settled) return SpecialCurrencyPolicy.Unread(currencies, "login");
        try {
            var manager = CurrencyManager.Instance();
            if (manager == null) return SpecialCurrencyPolicy.Unread(currencies, "none");
            // Every list's count is checked before any entry is read, so a shifted layout never walks a wrong-sized list.
            // An empty list is not walked: one the game has not set up yet has no first entry to start from.
            if (manager->SpecialItemBucket.LongCount is < 0 or > SpecialCurrencyPolicy.MaxEntries
                || manager->ItemBucket.LongCount is < 0 or > SpecialCurrencyPolicy.MaxEntries
                || manager->ContentItemBucket.LongCount is < 0 or > SpecialCurrencyPolicy.MaxEntries) return SpecialCurrencyPolicy.Unread(currencies, "count");
            var scrips = new List<SpecialCurrencyEntry>();
            var others = new List<SpecialCurrencyEntry>();
            var area = new List<SpecialCurrencyEntry>();
            if (manager->SpecialItemBucket.LongCount > 0) foreach (ref readonly var pair in manager->SpecialItemBucket) {
                if (scrips.Count >= SpecialCurrencyPolicy.MaxEntries) return SpecialCurrencyPolicy.Unread(currencies, "count");
                scrips.Add(new(pair.Item1, pair.Item2.Count, pair.Item2.MaxCount, false));
            }
            if (manager->ItemBucket.LongCount > 0) foreach (ref readonly var pair in manager->ItemBucket) {
                if (others.Count >= SpecialCurrencyPolicy.MaxEntries) return SpecialCurrencyPolicy.Unread(currencies, "count");
                others.Add(new(pair.Item1, pair.Item2.Count, pair.Item2.MaxCount, pair.Item2.IsUnlimited));
            }
            if (manager->ContentItemBucket.LongCount > 0) foreach (ref readonly var pair in manager->ContentItemBucket) {
                if (area.Count >= SpecialCurrencyPolicy.MaxEntries) return SpecialCurrencyPolicy.Unread(currencies, "count");
                area.Add(new(pair.Item1, pair.Item2.Count, pair.Item2.MaxCount, pair.Item2.IsUnlimited));
            }
            var items = data.GetExcelSheet<Item>();
            return SpecialCurrencyPolicy.Build(currencies, [[.. scrips], [.. others]], [.. area],
                id => items.GetRowOrDefault(id)?.ItemUICategory.RowId == CurrencyCategory);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            return SpecialCurrencyPolicy.Unread(currencies, "error");
        }
    }

    // The names for the chat check, in the game's language.
    internal static string[] Names(IDataManager data, IEnumerable<uint> ids) {
        var items = data.GetExcelSheet<Item>();
        return [.. ids.Select(id => items.GetRowOrDefault(id)?.Name.ExtractText() ?? "").Where(name => name.Length > 0)];
    }

    // Every item of the Currency category that has a name.
    internal static uint[] Known(IDataManager data) =>
        [.. data.GetExcelSheet<Item>().Where(row => row.ItemUICategory.RowId == CurrencyCategory && !row.Name.IsEmpty).Select(row => row.RowId)];
}

// The exact runtimes of the GC missions read (see GcMissionsCompatibility): the CurrencyManager source is byte-identical in
// ClientStructs 7.58.1.9524, 7.58.1.9564 and 7.58.1.9653. Not a NativeFamily: NativeCompatibility.cs is a core file of every
// fingerprint set the Site admits.
internal static class SpecialCurrencyCompatibility {
    internal static bool SupportsRuntime(string? game) => GcMissionsCompatibility.SupportsRuntime(game);
}
#endif
