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
#endif
