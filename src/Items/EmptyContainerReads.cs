using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// Forgejo #1781: after a login the game marks its item containers as loaded before their contents have arrived. The saddlebag's
// arrive only when the player opens it, a retainer's when the player calls that retainer. "Loaded" alone is therefore no proof
// that an empty container is empty. A container with items counts as read, as before; an empty one counts only by the rules here.
// Until then it is "not loaded": the last known contents stay. Managed only (no native read), so outside every fingerprint set.
internal enum ContainerState : byte { NotLoaded, Empty, Items }

// The four saddlebag pages of the character on screen, observed every frame on the framework thread. A page counts as empty
// once it has been loaded and empty for a second without a break, either with the saddlebag window open all that time or since
// its last items left it while the window was open. The game unloads the pages again within a session, so this holds only until
// the page is unloaded or has items. The caller passes every page as not loaded during a loading screen.
internal sealed class SaddlebagEmptyReads {
    internal const long SettleMilliseconds = 1000;
    // Closing the window and the page's last change may come in either order.
    internal const long JustShownMilliseconds = 3000;
    private struct Page { internal bool HadItems, TakenOut, Counts, Counting; internal long Since; }
    private readonly Page[] pages = new Page[InventoryObservationPolicy.CarriedLocations.Length];
    private ulong contentId;
    private long shownAt = -1;

    // The states in the order of InventoryObservationPolicy.CarriedLocations. True when an empty page starts to count: worth one
    // ordinary inventory read and upload, because the game reports no item change for it, or reported it before the page counted.
    internal bool Observe(ulong currentContentId, bool windowShown, ReadOnlySpan<ContainerState> states, long nowMilliseconds) {
        if (currentContentId != contentId) { Array.Clear(pages); shownAt = -1; contentId = currentContentId; }
        if (contentId == 0) return false;
        if (windowShown) shownAt = nowMilliseconds;
        var justShown = shownAt >= 0 && nowMilliseconds - shownAt <= JustShownMilliseconds;
        var found = false;
        for (var index = 0; index < pages.Length; index++) {
            ref var page = ref pages[index];
            var state = index < states.Length ? states[index] : ContainerState.NotLoaded;
            if (state == ContainerState.NotLoaded) { page = default; continue; }
            if (state == ContainerState.Items) { page = new Page { HadItems = true }; continue; }
            if (page.Counts) continue;
            if (page.HadItems) { page.HadItems = false; page.TakenOut = justShown; }
            if (!windowShown && !page.TakenOut) { page.Counting = false; continue; }
            if (!page.Counting) { page.Counting = true; page.Since = nowMilliseconds; }
            if (nowMilliseconds - page.Since < SettleMilliseconds) continue;
            page.Counts = found = true;
        }
        return found;
    }

    internal bool EmptyCounts(ulong currentContentId, string location) {
        var index = Array.IndexOf(InventoryObservationPolicy.CarriedLocations, location);
        return index >= 0 && currentContentId != 0 && currentContentId == contentId && pages[index].Counts;
    }

    // Between the native read and InventoryObservationPolicy.Assemble: an empty saddlebag page that doesn't count is not loaded,
    // so Assemble sends the kept copy and doesn't replace it.
    internal List<ContainerRead> Apply(IEnumerable<ContainerRead> reads, ulong currentContentId) =>
        [.. reads.Select(read => read.Loaded && read.Items.Length == 0
            && InventoryObservationPolicy.CarriedLocations.Contains(read.Location, StringComparer.Ordinal)
            && !EmptyCounts(currentContentId, read.Location) ? read with { Loaded = false } : read)];
}

// Empty copies kept before #1781 may come from a page that hadn't arrived. They are dropped once per character, with their read
// times: the page then counts as never read until the saddlebag is opened. An older version drops the mark when it saves.
internal static class KeptSaddlebagPolicy {
    internal static bool DropUnprovenEmpties(IDictionary<string, InventoryContainerObservation> kept, IDictionary<string, DateTime> readTimes) {
        var unproven = kept.Where(entry => entry.Value?.Items is not { Count: > 0 }).Select(entry => entry.Key).ToArray();
        foreach (var location in unproven) { kept.Remove(location); readTimes.Remove(location); }
        return unproven.Length > 0;
    }
}

[Flags]
internal enum RetainerPart : byte { Bags = 1, Listings = 2, Gear = 4, Gil = 8 }

// The active retainer's parts. The game's own retainer list says whether a part holds anything. An empty read that contradicts
// it counts only when the same part was seen filled since this retainer became active (the player has just emptied it).
internal sealed class RetainerEmptyReads {
    private string retainerId = "";
    private RetainerPart seen;

    // The stably active retainer, or null: every change starts over.
    internal void Bind(string? activeRetainerId) {
        var current = activeRetainerId ?? "";
        if (current == retainerId) return;
        retainerId = current;
        seen = 0;
    }

    // Whether an entirely empty read of the pages and crystals may be one that hasn't arrived. Nothing says that the list's item
    // count includes crystals, so without a counted item the retainer's worn gear has to be there: a retainer with a class wears
    // some, and its items come with it.
    internal static bool BagsMayBeFilled(int listItemCount, bool hasClass, bool gearArrived) => listItemCount > 0 || hasClass && !gearArrived;

    internal bool Counts(string activeRetainerId, RetainerPart part, bool empty, bool listSaysFilled) {
        Bind(activeRetainerId);
        if (!empty) { seen |= part; return true; }
        return !listSaysFilled || (seen & part) != 0;
    }
}
