using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GillionsGameSync;

// Hunt sync hotfix (12-05): contact, transport retries, pacing, the behind marker,
// the hunt outbox and the sync journal. Framework thread unless stated.
public sealed partial class Plugin {
    private readonly ContactMonitor contact = new();
    private readonly PersonalPacer personalPacer = new();
    private readonly ClockSkew siteClock = new();
    private readonly BehindTracker behind = new();
    private readonly TransportBackoff presenceBackoff = new(), ordinaryBackoff = new(), huntMapBackoff = new(), itemLinkBackoff = new();
    private readonly HuntKillLedger huntKills = new();
    private SyncJournal? journal;
    private volatile string behindLine = "";
    private volatile string exportStatus = "";
    private long nextReliabilityTick;
    private bool ordinaryTransportWait, ordinaryInventoryWait;
    private int huntNotCurrentTries, huntAttempts;
    private bool huntRetryLogged, huntStartedLogged;
    private bool huntInFlight;
    private DateTime huntRetryUtc, nextHuntUtc;
    private bool huntRetryIsTransport;
    private int huntFailures;
    private string huntGrantHash = "";

    private void StartJournal() {
        try {
            if (string.IsNullOrEmpty(configuration.SyncJournalSalt)) { configuration.SyncJournalSalt = Journal.NewSalt(); RequestConfigurationSave(); }
            journal = new SyncJournal(pluginInterface.GetPluginConfigDirectory());
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException) {
            journal = null; // Best effort; sync never depends on it.
        }
    }

    private void JournalAdd(in JournalEntry entry) => journal?.Add(entry);

    // Any failure that reached (or failed to reach) Gillions. Returns the failure kind.
    private SyncFailureKind SyncFailed(SyncCategory category, Exception? error, TimeSpan wait) {
        var kind = TransportRetryPolicy.Classify(error);
        var reason = TransportRetryPolicy.Reason(error);
        var now = Environment.TickCount64;
        if (kind == SyncFailureKind.Transport && contact.Fail(now, reason))
            JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Lost) { Reason = reason });
        if (kind != SyncFailureKind.Local) behind.Pending(category, now, reason);
        JournalAdd(new JournalEntry(DateTime.UtcNow, category, kind == SyncFailureKind.Refusal ? JournalEvent.Dropped : JournalEvent.Retry) {
            Reason = reason, Code = (error as GillionsHttpException)?.ServerCode, Status = (error as GillionsHttpException)?.Status is > 0 and var s ? s : null,
            Wait = wait.TotalSeconds, Next = DateTime.UtcNow + wait,
        });
        return kind;
    }

    // Any successful answer from Gillions. Contact back clears every transport wait.
    private void SyncSucceeded(SyncCategory category) {
        var now = Environment.TickCount64;
        if (contact.Succeed(now) is { } down) {
            var skipped = ClearTransportWaits();
            JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.Back) {
                DownSeconds = (int)down.TotalSeconds, Skipped = skipped.Length > 0 ? skipped : null,
            });
        }
        if (behind.Caught(category, now) is { } episode)
            JournalAdd(new JournalEntry(DateTime.UtcNow, category, JournalEvent.CaughtUp) { Seconds = (int)(episode / 1000) });
    }

    // Contact back or Sync now: skip transport waits for every category. Retry-After,
    // 429 and refusals keep their waits.
    private SyncCategory[] ClearTransportWaits() {
        var skipped = new List<SyncCategory>();
        var now = DateTime.UtcNow;
        if (presenceFailureCount > 0 && contact.Lost == false && nextRetainerPresenceUtc > now) { nextRetainerPresenceUtc = now; skipped.Add(SyncCategory.Presence); }
        presenceBackoff.Clear();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (huntRetryIsTransport && huntRetryUtc > now) { huntRetryUtc = nextHuntUtc = DateTime.MinValue; huntFailures = 0; skipped.Add(SyncCategory.Hunt); }
        huntRetryIsTransport = false;
        foreach (var (resource, retry) in privateRetries)
            if (retry.ClearTransportWait()) skipped.Add(resource == "hunt_bills" ? SyncCategory.Hunt : SyncCategory.Submarine);
        if (travelRetries.ClearTransportWait()) skipped.Add(SyncCategory.Travel);
#if GILLIONS_TEST_BUILD
        if (huntSplitRetry.ClearTransportWait()) skipped.Add(SyncCategory.Hunt);
#endif
        if (fateSender.ClearTransportWait(Environment.TickCount64)) skipped.Add(SyncCategory.Fate);
        if (huntMapBackoff.Failures > 0) { huntMapPoll.Backoff(now, TimeSpan.Zero); huntMapBackoff.Clear(); skipped.Add(SyncCategory.HuntMap); }
        nextPersonalUtc = DateTime.MinValue;
#endif
        if (itemLinkBackoff.Failures > 0) { BackoffItemLinkPoll(TimeSpan.Zero); itemLinkBackoff.Clear(); skipped.Add(SyncCategory.ItemLink); }
        if (ClearOrdinaryTransportWaits()) skipped.Add(SyncCategory.Sections);
        if (ordinaryTransportWait) {
            ordinaryTransportWait = false; ordinaryBackoff.Clear();
            if (activeOwnedState?.PendingGilLedgerEvents.Count > 0) nextGilLedgerUploadUtc = now;
            if (activeOwnedState?.RetainerState.PendingResultEvents.Count > 0) nextRetainerUploadUtc = now;
            if (ordinaryInventoryWait) inventoryUploads.Requeue(now, TimeSpan.Zero);
            ordinaryInventoryWait = false;
            nextAutomaticSyncUtc = now;
            skipped.Add(SyncCategory.Sections);
        }
        return [.. skipped.Distinct()];
    }

    // Sync now (owner rule 3): skips transport waits only, and asks presence first
    // when contact or the permission lease needs it.
    private void SyncNowSkipWaits() {
        var skipped = ClearTransportWaits();
        if (contact.Lost || !permissionAuthority.Fresh(Environment.TickCount64)) {
            presenceBackoff.Clear(); nextRetainerPresenceUtc = DateTime.MinValue;
            if (contact.Lost) skipped = [.. skipped, SyncCategory.Presence];
        }
        JournalAdd(new JournalEntry(DateTime.UtcNow, null, JournalEvent.SyncNow) { Skipped = skipped.Length > 0 ? skipped : null });
    }

    private bool ContactReady(SyncCategory category) => contact.Ready(category, Environment.TickCount64);

    // Once per framework tick, cheap: behind lines, journal flush.
    private void TickReliability(DateTime now) {
        var clock = Environment.TickCount64;
        if (clock < nextReliabilityTick) return;
        nextReliabilityTick = clock + 1000;
        if (loginJournalPending && activeOwnedState is not null && activeRetainerCharacterContentId != 0) {
            loginJournalPending = false;
            JournalAdd(new JournalEntry(now, null, JournalEvent.Login) { Character = Journal.CharacterHash(configuration.SyncJournalSalt, activeRetainerCharacterContentId) });
        }
        foreach (var (category, ms) in behind.NewlyBehind(clock).ToArray())
            JournalAdd(new JournalEntry(now, category, JournalEvent.Behind) { Seconds = (int)(ms / 1000) });
        behindLine = behind.Line(clock, NextTry) ?? "";
        journal?.MaybeFlush(clock);
    }

    private TimeSpan? NextTry(SyncCategory category) {
        var now = DateTime.UtcNow;
        return category switch {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            SyncCategory.Hunt => huntRetryUtc > now ? huntRetryUtc - now : null,
#endif
            SyncCategory.Presence => nextRetainerPresenceUtc > now ? nextRetainerPresenceUtc - now : null,
            _ => contact.Lost && nextRetainerPresenceUtc > now ? nextRetainerPresenceUtc - now : null,
        };
    }

#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // ---- Hunt grant and outbox (P3, P5) ----

    private string? CurrentHuntGrantHash() {
        if (!HasPairedSession || activeOwnedState is null || !PersonalEnabled("hunt_bills")) return null;
        var identity = PermissionIdentity("personalHunts");
        if (SitePermissionOrigin && !HuntSyncOutboxPolicy.Usable(identity)) return null;
        var session = configuration.ActiveSession!;
        return HuntSyncOutboxPolicy.GrantHash(session.Generation, session.DeviceId, identity, configuration.SyncPersonalHunts,
            HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId));
    }

    // Upload floor for hunt rows: the grant's first time under an unchanged grant.
    private DateTime HuntFloor() {
        var freshFrom = FreshFrom("personalHunts");
        if (!HasPairedSession || activeOwnedState is null) return freshFrom;
        return HuntSyncOutboxPolicy.Floor(configuration.HuntSyncOutbox, HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId),
            huntGrantHash.Length > 0 ? huntGrantHash : null, freshFrom);
    }

    // Called from permission reconciliation (framework thread). Explicit revoke or
    // any grant change clears this character's record; lease expiry ("unavailable")
    // is not a change and clears nothing.
    private void ObserveHuntGrant() {
        if (!HasPairedSession || activeOwnedState is null) { huntGrantHash = ""; return; }
        var key = HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId);
        var identity = SitePermissionOrigin ? PermissionIdentity("personalHunts") : "legacy";
        if (SitePermissionOrigin && !HuntSyncOutboxPolicy.Usable(identity)) return;
        var hash = CurrentHuntGrantHash();
        if (hash is null) {
            huntGrantHash = "";
            // Site decided Hunts are off for this device: consent revoked.
            if (HuntSyncOutboxPolicy.ClearCharacter(configuration.HuntSyncOutbox, key)) { huntKills.Clear(); RequestConfigurationSave(); }
            return;
        }
        var fresh = FreshFrom("personalHunts");
        if (HuntSyncOutboxPolicy.Observe(configuration.HuntSyncOutbox, key, hash, fresh == DateTime.MaxValue ? DateTime.UtcNow : fresh)) {
            huntKills.Clear(); RequestConfigurationSave();
        }
        if (huntGrantHash != hash) {
            huntGrantHash = hash;
            huntStartedLogged = false;
            if (HuntFloor() is var floor && floor != DateTime.MaxValue) huntLocal.RestampBelowUtc = floor;
            huntReadForced = true; // P4: read now, so the first upload follows the first presence.
        }
    }

    private void ClearHuntOutbox() {
        huntGrantHash = ""; huntKills.Clear();
        if (HuntSyncOutboxPolicy.ClearAll(configuration.HuntSyncOutbox)) RequestConfigurationSave();
    }

    private bool huntReadForced;

    // ---- Hunt journal and log lines (P10) ----

    private void JournalHuntQueued(string? payload) {
        if (journal is null && !huntRetryLogged && huntKills.Count == 0 && payload is null) return;
        var key = HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId);
        var retained = HuntSyncOutboxPolicy.Counts(payload);
        var pending = HuntSyncOutboxPolicy.Pending(configuration.HuntSyncOutbox, key, retained);
        foreach (var (count, id) in huntKills.Observe(pending, retained)) {
            behind.Pending(SyncCategory.Hunt, Environment.TickCount64);
            JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Queued) {
                Id = id, Queue = huntKills.Count, Bill = count.Bill, Order = count.Order, Target = count.Target, Kills = count.Kills, Of = count.Required,
            });
        }
    }

    private (string Id, HuntKillCount[] Changes) HuntSent(string uploadId, string payload) {
        var key = HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId);
        var counts = HuntSyncOutboxPolicy.Counts(payload);
        var changes = HuntSyncOutboxPolicy.Pending(configuration.HuntSyncOutbox, key, counts);
        huntAttempts++;
        if (changes.Length > 0) {
            JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Sent) {
                Id = uploadId, Queue = huntKills.Count, Carries = huntKills.Carried(changes), Try = huntAttempts,
            });
            log.Information("{Line}", "Gillions Hunt kills sent (" + string.Join(", ",
                changes.Take(8).Select(c => $"bill {c.Bill} target {c.Target}: {c.Kills}/{c.Required}")) + (changes.Length > 8 ? ", ..." : "") + ").");
        }
        return (uploadId, changes);
    }

    private void HuntAcknowledged(string uploadId, string payload, string? receiptJson, int status, long startedTick) {
        var key = HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId);
        var counts = HuntSyncOutboxPolicy.Counts(payload);
        var changes = HuntSyncOutboxPolicy.Pending(configuration.HuntSyncOutbox, key, counts);
        var elapsed = (int)Math.Clamp(Environment.TickCount64 - startedTick, 0, int.MaxValue);
        if (huntGrantHash.Length > 0 && HuntSyncOutboxPolicy.Acknowledge(configuration.HuntSyncOutbox, key, huntGrantHash, counts)) RequestConfigurationSave();
        huntKills.Acknowledged(counts);
        if (changes.Length > 0 || huntRetryLogged) {
            DateTime? received = null; bool? unchanged = null; string? receipt = null;
            try {
                using var doc = System.Text.Json.JsonDocument.Parse(receiptJson ?? "{}");
                var root = doc.RootElement;
                if (root.TryGetProperty("receivedAt", out var r) && r.TryGetDateTime(out var at)) received = at.ToUniversalTime();
                if (root.TryGetProperty("unchanged", out var u) && u.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False) unchanged = u.GetBoolean();
                if (root.TryGetProperty("snapshotId", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String) receipt = Journal.ReceiptId(id.GetString());
            } catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException) { }
            JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Acked) {
                Id = uploadId, Queue = huntKills.Count, Milliseconds = elapsed, Status = status, Received = received, Unchanged = unchanged, Receipt = receipt,
            });
            if (changes.Length > 0) log.Information("{Line}", $"Gillions Hunt kills received by Gillions ({changes.Length}, {elapsed} ms).");
        }
        if (huntRetryLogged) log.Information("{Line}", $"Gillions Hunt uploads caught up after {huntAttempts} attempts.");
        if (!huntStartedLogged) {
            huntStartedLogged = true;
            var bills = counts.Select(c => c.Bill).Distinct().Count();
            log.Information("{Line}", $"Gillions Hunt uploads started (first contact, {bills} bills).");
            JournalAdd(new JournalEntry(DateTime.UtcNow, SyncCategory.Hunt, JournalEvent.Started) { Queue = bills });
        }
        huntRetryLogged = false; huntAttempts = 0;
        SyncSucceeded(SyncCategory.Hunt);
    }

    // Hunt coverage failure schedule (replaces the 120-900 s wait for transport):
    //  - "not current": re-sample and resend after 1 s, up to 3 times;
    //  - transport: 5, 15, 30, 60 s, then the existing 60·2^n schedule;
    //  - Retry-After / 429 and other answers: unchanged.
    private TimeSpan HuntRetryDelay(Exception? error) {
        if (error is GillionsHttpException { HuntCoverageNotCurrent: true } && ++huntNotCurrentTries <= 3) {
            huntRetryIsTransport = false;
            return TimeSpan.FromSeconds(1);
        }
        var kind = TransportRetryPolicy.Classify(error);
        var serverWait = (error as GillionsHttpException)?.RetryAfter ?? TimeSpan.Zero;
        TimeSpan delay;
        if (kind is SyncFailureKind.Transport || error is GillionsHttpException { HuntCoverageNotCurrent: true }) {
            // After the four short steps the existing schedule starts again from its first step (120 s).
            var existing = PersonalSyncPolicy.RetrySeconds(Math.Max(1, huntFailures - TransportRetryPolicy.ShortSeconds.Length + 1));
            delay = huntFailures < TransportRetryPolicy.ShortSeconds.Length
                ? TransportRetryPolicy.Jittered(TransportRetryPolicy.Seconds(huntFailures, existing))
                : ResourceRetry.WithJitter(TimeSpan.FromSeconds(existing));
            huntRetryIsTransport = true;
        } else {
            var existing = ResourceRetry.WithJitter(TimeSpan.FromSeconds(PersonalSyncPolicy.RetrySeconds(huntFailures + 1)));
            delay = existing > serverWait ? existing : serverWait; huntRetryIsTransport = false;
        }
        huntFailures++;
        return delay;
    }

    private void LogHuntRetry(Exception? error, TimeSpan delay) {
        if (huntRetryLogged) return;
        huntRetryLogged = true;
        log.Information("{Line}", $"Gillions Hunt upload will retry in {Math.Ceiling(delay.TotalSeconds)} s ({Journal.ReasonText(TransportRetryPolicy.Reason(error))}).");
    }
#endif

    // ---- Export (Settings → Advanced) ----

    private void ExportSyncLog(string? folder = null) {
        if (journal is not { } current) { exportStatus = "Sync log is unavailable."; return; }
        var target = folder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var game = dataManager.GameData.Repositories.TryGetValue("ffxiv", out var repository) ? repository.Version : null;
        var header = new JournalHeader(PluginVersion, IsTesting ? "Testing" : "Stable", DateTime.UtcNow, game,
            typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetName().Version?.ToString());
        exportStatus = "Exporting sync log…";
        _ = Task.Run(() => {
            try { exportStatus = "Sync log saved: " + current.Export(target, header); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) {
                exportStatus = "Sync log could not be saved (" + error.GetType().Name + ").";
            }
        });
    }
}
