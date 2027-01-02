#if GILLIONS_TEST_BUILD
using System;

namespace GillionsGameSync;

public sealed partial class Plugin {
    // Testing 0.0.129.3 (Forgejo #1350 items 1-5): each housing storage change goes to the diagnostics, the Dalamud log and the
    // sync log (Support > Export sync log). Local only: nothing here queues, selects or sends anything.
    private void ReportHousing(HousingRead read, HousingContainerRead[] changed, bool house) {
        var now = SiteClock.UtcNow;
        if (house) {
            var line = HousingStoragePolicy.Line(read);
            RecordDiagnostic(line);
            log.Information("{Line}", line);
            JournalAdd(new JournalEntry(now, null, JournalEvent.Housing) {
                Route = new JournalHousing(HousingStoragePolicy.WhereText(read.Where), read.Own, read.Permission, read.Apartment, read.Room,
                    read.House, read.Containers.Length, read.Error),
            });
        }
        foreach (var container in changed) {
            var line = HousingStoragePolicy.Line(container);
            RecordDiagnostic(line);
            log.Information("{Line}", line);
            JournalAdd(new JournalEntry(now, null, JournalEvent.HousingContainer) {
                Route = new JournalHousingContainer(container.Name, container.Loaded, container.Size, container.Used, container.Known, container.Items, read.House) { Absent = container.Absent },
            });
        }
    }

    // A Housing* window set up or closing, by addon name.
    private void ReportHousingWindow(string addon, string when) {
        var line = $"Gillions housing storage: window {addon} {when}.";
        RecordDiagnostic(line);
        log.Information("{Line}", line);
        JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.HousingWindow) { Route = new JournalHousingWindow(addon, when) });
    }
}
#endif
