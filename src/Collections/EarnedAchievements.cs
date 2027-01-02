using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GillionsGameSync;

// #1968: achievements the game announced as earned, sent one by one. The game holds the whole list only after the
// Achievements window has been opened, so without this an achievement earned before that waits for the next visit.
// The ids are kept with the character that earned them until Gillions has accepted them. Gillions only adds them: the same id twice
// changes nothing, and no full list takes one away. Sent only to a Gillions whose presence answer names the contract.
internal static class EarnedAchievementsPolicy {
    internal const string Resource = "achievements_added";
    internal const string Contract = "achievements_added_v1";
    internal const string ContractField = "achievementsAddedContract";
    internal const int MaxPerSend = 200;
    internal const int MaxKept = 10000; // far more than the game has

    internal static bool SiteAccepts(string presenceJson) => SyncSectionReport.SiteNames(presenceJson, ContractField, Contract);

    // True when the id is new. A full or unusable list never throws: the next full list brings what is missing.
    internal static bool Keep(List<uint> pending, uint id) {
        if (id is 0 or > int.MaxValue || pending.Count >= MaxKept || pending.Contains(id)) return false;
        pending.Add(id);
        return true;
    }

    internal static byte[] Payload(string name, string world, uint[] ids) {
        if (ids.Length is < 1 or > MaxPerSend || ids.Any(id => id is 0 or > int.MaxValue) || ids.Distinct().Count() != ids.Length)
            throw new InvalidOperationException("Kept achievements failed validation and were preserved.");
        return JsonSerializer.SerializeToUtf8Bytes(new { character = new { name, world }, contract = Contract, ids });
    }

    // Only what this send carried; one earned meanwhile stays.
    internal static int Acknowledge(List<uint> pending, uint[] sent) => pending.RemoveAll(id => Array.IndexOf(sent, id) >= 0);
}

// When a send of its own starts. Every sync takes the kept ids along, so this one only starts a sync when nothing else did.
internal sealed class EarnedAchievementSchedule {
    private DateTime next = DateTime.MaxValue;

    // One was earned: two seconds later, so that several earned together go as one. A wait that is already running stays.
    internal void Earned(DateTime now) { if (next == DateTime.MaxValue) next = now + UnlockUploadSchedule.Settle; }

    // Every frame with no sync in flight. waiting: something is kept and Gillions takes it.
    internal bool Due(DateTime now, bool waiting) {
        if (!waiting) return false;
        if (next == DateTime.MaxValue) next = now; // kept from an earlier session, or Gillions takes them only now
        if (now < next) return false;
        next = DateTime.MaxValue;
        return true;
    }

    // That sync could not start or failed. A refusal has already set its own, longer wait.
    internal void Retry(DateTime now, TimeSpan delay, bool waiting) { if (waiting && next == DateTime.MaxValue) next = now + delay; }

    // Gillions refused it or asks to wait; or, with no delay, contact is back.
    internal void At(DateTime due) => next = due;

    // Another character or session: what is kept for it decides again.
    internal void Reset() => next = DateTime.MaxValue;
}
