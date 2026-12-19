#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD || GILLIONS_HUNT_ROUTE_TESTS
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
    // The follower's own flag for the followed target: at most once off its map (NewTarget) and once on its map (Arrival,
    // at the spawn area nearest you). 0.0.129.6: only when HuntFlagGate allows it; a target chosen while it doesn't waits,
    // and is flagged when it does (a page opens, or a zone change into its map). flaggedKey and arrivalKey are the
    // follower's memory of what it did; a click sets them too (FlagClickedTarget), so the follower never repeats it.
    internal static HuntFollowFlag Next(string current, bool onMap, bool allowed, ref string? flaggedKey, ref string? arrivalKey) {
        if (!allowed) return HuntFollowFlag.None;
        if (onMap) {
            if (arrivalKey == current) return HuntFollowFlag.None;
            arrivalKey = flaggedKey = current;
            return HuntFollowFlag.Arrival;
        }
        if (flaggedKey == current) return HuntFollowFlag.None;
        flaggedKey = current;
        return HuntFollowFlag.NewTarget;
    }

    // While the game follows its route, a website hunt_map is not shown, so there is only ever one flag, the game's
    // (PP ruling 12-08 on Reviewer 1's F1: a plan flag, and the Site's own picker, which sends no PlanRevision and looks like a
    // website click on the wire). A live sighting (an exact point) is shown, as the better point, and so is a flag the Site
    // marks as an explicit click ("source":"click"). Until the Site sends that marker, a "Show in FFXIV" click is not shown
    // while following. Everything while the game does not follow is as before.
    internal static bool DropsWebsiteFlag(bool following, bool explicitClick, bool sighting) =>
        following && !explicitClick && !sighting;

    // 0.0.129.6 (owner 12-16, PP ruling 12-19): a website flag the member did not click ("source":"click") is an automatic
    // flag: shown only when HuntFlagGate allows one (`allowed`: the target's zone, or a hunts page open). A live sighting
    // keeps its own rules (DropsUnaskedSighting).
    internal static bool DropsUnaskedWebsiteFlag(bool explicitClick, bool sighting, bool allowed) =>
        !explicitClick && !sighting && !allowed;

    // 0.0.129.6 (PP 12-19): a live sighting the member did not click is an automatic flag too: shown only while the automatic
    // Hunt maps permission (automaticHuntMaps, the Hunt awareness opt-in) allows one. Fail closed. A clicked sighting
    // ("source":"click") is shown; manual clicks still arrive with automatic OFF (PermissionAuthority.HuntReceiving).
    internal static bool DropsUnaskedSighting(bool explicitClick, bool sighting, bool automaticAllowed) =>
        sighting && !explicitClick && !automaticAllowed;

    // "Following" for the drop above (Reviewer 1 F2; PP ruling 12-08): only while the game itself flags, that is automatic
    // flags are allowed (HuntRouteAutoFlags) and there is a pinned or current stop. Otherwise website flags show as before.
    internal static bool Following(bool autoFlags, string? pinned, string? current) =>
        autoFlags && (pinned ?? current) is not null;

    // The automatic Hunt maps consent is held (the last decision received counts after its 30 s lease) whenever contact is
    // lost, whether or not route reports are flowing; an answer from Gillions or a new pairing still ends it.
    internal static bool HeldConsent(bool contactLost, bool handBackLocal) => contactLost || handBackLocal;
}

// 0.0.129.6 (owner 12-16: "The hunt marker map feature should only work when in the area of the mob or on the hunts page.";
// PP ruling 12-19, replacing the 0.0.128.1 owner latch). An automatic Hunt flag (the follower's own, or a website flag the
// member did not click) needs one of:
//  - a hunts page open: the Game Sync Hunts page, or the Hunt overlay the player turned on this session, drawn in the last
//    second (later also the Site's hunts page, by a presence field);
//  - the player on the target's map, once something happened since load or login: a zone change, a hunts page opening, a
//    click or Skip/Mark only/Restore in game, or a Site pin, skip or defer after the first presence (the member acting on
//    the site's hunts page). Kept from 12-09: load and login place nothing, even standing on the target's map.
// Otherwise the player's map is left alone: picking up bills, load, login and a new plan place nothing. Clicks flag
// anywhere. Local only: zone and Game Sync parts never need the Site.
// 0.0.129.6 (PP 12-19, option A): the last website flag dropped because it was not clicked and HuntFlagGate did not allow
// it (for example the next target after an automatic defer). It is flagged once, as soon as the gate allows its map (a
// zone change into it, or a hunts page opening), if it is still current. A newer command replaces it; a click, logout or
// reset clears it. T is the plugin's command with its response clock; the plugin checks it is still current.
internal sealed class HuntHeldWebsiteFlag<T> where T : class {
    private T? held;
    private uint mapId;
    internal bool Holding => held is not null;
    internal void Hold(T command, uint map) { held = command; mapId = map; }
    internal void Clear() { held = null; mapId = 0; }
    // The held command when `allowed` says its map may be flagged now, and it is then forgotten: at most one flag.
    internal T? Release(System.Func<uint, bool> allowed) {
        if (held is not { } command || !allowed(mapId)) return null;
        Clear();
        return command;
    }
}

internal sealed class HuntFlagGate {
    private uint seenMap;
    private bool siteSeen;
    // True from load or login until the first zone change, page opening, click or Site choice.
    internal bool Quiet { get; private set; } = true;

    // Every frame with the player's map (0 while between areas or logged out): a change after the first map seen is a
    // zone change.
    internal void Map(uint map) {
        if (map == 0) return;
        if (seenMap != 0 && map != seenMap) Quiet = false;
        seenMap = map;
    }

    // A hunts page drawn (opened), a click, Skip, Mark only or Restore.
    internal void Act() => Quiet = false;

    // Every presence that carried preferences, with what applying them changed. The first one after load or login only
    // brings back the saved /hunts state; a later change is the member acting on the site's hunts page. Returns true then.
    internal bool Site(RouteChange change) {
        bool acted = siteSeen && change != RouteChange.None;
        siteSeen = true;
        if (acted) Quiet = false;
        return acted;
    }

    internal bool Allows(bool onMap, bool pageOpen) => pageOpen || (onMap && !Quiet);

    // Load, login, logout or another character (ResetHuntRouteFollower), and plugin load (a new gate).
    internal void Reset() { seenMap = 0; siteSeen = false; Quiet = true; }
}
#endif
