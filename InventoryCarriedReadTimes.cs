using System;
using System.Collections.Generic;
using System.Linq;

namespace GillionsGameSync;

// 0.0.129.5 (PP 12-13, relic tracker #1349): when each carried saddlebag was last read, so the Site dates carried bags by
// their real last read and not by the upload. The carried contents' own time (InventoryContainerObservation.ObservedAtUtc)
// moves only when the contents change; a bag opened with the same contents was read again without moving it. The read
// times are kept beside the carried store, per owned character, as plain times. No native read here, and nothing in the
// native fingerprint sets changes: InventoryObservationPolicy (a core file) is used as it is.
internal static class CarriedReadTimePolicy {
    // After InventoryObservationPolicy.Assemble: every carried location loaded in this capture whose contents the store now
    // holds (Assemble remembers every loaded read of at most MaximumCarriedItems rows) was read at nowUtc. Returns whether
    // a read time moved. A clock that moved back never moves a time back, unless the contents changed in this capture.
    internal static bool Record(IEnumerable<ContainerRead> reads, IDictionary<string, InventoryContainerObservation> carried,
        IDictionary<string, DateTime> readTimes, DateTime nowUtc) {
        var moved = false;
        foreach (var read in reads) {
            if (!read.Loaded || read.Items.Length > InventoryObservationPolicy.MaximumCarriedItems
                || !InventoryObservationPolicy.CarriedLocations.Contains(read.Location, StringComparer.Ordinal)
                || !carried.TryGetValue(read.Location, out var stored) || stored is null) continue;
            var changedNow = stored.ObservedAtUtc == nowUtc;
            if (!changedNow && readTimes.TryGetValue(read.Location, out var last) && last >= nowUtc) continue;
            readTimes[read.Location] = nowUtc;
            moved = true;
        }
        return moved;
    }

    // The last read time of each carried location, in UTC: the later of its read time and its contents' time. Settings from
    // before 0.0.129.5 have no read time, so the contents' time is sent. A location with no credible time is left out.
    internal static Dictionary<string, DateTime> CarriedAt(IEnumerable<string> carriedLocations, IDictionary<string, InventoryContainerObservation> carried,
        IDictionary<string, DateTime> readTimes, DateTime nowUtc) {
        var result = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var location in carriedLocations) {
            if (!carried.TryGetValue(location, out var stored) || stored is null) continue;
            if (LastRead(stored.ObservedAtUtc, readTimes.TryGetValue(location, out var read) ? read : null, nowUtc) is { } at) result[location] = at;
        }
        return result;
    }

    internal static DateTime? LastRead(DateTime changedAt, DateTime? readAt, DateTime nowUtc) {
        var (changed, read) = (Credible(changedAt, nowUtc), Credible(readAt, nowUtc));
        return changed is { } c && read is { } r ? (r > c ? r : c) : read ?? changed;
    }

    // A time is credible when, as UTC, it is in 2020 or later and no more than five minutes after now. A setting read back
    // with an unspecified kind is taken as UTC (it was written as UTC); a local time is converted.
    private static DateTime? Credible(DateTime? value, DateTime nowUtc) {
        if (value is not { } time) return null;
        var utc = time.Kind switch {
            DateTimeKind.Local => time.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(time, DateTimeKind.Utc),
            _ => time,
        };
        return utc.Year >= 2020 && utc <= nowUtc.AddMinutes(5) ? utc : null;
    }
}
