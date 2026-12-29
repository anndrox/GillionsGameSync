#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_SPECIAL_CURRENCY_TESTS
using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// Forgejo #1847: the game keeps scrips, Bicolor Gemstones, society currencies and more outside the Currency container, in its
// own lists (CurrencyManager). The rules for those lists; no game types, so the test project compiles this file as it is.
// SpecialCurrencyLocal.cs reads the game.
internal readonly record struct SpecialCurrencyEntry(uint ItemId, long Count, long Max, bool Unlimited);

// Rows: today's rows first, then the new ones. ZeroIds: sent with 0. Area: the entries of the list for single areas (Bozja,
// Island Sanctuary), counted for the chat check only and never sent. LeftOut: entries of another category. LimitId: with the
// reason "limit", the item whose amount could not be right.
internal sealed record SpecialCurrencyRead(string State, string Reason, CurrencyRow[] Rows, uint[] SentIds, uint[] ZeroIds, int LeftOut, int Area, uint[] AreaHeldIds, uint LimitId = 0);

internal static class SpecialCurrencyPolicy {
    internal const string Source = "native_currency_manager";
    internal const string Read = "read", NotRead = "not_read";
    // The game's largest list has 113 entries today. A larger one is not the list we know.
    internal const int MaxEntries = 256;

    internal static SpecialCurrencyRead Unread(CurrencyRow[] currencies, string reason, uint limitId = 0) =>
        new(NotRead, reason, currencies, [], [], 0, 0, [], limitId);

    // lists: the scrips, then the other currencies. isCurrency: the item is in the game's Currency category.
    //  - An id that Currency already gave is not sent twice, and no amounts are ever added up.
    //  - "read" makes the Site replace every stored amount of these currencies, so it needs both lists complete. Otherwise none
    //    of them is sent: a list without an entry has not arrived, nothing but zeros may not have arrived, and an amount
    //    that is impossible or above its own limit means that this is not the list we know.
    //  - An id the game has no entry for is left out: not known, which is not 0. Items of another category are only counted.
    internal static SpecialCurrencyRead Build(CurrencyRow[] currencies, IReadOnlyList<SpecialCurrencyEntry[]> lists, SpecialCurrencyEntry[] area,
        Func<uint, bool> isCurrency) {
        var rows = new List<CurrencyRow>(currencies);
        var known = new HashSet<uint>(currencies.Select(row => row.ItemId));
        var sent = new List<uint>();
        var zero = new List<uint>();
        var leftOut = 0;
        var held = false;
        foreach (var list in lists) {
            var entries = 0;
            foreach (var entry in list) {
                if (entry.ItemId == 0 || !isCurrency(entry.ItemId)) { leftOut++; continue; }
                if (entry.Count is < 0 or > int.MaxValue || !entry.Unlimited && entry.Max > 0 && entry.Count > entry.Max) return Unread(currencies, "limit", entry.ItemId);
                entries++;
                held |= entry.Count > 0;
                if (!known.Add(entry.ItemId)) continue;
                rows.Add(new(entry.ItemId, (int)entry.Count, Source));
                sent.Add(entry.ItemId);
                if (entry.Count == 0) zero.Add(entry.ItemId);
            }
            if (entries == 0) return Unread(currencies, "missing");
        }
        return !held ? Unread(currencies, "empty")
            : new(Read, "ok", [.. rows], [.. sent], [.. zero], leftOut, area.Length, [.. area.Where(entry => entry.Count > 0).Select(entry => entry.ItemId)]);
    }
}
#endif
