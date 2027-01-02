using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Reflection;

namespace GillionsGameSync;

// #1967: one clock for the whole plugin, on Gillions' time. A PC clock that is fast, slow or moved never changes what Game
// Sync sends, and nobody has to correct Windows.
//
// The measure is the time a presence answer names (SiteTime), written somewhere between the request and the answer. So Gillions'
// clock was between that time and that time + its rounding + the round trip when the answer arrived. The clock is set to the lower
// end, so a time it gives is never later than Gillions' own; it then runs on the stopwatch, which a change of the Windows clock does not touch. It runs 0.02 % slow, more than
// a PC's stopwatch is off, and each answer that shows a later lower end moves it up again.
//
// Before the first answer the clock starts at the PC's time and is not Settled: nothing with an observation time is sent. What was
// recorded meanwhile is moved once, by the measured difference (ClockRepair).

// The time an answer names. X-Gillions-Time is the clock of the site itself, the one that judges our uploads, in milliseconds. Date has
// whole seconds and comes from the outermost proxy, so it counts only when the other is missing or not as agreed.
internal readonly record struct SiteTime(DateTime Utc, TimeSpan Rounding) {
    internal const string Header = "X-Gillions-Time";
    internal static readonly TimeSpan WholeSeconds = TimeSpan.FromSeconds(1);

    internal static SiteTime FromDate(DateTimeOffset date) => new(date.UtcDateTime, WholeSeconds);

    // Only the exact origin's answer says anything about Gillions' clock.
    internal static SiteTime? Read(HttpResponseMessage response, string origin) {
        if (response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) != origin) return null;
        if (response.Headers.TryGetValues(Header, out var values) && values.ToArray() is [var value]
            && DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var exact))
            return new(exact, TimeSpan.Zero);
        return response.Headers.Date is { } date ? FromDate(date) : null;
    }
}

internal sealed class GillionsClock {
    internal const double Slow = 0.0002;
    internal static readonly TimeSpan LongestRoundTrip = TimeSpan.FromSeconds(30);
    // A difference between the Windows clock and the stopwatch of more than this since the last look: the clock was changed,
    // or the PC slept. The next answer measures again.
    internal static readonly TimeSpan JumpTolerance = TimeSpan.FromSeconds(2);

    private readonly object gate = new();
    private readonly Func<TimeSpan> elapsed;
    private readonly Func<DateTime> wall;
    private DateTime anchor;
    private TimeSpan anchorAt;
    private DateTime lookWall;
    private TimeSpan lookAt;
    private bool settled;
    private DateTime unsettledFrom;

    internal GillionsClock(Func<TimeSpan>? elapsed = null, Func<DateTime>? wall = null) {
        var started = Stopwatch.GetTimestamp();
        this.elapsed = elapsed ?? (() => Stopwatch.GetElapsedTime(started));
        this.wall = wall ?? (() => DateTime.UtcNow);
        anchor = lookWall = unsettledFrom = this.wall();
        anchorAt = lookAt = this.elapsed();
    }

    internal TimeSpan Elapsed => elapsed();
    internal DateTime UtcNow { get { lock (gate) return At(elapsed()); } }
    internal bool Settled { get { lock (gate) return settled; } }
    // How far the Windows clock is ahead (+) or behind (-), for the sync log and Support only. Null before the first answer.
    internal double? PcAheadSeconds { get { lock (gate) return settled ? (wall() - At(elapsed())).TotalSeconds : null; } }

    private DateTime At(TimeSpan at) => anchor + (at - anchorAt) * (1 - Slow);

    // One presence answer: the time it names, and the stopwatch when the request left and when the answer's headers arrived.
    internal ClockChange Observe(SiteTime? time, TimeSpan sent, TimeSpan received) {
        lock (gate) {
            var roundTrip = received - sent;
            if (roundTrip < TimeSpan.Zero || roundTrip > LongestRoundTrip) return default;
            var first = !settled;
            var from = unsettledFrom;
            // An answer without a time can't correct anything: the PC's time stands, as it always did.
            if (time is not { } at) { settled = true; return new(first, from, TimeSpan.Zero, false); }
            var earliest = at.Utc;
            var latest = earliest + at.Rounding + roundTrip;
            var shown = At(received);
            settled = true;
            if (!first && shown >= earliest && shown <= latest) return default;
            anchor = earliest; anchorAt = received;
            return new(first, from, earliest - shown, shown > earliest + SiteTime.WholeSeconds + roundTrip);
        }
    }

    // Once a second: true when the Windows clock moved against the stopwatch. Time runs on meanwhile; the next answer measures.
    internal bool Jumped() {
        lock (gate) {
            var (wallNow, now) = (wall(), elapsed());
            var moved = wallNow - lookWall - (now - lookAt);
            lookWall = wallNow; lookAt = now;
            if (moved.Duration() <= JumpTolerance) return false;
            if (settled) { settled = false; unsettledFrom = At(now); }
            return true;
        }
    }
}

// First: the clock was not settled before this answer. From: the first time given while it wasn't. Step: what the answer moved it
// by. WasAhead: the time shown before was over a second later than Gillions' clock can have been, so it was wrong and not just rounded, or
// taken from a proxy whose clock differs a little.
internal readonly record struct ClockChange(bool First, DateTime From, TimeSpan Step, bool WasAhead) {
    internal static readonly TimeSpan Noticeable = TimeSpan.FromSeconds(1);
    // The times that were in the settings when the plugin started. An earlier session recorded them, so they never move: on a PC that
    // is behind they can lie after this session's start and still be old. Null: not known, then no time moves.
    internal IReadOnlySet<DateTime>? Kept { get; init; }
    // Not an answer: the repair only lists the times it comes to, and changes none (PluginConfiguration.TimesAtStart).
    internal HashSet<DateTime>? List { get; init; }
}

internal static class SiteClock {
    internal static GillionsClock Shared { get; } = new();
    internal static DateTime UtcNow => Shared.UtcNow;
    internal static DateTimeOffset OffsetNow => new(UtcNow, TimeSpan.Zero);
    internal static DateTime LocalNow => UtcNow.ToLocalTime();
}

// What an answer that moves the clock does to times recorded before it.
internal static partial class ClockRepair {
    // A time this session recorded while the clock was not settled moves by the measured difference, once. Any time still later
    // than now (an older version on a PC that was ahead kept it) becomes now: no kept time may hold back a newer read. An earlier
    // time, and one an earlier session kept, never moves, so an old observation never looks new.
    internal static DateTime Time(DateTime value, ClockChange change, DateTime now) {
        if (value == DateTime.MinValue || value == DateTime.MaxValue) return value;
        if (change.List is { } list) { list.Add(value); return value; }
        var ours = change.First && change.Kept is { } kept && !kept.Contains(value);
        var moved = ours && value >= change.From && value <= now - change.Step ? value + change.Step : value;
        return moved > now ? now : moved;
    }

    internal static DateTime? Time(DateTime? value, ClockChange change, DateTime now) =>
        value is { } at ? Time(at, change, now) : null;

    internal static void Each<T>(System.Collections.Generic.List<T>? rows, Func<T, T> repair) {
        for (var index = 0; index < (rows?.Count ?? 0); index++) rows![index] = repair(rows[index]);
    }

    // The clock moved back: a wait planned on the earlier time would last that much longer. Every DateTime field of our own
    // objects, reached from `roots`, that is later than now becomes now, so the wait simply ends. Kept settings are not ours to
    // walk here (`except`): Time handles them by name.
    internal static int EndWaits(DateTime now, IEnumerable<object> roots, params object?[] except) {
        var own = typeof(ClockRepair).Assembly;
        var seen = new HashSet<object>(except.OfTypeObject(), ReferenceEqualityComparer.Instance);
        var open = new Stack<object>(roots);
        var ended = 0;
        while (open.TryPop(out var item)) {
            if (!seen.Add(item)) continue;
            var type = item as Type ?? item.GetType();
            var target = item is Type ? null : item;
            var flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly
                | (target is null ? BindingFlags.Static : BindingFlags.Instance);
            for (var at = type; at is not null && at.Assembly == own; at = at.BaseType) {
                foreach (var field in at.GetFields(flags)) {
                    if (field.IsLiteral || field.IsInitOnly && (target is null || field.FieldType == typeof(DateTime))) continue;
                    if (field.FieldType == typeof(DateTime) || field.FieldType == typeof(DateTime?)) {
                        if (field.GetValue(target) is not DateTime value || value == DateTime.MaxValue || value <= now) continue;
                        field.SetValue(target, now); ended++;
                    } else if (!field.FieldType.IsValueType && field.FieldType.Assembly == own && !typeof(Delegate).IsAssignableFrom(field.FieldType)
                        && field.GetValue(target) is { } next) {
                        open.Push(next);
                    }
                }
            }
        }
        return ended;
    }

    private static IEnumerable<object> OfTypeObject(this object?[] items) {
        foreach (var item in items) if (item is not null) yield return item;
    }
}
