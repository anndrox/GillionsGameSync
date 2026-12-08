#if GILLIONS_TEST_BUILD || GILLIONS_HUNT_ROUTE_TESTS
namespace GillionsGameSync;

// 0.0.127: the follower's own flag, told apart: placed, no point to place (a line says so), or the map did not open.
internal enum HuntFlagResult : byte { Placed, NoPoint, NotOpened }

// 0.0.127 (design v9.1 sections 2 and 7): what a player's click on a Hunt row leaves behind for the route follower.
// Framework thread only. Pure: the plugin feeds it the follower's keys, plans and the website's hunt_map commands.
// - ClickKey: after a follow click that changed the pin, the first website hunt_map built from a route plan (PlanRevision)
//   for that stop shows no second map: the click already flagged it. One command only; never a next candidate
//   (CandidateIndex > 0); cleared as soon as the followed target (Pinned ?? Current) is another key. No timer.
// - FlagWhenPlanned: a click on a skipped row pins a target that has no leg yet; the first plan applied after the click
//   flags it when its first leg is that target, or says it can't be routed when the plan leaves it out.
internal sealed class HuntRouteClickLatch {
    internal enum Planned : byte { None, Flag, CantRoute }
    internal string? ClickKey { get; private set; }
    internal string? FlagWhenPlanned { get; private set; }

    // A click that changed the pin arms the latch; re-clicking the pinned row (no new report goes out) never does.
    // Reviewer 1 D1: only when the click's own map opened (shown); a failed flag disarms, so the website's map still shows.
    internal void Arm(string key, bool shown) => ClickKey = shown ? key : null;

    internal void AwaitPlan(string key) => FlagWhenPlanned = key;

    // Every frame while Gillions follows, before anything else in FollowHuntRoute.
    internal void Follow(string? pinned, string? current) {
        if (ClickKey is not null && ClickKey != (pinned ?? current)) ClickKey = null;
        if (FlagWhenPlanned is not null && FlagWhenPlanned != pinned) FlagWhenPlanned = null;
    }

    // A website hunt_map: true when it is the one command the click stands for. It is taken (cleared) either way the
    // caller then presents it: an exact sighting is still shown, anything else shows no map.
    internal bool Take(long? planRevision, int candidateIndex, string? followedKey, bool commandIsFollowedStop) {
        if (planRevision is null || candidateIndex != 0 || ClickKey is null || ClickKey != followedKey || !commandIsFollowedStop) return false;
        ClickKey = null;
        return true;
    }

    // The first plan applied after a skipped-row click always clears the hook.
    internal Planned PlanApplied(string? firstLegKey, bool keyInPlan) {
        if (FlagWhenPlanned is not { } key) return Planned.None;
        FlagWhenPlanned = null;
        return firstLegKey == key ? Planned.Flag : keyInPlan ? Planned.None : Planned.CantRoute;
    }

    internal void Reset() => ClickKey = FlagWhenPlanned = null;
}

// 0.0.127.1 (owner 12-08: "It is not supposed to depend on the site"; PP ruling 12-08): the game owns its route's flags.
// Supersedes the 0.0.123 Site agreement on next-target flags (the website flagged a new target while in contact, and the
// arrival flag waited up to 15 s for the website's). Nothing here reads contact, the Site's switch or a website flag.
internal enum HuntFollowFlag : byte { None, NewTarget, Arrival }

internal static class HuntRouteOwnFlags {
    // The follower's own flag for the followed target: once when it becomes the target (at once at the nearest spawn point
    // when already on its map), then once on arrival. flaggedKey and arrivalKey are the follower's memory of what it did.
    internal static HuntFollowFlag Next(string current, bool arrived, ref string? flaggedKey, ref string? arrivalKey) {
        if (flaggedKey != current) {
            flaggedKey = current;
            if (!arrived) return HuntFollowFlag.NewTarget;
            arrivalKey = current;
            return HuntFollowFlag.Arrival;
        }
        if (!arrived || arrivalKey == current) return HuntFollowFlag.None;
        arrivalKey = current;
        return HuntFollowFlag.Arrival;
    }

    // While the game follows its route, a website hunt_map is not shown, so there is only ever one flag, the game's
    // (PP ruling 12-08 on Reviewer 1's F1: a plan flag, and the Site's own picker, which sends no PlanRevision and looks like a
    // website click on the wire). A live sighting (an exact point) is shown, as the better point, and so is a flag the Site
    // marks as an explicit click ("source":"click"). Until the Site sends that marker, a "Show in FFXIV" click is not shown
    // while following. Everything while the game does not follow is as before.
    internal static bool DropsWebsiteFlag(bool following, bool explicitClick, bool sighting) =>
        following && !explicitClick && !sighting;

    // "Following" for the drop above (Reviewer 1 F2; PP ruling 12-08): only while the game itself flags, that is automatic
    // flags are allowed (HuntRouteAutoFlags) and there is a pinned or current stop. Otherwise website flags show as before.
    internal static bool Following(bool autoFlags, string? pinned, string? current) =>
        autoFlags && (pinned ?? current) is not null;

    // The automatic Hunt maps consent is held (the last decision received counts after its 30 s lease) whenever contact is
    // lost, whether or not route reports are flowing; an answer from Gillions or a new pairing still ends it.
    internal static bool HeldConsent(bool contactLost, bool handBackLocal) => contactLost || handBackLocal;
}
#endif
