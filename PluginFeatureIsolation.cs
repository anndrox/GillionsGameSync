using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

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
        preJit = Task.Run(() => {
            var result = PreJit.Run(assembly, token);
            if (!result.Canceled)
                log.Information("Game Sync pre-JIT: {Prepared} methods in {Milliseconds} ms on a worker ({Failed} failed).",
                    result.Prepared, result.ElapsedMilliseconds, result.Failed);
        });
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
