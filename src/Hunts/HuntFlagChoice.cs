namespace GillionsGameSync;

// 0.0.127.1 (owner 12-08: a bill row's flag must put a flag on the map): which point a Hunts row click flags
// (FlagHuntTarget). Pure, so the tests link it. The first source that exists:
// - while Gillions follows: a live sighting (an exact point, read on this PC or from chat), the linked FATE while it is up,
//   the route leg's own point, the website's usual-area point, then the target's own spawn point;
// - otherwise: the website's current point (any kind), the linked FATE while it is up, the route leg's own point, then the
//   target's own spawn point.
// The spawn point (HuntBillSpawn; Testing only) is always last, so it never replaces a point the website or the game holds.
internal enum HuntFlagSource : byte { None, Website, Fate, Leg, Spawn }

internal static class HuntFlagChoice {
    internal static HuntFlagSource Choose(bool following, bool website, bool websiteExact, bool fate, bool leg, bool spawn) {
        if (following && website && websiteExact) return HuntFlagSource.Website;
        if (!following && website) return HuntFlagSource.Website;
        if (fate) return HuntFlagSource.Fate;
        if (leg) return HuntFlagSource.Leg;
        if (website) return HuntFlagSource.Website;
        return spawn ? HuntFlagSource.Spawn : HuntFlagSource.None;
    }
}
