using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;

namespace GillionsGameSync;

// Release B (12-06): the plugin side of points 6 and 9 (FeatureIsolation.cs) and the item 2 pre-JIT worker and
// first-frame line (handoffs\plugin\DESIGN-RELEASE-B-20261206.md). Framework thread unless stated.
public sealed partial class Plugin {
    // A pause may be noticed off the framework thread (a refusal); its note is written on the next frame.
    private readonly ConcurrentQueue<(ComponentSpec Spec, PausedLane Lane, string Cause)> pauseNotes = new();
    private volatile bool disposing;
    private bool firstFrameReported, firstCharacterFrameReported;
    private readonly CancellationTokenSource preJitCancellation = new();
    private Task? preJit;
    // 0.0.121 item 4: replaced in StartPreJit, so the 5 s cap counts from the worker's start.
    private LoadHold loadHold = new(Environment.TickCount64);
    private volatile WarmUpSummary? warmUpSummary;

    private sealed record WarmUpSummary(PreJit.Result Jit, PreJit.WarmResult Sheets) {
        internal string Text => string.Create(CultureInfo.InvariantCulture,
            $"pre-JIT {Jit.Prepared} methods {Jit.ElapsedMilliseconds} ms, {Jit.Failed} failed; sheets {Sheets.ElapsedMilliseconds} ms ({Sheets.Steps}), {Sheets.Failed} failed");
    }

    private FeatureIsolation NewFeatureIsolation() => new() {
        Paused = (spec, lane, cause) => pauseNotes.Enqueue((spec, lane, cause)),
        Slow = FeatureSlow,
        BackUnder = FeatureBackUnder,
        Disposed = () => disposing || disposed,
    };

    private FeatureIsolation Isolation => backgroundObservation.Isolation;

    // ---- point 6: the note, once per feature per session ----

    private void DrainPauseNotes() {
        while (pauseNotes.TryDequeue(out var note)) {
            var label = PausedLabel(note.Spec, note.Lane);
            var refusal = FeatureIsolation.BuildRefusalCodes.Contains(note.Cause);
            var cause = refusal ? Journal.SafeCode(note.Cause) ?? "refused" : Journal.SafeErrorType(note.Cause) ?? "Exception";
            log.Information(refusal
                ? "Game Sync: {Feature} paused for this session because Gillions says this version can't send it ({Cause}). Other features continue. Reload the plugin or update to try again."
                : "Game Sync: {Feature} paused for this session after repeated errors ({Cause}). Other features continue. Reload the plugin or update to try again.",
                label, cause);
            JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Paused) {
                Feature = note.Spec.Name, Lane = note.Lane,
                Code = refusal ? cause : null, ErrorType = refusal ? null : cause,
            });
            health.Paused(label, cause, PausedPermission(note.Spec, note.Lane));
        }
    }

    internal static string PausedLabel(ComponentSpec spec, PausedLane lane) => lane switch {
        PausedLane.Hunt => "Hunt uploads",
        PausedLane.Submarine => "Submarine uploads",
        _ => spec.Label,
    };

    // The permission that hides a paused feature from the health dot when off (as refusals do); null is always shown.
    private Func<bool>? PausedPermission(ComponentSpec spec, PausedLane lane) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        return (spec.Name, lane) switch {
            ("private uploads", PausedLane.Hunt) or ("Hunt bills", _) => () => PersonalEnabled("hunt_bills"),
            ("private uploads", PausedLane.Submarine) => () => PersonalEnabled("submarine_personal"),
            ("private uploads", _) => () => PersonalEnabled("hunt_bills") || PersonalEnabled("submarine_personal"),
            ("travel observation" or "travel upload", _) => () => TravelEnabled,
            ("market", _) => () => MarketEnabled,
            ("Party Finder", _) => () => PartyFinderContributionEnabled,
            _ => null,
        };
#else
        return spec.Name == "Party Finder" ? () => PartyFinderContributionEnabled : null;
#endif
    }

    // Consent paths that used to sit inside a pausable feature's tick (design answer 1): they run as core components,
    // so permission off clears and cancels exactly as before while that feature is paused.
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private void ApplyPrivatePermissionChanges() {
        foreach (var resource in PersonalSyncPolicy.Resources) {
            var enabled = PersonalEnabled(resource);
            if (resource == "hunt_bills" && !enabled) huntCoverageSync.Clear();
            var before = resource == "hunt_bills" ? observedPersonalHunts : observedPersonalSubmarines;
            if (before && !enabled && personalCancellation.Remove(resource, out var canceled)) { canceled.Cancel(); canceled.Dispose(); }
            if (resource == "hunt_bills") observedPersonalHunts = enabled; else observedPersonalSubmarines = enabled;
        }
    }

    private bool PrivateLanePaused(string resource) =>
        Isolation.LanePaused(resource == "hunt_bills" ? PausedLane.Hunt : PausedLane.Submarine);
#endif

    // ---- point 9: slow and back under budget (at most one pair per 3 minutes per feature) ----

    private void FeatureSlow(ComponentSpec? spec, int low, int high) {
        log.Information("Game Sync: slow: {Feature} p95 {Range}.", spec?.Label ?? "all features (per frame)",
            new FeatureIsolation.FrameTimeRow("", low, high, true).Range);
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Slow) {
            Feature = spec?.Name ?? Journal.TotalFeature, LowMicroseconds = low, HighMicroseconds = high,
        });
    }

    private void FeatureBackUnder(ComponentSpec? spec) {
        log.Information("Game Sync: back under budget: {Feature}.", spec?.Label ?? "all features (per frame)");
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.UnderBudget) { Feature = spec?.Name ?? Journal.TotalFeature });
    }

    // ---- item 2: measurement 2 and the pre-JIT worker ----

    // Once after the first frame, and once after the first frame with a character: the top components by time.
    // Component names only: no character, world or id.
    private void ReportFirstFrame(long frameStarted) {
        var character = activeOwnedState is not null;
        if (firstFrameReported && (firstCharacterFrameReported || !character)) return;
        var label = firstFrameReported ? "first character frame" : "first frame";
        firstFrameReported = true;
        if (character) firstCharacterFrameReported = true;
        var total = Stopwatch.GetElapsedTime(frameStarted).TotalMilliseconds;
        log.Information("Game Sync {Label}: {Total} ms ({Breakdown}).", label,
            total.ToString("0.0", CultureInfo.InvariantCulture), Isolation.FrameBreakdown(5));
    }

    private void StartPreJit() {
        var token = preJitCancellation.Token;
        var assembly = typeof(Plugin).Assembly;
        var hold = loadHold = new LoadHold(Environment.TickCount64);
        var steps = HuntSheetWarmUp(dataManager);
        preJit = Task.Run(() => {
            var jit = PreJit.Run(assembly, token);
            var sheets = jit.Canceled ? default : PreJit.WarmUp(steps, token);
            // Reviewer (item 4): once Dispose has canceled the token, the worker logs nothing and touches no plugin state.
            if (token.IsCancellationRequested) return;
            var summary = new WarmUpSummary(jit, sheets);
            warmUpSummary = summary;
            if (hold.Warmed() && !token.IsCancellationRequested)
                log.Information("Game Sync warm-up finished after the hold: {Summary}.", summary.Text);
        });
    }

    // The sheets the first Hunt read loads (HuntBillLocalView), in the language that read uses: Dalamud passes no language,
    // so Lumina's default. Each step also reads a row and starts an enumeration, so the row-reader code is compiled too.
    private static PreJit.WarmStep[] HuntSheetWarmUp(IDataManager data) => [
        Sheet<Lumina.Excel.Sheets.MobHuntOrderType>(data), Sheet<Lumina.Excel.Sheets.MobHuntTarget>(data),
        Sheet<Lumina.Excel.Sheets.BNpcName>(data), Sheet<Lumina.Excel.Sheets.EventItem>(data),
        Sheet<Lumina.Excel.Sheets.TerritoryType>(data), Sheet<Lumina.Excel.Sheets.Map>(data), Sheet<Lumina.Excel.Sheets.Fate>(data),
        new("MobHuntOrder", () => {
            var sheet = data.GetSubrowExcelSheet<Lumina.Excel.Sheets.MobHuntOrder>();
            _ = sheet.HasRow(1);
            foreach (var rows in sheet) { _ = rows.RowId; break; }
        }),
    ];

    private static PreJit.WarmStep Sheet<T>(IDataManager data) where T : struct, Lumina.Excel.IExcelRow<T> =>
        new(typeof(T).Name, () => {
            var sheet = data.GetExcelSheet<T>();
            _ = sheet.HasRow(1);
            _ = sheet.GetRowOrDefault(1);
            foreach (var row in sheet) { _ = row.RowId; break; }
        });

    // Framework thread, first thing each frame after local consent. True: this frame is held (no component runs).
    private bool HoldForWarmUp() {
        if (loadHold.Hold(Environment.TickCount64, out var release)) return true;
        if (release is not { } ended) return false;
        Isolation.ReleaseHold();
        var seconds = (ended.HeldMilliseconds / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
        if (ended.Capped)
            log.Information("Game Sync warm-up: held {Frames} frames, {Seconds} s; still warming at the {Cap} s cap, so features started anyway.",
                ended.HeldFrames, seconds, LoadHold.CapMilliseconds / 1000);
        else
            log.Information("Game Sync warm-up: held {Frames} frames, {Seconds} s ({Summary}).", ended.HeldFrames, seconds,
                warmUpSummary?.Text ?? "no summary");
        return false;
    }

    // Dispose: cancel, wait at most 250 ms, never hang.
    private void StopPreJit() {
        preJitCancellation.Cancel();
        try {
            if (preJit is { } worker && !worker.Wait(250)) log.Information("Game Sync: pre-JIT still running at unload.");
        } catch (AggregateException) {
            // The worker never throws; a fault here is ignored at unload.
        }
    }
}
