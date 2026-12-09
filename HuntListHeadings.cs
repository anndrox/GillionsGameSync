namespace GillionsGameSync;

// 0.0.127 (PP 12-08, agreed with the design lane): the headings of the Hunts page's Targets list. The route view (TEST) heads
// its rows by zone, never by the planner's region groups (HuntRoutePlan.Groups, whose labels can join regions), and the bill
// view by bill. A heading opens each run of consecutive rows with one label, so a zone the route comes back to later is
// headed again, in route order, never merged with its first visit. The heading's tooltip is the run's first row's (in the
// route view, how you reach that zone: the rows' own fare line). Display only: the plan and the route report sent to the
// website are unchanged. Pure, with no lambdas, so the tests link it directly and it adds no static constructor.
internal readonly record struct HuntListHeading(int Row, string Label, string Tooltip);

internal static class HuntListHeadings {
    internal static HuntListHeading[] Runs(string[] labels, string[] tooltips) {
        if (labels.Length != tooltips.Length) throw new System.ArgumentException("one tooltip per row");
        var headings = new System.Collections.Generic.List<HuntListHeading>();
        for (int row = 0; row < labels.Length; row++)
            if (row == 0 || labels[row] != labels[row - 1]) headings.Add(new(row, labels[row], tooltips[row]));
        return headings.ToArray();
    }
}
