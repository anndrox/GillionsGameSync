using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace GillionsGameSync;

// Release B (12-06), design points 6 and 9 (handoffs\plugin\DESIGN-RELEASE-B-20261206.md, Reviewer PASS d771127d).
// Point 6: a feature that keeps failing pauses itself for this session; core components never pause.
// Point 9: each component's time per call is measured; slow deferrable components run every other frame.
// Counting and timing happen on the framework thread only: a core call from another thread (a permission answer)
// runs ungated and uncounted. The refusal counter is locked. No game or Dalamud types, so tests link it.

// Core: never paused (consent, resets, session, persistence, the contact probe, the health dot).
// Container: holds other components; timed inclusively, no budget.
internal enum ComponentKind : byte { Core, Feature, Container }

internal sealed record ComponentSpec(string Name, ComponentKind Kind, bool Deferrable, string Label) {
    internal bool Budgeted => Kind == ComponentKind.Feature || Deferrable;
}

internal static class FeatureRegistry {
    private static ComponentSpec Core(string name) => new(name, ComponentKind.Core, false, name);
    private static ComponentSpec Feature(string name, string label, bool deferrable = false) => new(name, ComponentKind.Feature, deferrable, label);

    // Every Observe("…") and backgroundObservation.Run("…") literal in the source (tests/release-b-contract-test.ps1 checks both ways).
    internal static readonly ComponentSpec[] All = [
        Core("sync reliability"), Core("observation recovery"), Core("session context"),
        // Testing 0.0.129.8 (PP 12-24): core, never paused: a paused measure would miss a character switch and give wrong facts.
        Core("login load measure"),
        // #1781: core, never paused: a paused watch would miss that the saddlebag was opened or unloaded.
        Core("saddlebag pages"),
        new("framework update", ComponentKind.Container, false, "framework update"),
        Core("settings save"),
        new("status display", ComponentKind.Container, false, "status display"),
        Core("connection status"), Core("duty state"), Core("travel duty pause"), Core("transient state"),
        Core("pairing destination notice"),
        // Consent: permission changes and every reset always apply, whatever is paused.
        Core("sharing permissions"), Core("market permission"), Core("travel permission"), Core("Party Finder permission"),
        Core("private upload cancellation"), Core("private permission changes"), Core("appearance permission"),
        Core("appearance reset"), Core("Watched FATE reset"), Core("desynthesis reset"), Core("Hunt awareness reset"),
        Core("Hunt observation reset"), Core("travel reset"), Core("Hunt map reset"), Core("FATE reset"), Core("Hunt coverage reset"),
        // The contact probe: point 1 owns its failures; being slow is not a fault.
        new("presence", ComponentKind.Core, true, "Presence"),
        Feature("Party Finder", "Party Finder contribution"),
        Feature("Hunt observation", "Hunt reading"),
        Feature("Hunt journal", "Hunt journal"),
        Feature("Hunt bills", "Hunt bills"),
        Feature("Hunt focus", "Hunt focus"),
        Feature("private uploads", "Private uploads"),
        Feature("FATE upload", "FATE uploads"),
        Feature("travel observation", "Travel reading"),
        Feature("travel upload", "Travel uploads"),
        Feature("character appearance", "Appearance"),
        Feature("desynthesis results", "Desynthesis results"),
        Feature("Retainer ventures", "Retainer ventures"),
        Feature("Gil ledger", "Gil ledger"),
        Feature("Retainer listings", "Retainer listings"),
        Feature("FATE observation", "FATE reading", deferrable: true),
        Feature("Watched FATEs", "Watched FATEs", deferrable: true),
        Feature("Hunt awareness", "Hunt awareness", deferrable: true),
        Feature("dashboard", "Dashboard", deferrable: true),
        Feature("market", "Market contribution", deferrable: true),
        Feature("Hunt map requests", "Hunt map requests", deferrable: true),
        Feature("website links", "Website links", deferrable: true),
        Feature("website item links", "Website item links", deferrable: true),
        Feature("Hunts tab", "Hunts tab", deferrable: true),
        Feature("Hunt route", "Hunt route", deferrable: true),
        Feature("Hunt progress display", "Hunt progress display", deferrable: true),
        Feature("appearance status", "Appearance status", deferrable: true),
    ];

    // 0.0.121 item 4, the stagger: the first frame after the load hold on which a component may run (1 for every other name).
    // Frame 2: Hunt observation and every component that reads it, in today's order, so no Hunt reader runs before the
    // session's first observation (Reviewer condition). Frame 3: everything that can send presence, including private uploads
    // (TickPersonalSync sends presence itself; Reviewer D1, 12-06). The contract test holds every presence call site to frame 3.
    // Session context and sharing permissions are in no group: they always run on frame 1 (condition d; a test locks it).
    internal const int StaggerFrames = 3;
    internal static readonly IReadOnlyDictionary<string, int> StaggerFrame = new Dictionary<string, int>(StringComparer.Ordinal) {
        ["Hunt observation"] = 2, ["Hunt bills"] = 2, ["Hunt awareness"] = 2, ["dashboard"] = 2,
        ["Hunts tab"] = 2, ["Hunt progress display"] = 2, ["Hunt route"] = 2,
        ["presence"] = 3, ["Hunt focus"] = 3, ["travel upload"] = 3, ["private uploads"] = 3,
    };

    private static readonly Dictionary<string, ComponentSpec> ByName = All.ToDictionary(spec => spec.Name, StringComparer.Ordinal);
    internal static bool IsRegistered(string name) => ByName.ContainsKey(name);
    // Runtime fallback only: an unregistered name is core and never deferred.
    internal static ComponentSpec Find(string name) => ByName.TryGetValue(name, out var spec) ? spec : Core(name);
}

// The private-uploads lanes the refusal half can pause on their own (Hunt and Submarine share one component).
internal enum PausedLane : byte { None, Hunt, Submarine }

internal sealed class FeatureIsolation {
    // ---- point 6: episodes ----
    internal const long EpisodeWindowMilliseconds = 60_000;
    internal const int EpisodesToPause = 3;
    internal const long StreakMilliseconds = 10_000;
    internal const int StreakFailures = 3;
    // Reviewer carry-forward: a failure within 1 s of the previous episode's end continues that episode (load flicker).
    internal const long EpisodeJoinMilliseconds = 1_000;
    internal const int RefusalsToPause = 3;
    // Site codes meaning "this build can't send it" (checked against Site 57079154 by the Reviewer).
    internal static readonly HashSet<string> BuildRefusalCodes = new(StringComparer.Ordinal) {
        "CLIENT_VERSION_UNSUPPORTED", "UNSUPPORTED_CLIENT", "VERSION_UNSUPPORTED",
        "TRAVEL_CLIENT_UNSUPPORTED", "HUNT_COVERAGE_CAPABILITY_REQUIRED", "FATE_SCHEMA_UNSUPPORTED",
    };

    // ---- point 9: budgets (µs, on bucket edges) ----
    internal const int FeatureBudgetMicroseconds = 512;
    internal const int TotalBudgetMicroseconds = 2048;
    internal const double BackUnderFraction = 0.8;
    internal const int BackUnderMinutes = 2;
    internal const long MinuteMilliseconds = 60_000;

    private sealed class Slot(ComponentSpec spec, int index) {
        internal readonly ComponentSpec Spec = spec;
        internal readonly int Index = index;
        internal readonly int StaggerFrame = FeatureRegistry.StaggerFrame.GetValueOrDefault(spec.Name, 1);
        // Episodes.
        internal bool InEpisode;
        internal long EpisodeStart, LastEpisodeEnd = long.MinValue / 2;
        internal int EpisodeFailures;
        internal readonly long[] Starts = Enumerable.Repeat(long.MinValue / 2, EpisodesToPause).ToArray();
        internal int StartCursor;
        internal volatile bool Paused;
        // Timing.
        internal readonly int[] Buckets = new int[Histogram.Count];
        internal int Calls;
        internal long LastCost;
        internal long FrameCost;
        internal long FrameId = -1;
        internal bool Over;
        internal int UnderStreak;
        internal int LastP95Bucket = -1;
    }

    private readonly Dictionary<string, Slot> slots = new(StringComparer.Ordinal);
    private readonly List<Slot> ordered = [];
    private readonly Func<long> clock;
    private readonly object refusalLock = new();
    private readonly Dictionary<SyncCategory, int> buildRefusals = [];
    private volatile bool huntLanePaused, submarineLanePaused;
    private readonly int[] totalBuckets = new int[Histogram.Count];
    private int totalCalls;
    private bool totalOver;
    private int totalUnderStreak;
    private int totalLastP95Bucket = -1;
    private long frame;
    // 0.0.121 item 4: the frame number of the first frame after the load hold; 0 once the stagger is over (or never started).
    private long staggerFirst;
    private long frameTotal;
    private bool inFrame;
    private long minuteStart;
    private volatile FrameTimeRow[] report = [];

    // Registered slots are made once here and this map is never written again, so the refusal half (any thread)
    // reads it safely; only unregistered names are added later, on the framework thread, to `slots`.
    private readonly Dictionary<string, Slot> registered = new(StringComparer.Ordinal);
    // The framework thread: the constructing thread until the first BeginFrame.
    private int frameThread = Environment.CurrentManagedThreadId;
    private bool OnFrameThread => Environment.CurrentManagedThreadId == frameThread;

    internal FeatureIsolation(Func<long>? clock = null) {
        this.clock = clock ?? (() => Environment.TickCount64);
        minuteStart = this.clock();
        foreach (var spec in FeatureRegistry.All) {
            var slot = new Slot(spec, ordered.Count);
            slots.Add(spec.Name, slot);
            ordered.Add(slot);
            registered.Add(spec.Name, slot);
        }
    }

    // Callbacks (framework thread; the refusal pause may come from the thread that saw the refusal).
    internal Action<ComponentSpec, PausedLane, string>? Paused { get; init; }
    internal Action<ComponentSpec?, int, int>? Slow { get; init; }
    internal Action<ComponentSpec?>? BackUnder { get; init; }
    internal Func<bool> Disposed { get; init; } = static () => false;

    private Slot SlotFor(string component) {
        if (registered.TryGetValue(component, out var slot)) return slot;
        // An unregistered name off the framework thread gets a throwaway slot; `slots` is written on the framework thread only.
        if (!OnFrameThread) return new Slot(FeatureRegistry.Find(component), -1);
        if (slots.TryGetValue(component, out slot)) return slot;
        slot = new Slot(FeatureRegistry.Find(component), ordered.Count);
        slots.Add(component, slot);
        ordered.Add(slot);
        return slot;
    }

    // ---- the Run gate ----

    internal enum Gate : byte { Run, Paused, Deferred }

    internal Gate Enter(string component, out object handle) {
        var slot = SlotFor(component);
        handle = slot;
        if (slot.Paused) return Gate.Paused;
        // The stagger: not yet this component's frame. Not a deferral for budgets, so nothing is added to the frame total.
        if (staggerFirst > 0 && inFrame && OnFrameThread && frame - staggerFirst + 1 < slot.StaggerFrame) return Gate.Deferred;
        if (slot.Spec.Deferrable && inFrame && OnFrameThread && (slot.Over || totalOver) && ((frame + slot.Index) & 1) == 1) {
            // Counted at its last cost, so deferral can't lower the measured total (D4).
            frameTotal += slot.LastCost;
            return Gate.Deferred;
        }
        return Gate.Run;
    }

    // 0.0.121 item 3: frame-thread work a component does outside its Run (presence's send callback) is charged to its row,
    // so its p95 shows the whole frame cost. Framework thread only; never gates, defers or pauses.
    internal void Charge(string component, long elapsedTicks) {
        if (!OnFrameThread || !registered.TryGetValue(component, out var slot)) return;
        Record(slot, elapsedTicks);
    }

    internal void Succeeded(object handle, long elapsedTicks) {
        var slot = (Slot)handle;
        if (!OnFrameThread || slot.Index < 0) return;
        Record(slot, elapsedTicks);
        if (slot.InEpisode) { slot.InEpisode = false; slot.LastEpisodeEnd = clock(); }
    }

    internal void Failed(object handle, long elapsedTicks, Exception error) {
        var slot = (Slot)handle;
        if (!OnFrameThread || slot.Index < 0) return;
        Record(slot, elapsedTicks);
        if (!Counts(error) || slot.Spec.Kind != ComponentKind.Feature || slot.Paused) return;
        var now = clock();
        if (!slot.InEpisode) {
            slot.InEpisode = true;
            if (now - slot.LastEpisodeEnd < EpisodeJoinMilliseconds) {
                // Flicker: the previous episode continues; no new start is counted.
            } else {
                slot.EpisodeStart = now;
                slot.EpisodeFailures = 0;
                slot.Starts[slot.StartCursor] = now;
                slot.StartCursor = (slot.StartCursor + 1) % slot.Starts.Length;
                // The oldest of the last EpisodesToPause starts is the one the cursor now points at.
                if (now - slot.Starts[slot.StartCursor] <= EpisodeWindowMilliseconds) { Pause(slot, PausedLane.None, error.GetType().Name); return; }
            }
        }
        slot.EpisodeFailures++;
        if (slot.EpisodeFailures >= StreakFailures && now - slot.EpisodeStart >= StreakMilliseconds) Pause(slot, PausedLane.None, error.GetType().Name);
    }

    private bool Counts(Exception error) =>
        error is not OperationCanceledException && !(error is ObjectDisposedException && Disposed());

    private void Pause(Slot slot, PausedLane lane, string cause) {
        slot.Paused = true;
        slot.InEpisode = false;
        Paused?.Invoke(slot.Spec, lane, cause);
    }

    // Any thread; an unregistered name is core and never paused.
    internal bool IsPaused(string component) => registered.TryGetValue(component, out var slot) && slot.Paused;

    // ---- the refusal half (any thread) ----

    // Returns true when this refusal paused a lane or component.
    internal bool Refused(SyncCategory category, string? code) {
        if (code is null || !BuildRefusalCodes.Contains(code)) return false;
        string? component = category switch {
            SyncCategory.Travel => "travel upload", SyncCategory.Fate => "FATE upload",
            SyncCategory.Hunt or SyncCategory.Submarine => "private uploads",
            _ => null, // A category with no row (desynthesis, sections, …) pauses nothing.
        };
        if (component is null) return false;
        lock (refusalLock) {
            var count = buildRefusals.GetValueOrDefault(category) + 1;
            buildRefusals[category] = count;
            if (count != RefusalsToPause) return false;
        }
        var spec = FeatureRegistry.Find(component);
        switch (category) {
            case SyncCategory.Hunt: huntLanePaused = true; Paused?.Invoke(spec, PausedLane.Hunt, code); return true;
            case SyncCategory.Submarine: submarineLanePaused = true; Paused?.Invoke(spec, PausedLane.Submarine, code); return true;
            default:
                var slot = registered[component];
                lock (refusalLock) {
                    if (slot.Paused) return false;
                    Pause(slot, PausedLane.None, code);
                }
                return true;
        }
    }

    internal bool LanePaused(PausedLane lane) => lane switch {
        PausedLane.Hunt => huntLanePaused, PausedLane.Submarine => submarineLanePaused, _ => false,
    };

    // ---- point 9: frames, minutes and the report ----

    internal void BeginFrame() {
        frameThread = Environment.CurrentManagedThreadId; frame++; frameTotal = 0; inFrame = true;
        if (staggerFirst > 0 && frame - staggerFirst >= FeatureRegistry.StaggerFrames) staggerFirst = 0;
    }

    // 0.0.121 item 4: called on the frame the load hold ends, before that frame's BeginFrame. That frame is stagger frame 1.
    internal void ReleaseHold() => staggerFirst = frame + 1;

    // Stagger frame number of the current frame (1-based), or 0 when no stagger is running. For tests and the contract.
    internal int StaggerFrameNow => staggerFirst > 0 && inFrame ? (int)(frame - staggerFirst + 1) : 0;

    internal void EndFrame() {
        if (!inFrame) return;
        inFrame = false;
        totalBuckets[Histogram.Bucket(frameTotal)]++;
        totalCalls++;
        var now = clock();
        if (now - minuteStart >= MinuteMilliseconds) { minuteStart = now; Roll(); }
    }

    private void Record(Slot slot, long ticks) {
        slot.LastCost = ticks;
        slot.Buckets[Histogram.Bucket(ticks)]++;
        slot.Calls++;
        if (slot.FrameId != frame) { slot.FrameId = frame; slot.FrameCost = 0; }
        slot.FrameCost += ticks;
        if (inFrame && slot.Spec.Budgeted) frameTotal += ticks;
    }

    private void Roll() {
        foreach (var slot in ordered) {
            if (slot.Calls == 0) { slot.LastP95Bucket = -1; continue; }
            var p95 = Histogram.P95(slot.Buckets, slot.Calls);
            slot.LastP95Bucket = p95;
            Array.Clear(slot.Buckets);
            slot.Calls = 0;
            if (!slot.Spec.Budgeted) continue;
            Step(ref slot.Over, ref slot.UnderStreak, p95, FeatureBudgetMicroseconds, slot.Spec);
        }
        if (totalCalls > 0) {
            var p95 = Histogram.P95(totalBuckets, totalCalls);
            totalLastP95Bucket = p95;
            Array.Clear(totalBuckets);
            totalCalls = 0;
            Step(ref totalOver, ref totalUnderStreak, p95, TotalBudgetMicroseconds, null);
        }
        report = BuildReport();
    }

    // Over after one minute starting at or above the budget; back after 2 minutes ending at or below 80% of it.
    private void Step(ref bool over, ref int underStreak, int p95Bucket, int budgetMicroseconds, ComponentSpec? spec) {
        if (!over) {
            if (Histogram.LowerMicroseconds(p95Bucket) >= budgetMicroseconds) {
                over = true;
                underStreak = 0;
                Slow?.Invoke(spec, Histogram.LowEdge(p95Bucket), Histogram.HighEdge(p95Bucket));
            }
            return;
        }
        if (Histogram.UpperMicroseconds(p95Bucket) <= budgetMicroseconds * BackUnderFraction) {
            if (++underStreak >= BackUnderMinutes) { over = false; underStreak = 0; BackUnder?.Invoke(spec); }
        } else underStreak = 0;
    }

    internal bool IsOver(string component) => slots.TryGetValue(component, out var slot) && slot.Over;
    internal bool TotalOver => totalOver;

    // HighMicroseconds is -1 for the overflow bucket (65.5 ms or more).
    internal sealed record FrameTimeRow(string Label, int LowMicroseconds, int HighMicroseconds, bool Over) {
        internal string Range => HighMicroseconds < 0 ? $"{LowMicroseconds}+ µs" : $"{LowMicroseconds}-{HighMicroseconds} µs";
    }

    // The Advanced tab: worst 8 budgeted components by last minute's p95, then the total. Built once a minute.
    internal FrameTimeRow[] Report => report;

    private FrameTimeRow[] BuildReport() {
        var rows = ordered.Where(slot => slot.Spec.Budgeted && slot.LastP95Bucket >= 0)
            .OrderByDescending(slot => slot.LastP95Bucket).Take(8)
            .Select(slot => new FrameTimeRow(slot.Spec.Label, Histogram.LowEdge(slot.LastP95Bucket), Histogram.HighEdge(slot.LastP95Bucket), slot.Over)).ToList();
        if (totalLastP95Bucket >= 0)
            rows.Add(new FrameTimeRow("All features (per frame)", Histogram.LowEdge(totalLastP95Bucket), Histogram.HighEdge(totalLastP95Bucket), totalOver));
        return [.. rows];
    }

    // Measurement 2: this frame's top components by time, inclusive (containers included).
    internal string FrameBreakdown(int top) => string.Join(", ", ordered.Where(slot => slot.FrameId == frame && slot.FrameCost > 0)
        .OrderByDescending(slot => slot.FrameCost).Take(top)
        .Select(slot => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{slot.Spec.Name} {Histogram.Milliseconds(slot.FrameCost):0.0} ms")));
}

// 0.0.121 item 4, the load hold (handoffs\plugin\DESIGN-TESTING-0121-20261206.md, Reviewer PASS 418119f8 with conditions).
// From StartPreJit until the worker's pre-JIT and sheet warm-up finish, or CapMilliseconds, no component runs; local consent
// is still noted every frame (condition c, in Plugin.OnFrameworkUpdate). The worker and the frame race only at the cap; the
// state word settles it, so exactly one side writes the outcome line.
internal sealed class LoadHold(long startedMilliseconds) {
    internal const long CapMilliseconds = 5_000;
    private const int Holding = 0, WarmedState = 1, CappedState = 2;
    private int state;
    private bool released;

    internal readonly record struct Release(int HeldFrames, long HeldMilliseconds, bool Capped);

    internal int HeldFrames { get; private set; }
    internal bool Released => released;

    // The worker, when the warm-up is done. True: the hold already ended at the cap, so the worker writes the late line itself.
    internal bool Warmed() => Interlocked.CompareExchange(ref state, WarmedState, Holding) == CappedState;

    // Framework thread, once per frame before any component. True: hold this frame. On the frame the hold ends, `release`
    // is set (once); from then on it returns false with no release.
    internal bool Hold(long now, out Release? release) {
        release = null;
        if (released) return false;
        var warmed = Volatile.Read(ref state) == WarmedState;
        if (!warmed) {
            if (now - startedMilliseconds < CapMilliseconds) { HeldFrames++; return true; }
            // At the cap: if the worker finished in between, this is a normal release.
            warmed = Interlocked.CompareExchange(ref state, CappedState, Holding) == WarmedState;
        }
        released = true;
        release = new Release(HeldFrames, now - startedMilliseconds, !warmed);
        return false;
    }
}

// Quarter-octave buckets: edges at 2^(k/4) µs, k = 0..64 (1 µs to 65.5 ms). Bucket 0 is under 1 µs, bucket 65 is 65.5 ms or more.
// 512 µs (k = 36) and 2048 µs (k = 44) are edges.
internal static class Histogram {
    internal const int Edges = 65;
    internal const int Count = Edges + 1;
    private static readonly long[] EdgeTicks = Enumerable.Range(0, Edges)
        .Select(k => (long)Math.Ceiling(Math.Pow(2, k / 4.0) * Stopwatch.Frequency / 1_000_000.0)).ToArray();

    internal static int Bucket(long ticks) {
        int low = 0, high = Edges; // first edge greater than ticks
        while (low < high) { var mid = (low + high) >> 1; if (EdgeTicks[mid] > ticks) high = mid; else low = mid + 1; }
        return low;
    }

    internal static double LowerMicroseconds(int bucket) => bucket <= 0 ? 0 : Math.Pow(2, (bucket - 1) / 4.0);
    internal static double UpperMicroseconds(int bucket) => bucket >= Edges ? double.PositiveInfinity : Math.Pow(2, bucket / 4.0);
    // Whole-µs edges for display: the lower edge floored, the upper edge rounded up, -1 for the overflow bucket.
    internal static int LowEdge(int bucket) => (int)LowerMicroseconds(bucket);
    internal static int HighEdge(int bucket) => bucket >= Edges ? -1 : (int)Math.Ceiling(UpperMicroseconds(bucket));
    internal static long TicksFromMicroseconds(double microseconds) => (long)Math.Round(microseconds * Stopwatch.Frequency / 1_000_000.0);
    internal static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    // The bucket holding the 95th percentile call.
    internal static int P95(int[] buckets, int calls) {
        var need = (int)Math.Ceiling(calls * 0.95);
        var seen = 0;
        for (var b = 0; b < buckets.Length; b++) { seen += buckets[b]; if (seen >= need) return b; }
        return buckets.Length - 1;
    }
}
