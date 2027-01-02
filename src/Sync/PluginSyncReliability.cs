using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GillionsGameSync;

// Hunt sync hotfix: contact, transport retries, pacing, the behind marker,
// the hunt outbox and the sync journal. Framework thread unless stated.
public sealed partial class Plugin {
    private readonly ContactMonitor contact = new();
    private readonly PersonalPacer personalPacer = new();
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
    // Release A: health dot (point 3) and the self-check line (point 7).
    private readonly SyncHealth health = new();
    private volatile int healthLevel;
    private string healthTooltip = "";
    private long healthTooltipAt = long.MinValue / 2;
    private int selfCheckState; // 0 none, 1 reported "not yet", 2 reported contact OK
    private SelfCheckFacts? lastSelfCheck;

    private void StartJournal() {
        try {
            if (string.IsNullOrEmpty(configuration.SyncJournalSalt)) { configuration.SyncJournalSalt = Journal.NewSalt(); RequestConfigurationSave(); }
            // No folder (a host or test that gives none): no journal, the same best-effort path as an IO error; a SyncJournal
            // without a folder would throw on its first write (CI red at 89f37eb, when "measure off" reached it).
            var folder = pluginInterface.GetPluginConfigDirectory();
            journal = string.IsNullOrEmpty(folder) ? null : new SyncJournal(folder);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException) {
            journal = null; // Best effort; sync never depends on it.
        }
    }

    private void JournalAdd(in JournalEntry entry) => journal?.Add(entry);

    private readonly RefusalLineGate refusalLines = new();

    // Any failure that reached (or failed to reach) Gillions. Returns the failure kind.
    private SyncFailureKind SyncFailed(SyncCategory category, Exception? error, TimeSpan wait) {
        var kind = TransportRetryPolicy.Classify(error);
        var reason = TransportRetryPolicy.Reason(error);
        var now = Environment.TickCount64;
        if (kind == SyncFailureKind.Transport && contact.Fail(now, reason))
            JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.Lost) { Reason = reason });
        // Any Gillions JSON answer, even a refusal or "busy", proves contact.
        if (TransportRetryPolicy.SiteAnswer(error)) ContactProven(now);
        if (kind != SyncFailureKind.Local) behind.Pending(category, now, reason);
        // A refusal the category re-samples (hunt "not current" and the like) is a retry, not a drop.
        var dropped = TransportRetryPolicy.FailureEvent(error) == JournalEvent.Dropped;
        if (dropped) health.Refused(category, (error as GillionsHttpException)?.ServerCode);
        // Release B point 6: "this build can't send it" 3 times pauses only the matching lane (any thread).
        Isolation.Refused(category, (error as GillionsHttpException)?.ServerCode);
        // 0.0.121 item 2: a refusal read elsewhere (presence, sections, links) gets the same one line; one already
        // written at its read point within 60 s is not repeated. Never the journal.
        if (error is GillionsSyncRejectedException refused && refusalLines.Allow(refused, now) is { } line)
            log.Information("{Line}", line);
        JournalAdd(new JournalEntry(SiteClock.UtcNow, category, dropped ? JournalEvent.Dropped : JournalEvent.Retry) {
            Reason = reason, Code = (error as GillionsHttpException)?.ServerCode, Status = (error as GillionsHttpException)?.Status is > 0 and var s ? s : null,
            Wait = wait.TotalSeconds, Next = SiteClock.UtcNow + wait,
        });
        return kind;
    }

    // Any successful answer from Gillions. Contact back clears every transport wait.
    private void SyncSucceeded(SyncCategory category) {
        var now = Environment.TickCount64;
        ContactProven(now);
        health.Accepted(category);
        if (behind.Caught(category, now) is { } episode)
            JournalAdd(new JournalEntry(SiteClock.UtcNow, category, JournalEvent.CaughtUp) { Seconds = (int)(episode / 1000) });
    }

    // Contact is back: transport waits end, and the categories are released in order
    // after a random 0-3 s start.
    private void ContactProven(long now) {
        if (contact.Succeed(now) is not { } down) return;
        var skipped = ClearTransportWaits();
        JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.Back) {
            DownSeconds = (int)down.TotalSeconds, Skipped = skipped.Length > 0 ? skipped : null,
        });
    }

    // The user switched a category off: it must not show as behind or refused.
    private void ForgetSyncCategory(SyncCategory category) { behind.Forget(category); health.Accepted(category); }

    // Contact back or Sync now: skip transport waits for every category. Retry-After,
    // 429 and refusals keep their waits.
    private SyncCategory[] ClearTransportWaits() {
        var skipped = new List<SyncCategory>();
        var now = SiteClock.UtcNow;
        if (presenceFailureCount > 0 && contact.Lost == false && nextRetainerPresenceUtc > now) { nextRetainerPresenceUtc = now; skipped.Add(SyncCategory.Presence); }
        presenceBackoff.Clear();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (huntRetryIsTransport && huntRetryUtc > now) { huntRetryUtc = nextHuntUtc = DateTime.MinValue; huntFailures = 0; skipped.Add(SyncCategory.Hunt); }
        huntRetryIsTransport = false;
        foreach (var (resource, retry) in privateRetries)
            if (retry.ClearTransportWait()) skipped.Add(resource == "hunt_bills" ? SyncCategory.Hunt : SyncCategory.Submarine);
        if (travelRetries.ClearTransportWait()) skipped.Add(SyncCategory.Travel);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (huntSplitRetry.ClearTransportWait()) skipped.Add(SyncCategory.Hunt);
#endif
        if (fateSender.ClearTransportWait(Environment.TickCount64)) skipped.Add(SyncCategory.Fate);
        if (huntMapBackoff.Failures > 0) { huntMapPoll.Backoff(now, TimeSpan.Zero); huntMapBackoff.Clear(); skipped.Add(SyncCategory.HuntMap); }
        nextPersonalUtc = DateTime.MinValue;
#endif
        if (itemLinkBackoff.Failures > 0) { BackoffItemLinkPoll(TimeSpan.Zero); itemLinkBackoff.Clear(); skipped.Add(SyncCategory.ItemLink); }
        // A refused link poll is one cheap request; Sync now and a returning connection ask again, and a
        // refusal that still holds pauses it again.
        else if (itemLinkRefusalPause) { BackoffItemLinkPoll(TimeSpan.Zero); skipped.Add(SyncCategory.ItemLink); }
        itemLinkRefusalPause = false;
        if (ClearOrdinaryTransportWaits()) skipped.Add(SyncCategory.Sections);
        if (ordinaryTransportWait) {
            ordinaryTransportWait = false; ordinaryBackoff.Clear();
            if (activeOwnedState?.PendingGilLedgerEvents.Count > 0) nextGilLedgerUploadUtc = now;
            if (EarnedAchievementsWaiting) earnedAchievements.At(now);
            if (activeOwnedState?.RetainerState.PendingResultEvents.Count > 0) nextRetainerUploadUtc = now;
            if (ordinaryInventoryWait) inventoryUploads.Requeue(now, TimeSpan.Zero);
            ordinaryInventoryWait = false;
            nextAutomaticSyncUtc = now;
            skipped.Add(SyncCategory.Sections);
        }
        return [.. skipped.Distinct()];
    }

    // Sync now: skips transport waits only, and asks presence first
    // when contact or the permission lease needs it.
    private void SyncNowSkipWaits() {
        var skipped = ClearTransportWaits();
        if (contact.Lost || !permissionAuthority.Fresh(Environment.TickCount64)) {
            presenceBackoff.Clear(); nextRetainerPresenceUtc = DateTime.MinValue;
            if (contact.Lost) skipped = [.. skipped, SyncCategory.Presence];
        }
        JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.SyncNow) { Skipped = skipped.Length > 0 ? skipped : null });
    }

    // #1967: nothing leaves before Gillions' answer has settled the clock; presence, which measures it, doesn't ask here.
    private bool ContactReady(SyncCategory category) => SiteClock.Shared.Settled && contact.Ready(category, Environment.TickCount64);

    // The first answer is on its way. Not without contact: then a Sync now runs and says what is wrong.
    private bool ClockPending => !SiteClock.Shared.Settled && !contact.Lost && HasPairedSession && activeOwnedState is not null;

    private HashSet<DateTime>? timesAtStart; // what the settings held when the plugin started (ClockChange.Kept)

    // Framework thread, before anything else of a presence answer is used. False when the clock had been ahead: the
    // session starts over: nothing read or planned on the earlier time may stay, and presence asks again at once.
    private bool ClockMeasured(ClockChange change) {
        change = change with { Kept = timesAtStart };
        if (!change.First && !change.WasAhead && change.Step <= ClockChange.Noticeable) return true;
        var now = SiteClock.UtcNow;
        configuration.RepairTimes(change, now);
        GcMissionsStore.Repair(change, now);
        RequestConfigurationSave();
        JournalAdd(new JournalEntry(now, null, JournalEvent.ClockSet) { Wait = SiteClock.Shared.PcAheadSeconds });
        if (!change.WasAhead) return true;
        var (character, generation, pressed) = (activeRetainerCharacterContentId, activeGeneration, syncNowQueue.Queued);
        ResetSessionContext(character, samePairing: true);
        activeGeneration = generation; // as in the observation recovery
        ClockRepair.EndWaits(now, [this, typeof(NativeInventoryCollector)], configuration);
        // The reset forgets the character, and finding it again resets once more: that happens here, not on the next frame, where it
        // would drop the press. A Sync now that waits for this answer still goes, for the same character and pairing only.
        RefreshSessionContext();
        if (pressed && activeRetainerCharacterContentId == character && activeGeneration == generation) syncNowQueue.Press();
        return false;
    }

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
        healthLevel = (int)health.Level(contact, behind, clock);
        // #1967: the Windows clock moved or the PC slept: presence measures again before anything with a time is sent.
        if (SiteClock.Shared.Jumped() && HasPairedSession) nextRetainerPresenceUtc = now;
        if (selfCheckState == 0 && !loginJournalPending && !HasPairedSession) ReportSelfCheck(null, null, null);
        journal?.MaybeFlush(clock);
    }

    private TimeSpan? NextTry(SyncCategory category) {
        var now = SiteClock.UtcNow;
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

    // 0.0.121 item 1: one INF line per session for each distinct set of kept bills an upload leaves out because an older
    // build observed them. Bill numbers and versions only. Called only where a Hunt upload has just been prepared.
    private string huntSkipNoted = "";
    private void NoteSkippedHuntBills(string key, DateTime floor) {
        var skipped = new HuntBillRetentionPolicy(configuration.HuntBills).SkippedForVersion(key, floor);
        if (skipped.Length == 0) return;
        var text = string.Join(", ", skipped.Select(s => FormattableString.Invariant($"bill {s.BillTypeId} ({s.CollectorVersion})")));
        if (text == huntSkipNoted) return;
        huntSkipNoted = text;
        log.Information("{Line}", $"Gillions Hunt upload skips bills kept from an older Game Sync: {text}. Gillions can't check them against {HuntBillRetentionPolicy.RunningCollectorVersion}.");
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
        if (HuntSyncOutboxPolicy.Observe(configuration.HuntSyncOutbox, key, hash, fresh == DateTime.MaxValue ? SiteClock.UtcNow : fresh)) {
            huntKills.Clear(); RequestConfigurationSave();
        }
        if (huntGrantHash != hash) {
            huntGrantHash = hash;
            huntStartedLogged = false;
            if (HuntFloor() is var floor && floor != DateTime.MaxValue) huntLocal.RestampBelowUtc = floor;
            huntReadForced = true; // P4: read now, so the first upload follows the first presence.
        }
    }

    // Every switch to off (explicit, legacy or the local toggle) drops
    // this character's pending counts, so off-then-on can't send rows from before the off.
    // A lease lapse ("unavailable") is the outage case and keeps them.
    private void DropHuntOutboxAtOff(string identity) {
        if (identity.StartsWith("unavailable", StringComparison.Ordinal) || PersonalEnabled("hunt_bills")) return;
        huntGrantHash = ""; huntKills.Clear();
        if (HasPairedSession && activeOwnedState is not null
            && HuntSyncOutboxPolicy.ClearCharacter(configuration.HuntSyncOutbox, HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId)))
            RequestConfigurationSave();
    }

    private void ClearHuntOutbox() {
        huntGrantHash = ""; huntKills.Clear();
        if (HuntSyncOutboxPolicy.ClearAll(configuration.HuntSyncOutbox)) RequestConfigurationSave();
    }

    private bool huntReadForced;

    // ---- Hunt journal and log lines (P10) ----

    // 0.0.125: the gate for the queued line below only, a line in this PC's journal. PersonalEnabled("hunt_bills")
    // with the held rule on its permission half: the last decision received still counts after its 30 s lease lapses, so a
    // kill made offline is journalled. An answer from Gillions (Invalidate) or a new pairing (Bind) ends it.
    // 0.0.126 (lost kills): the same gate as the held kills. The permission half holds while the decision is
    // valid, not only once contact is lost (a presence request can hang past the lease first), and the retention half also
    // admits kills held in memory with local retention off (HuntBills.cs HoldAdmitted). Uploads and the forced read keep
    // PersonalEnabled: a lapsed lease sends nothing.
    private bool HuntJournalEnabled => !SitePermissionOrigin ? PersonalEnabled("hunt_bills")
        : HasPairedSession && activeOwnedState is not null
            && permissionAuthority.AllowsHeld("personalHunts", configuration.SyncPersonalHunts, held: true, Environment.TickCount64)
            && (configuration.HuntBills.LocalRetentionEnabled || ExplicitPermission("personalHunts") || huntLocal.HoldAdmitted);

    private void JournalHuntQueued(string? payload) {
        if (journal is null && !huntRetryLogged && huntKills.Count == 0 && payload is null) return;
        var key = HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId);
        var retained = HuntSyncOutboxPolicy.Counts(payload);
        var pending = HuntSyncOutboxPolicy.Pending(configuration.HuntSyncOutbox, key, retained);
        foreach (var (count, id) in huntKills.Observe(pending, retained)) {
            behind.Pending(SyncCategory.Hunt, Environment.TickCount64);
            JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Hunt, JournalEvent.Queued) {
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
            JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Hunt, JournalEvent.Sent) {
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
            JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Hunt, JournalEvent.Acked) {
                Id = uploadId, Queue = huntKills.Count, Milliseconds = elapsed, Status = status, Received = received, Unchanged = unchanged, Receipt = receipt,
            });
            if (changes.Length > 0) log.Information("{Line}", $"Gillions Hunt kills received by Gillions ({changes.Length}, {elapsed} ms).");
        }
        if (huntRetryLogged) log.Information("{Line}", $"Gillions Hunt uploads caught up after {huntAttempts} attempts.");
        if (!huntStartedLogged) {
            huntStartedLogged = true;
            var bills = counts.Select(c => c.Bill).Distinct().Count();
            log.Information("{Line}", $"Gillions Hunt uploads started (first contact, {bills} bills).");
            JournalAdd(new JournalEntry(SiteClock.UtcNow, SyncCategory.Hunt, JournalEvent.Started) { Queue = bills });
        }
        huntRetryLogged = false; huntAttempts = 0;
        SyncSucceeded(SyncCategory.Hunt);
    }

    // Hunt coverage failure schedule (replaces the 120-900 s wait for transport):
    //  - "not current": re-sample and resend after 1 s, up to 3 times, then 5, 15, 30, 60 s and
    //    60 s from then on, never the long schedule (a slow uplink);
    //  - transport: 5, 15, 30, 60 s, then the existing 60·2^n schedule;
    //  - a Gillions 5xx or 429 with Retry-After of at most 60 s (SITE_BUSY): max(Retry-After, the
    //    5, 15, 30, 60 s step +0-20%), the step capped at 60 s;
    //  - a longer Retry-After and other answers: unchanged.
    private TimeSpan HuntRetryDelay(Exception? error) {
        if (error is GillionsHttpException { HuntCoverageNotCurrent: true }) {
            var tries = huntNotCurrentTries++;
            huntRetryIsTransport = tries >= 3;
            return tries < 3 ? TimeSpan.FromSeconds(1) : TransportRetryPolicy.NotCurrentWait(tries);
        }
        var kind = TransportRetryPolicy.Classify(error);
        var serverWait = (error as GillionsHttpException)?.RetryAfter ?? TimeSpan.Zero;
        TimeSpan delay;
        if (TransportRetryPolicy.ShortServerWait(error)) {
            // A short Gillions busy (SITE_BUSY 503, 429, Retry-After ≤ 60 s): the short steps, never 120 s+.
            delay = TransportRetryPolicy.ShortServerWaitDelay(huntFailures, serverWait);
            huntRetryIsTransport = false;
        } else if (kind is SyncFailureKind.Transport) {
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

    // ---- Health dot and self-check (release A) ----

    private SyncHealthLevel HealthLevel => (SyncHealthLevel)healthLevel;

    // Built only while the dot is hovered, at most once a second.
    private string HealthTooltip() {
        var clock = Environment.TickCount64;
        if (clock - healthTooltipAt >= 1000) {
            healthTooltip = health.Tooltip(contact, behind, clock, NextTry);
            healthTooltipAt = clock;
        }
        return healthTooltip;
    }

    // Unlink: nothing is refused or behind for a device that no longer syncs.
    private void ClearSyncHealth() { health.Clear(); behind.Clear(); healthLevel = (int)SyncHealthLevel.Green; }

    private static readonly (NativeFamily Family, string Name)[] SelfCheckFamilies =
        [(NativeFamily.Hunt, "Hunt"), (NativeFamily.Travel, "Travel"), (NativeFamily.Fate, "FATE"), (NativeFamily.Submarine, "Submarine")];

    private static string? DalamudVersion => typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetName().Version?.ToString();
    private string? GameBuildVersion => dataManager.GameData.Repositories.TryGetValue("ffxiv", out var repository) ? repository.Version : null;

    private SelfCheckFacts SelfCheckNow(bool? contactOk, Exception? error, int? milliseconds) {
        var game = GameBuildVersion;
        string[] supported = [.. SelfCheckFamilies.Where(f => NativeCompatibility.SupportsRuntime(f.Family, game)).Select(f => f.Name)];
        (string, bool)[] personal = [];
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (HasPairedSession) personal = [("Hunts", PersonalEnabled("hunt_bills")), ("Submarines", PersonalEnabled("submarine_personal"))];
#endif
        return new(PluginVersion, IsTesting ? "Testing" : "Stable", game, supported, DalamudVersion, HasPairedSession,
            HasPairedSession ? contactOk : null, milliseconds, error is null ? JournalReason.None : TransportRetryPolicy.Reason(error), personal, journal is not null,
            SiteClock.Shared.PcAheadSeconds);
    }

    // One line per session after the first presence (or at login when not paired);
    // if that first presence failed, once more when contact succeeds.
    private void ReportSelfCheck(bool? contactOk, Exception? error, int? milliseconds) {
        if (selfCheckState == 2 || selfCheckState == 1 && contactOk != true) return;
        selfCheckState = contactOk == true ? 2 : 1;
        var facts = SelfCheckNow(contactOk, error, milliseconds);
        lastSelfCheck = facts;
        log.Information("{Line}", facts.Line());
        JournalAdd(new JournalEntry(SiteClock.UtcNow, null, JournalEvent.SelfCheck) { Check = facts });
    }

    // ---- Export (Settings → Advanced) ----

    private void ExportSyncLog(string? folder = null) {
        if (journal is not { } current) { exportStatus = "Sync log is unavailable."; return; }
        var target = folder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var header = new JournalHeader(PluginVersion, IsTesting ? "Testing" : "Stable", SiteClock.UtcNow, GameBuildVersion, DalamudVersion,
            lastSelfCheck ?? SelfCheckNow(null, null, null));
        exportStatus = "Exporting sync log…";
        _ = Task.Run(() => {
            try { exportStatus = "Sync log saved: " + current.Export(target, header); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) {
                exportStatus = "Sync log could not be saved (" + error.GetType().Name + ").";
            }
        });
    }
}
