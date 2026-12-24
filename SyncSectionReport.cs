using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GillionsGameSync;

internal enum SyncSectionOutcome { Sent, Unchanged, Skipped }

// One Collections list left out of a section, with the game sheet or native state that wasn't ready and its first
// missing row. Key and Source are fixed identifiers; nothing here comes from the character or the payload.
internal sealed record SyncSectionList(string Key, string Source, uint? Row);

// How one section of one sync ended. Reason is a fixed code (see SyncSectionReport); HttpStatus and Code are kept only
// for a section Gillions refused. LastSentUtc is the last time this session sent the section.
internal sealed record SyncSectionStatus(string Resource, SyncSectionOutcome Outcome, string Reason, IReadOnlyList<SyncSectionList> Lists,
    int? HttpStatus, string Code, DateTime ObservedUtc, DateTime? LastSentUtc) {
    // PP 12-24 (PC audit 3): withheld until the game loads it for this character in this login (NativeLoginLoads). Window only:
    // the status Gillions receives keeps its fixed reason (not_opened).
    internal bool LoginLoad { get; init; }
}

// A section Gillions refused (Waiting is false) or that waits out the retry delay after a refusal (Waiting is true).
internal sealed record SyncSectionPark(int? HttpStatus, string Code, bool Waiting);

// Every per-section diagnostic (the /xllog line, the Advanced tab, the support summary, the Sync now message and the
// status Gillions may receive) is built here from fixed names, fixed reason codes, game sheet names, row numbers and
// HTTP statuses. Character names, worlds, content ids, tokens and payloads never reach these inputs.
internal static class SyncSectionReport {
    internal const string NotLoaded = "not_loaded";
    // A section reported as "not opened" when it can't be read: glamour plates, Shared FATEs, the quest journal and GC missions
    // load only while the player has their window or list open. Allied societies (reputation) are read from QuestManager with no
    // window (ReputationCollector); they share this reason only for the rare failed read. Gillions keeps the last copy, and trying
    // again doesn't help, so it is reported but never costs "Sync completed." or asks to try again.
    internal const string NotOpened = "not_opened";
    internal const string AchievementsWindow = "achievements_window";
    internal const string ChangedDuringRead = "changed_during_read";
    internal const string ListsNotReady = "lists_not_ready";
    internal const string SiteRefused = "site_refused";
    internal const string SiteRetryWait = "site_retry_wait";
    internal const string StatusContract = "sync_status_v1";
    internal const string StatusPath = "/api/game-sync/sync-status";

    private static readonly (string Resource, string Name)[] Sections = [
        ("inventory", "Inventory"), ("currencies", "Currencies"), ("achievements", "Achievements"), ("collectibles", "Collections"),
        ("character", "Character"), ("quest_journal", "Quest journal"), ("reputation", "Allied societies"), ("shared_fates", "Shared FATEs"),
        ("glamour_plates", "Glamour plates"), ("gil_ledger", "Gil history"), ("retainer_ventures", "Retainer ventures"),
        // Testing 0.0.129.0: only a Testing build syncs it; the name keeps its lines and the Sync now message readable.
        ("gc_missions", "Grand Company missions"),
    ];

    // GC missions load only while their window is open, like the other open-in-game sections.
    private static readonly HashSet<string> OpenInGameSections = new(StringComparer.Ordinal) { "glamour_plates", "shared_fates", "quest_journal", "reputation", "gc_missions" };

    // The sections the Site's sync_status_v1 accepts (section-status.mjs SECTIONS). It refuses a whole report that names
    // any other, so a section outside this list (gc_missions, 0.0.129.0) stays in the local report and is not sent.
    private static readonly HashSet<string> SiteStatusSections = new(StringComparer.Ordinal) {
        "inventory", "currencies", "achievements", "collectibles", "character", "quest_journal", "reputation", "shared_fates",
        "glamour_plates", "gil_ledger", "retainer_ventures",
    };

    internal static IEnumerable<string> Resources => Sections.Select(section => section.Resource);
    internal static IEnumerable<string> Names => Sections.Select(section => section.Name);

    internal static string Name(string resource) {
        foreach (var section in Sections) if (section.Resource == resource) return section.Name;
        return "Another section";
    }

    // A game sheet, native state or site code name: letters, digits and underscores only, else nothing.
    internal static string SafeToken(string? value) =>
        value is { Length: > 0 and <= 48 } && Regex.IsMatch(value, "^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant) ? value : "";

    // sections: the resources this sync covered, in order. sent: resources Gillions accepted. withheld: the collectors'
    // "<resource>[.<list>]:<availability>[:<source>:<row>]" entries. parked: resources Gillions refused or that wait out a
    // refusal. A covered section that was neither sent, withheld nor parked had nothing new to send.
    internal static IReadOnlyList<SyncSectionStatus> Build(IReadOnlyList<string> sections, IReadOnlySet<string> sent, IReadOnlyList<string> withheld,
        IReadOnlyDictionary<string, SyncSectionPark> parked, DateTime now, IReadOnlyDictionary<string, DateTime> lastSent) {
        var order = sections.Concat(parked.Keys.Where(resource => !sections.Contains(resource))).Distinct(StringComparer.Ordinal);
        var result = new List<SyncSectionStatus>();
        foreach (var resource in order) {
            DateTime? last = sent.Contains(resource) ? now : lastSent.TryGetValue(resource, out var previous) ? previous : null;
            var lists = new List<SyncSectionList>();
            string? whole = null;
            foreach (var entry in withheld) {
                var parts = entry.Split(':');
                if (parts[0] == resource) whole ??= parts.Length > 1 ? parts[1] : nameof(NativeAvailability.NotLoaded);
                else if (parts[0].StartsWith(resource + ".", StringComparison.Ordinal)) {
                    var key = SafeToken(parts[0][(resource.Length + 1)..]);
                    uint? row = parts.Length > 3 && uint.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
                    if (key.Length > 0 && lists.All(list => list.Key != key)) lists.Add(new(key, parts.Length > 2 ? SafeToken(parts[2]) : "", row));
                }
            }
            if (parked.TryGetValue(resource, out var park))
                result.Add(new(resource, SyncSectionOutcome.Skipped, park.Waiting ? SiteRetryWait : SiteRefused, lists,
                    park.HttpStatus is >= 100 and <= 599 ? park.HttpStatus : null, SafeToken(park.Code), now, last));
            else if (whole is not null)
                result.Add(new SyncSectionStatus(resource, SyncSectionOutcome.Skipped,
                    whole == nameof(NativeAvailability.StaleContext) ? ChangedDuringRead
                    : lists.Count > 0 ? ListsNotReady
                    : resource == "achievements" ? AchievementsWindow
                    : OpenInGameSections.Contains(resource) ? NotOpened : NotLoaded, lists, null, "", now, last) {
                    LoginLoad = withheld.Any(entry => entry.StartsWith(resource + ":", StringComparison.Ordinal) && NativeLoginLoads.IsLoginLoad(entry)),
                });
            else
                result.Add(new(resource, sent.Contains(resource) ? SyncSectionOutcome.Sent : SyncSectionOutcome.Unchanged,
                    lists.Count > 0 ? ListsNotReady : "", lists, null, "", now, last));
        }
        return result;
    }

    private static string Detail(SyncSectionList list) =>
        list.Source.Length == 0 ? "not ready"
        : list.Row is { } row ? $"{list.Source} row {row.ToString(CultureInfo.InvariantCulture)} missing"
        : $"{list.Source} not loaded";

    private static string Lists(SyncSectionStatus status) =>
        string.Join(", ", status.Lists.Select(list => $"{CollectibleSnapshotPolicy.Label(list.Key)} ({Detail(list)})"));

    private static string Labels(SyncSectionStatus status) => string.Join(", ", status.Lists.Select(list => CollectibleSnapshotPolicy.Label(list.Key)));
    private static string Labels(IEnumerable<SyncSectionList> lists) => string.Join(", ", lists.Select(list => CollectibleSnapshotPolicy.Label(list.Key)));
    private static bool KeptLonger(SyncSectionList list) => list.Source == PortraitShrinkGuard.Source;

    internal static string ReasonText(SyncSectionStatus status) => status.Reason switch {
        NotLoaded => "not loaded in game yet",
        NotOpened => "not loaded in game right now, Gillions keeps the last copy",
        AchievementsWindow => "the Achievements window hasn't been opened since login",
        ChangedDuringRead => "the area or character changed during the read",
        ListsNotReady when status.Outcome == SyncSectionOutcome.Skipped => "not ready: " + Lists(status),
        ListsNotReady => "without " + Lists(status),
        SiteRefused => "Gillions refused it (" + (status.HttpStatus is { } http ? "HTTP " + http.ToString(CultureInfo.InvariantCulture) : "no status")
            + (status.Code.Length > 0 ? ", " + status.Code : "") + ")",
        SiteRetryWait => "waiting to retry after Gillions refused it",
        _ => "",
    };

    private static string OutcomeWord(SyncSectionOutcome outcome) => outcome switch {
        SyncSectionOutcome.Sent => "sent", SyncSectionOutcome.Unchanged => "unchanged", _ => "skipped",
    };

    // The /xllog line, e.g. "Gillions Game Sync: Collections sent without portrait conditions (BannerCondition row 123 missing)."
    internal static string LogLine(SyncSectionStatus status) {
        var reason = ReasonText(status);
        var joiner = status.Outcome == SyncSectionOutcome.Skipped ? ", " : " ";
        return $"Gillions Game Sync: {Name(status.Resource)} {OutcomeWord(status.Outcome)}{(reason.Length > 0 ? joiner + reason : "")}.";
    }

    // Background syncs log a section only when its outcome or reason differs from the last line logged for it; a manual
    // sync logs every section.
    internal static bool ShouldLog(bool manual, SyncSectionStatus? previous, SyncSectionStatus current) =>
        manual || previous is null || LogLine(previous) != LogLine(current);

    private static string Time(DateTime utc, DateTime nowUtc) {
        var local = utc.ToLocalTime();
        return local.Date == nowUtc.ToLocalTime().Date
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
    }

    // The Advanced tab and support summary line, e.g. "Achievements: skipped 05:12 · the Achievements window hasn't been
    // opened since login · last sent 4 Nov 21:03".
    internal static string StatusLine(SyncSectionStatus status, DateTime nowUtc) {
        var parts = new List<string> { $"{Name(status.Resource)}: {OutcomeWord(status.Outcome)} {Time(status.ObservedUtc, nowUtc)}" };
        var reason = ReasonText(status);
        if (reason.Length > 0) parts.Add(reason);
        if (status.Outcome != SyncSectionOutcome.Sent)
            parts.Add(status.LastSentUtc is { } last ? "last sent " + Time(last, nowUtc) : "not sent this session");
        return string.Join(" · ", parts);
    }

    internal const string AchievementsStep = "Open the Achievements window in game, then sync again.";
    // The game has the title list only once its window has been opened this login (Testing's titleIds).
    internal const string TitlesStep = "Open Character > Profile > Acquired Titles once, then sync.";
    // PP 12-24 (PC audit 3): what the player does for a section the login load watch holds back.
    internal const string PlatesStep = "Open your glamour plates once after logging in to update them.";
    // PC review of f1faae27, finding 3: each tab counts on its own, so the step names the tabs.
    internal const string SharedFatesStep = "Open the Shared FATE window and each of its tabs once after logging in to update it.";

    private static bool WaitsForTitlesWindow(SyncSectionList list) => list.Key == "titleIds" && list.Source == "TitleList";

    // The Sync now result. "Sync completed." only when every section was sent or unchanged (a section that only loads with
    // its window open doesn't count against it); otherwise it names what was paused, what wasn't ready and which Collections
    // lists were left out, and "Try again in a moment." only when trying again can help. Achievements and titles name
    // their step; titles left out on their own don't ask to try again, since waiting doesn't load them.
    internal static string Message(IReadOnlyList<SyncSectionStatus> statuses, bool anySent) {
        var paused = statuses.Where(status => status.Reason is SiteRefused or SiteRetryWait).Select(status => Name(status.Resource)).ToArray();
        var notReady = statuses.Where(status => status.Outcome == SyncSectionOutcome.Skipped && status.Reason is not (SiteRefused or SiteRetryWait or NotOpened or AchievementsWindow))
            .Select(status => status.Lists.Count > 0 ? $"{Name(status.Resource)} (not ready: {Labels(status)})" : Name(status.Resource)).ToArray();
        // PC review 12-24 finding 5: a portrait list held back because it read shorter (PortraitShrunk) gets its own sentence and
        // never asks to try again soon; it needs a whole read, or the same shorter read three times at least 10 minutes apart.
        var partial = statuses.Where(status => status.Outcome != SyncSectionOutcome.Skipped && status.Lists.Any(list => !KeptLonger(list))).ToArray();
        var kept = statuses.Where(status => status.Outcome != SyncSectionOutcome.Skipped).SelectMany(status => status.Lists).Where(KeptLonger).ToArray();
        var achievements = statuses.Any(status => status.Outcome == SyncSectionOutcome.Skipped && status.Reason == AchievementsWindow);
        var titles = statuses.Any(status => status.Lists.Any(WaitsForTitlesWindow));
        var platesStep = statuses.Any(status => status.LoginLoad && status.Resource == "glamour_plates");
        var fatesStep = statuses.Any(status => status.LoginLoad && status.Resource == "shared_fates");
        if (paused.Length == 0 && notReady.Length == 0 && partial.Length == 0 && kept.Length == 0 && !achievements && !platesStep && !fatesStep)
            return anySent ? "Sync completed." : "Your supported data is already current.";
        var sentences = new List<string>();
        if (paused.Length > 0) sentences.Add($"Gillions paused updates for {string.Join(", ", paused)}. Game Sync will retry.");
        if (notReady.Length > 0) sentences.Add($"Not ready yet, kept unchanged on Gillions: {string.Join(", ", notReady)}.");
        foreach (var status in partial) sentences.Add($"{Name(status.Resource)} were sent without {Labels(status.Lists.Where(list => !KeptLonger(list)))} (not ready yet).");
        if (notReady.Length > 0 || partial.Any(status => status.Lists.Any(list => !WaitsForTitlesWindow(list) && !KeptLonger(list)))) sentences.Add("Try again in a moment.");
        if (kept.Length > 0) sentences.Add($"Gillions keeps your longer list of {Labels(kept)}: this read was shorter.");
        if (achievements) sentences.Add(AchievementsStep);
        if (titles) sentences.Add(TitlesStep);
        if (platesStep) sentences.Add(PlatesStep);
        if (fatesStep) sentences.Add(SharedFatesStep);
        return string.Join(" ", sentences);
    }

    // The exact shape Message produces, so the Game Sync window can show it and still drop any other text.
    private static readonly Regex MessageShape = BuildMessageShape();

    private static Regex BuildMessageShape() {
        static string Any(IEnumerable<string> values) => "(?:" + string.Join("|", values.Select(Regex.Escape)) + ")";
        static string List(string item) => item + "(?:, " + item + ")*";
        var labels = List(Any(CollectibleSnapshotPolicy.LabelValues));
        var name = Any(Names);
        var notReadyItem = "(?:" + name + "(?: \\(not ready: " + labels + "\\))?)";
        var paused = "Gillions paused updates for " + List(name) + "\\. Game Sync will retry\\.";
        var notReady = "Not ready yet, kept unchanged on Gillions: " + List(notReadyItem) + "\\.";
        var partial = name + " were sent without " + labels + " \\(not ready yet\\)\\.";
        var keptLonger = "Gillions keeps your longer list of " + labels + ": this read was shorter\\.";
        // Not-ready sentences always end with "Try again"; left-out sentences alone may not (titles only).
        var tryAgain = "(?:(?:" + notReady + ")(?: " + partial + ")* Try again in a moment\\.|" + partial + "(?: " + partial + ")*(?: Try again in a moment\\.)?)";
        var step = Regex.Escape(AchievementsStep);
        var titlesStep = Regex.Escape(TitlesStep);
        var loginSteps = "(?:(?<=\\.) )?(?:" + Regex.Escape(PlatesStep) + ")?(?:(?<=\\.) )?(?:" + Regex.Escape(SharedFatesStep) + ")?";
        // paused, then the not-ready and left-out sentences, then the Achievements step, then the titles step; at least one of them.
        return new Regex("^(?=.)(?:" + paused + ")?(?:(?<=\\.) )?(?:" + tryAgain + ")?(?:(?<=\\.) )?(?:" + keptLonger + ")?(?:(?<=\\.) )?(?:" + step + ")?(?:(?<=\\.) )?(?:" + titlesStep + ")?" + loginSteps + "$", RegexOptions.CultureInvariant);
    }

    internal static bool IsMessage(string value) => MessageShape.IsMatch(value);

    // PP 12-22: Sync now says when it finished: "Sent at" when anything went out, else "Checked at", in the PC's local time.
    internal const string Queued = "Sync now is queued: sending when the current sync finishes.";
    internal static string Stamped(string message, bool anySent, DateTime localNow) =>
        message + string.Format(CultureInfo.InvariantCulture, anySent ? " Sent at {0:HH:mm:ss}." : " Checked at {0:HH:mm:ss}.", localNow);
    private static readonly Regex StampShape = new(@"^(?<message>.{1,2000}?) (?:Sent|Checked) at (?:[01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]\.$",
        RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(50));
    // The message without its time, when it has exactly one; the public UI then checks that message as before.
    internal static bool TryUnstamp(string value, out string message) {
        message = "";
        if (value.Length > 2100) return false;
        try {
            var match = StampShape.Match(value);
            if (!match.Success) return false;
            message = match.Groups["message"].Value;
            return true;
        } catch (RegexMatchTimeoutException) { return false; }
    }

    // The support summary block: one status line per section from the last sync.
    internal static string Summary(IReadOnlyList<SyncSectionStatus> statuses, DateTime nowUtc) =>
        statuses.Count == 0 ? "Sections: no sync this session"
        : "Sections:\n" + string.Join("\n", statuses.Select(status => "- " + StatusLine(status, nowUtc)));

    // The status Gillions may receive after a sync, only when it advertises sync_status_v1. It carries the same fixed
    // codes; the character identity is the snapshot's own, so Gillions files it under the right character.
    // True when the report holds nothing for the Site beyond sections it doesn't know (a GC-missions-only sync): sending
    // it would only post an empty list. An empty report is sent as before.
    internal static bool OnlyLocalSections(IReadOnlyList<SyncSectionStatus> statuses) =>
        statuses.Count > 0 && statuses.All(status => !SiteStatusSections.Contains(status.Resource));

    internal static object SiteStatus(object identity, IReadOnlyList<SyncSectionStatus> statuses) => new {
        character = identity,
        schemaVersion = 1,
        sections = statuses.Where(status => SiteStatusSections.Contains(status.Resource)).Select(status => new {
            section = status.Resource,
            outcome = OutcomeWord(status.Outcome),
            reason = status.Reason,
            lists = status.Lists.Select(list => new { key = list.Key, source = list.Source, row = list.Row }).ToArray(),
            httpStatus = status.HttpStatus,
            code = status.Code,
        }).ToArray(),
    };

    // True only when the presence response names sync_status_v1; older Sites never receive the status.
    internal static bool SiteSupportsStatus(string presenceJson) {
        try {
            using var document = JsonDocument.Parse(presenceJson);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("syncStatusContract", out var contract)
                && contract.ValueKind == JsonValueKind.String && contract.GetString() == StatusContract;
        } catch (JsonException) {
            return false;
        }
    }
}
