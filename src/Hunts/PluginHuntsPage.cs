using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Dalamud.Bindings.ImGui;

namespace GillionsGameSync;

// 0.0.127 (design v9.1 section 3.1): the Hunts page of the Gillions window. One Targets list replaces "Hunt bill targets"
// and "Suggested route": route order under zone headings while a current route plan exists (TEST), else bill order under
// bill labels. Rows use the overlay's row style and guards (HuntRow, the freeze, the repeat-click rule). Every click is
// queued (QueueUiAction); the draw never opens the map.
internal sealed record HuntPageRow(string Id, string Group, string GroupTip, bool GroupIsZone, int Number, string Name, string Zone,
    uint TargetId, uint MapId, uint FateId, int Current, int Required, string Bills, string Fare, string FareTip, bool NoSpawns,
    bool Followed, bool Clickable);

public sealed partial class Plugin {
    private readonly HuntRowHold<HuntPageRow> pageHold = new(row => row.Id);
    private (Vector2 Min, Vector2 Max) huntListRect;
    private bool pageMenuOpen;
    private const string NoBillsLine = "No Hunt bills yet. Take daily or weekly bills from a Hunt board and they'll show here.";

    private void DrawHuntsPage() {
        // The Hunts tab's side effects, now the Hunts page's: the bill/route/FATE reads run while it is drawn.
        Volatile.Write(ref huntTabRequestedUntil, Environment.TickCount64 + 1000);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        RequestWatchedFateMarkers();
#endif
        fateLocal.RequestHunts();
        var view = huntTab;
        var fates = fateLocal.Hunts;
        long tick = Environment.TickCount64;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // 0.0.129.6 (owner 12-16): Hunt uploads waiting for the PC clock, first and full strength.
        if (HuntClockText() is { } clockNotice) {
            ImGui.PushStyleColor(ImGuiCol.Text, UiAmber);
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(clockNotice.Short);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) Tooltip(clockNotice.Full);
            if (DimLink("PC clock help", external: true)) Dalamud.Utility.Util.OpenLink(HuntClockNotice.HelpUrl); // Site's public page (PP 12-19)
        }
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (HuntRouteNotice() is { } notice) {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(UiAmber.X, UiAmber.Y, UiAmber.Z, .8f));
            Label(notice.Short);
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) Tooltip(notice.Full);
        }
#endif
        if (view.Location.Length > 0 && view.Location != LocationUploadPresentation.Sent) DimLine(view.Location);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 2 * UiScale));
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, new Vector4(.28f, .41f, .55f, 1));
        try {
            DrawHuntTargets(view, fates, tick);
            DrawBRankMarks(view.Marks);
            DrawFatesHere(fates, tick);
        } finally {
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
        }
    }

    private static string BillLabel(HuntTabBillRow row, bool comma = false) =>
        row.Weekly ? "Weekly bill" : comma ? $"Daily bill, Tier {row.Tier}" : $"Daily bill · Tier {row.Tier}";

    private void DrawHuntTargets(HuntsTabView view, HuntsFates fates, long tick) {
        float s = UiScale;
        long now = tick;
        var bills = view.Bills;
        bool known = tick < bills.ExpiresAt && !bills.EmptyConfirmed && bills.Rows.Length > 0;
        var open = known ? bills.Rows.Where(row => !row.Target.Complete).ToArray() : [];
        var done = known ? bills.Rows.Where(row => row.Target.Complete).GroupBy(row => (row.TargetId, row.MapId, row.TargetId == 0 ? row.Target.Key : ""))
            .Select(group => group.First()).Where(row => !open.Any(other => other.TargetId != 0 && other.TargetId == row.TargetId && other.MapId == row.MapId)).ToArray() : [];
        HuntTabBillRow[] fateLeftOut = [];
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // #1479: "Skip FATE targets" leaves targets that only appear in a FATE out of both lists and the count; one dim line names them.
        // After "done", so a target done on one bill and still open (FATE-linked) on another is not listed as done.
        (open, fateLeftOut) = HuntFateSkip.Split(open, row => row.TargetId, row => row.FateId, configuration.SkipHuntFateTargets);
#endif
        int left = open.GroupBy(row => (row.TargetId, row.MapId, row.TargetId == 0 ? row.Target.Key : "")).Count();
        bool routeView = false, following = false;
        string summary = known ? $"{left} left" : "", tip = "";
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        var plan = huntRoutePlan;
        following = HuntRouteActive;
        routeView = known && plan.Legs.Length > 0 && HuntRoutePlanCurrent;
        if (routeView) {
            summary = $"{left} left · ~{plan.Gil:N0} gil in teleports · ~{Math.Max(1, (int)Math.Ceiling(plan.Seconds / 60))} min";
            tip = (plan.UnknownFares > 0 ? $"And {plan.UnknownFares} unpriced. " : "") + "Prices with ~ are estimates; prices from your Teleport list replace them.";
        }
#endif
        Section("Targets", summary, tooltip: tip);
        DrawHuntOverlayButton();
        if (!known || open.Length == 0 && done.Length == 0 && fateLeftOut.Length == 0) { DimLine(NoBillsLine); return; }

        var live = new List<HuntPageRow>();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (routeView) {
            string? followed = HuntRouteGold ? huntRouteFollower.Pinned ?? huntRouteFollower.Current : null;
            int number = 0;
            foreach (var leg in plan.Legs) {
                number++;
                var stop = leg.Stop;
                var rows = open.Where(row => row.TargetId == stop.TargetId && row.MapId == stop.MapId).ToArray();
                if (rows.Length == 0) continue;
                var most = rows.OrderByDescending(row => row.Target.Remaining).First();
                string billText = rows.Length == 1 ? BillLabel(rows[0], comma: true)
                    : string.Join(", ", rows.Select(row => $"{BillLabel(row, comma: true)}: {row.Target.Current}/{row.Target.Required}"));
                // The heading is the stop's own zone and, from the run's first row, its fare line; never a planner region group.
                live.Add(new(stop.Key, stop.Zone, HuntRouteFareTip(leg), true, number, stop.Name, stop.Zone, stop.TargetId, stop.MapId,
                    rows[0].FateId, most.Target.Current, most.Target.Required, billText, HuntRouteFareText(leg), HuntRouteFareTip(leg),
                    stop.Points.Length == 0, stop.Key == followed, true));
            }
        } else
#endif
        {
            var point = view.Point;
            foreach (var group in open.GroupBy(row => (row.Weekly, row.BillId, row.OrderId, row.Tier))
                .OrderBy(group => group.Key.Weekly).ThenBy(group => group.Key.BillId)) {
                foreach (var row in group) {
                    bool fateUp = row.FateId != 0 && fates.Map == row.MapId && Array.Find(fates.Rows, fate => fate.Id == row.FateId) is { Position: not null };
                    bool clickable = row.TargetId != 0 && (point?.Matches(row.TargetId, row.MapId) == true || fateUp);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    // 0.0.127.1: else its own spawn point (FlagHuntTarget's last source); a row with no point draws no flag.
                    clickable = clickable || HuntBillSpawnKnown(row.TargetId, row.MapId, row.FateId);
#endif
                    live.Add(new($"{group.Key.BillId}:{row.Target.Key}", BillLabel(row), "", false, 0, row.Target.Name, row.Zone, row.TargetId, row.MapId,
                        row.FateId, row.Target.Current, row.Target.Required, BillLabel(row, comma: true), "", "", false, false, clickable));
                }
            }
        }
        bool pointer = pageMenuOpen || ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(huntListRect.Min, huntListRect.Max);
        var shown = pageHold.Rows([.. live], routeView ? "route" : "bills", pointer, now);
        pageMenuOpen = false;
        var listMin = ImGui.GetCursorScreenPos();
        // One heading per run of rows with one label (HuntListHeadings): a zone the route returns to is headed again.
        var headings = HuntListHeadings.Runs([.. shown.Select(row => row.Group)], [.. shown.Select(row => row.GroupTip)]);
        int heading = 0;
        for (int index = 0; index < shown.Length; index++) {
            if (heading < headings.Length && headings[heading].Row == index) {
                HuntGroupHeading(headings[heading].Label, headings[heading].Tooltip, shown[index].GroupIsZone, heading == 0);
                heading++;
            }
            DrawHuntPageRow(shown[index], routeView, following, fates, now);
        }
        huntListRect = (listMin, new Vector2(listMin.X + ImGui.GetContentRegionAvail().X, ImGui.GetCursorScreenPos().Y));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (routeView && plan.Unrouted.Length > 0)
            HuntDimRow("Not routed (zone unknown): " + string.Join(", ", plan.Unrouted.Select(stop => stop.Name)));
        if (fateLeftOut.Length > 0) {
            HuntDimRow("Left out, FATE targets: " + string.Join(", ", fateLeftOut.GroupBy(row => (row.TargetId, row.MapId)).Select(group => group.First().Target.Name)));
            if (ImGui.IsItemHovered()) Tooltip("\"Skip FATE targets\" is on in Settings.");
        }
        if (following && huntRouteSkipped is { Length: > 0 } skipped) {
            HuntDimRow("Skipped: " + string.Join(", ", skipped.Select(stop => stop.Name)) + " ·");
            ImGui.SameLine();
            if (DimLink("Restore")) QueueUiAction(RestoreSkippedHuntRoute);
            if (ImGui.IsItemHovered()) Tooltip("Also clears targets Gillions put off while their FATE or B rank is down.");
        }
#endif
        if (done.Length > 0 && DoneHeading(done.Length)) {
            foreach (var row in done) {
                ImGui.PushID("done:" + row.Target.Key);
                var hit = HuntRow(false);
                IconCheck(ImGui.GetWindowDrawList(), new Vector2(hit.Min.X + 5.5f * s, (hit.Min.Y + hit.Max.Y) / 2), 4 * s, Colour(UiGreen));
                HuntRowText(hit, row.Target.Name, $"{row.Target.Current}/{row.Target.Required}", 42 * s, 106 * s, false, true);
                ImGui.PopID();
            }
        }
    }

    // A dim line in a list starts at the number column, so it reads as a heading for the rows below.
    private static void HuntDimRow(string text) {
        ImGui.Indent(11 * UiScale);
        DimLine(text);
        ImGui.Unindent(11 * UiScale);
    }

    private void HuntGroupHeading(string text, string tooltip, bool zone, bool first) {
        float s = UiScale;
        if (!first && zone) ImGui.Dummy(new Vector2(0, 4 * s));
        var min = ImGui.GetCursorScreenPos();
        float height = ImGui.GetTextLineHeight() + 2 * s;
        ImGui.Dummy(new Vector2(Math.Max(1, ImGui.GetContentRegionAvail().X), height));
        var ink = ImGui.GetWindowDrawList();
        float x = min.X + 11 * s;
        if (zone) { IconMarker(ink, new Vector2(x + 5 * s, min.Y + height / 2), 5 * s, DimColour); x += 14 * s; }
        ink.AddText(new Vector2(x, min.Y + s), DimColour, text);
        if (tooltip.Length > 0 && ImGui.IsItemHovered()) Tooltip(tooltip);
    }

    private bool DoneHeading(int count) {
        float s = UiScale;
        bool open = sectionOpen.GetValueOrDefault("Hunts: Done", false);
        var min = ImGui.GetCursorScreenPos();
        string text = $"Done · {count}";
        float height = ImGui.GetFrameHeight();
        var size = new Vector2(11 * s + ImGui.CalcTextSize(text).X + 18 * s, height);
        bool clicked = ImGui.InvisibleButton("##done", size);
        bool hovered = ImGui.IsItemHovered();
        var ink = ImGui.GetWindowDrawList();
        uint colour = hovered ? Colour(UiTeal) : DimColour;
        ink.AddText(min + new Vector2(11 * s, (height - ImGui.GetTextLineHeight()) / 2), colour, text);
        IconChevron(ink, min + new Vector2(size.X - 6 * s, height / 2), 3.5f * s, open, colour);
        if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (clicked) { open = !open; sectionOpen["Hunts: Done"] = open; }
        return open;
    }

    // Lead slots: flag (11) · number (16, right-aligned) · type (13) · name. Right-aligned: count (28) · fare (84) · action (16).
    private void DrawHuntPageRow(HuntPageRow row, bool routeView, bool following, HuntsFates fates, long now) {
        float s = UiScale;
        ImGui.PushID(row.Id);
        var hit = HuntRow(row.Clickable);
        bool tip = hit.Hovered && HoverDelay(ImGui.GetID("##hover"));
        var after = ImGui.GetCursorScreenPos();
        var ink = ImGui.GetWindowDrawList();
        float mid = (hit.Min.Y + hit.Max.Y) / 2, textY = mid - ImGui.GetTextLineHeight() / 2;
        if (row.Followed) IconFlag(ink, new Vector2(hit.Min.X + 1 * s, mid - 5.5f * s), 11 * s, Colour(UiGold));
        if (row.Number > 0) {
            string number = row.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            ink.AddText(new Vector2(hit.Min.X + 27 * s - ImGui.CalcTextSize(number).X, textY), DimColour, number);
        }
        if (row.FateId != 0) IconDiamond(ink, new Vector2(hit.Min.X + 33.5f * s, mid), 3.5f * s, DimColour);
        HuntRowText(hit, row.Name, $"{row.Current}/{row.Required}", 42 * s, 106 * s, row.Followed, false);
        if (row.Fare.Length > 0) {
            float fareRight = hit.Max.X - 20 * s;
            ink.AddText(new Vector2(fareRight - ImGui.CalcTextSize(row.Fare).X, textY), DimColour, row.Fare);
        }
        bool skip = false, skipHovered = false;
        if (routeView && following) {
            // The ✕ (Skip) is its own item over the row's AllowOverlap Selectable: a click on it skips and does not follow.
            ImGui.SetCursorScreenPos(new Vector2(hit.Max.X - 16 * s, hit.Min.Y));
            skip = ImGui.InvisibleButton("##skip", new Vector2(16 * s, hit.Max.Y - hit.Min.Y));
            skipHovered = ImGui.IsItemHovered();
            if (hit.Hovered || skipHovered)
                IconCross(ink, new Vector2(hit.Max.X - 8 * s, mid), 3.5f * s, skipHovered ? ImGui.GetColorU32(ImGuiCol.Text) : DimColour);
            if (skipHovered) { ImGui.SetMouseCursor(ImGuiMouseCursor.Hand); Tooltip("Skip: leave it out of the route until you restore it or nothing else is left."); }
            ImGui.SetCursorScreenPos(after);
        } else if (row.Clickable && !routeView) {
            IconFlag(ink, new Vector2(hit.Max.X - 14 * s, mid - 5.5f * s), 11 * s, hit.Hovered ? ImGui.GetColorU32(ImGuiCol.Text) : DimColour);
        }
        uint target = row.TargetId, map = row.MapId, fateId = row.FateId;
        string name = row.Name;
        if (skip && pageHold.Click("skip:" + row.Id, now)) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            QueueUiAction(() => SkipHuntTarget(target, map));
#endif
        } else if (hit.Clicked && pageHold.Click(row.Id, now)) {
            // Bill order (no current plan) is always flag only; route order follows while Gillions follows.
            if (routeView && following) QueueUiAction(() => ClickHuntRow(target, map, name, fateId));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            else if (routeView) QueueUiAction(() => FlagHuntRouteRow(target, map, name, fateId));
#endif
            else QueueUiAction(() => {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                NoteHuntClick(); // a bill-order row click
#endif
                FlagHuntTarget(target, map, name, fateId, following: false);
            });
        }
        if (tip && !skipHovered) Tooltip(HuntPageTooltip(row, routeView, following));
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (routeView && following) {
            if (hit.Menu) ImGui.OpenPopup("##menu");
            if (ImGui.BeginPopup("##menu")) {
                pageMenuOpen = true;
                if (ImGui.MenuItem("Skip")) QueueUiAction(() => SkipHuntTarget(target, map));
                if (ImGui.MenuItem("Mark only")) QueueUiAction(() => MarkHuntTarget(target, map));
                if (ImGui.IsItemHovered()) Tooltip("Marks it on your map without changing your current target.");
                ImGui.EndPopup();
            }
        }
#endif
        // While its FATE is up, one indented sub-row shows its progress and time left.
        if (row.FateId != 0 && fates.Map == row.MapId && Array.Find(fates.Rows, fate => fate.Id == row.FateId) is { } live) {
            ImGui.Indent(42 * s);
            float width = Math.Max(1, ImGui.GetContentRegionAvail().X - 106 * s);
            if (live.Progress is { } progress) ImGui.ProgressBar(progress / 100f, new Vector2(width, ImGui.GetTextLineHeight()), $"FATE {progress}%");
            else ImGui.TextDisabled("FATE progress unknown");
            ImGui.SameLine();
            ImGui.TextDisabled(live.TimeLeft(now));
            ImGui.Unindent(42 * s);
        }
        ImGui.PopID();
    }

    private static string HuntPageTooltip(HuntPageRow row, bool routeView, bool following) {
        string left = $"{Math.Max(0, row.Required - row.Current)} left";
        var lines = new List<string> { row.Name, $"{row.Zone} · {row.Bills} · {left}" };
        if (row.FareTip.Length > 0) lines.Add(row.FareTip);
        if (row.NoSpawns) lines.Add($"No known spawn points; search {row.Zone}.");
        if (row.Followed) lines.Add("Your current target. Gillions stays on it until it's done or you leave its zone after reaching it.");
        if (routeView && following) {
            lines.Add(row.Followed ? "Click: mark it on your map again" : "Click: hunt this next (marks it on your map)");
            lines.Add("× or right-click: skip");
        } else if (row.Clickable) lines.Add("Click: mark it on your map");
        else lines.Add("No map point yet: search the zone, or pick it on Gillions.");
        return string.Join("\n", lines);
    }

    // B-rank marks: B in the type slot, name, when it was seen, and a flag; the whole row marks it.
    private void DrawBRankMarks(HuntTabMark[] marks) {
        if (marks.Length == 0) return;
        float s = UiScale;
        Section("B-rank marks");
        foreach (var mark in marks) {
            ImGui.PushID((int)mark.TargetId);
            var point = mark.Point;
            bool clickable = point is not null && point.Clock.Unexpired(point.ExpiresAt) && !(point.RelayUntil <= DateTime.UtcNow);
            var hit = HuntRow(clickable);
            var ink = ImGui.GetWindowDrawList();
            float mid = (hit.Min.Y + hit.Max.Y) / 2, textY = mid - ImGui.GetTextLineHeight() / 2;
            ink.AddText(new Vector2(hit.Min.X + 29 * s, textY), DimColour, "B");
            string seen = mark.SeenAt is { } at ? LastSeenLabel(at, DateTime.UtcNow)["Last ".Length..] : "not seen yet";
            HuntRowText(hit, mark.Name, "", 42 * s, 20 * s, false, false);
            ink.AddText(new Vector2(hit.Max.X - 20 * s - ImGui.CalcTextSize(seen).X, textY), DimColour, seen);
            if (clickable) IconFlag(ink, new Vector2(hit.Max.X - 14 * s, mid - 5.5f * s), 11 * s, hit.Hovered ? ImGui.GetColorU32(ImGuiCol.Text) : DimColour);
            if (hit.Hovered && HoverDelay(ImGui.GetID("##hover")))
                Tooltip($"{mark.Name}\n{mark.Zone}\n{(clickable ? "Click: mark it on your map" : "No map point yet: search the zone, or pick it on Gillions.")}");
            if (hit.Clicked && clickable && pageHold.Click("b:" + mark.TargetId, Environment.TickCount64)) {
                var name = mark.Name;
                QueueUiAction(() => {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                    NoteHuntClick(); // a sighting row click
#endif
                    if (ReferenceEquals(point, CurrentHuntTabPoint())) FlagHuntTarget(point!.TargetId, point.MapId, name, 0, following: false);
                });
            }
            ImGui.PopID();
        }
    }

    // FATEs here: ★ for watched, name, progress, time, and a flag; the whole row marks it.
    private void DrawFatesHere(HuntsFates snapshot, long tick) {
        if (snapshot.Rows.Length == 0) return;
        float s = UiScale;
        Section("FATEs here", tooltip: snapshot.Complete ? null : "Some FATE details are unavailable.");
        for (int index = 0; index < snapshot.Rows.Length; index++) {
            var row = snapshot.Rows[index];
            ImGui.PushID(index);
            bool watched = false;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            watched = IsWatchedFate(row.Id, tick);
#endif
            bool clickable = row.Position is not null;
            var hit = HuntRow(clickable);
            var ink = ImGui.GetWindowDrawList();
            float mid = (hit.Min.Y + hit.Max.Y) / 2, textY = mid - ImGui.GetTextLineHeight() / 2;
            if (watched) DrawWatchedFateStar(ink, new Vector2(hit.Min.X + 33.5f * s, mid), ImGui.GetTextLineHeight());
            string time = row.TimeLeft(tick);
            float timeWidth = ImGui.CalcTextSize(time).X;
            float barRight = hit.Max.X - 20 * s - timeWidth - 6 * s, barLeft = barRight - 60 * s;
            HuntRowText(hit, row.Name, "", 42 * s, hit.Max.X - barLeft + 6 * s, false, row.State == "preparing");
            if (row.Progress is { } progress) {
                var barTop = new Vector2(barLeft, mid - 4 * s);
                ink.AddRectFilled(barTop, new Vector2(barRight, mid + 4 * s), ImGui.GetColorU32(ImGuiCol.FrameBg), 2 * s);
                ink.AddRectFilled(barTop, new Vector2(barLeft + (barRight - barLeft) * progress / 100f, mid + 4 * s), ImGui.GetColorU32(ImGuiCol.PlotHistogram), 2 * s);
            }
            ink.AddText(new Vector2(barRight + 6 * s, textY), DimColour, time);
            if (clickable) IconFlag(ink, new Vector2(hit.Max.X - 14 * s, mid - 5.5f * s), 11 * s, hit.Hovered ? ImGui.GetColorU32(ImGuiCol.Text) : DimColour);
            if (hit.Hovered && HoverDelay(ImGui.GetID("##hover")))
                Tooltip($"{row.Name}\n{snapshot.Zone} · {FateLevel(row)}{(watched ? " · Watched" : "")}\n{(row.Progress is { } p ? $"{p}%" : "Progress unavailable")} · {time}"
                    + (clickable ? "\nClick: mark it on your map" : ""));
            if (hit.Clicked && clickable && pageHold.Click("f:" + row.Id, Environment.TickCount64)) {
                ushort id = row.Id; uint map = snapshot.Map; string name = row.Name;
                QueueUiAction(() => FlagFate(id, map, name));
            }
            ImGui.PopID();
        }
    }
}
