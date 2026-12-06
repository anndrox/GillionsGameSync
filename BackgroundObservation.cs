using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;

namespace GillionsGameSync;

internal sealed class BackgroundObservation(Action<string, Exception> warn, FeatureIsolation? isolation = null) {
    private readonly HashSet<(string Component, Type Error, MethodBase? Source)> reported = [];
    private long? lastProgress;

    // Release B: the breaker (point 6) and the frame-time budgets (point 9). Counting lives here, in Run, never in Report.
    internal FeatureIsolation Isolation { get; } = isolation ?? new FeatureIsolation();

    internal bool RecoverIfStalled(long clock, bool paired) {
        if (!paired) {
            lastProgress = null;
            return false;
        }
        lastProgress ??= clock;
        if (clock - lastProgress < 30_000) return false;
        // If recovery itself fails, give it another full interval before retrying.
        lastProgress = clock;
        return true;
    }

    internal void Completed(long clock) {
        if (lastProgress.HasValue) lastProgress = clock;
    }

    // A paused feature is not called (false); a deferred one skips this frame (true, not a failure).
    internal bool Run<T>(string component, T state, DateTime now, Action<T, DateTime> tick) {
        var gate = Isolation.Enter(component, out var handle);
        if (gate == FeatureIsolation.Gate.Paused) return false;
        if (gate == FeatureIsolation.Gate.Deferred) return true;
        var started = Stopwatch.GetTimestamp();
        try {
            tick(state, now);
            Isolation.Succeeded(handle, Stopwatch.GetTimestamp() - started);
            return true;
        } catch (Exception error) {
            Isolation.Failed(handle, Stopwatch.GetTimestamp() - started, error);
            Report(component, error);
            return false;
        }
    }

    // The same gate for a tick that returns a value (Hunt observation); a paused, deferred or failed tick gives `fallback`.
    internal TResult Run<T, TResult>(string component, T state, DateTime now, Func<T, DateTime, TResult> tick, TResult fallback) {
        var gate = Isolation.Enter(component, out var handle);
        if (gate != FeatureIsolation.Gate.Run) return fallback;
        var started = Stopwatch.GetTimestamp();
        try {
            var result = tick(state, now);
            Isolation.Succeeded(handle, Stopwatch.GetTimestamp() - started);
            return result;
        } catch (Exception error) {
            Isolation.Failed(handle, Stopwatch.GetTimestamp() - started, error);
            Report(component, error);
            return fallback;
        }
    }

    // Warn once per component, type and site. Never counts toward a pause (permission keys and upload names come here too).
    internal void Report(string component, Exception error) {
        if (reported.Add((component, error.GetType(), error.TargetSite))) warn(component, error);
    }
}
