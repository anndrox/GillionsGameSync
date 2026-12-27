using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.Exd;
using Lumina.Excel.Sheets;

namespace GillionsGameSync;

// Read-only collectors are kept separate from pairing and transport. They only
// inspect client state already resident in the game and never automate UI,
// capture packets, or depend on another plugin.
public static class DirectGameSnapshotCollector {
    private static readonly RetainerResultViewCache ResultView = new();
    internal static void ClearTransientState() { ResultView.Clear(); NativeInventoryCollector.ClearTransientState(); }
    internal static void ResetResultView() => ResultView.Clear();
    // Capture is local-only. It runs while the player naturally opens a
    // retainer and lets one later manual sync submit every retainer observed in
    // the current session together.
    public static bool CaptureLoadedRetainerListings() => NativeInventoryCollector.CaptureLoadedRetainerListings();

    public static bool HasActiveRetainer() => NativeInventoryCollector.HasActiveRetainer();

    internal static RetainerContext? FindLoadedRetainerItem(uint itemId) => NativeInventoryCollector.FindLoadedRetainerItem(itemId);
    internal static RetainerBalanceRead? ReadActiveRetainerGil() => NativeInventoryCollector.ReadActiveRetainerGil();

    internal static bool CaptureRetainerVentureResultObservation(RetainerVentureLocalState state, out string resultProbeStatus) {
        var now = DateTime.UtcNow;
        // The game can clear the active retainer's completion timestamp while
        // constructing the result view. Capture reward evidence against the
        // prior positive assignment before the fresh roster replaces it.
        return RetainerVentureSnapshotPolicy.AddPendingResult(state, ReadChangedRetainerResult(state, now, out resultProbeStatus));
    }

    internal static RetainerVentureResultEvent? ReadChangedRetainerResult(RetainerVentureLocalState state, DateTime now, out string resultProbeStatus) {
        var read = RetainerVentureNativeCollector.ReadVisibleResult(now, state, ResultView, out resultProbeStatus);
        if (read is null && resultProbeStatus != "unchanged") ResultView.Clear();
        return RetainerVentureSnapshotPolicy.CreateResultEvent(state, read);
    }

    internal static bool CaptureRetainerVentureRosterAndGear(RetainerVentureLocalState state) {
        var now = DateTime.UtcNow;
        var changed = RetainerVentureSnapshotPolicy.MergeGear(state, RetainerVentureNativeCollector.ReadLoadedActiveRetainerGear(now));
        changed |= RetainerVentureSnapshotPolicy.MergeRoster(state, RetainerVentureNativeCollector.ReadCompleteRoster(now), now);
        return changed;
    }

    internal static bool CaptureRetainerInventoryCoverage(RetainerVentureLocalState state) =>
        RetainerVentureSnapshotPolicy.MergeInventorySources(state, NativeInventoryCollector.ReadRetainerInventoryCoverage(state.Retainers));

    // Resources whose native source is not ready are withheld (named in
    // `withheld`), never sent as an empty or zero result: the Site replaces
    // these resources wholesale, so an empty upload would delete valid data.
    internal static IEnumerable<GameSnapshot> Collect(IDalamudPluginInterface pluginInterface, IClientState clientState, IObjectTable objects, IDataManager dataManager, IUnlockState unlockState, IReadOnlyDictionary<string, long>? retainerGilBalances, RetainerVentureLocalState? retainerVentureState, IEnumerable<string> scopes,
        IDictionary<string, InventoryContainerObservation>? inventoryContainers, ICollection<string>? withheld, NativeRowBudget budget,
        IDictionary<string, DateTime>? inventoryReadTimes = null, bool loginSettled = false) {
        var selected = new HashSet<string>(scopes ?? [], StringComparer.Ordinal);
        var identity = new { name = objects.LocalPlayer?.Name.TextValue ?? "", world = objects.LocalPlayer?.HomeWorld.Value.Name.ToString() ?? "" };
        if (identity.name.Length == 0 || identity.world.Length == 0) {
            // Loading screens and logout clear the local player before the
            // permit's character does; nothing is attributable until it returns.
            foreach (var scope in selected) withheld?.Add(scope + ":" + NativeAvailability.StaleContext);
            yield break;
        }
        if (selected.Contains("inventory")) {
            var inventory = NativeInventoryCollector.ReadAllContainers(dataManager, inventoryContainers ?? new Dictionary<string, InventoryContainerObservation>(StringComparer.Ordinal), budget,
                inventoryReadTimes ?? new Dictionary<string, DateTime>(StringComparer.Ordinal));
            if (inventory is null) withheld?.Add("inventory:" + NativeAvailability.NotLoaded);
            else {
                var retainerGil = (retainerGilBalances ?? new Dictionary<string, long>()).Where(entry => !string.IsNullOrWhiteSpace(entry.Key) && entry.Value >= 0).Select(entry => new { retainerId = entry.Key, gil = entry.Value }).ToArray();
                object inventoryPayload = new { character = identity, items = inventory.Items, armoireItems = inventory.ArmoireItems, armoireObserved = inventory.ArmoireObserved, retainerListings = inventory.RetainerListings, retainerListingsObserved = inventory.RetainerListingsObserved, retainerListingRetainerIds = inventory.RetainerListingRetainerIds, retainerBags = inventory.RetainerBags, retainerBagsObserved = inventory.RetainerBagsObserved, retainerGil,
                    // Additive, ignored by older Sites: which player containers were
                    // read now, carried from their last loaded read, or never seen.
                    observedLocations = inventory.ObservedLocations, carriedLocations = inventory.CarriedLocations, unobservedLocations = inventory.UnobservedLocations,
                    // 0.0.129.5 (PP 12-13, relic tracker #1349), additive: when each carried container was last read (UTC), so the
                    // Site dates carried saddlebags by their real last read, not by this upload. Carried containers only.
                    carriedObservedAt = inventory.CarriedObservedAt,
                    retainerBagRetainerIds = inventory.RetainerBagRetainerIds,
                    // Additive, ignored by older Sites: the retainer whose selling list was loaded and read in this capture
                    // (empty otherwise), so the Site marks listings "seen now" only after a real re-read, not a cached copy.
                    retainerListingsReadRetainerIds = inventory.RetainerListingsReadRetainerIds };
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                // Testing only: glamour dresser contents beside the armoire, same carry-forward rule.
                inventoryPayload = GlamourDresserSnapshotPolicy.With(inventoryPayload, GlamourDresserCollector.Read(dataManager));
#endif
#if GILLIONS_TEST_BUILD
                // Testing 0.0.129.5 (Forgejo #1321 item 1): each stack's display tab and slot, for the bags, the saddlebags read
                // now and the active retainer's bag; displayGrids for the sections read. Additive; nothing else changes.
                var orderRetainerId = inventory.RetainerBagRetainerIds.FirstOrDefault();
                var order = ItemOrderLocal.Read(dataManager, orderRetainerId);
                ItemOrderLocal.LastRetainerId = orderRetainerId;
                inventoryPayload = ItemOrderPolicy.With(inventoryPayload, inventory.RowSlots, ItemOrderLocal.Maps(order), orderRetainerId);
#endif
                yield return new GameSnapshot("inventory", inventoryPayload);
            }
        }
        if (selected.Contains("currencies")) {
            var currencies = CurrencyCollector.Read();
            if (currencies is null) withheld?.Add("currencies:" + NativeAvailability.NotLoaded);
#if GILLIONS_TEST_BUILD
            else {
                // Forgejo #1847: with the currencies the game keeps outside the Currency container. specialCurrencies is
                // additive: "read", or "not_read" when only the container's rows are in this upload. "read" lets the Site
                // replace every stored amount of the others.
                var special = SpecialCurrencyLocal.Read(dataManager, currencies, loginSettled);
                yield return new GameSnapshot("currencies", new { character = identity, items = special.Rows, specialCurrencies = special.State });
            }
#else
            else yield return new GameSnapshot("currencies", new { character = identity, items = currencies });
#endif
        }
        if (selected.Contains("achievements")) {
            var achievements = AchievementCollector.ReadUnlockedIds(dataManager, unlockState, budget);
            // The game exposes the achievement list only after the Achievements window has been opened in this session. Until
            // then, record it as withheld so a manual sync says "Not ready yet" and names achievements, instead of "already current".
            if (achievements.Loaded) yield return new GameSnapshot("achievements", new { character = identity, ids = achievements.Ids, complete = true });
            else withheld?.Add("achievements:" + NativeAvailability.NotLoaded);
        }
        if (selected.Contains("character")) {
            // The Site replaces jobs, gear, recipes and fish wholesale.
            var progress = CharacterProgressCollector.Read(dataManager, unlockState, budget);
            if (progress is null) withheld?.Add("character:" + NativeAvailability.NotLoaded);
            else yield return new GameSnapshot("character", new { character = identity, currentJobId = progress.CurrentJobId, jobs = progress.Jobs, equippedItems = progress.EquippedItems, craftingRecipeIds = progress.CraftingRecipeIds, gatheringLogIds = progress.GatheringLogIds });
        }
        if (selected.Contains("quest_journal")) {
            var quests = QuestJournalCollector.Read(dataManager, unlockState, budget);
            // A section that isn't read is named as withheld, so Sync now and the log say so instead of nothing.
            if (quests == null) withheld?.Add("quest_journal:" + NativeAvailability.NotLoaded);
            else yield return new GameSnapshot("quest_journal", new {
                character = identity,
                schemaVersion = 1,
                ready = true,
                complete = true,
                coverage = new {
                    oneTimeNormalQuests = true,
                    repeatableExcluded = true,
                    levequestsExcluded = true,
                    tribalAndDailyExcluded = true,
                    questManagerIdMapping = true,
                },
                completedQuestIds = quests.CompletedQuestIds,
                contentHash = quests.ContentHash,
                eligibleCount = quests.EligibleCount,
                verifiedCount = quests.VerifiedCount,
                excludedByIdRangeCount = quests.ExcludedByIdRangeCount,
            });
        }
        if (selected.Contains("reputation")) {
            var reputation = ReputationCollector.Read();
            if (reputation == null) withheld?.Add("reputation:" + NativeAvailability.NotLoaded);
            else yield return new GameSnapshot("reputation", new {
                character = identity,
                schemaVersion = 1,
                complete = true,
                alliedSocieties = reputation.Entries.Select(entry => new {
                    beastTribeId = entry.BeastTribeId,
                    rank = entry.Rank,
                    reputation = entry.Reputation,
                }).ToArray(),
            });
        }
        if (selected.Contains("shared_fates")) {
            var sharedFates = SharedFateCollector.ReadComplete();
            if (sharedFates == null) withheld?.Add("shared_fates:" + NativeAvailability.NotLoaded);
            else yield return new GameSnapshot("shared_fates", new {
                character = identity,
                schemaVersion = 1,
                complete = true,
                tabs = sharedFates.Tabs.Select(tab => new {
                    tabIndex = tab.TabIndex,
                    zones = tab.Zones.Select(zone => new {
                        territoryTypeId = zone.TerritoryTypeId,
                        rank = zone.Rank,
                        maxRank = zone.MaxRank,
                        completedFates = zone.CompletedFates,
                        neededFates = zone.NeededFates,
                    }).ToArray(),
                }).ToArray(),
            });
        }
        if (selected.Contains("collectibles")) {
            // Per list: one unavailable source (a portrait condition row, the folklore books, an empty catalog) leaves only
            // that list out, and the rest is sent. A list the Site would clear when left out (minions, mounts, orchestrion
            // rolls, fashion accessories) still withholds the whole send, as does a character change mid-read. Every list
            // left out is recorded as withheld, so a manual sync names it instead of Collections silently keeping an old time.
            // The parts keep the earlier payload's property order, so an all-ready payload and its hash are unchanged.
            var collectibles = CollectibleSnapshotPolicy.Capture(() => CollectibleCollector.ReadCharacter(clientState), identity, [
                new("cards", () => CollectibleCollector.ReadCards(dataManager, unlockState, budget)), new("minions", () => CollectibleCollector.ReadMinions(dataManager, unlockState, budget)), new("mounts", () => CollectibleCollector.ReadMounts(dataManager, unlockState, budget)), new("bardings", () => CollectibleCollector.ReadBardings(dataManager, unlockState, budget)), new("emotes", () => CollectibleCollector.ReadEmotes(dataManager, unlockState, budget)),
                new("orchestrions", () => CollectibleCollector.ReadOrchestrions(dataManager, unlockState, budget)), new("fashions", () => CollectibleCollector.ReadFashions(dataManager, unlockState, budget)), new("blueMageSpells", () => CollectibleCollector.ReadBlueMageSpells(dataManager, unlockState, budget)), new("sightseeingLogIds", () => CollectibleCollector.ReadSightseeingLog(dataManager, unlockState, budget)), new("aetherCurrentIds", () => CollectibleCollector.ReadAetherCurrents(dataManager, unlockState, budget)),
                new("portraitBackgrounds", () => CollectibleCollector.ReadPortraitBackgrounds(dataManager, unlockState, budget)), new("portraitConditions", () => CollectibleCollector.ReadPortraitConditions(dataManager, unlockState, budget)), new("portraitDecorations", () => CollectibleCollector.ReadPortraitDecorations(dataManager, unlockState, budget)), new("portraitFacials", () => CollectibleCollector.ReadPortraitFacials(dataManager, unlockState, budget)), new("portraitFrames", () => CollectibleCollector.ReadPortraitFrames(dataManager, unlockState, budget)), new("portraitPoses", () => CollectibleCollector.ReadPortraitPoses(dataManager, unlockState, budget)),
                new("masterRecipeBookIds", () => CollectibleCollector.ReadMasterRecipeBooks(dataManager, unlockState, budget)), new("folkloreBookIds", () => CollectibleCollector.ReadFolkloreBookIds(dataManager, budget)),
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                // Both builds since Stable 1.0.31.23 (Testing first): gallery ownership keys, after the others as before. A list past the Site's limit, and outfits
                // until a dresser is loaded this session, are left out (unknown on the Site), never sent empty.
                new("facewearGlassesIds", () => CollectibleOwnership.WithinLimit(CollectibleCollector.ReadFacewear(dataManager, unlockState, budget))),
                new("hairstyleUnlockLinks", () => CollectibleOwnership.WithinLimit(CollectibleCollector.ReadHairstyleUnlockLinks(dataManager, unlockState, budget))),
                new("outfitSetIds", () => CollectibleOwnership.WithinLimit(CollectibleCollector.ReadOutfitSetIds(dataManager))),
                // Titles last, so the earlier lists keep their payload order.
                new("titleIds", () => CollectibleOwnership.WithinLimit(CollectibleCollector.ReadTitles(dataManager, unlockState, budget))),
#endif
            ]);
            if (collectibles.Payload is not null) yield return new GameSnapshot(CollectibleSnapshotPolicy.Resource, collectibles.Payload);
            foreach (var entry in collectibles.Withheld) withheld?.Add(entry);
        }
        if (selected.Contains("glamour_plates")) {
            var plates = GlamourPlateCollector.Read();
            // The manager is unavailable outside some normal client states.
            // Absence is not proof that every plate was cleared, so retain the
            // last successful server snapshot until a loaded manager is read.
            if (plates != null) yield return new GameSnapshot("glamour_plates", new { character = identity, complete = true, plates });
            else withheld?.Add("glamour_plates:" + NativeAvailability.NotLoaded);
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // Testing 0.0.128.0 (PP 12-09): today's GC missions as last read for this character, sent on change (the payload
        // hash). 0.0.129.0: selected, since gc_missions is in the Testing SyncScopes (the Site registered it in #1268).
        if (selected.Contains(GcMissionsPolicy.Resource)) {
            var missions = GcMissionsStore.For(GcMissionsLocal.ContentId());
            if (missions is null) withheld?.Add(GcMissionsPolicy.Resource + ":" + NativeAvailability.NotLoaded);
            else yield return new GameSnapshot(GcMissionsPolicy.Resource, GcMissionsPolicy.Payload(missions, identity));
        }
#endif
        if (selected.Contains("retainer_ventures") && retainerVentureState is not null && !string.IsNullOrWhiteSpace(retainerVentureState.CharacterContentId)) {
            var retainerIdentity = new { contentId = retainerVentureState.CharacterContentId, name = identity.name, world = identity.world };
            var payload = RetainerVentureSnapshotPolicy.BuildPayload(retainerVentureState, retainerIdentity);
            yield return new GameSnapshot("retainer_ventures", payload, payload.ResultEvents.Select(entry => entry.EventId).ToArray());
        }
    }
}

internal static class RetainerVentureNativeCollector {
    public static unsafe RetainerVentureRosterRead? ReadCompleteRoster(DateTime observedAtUtc) {
        try {
            var manager = RetainerManager.Instance();
            if (manager == null || !manager->IsReady) return null;
            var retainers = new List<RetainerVentureRosterEntry>(RetainerVentureSnapshotPolicy.MaxRetainers);
            for (var index = 0; index < RetainerVentureSnapshotPolicy.MaxRetainers; index++) {
                var retainer = manager->Retainers[index];
                if (retainer.RetainerId == 0) continue;
                retainers.Add(new RetainerVentureRosterEntry(
                    retainer.RetainerId.ToString(),
                    retainer.NameString ?? "",
                    retainer.ClassJob,
                    retainer.Level,
                    retainer.VentureId,
                    retainer.VentureComplete,
                    retainer.Gil));
            }
            return new RetainerVentureRosterRead(observedAtUtc, true, retainers.ToArray());
        } catch {
            return null;
        }
    }

    public static unsafe RetainerVentureGearRead? ReadLoadedActiveRetainerGear(DateTime observedAtUtc) {
        try {
            var inventory = InventoryManager.Instance();
            var retainers = RetainerManager.Instance();
            var active = retainers == null ? null : retainers->GetActiveRetainer();
            if (inventory == null || active == null || active->RetainerId == 0) return null;
            // Retainer gear stays resident after a switch; attribute it only to a stably active retainer.
            if (NativeInventoryCollector.StableActiveRetainerId(observedAtUtc) != active->RetainerId.ToString()) return null;
            var container = inventory->GetInventoryContainer(InventoryType.RetainerEquippedItems);
            if (container == null || !container->IsLoaded || container->Items == null || container->Size < 0) return null;
            var equipped = new List<RetainerVentureGearItem>();
            for (var index = 0; index < container->Size; index++) {
                var item = container->Items[index];
                if (item.ItemId == 0 || item.IsSymbolic) continue;
                equipped.Add(new RetainerVentureGearItem(index, item.ItemId,
                    (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0));
            }
            // #1781: a retainer with a class but no gear at all: the gear hasn't arrived, unless it was seen worn before.
            if (!NativeInventoryCollector.RetainerGearCounts(active->RetainerId.ToString(), equipped.Count == 0, active->ClassJob != 0)) return null;
            return new RetainerVentureGearRead(active->RetainerId.ToString(), observedAtUtc, equipped.ToArray());
        } catch {
            return null;
        }
    }

    public static unsafe RetainerVentureResultRead? ReadVisibleResult(DateTime observedAtUtc, RetainerVentureLocalState state, RetainerResultViewCache view, out string probeStatus) {
        try {
            var agent = AgentRetainerTask.Instance();
            if (agent == null || !agent->IsAgentActive()) {
                probeStatus = "inactive";
                return null;
            }
            if (agent->IsLoading) {
                probeStatus = "loading";
                return null;
            }
            if (agent->DisplayType != 3) {
                probeStatus = "not_completed_view";
                return null;
            }
            var manager = RetainerManager.Instance();
            var active = manager == null ? null : manager->GetActiveRetainer();
            if (active == null || active->RetainerId == 0) {
                probeStatus = "completed_view_missing_active_retainer";
                return null;
            }
            var ventureId = (uint)agent->RetainerData.RewardRetainerTaskId;
            if (ventureId == 0) {
                probeStatus = "completed_view_missing_venture_id";
                return null;
            }
            var retainerId = active->RetainerId.ToString();
            var nativeCompletionUnix = active->VentureId == ventureId ? active->VentureComplete : 0;
            var completionUnix = RetainerVentureSnapshotPolicy.ResolveResultCompletionUnix(state, retainerId, ventureId, nativeCompletionUnix);
            if (completionUnix == 0) {
                probeStatus = "completed_view_missing_completion_evidence";
                return null;
            }
            var values = new RetainerResultValues(retainerId, ventureId, completionUnix, agent->RetainerData.RewardXP,
                agent->RetainerData.RewardItemIds[0], agent->RetainerData.RewardItemCount[0],
                agent->RetainerData.RewardItemIds[1], agent->RetainerData.RewardItemCount[1]);
            if (!values.HasRewards) {
                probeStatus = "completed_view_missing_reward_items";
                return null;
            }
            if (!view.Changed(state.CharacterContentId, values)) {
                probeStatus = "unchanged";
                return null;
            }
            var items = new List<RetainerVentureResultItem>(2);
            if (values.FirstId > 0 && values.FirstQuantity > 0) items.Add(new(values.FirstId, values.FirstQuantity));
            if (values.SecondId > 0 && values.SecondQuantity > 0) items.Add(new(values.SecondId, values.SecondQuantity));
            probeStatus = nativeCompletionUnix == completionUnix ? "captured_native_completion" : "captured_prior_completion";
            return new RetainerVentureResultRead(retainerId, ventureId, completionUnix,
                observedAtUtc, values.Experience, items.ToArray());
        } catch {
            probeStatus = "read_error";
            return null;
        }
    }
}

internal static class ReputationCollector {
    public static unsafe ReputationRead? Read() {
        try {
            var manager = QuestManager.Instance();
            if (manager == null) return null;
            var entries = new List<AlliedSocietyProgress>();
            var reputation = manager->BeastReputation;
            for (var index = 0; index < reputation.Length; index++) {
                var rank = ProgressionSnapshotPolicy.NormalizeAlliedSocietyRank(reputation[index].Rank);
                var value = reputation[index].Value;
                if (rank == 0 && value == 0) continue;
                entries.Add(new AlliedSocietyProgress((uint)index + 1, rank, value));
            }
            return new ReputationRead(entries.ToArray());
        } catch {
            return null;
        }
    }
}

internal static class SharedFateCollector {
    public static string LastAttemptDiagnostic { get; private set; } = "Shared FATE collector has not run.";

    // Testing 0.0.129.8 (PP 12-24, PC audit 3, diagnostics only): the loaded flags of game memory that has no owner, at a character's
    // first frame, so one two-character check shows which survive a switch. Fixed names (SyncJournal.LoginFlagNames), on or off.
    internal static unsafe (string Name, bool On)[] LoginFlags(IUnlockState unlockState) {
        var flags = new List<(string Name, bool On)>();
        var inventory = InventoryManager.Instance();
        foreach (var (type, name) in new[] { (InventoryType.SaddleBag1, "saddlebag1"), (InventoryType.SaddleBag2, "saddlebag2"),
                     (InventoryType.PremiumSaddleBag1, "premiumsaddlebag1"), (InventoryType.PremiumSaddleBag2, "premiumsaddlebag2"), (InventoryType.RetainerPage1, "retainerpage1") }) {
            InventoryContainer* container = inventory == null ? null : inventory->GetInventoryContainer(type);
            flags.Add((name, container != null && container->IsLoaded));
        }
        var retainers = RetainerManager.Instance();
        flags.Add(("retainers_ready", retainers != null && retainers->IsReady));
        flags.Add(("retainer_selected", retainers != null && retainers->LastSelectedRetainerId != 0));
        var mirage = MirageManager.Instance();
        flags.Add(("dresser_requested", mirage != null && mirage->PrismBoxRequested));
        flags.Add(("dresser_loaded", mirage != null && mirage->PrismBoxLoaded));
        flags.Add(("plates_requested", mirage != null && mirage->GlamourPlatesRequested));
        flags.Add(("plates_loaded", mirage != null && mirage->GlamourPlatesLoaded));
        var ui = UIState.Instance();
        flags.Add(("armoire_loaded", ui != null && ui->Cabinet.IsCabinetLoaded()));
        flags.Add(("achievements_loaded", unlockState.IsAchievementListLoaded));
        flags.Add(("titles_loaded", unlockState.IsTitleListLoaded));
        var tabs = new LoginPartKey[NativeLoginLoads.FateTabs];
        ProbeTabs(out _, tabs);
        flags.Add(("fate_tabs_filled", Array.Exists(tabs, key => key.HasData)));
        return flags.ToArray();
    }

    // PP 12-24 (REVIEW-3 S3): the login load measure's view of the Shared FATE window: whether it is open, one key per tab as
    // ReadComplete builds it (LoginLoadKeys.FateKeys), and whether the whole set would be sent (its result). The zones are
    // copied from memory every frame without allocating; the keys are made again only when that copy changed.
    private static readonly List<FateZoneRaw[]> FateMemory = [];
    private static readonly LoginPartKey[] FateKeys = new LoginPartKey[NativeLoginLoads.FateTabs];
    private static ulong fateMemoryHash;
    private static int fateMemoryTabs = -1;
    private static bool fateSendable;
    internal static unsafe bool ProbeTabs(out bool shown, LoginPartKey[] keys) {
        shown = false;
        var agent = AgentFateProgress.Instance();
        if (agent == null) { Array.Fill(keys, LoginPartKey.Nothing); return false; }
        shown = agent->IsAddonShown();
        var hash = LoginLoadMeasure.Seed;
        var position = 0;
        foreach (ref var tab in agent->Tabs) {
            var zones = tab.Zones;
            if (position == FateMemory.Count) FateMemory.Add(new FateZoneRaw[zones.Length]);
            if (FateMemory[position].Length != zones.Length) FateMemory[position] = new FateZoneRaw[zones.Length];
            var copy = FateMemory[position];
            for (var i = 0; i < zones.Length; i++) {
                ref var zone = ref zones[i];
                copy[i] = new FateZoneRaw(zone.TerritoryTypeId, zone.CurrentRank, zone.MaxRank, zone.FateProgress, zone.NeededFates);
                hash = LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(LoginLoadMeasure.Mix(hash, copy[i].TerritoryTypeId),
                    (ulong)copy[i].CurrentRank << 8 | copy[i].MaxRank), (ulong)copy[i].FateProgress << 16 | copy[i].NeededFates);
            }
            position++;
        }
        hash = LoginLoadMeasure.Mix(hash, (ulong)position);
        if (position != fateMemoryTabs || hash != fateMemoryHash) {
            fateSendable = LoginLoadKeys.FateKeys(FateMemory, position, FateKeys);
            fateMemoryTabs = position; fateMemoryHash = hash;
        }
        FateKeys.CopyTo(keys, 0);
        return fateSendable;
    }

    public static unsafe SharedFateRead? ReadComplete() {
        try {
            var agent = AgentFateProgress.Instance();
            if (agent == null) {
                LastAttemptDiagnostic = "Shared FATE omitted: native agent unavailable.";
                return null;
            }
            var nativeTabs = new List<IReadOnlyCollection<SharedFateZoneProgress>>();
            var tabDiagnostics = new List<string>();
            var position = 0;
            foreach (ref var tab in agent->Tabs) {
                var zoneEntries = new List<SharedFateZoneProgress>();
                var zeroTerritories = 0;
                var zeroMaximumRanks = 0;
                var outOfRangeMaximumRanks = 0;
                var nonCanonicalMaximumRanks = 0;
                var ranksAboveMaximum = 0;
                var unavailableRequirements = 0;
                var progressAboveRequirement = 0;
                foreach (ref var zone in tab.Zones) {
                    if (zone.TerritoryTypeId == 0) {
                        zeroTerritories++;
                        continue;
                    }
                    var maximumRank = ProgressionSnapshotPolicy.NormalizeSharedFateMaximumRank(position, zone.MaxRank);
                    zoneEntries.Add(new SharedFateZoneProgress(zone.TerritoryTypeId, zone.CurrentRank, maximumRank, zone.FateProgress, zone.NeededFates));
                    if (zone.MaxRank == 0) zeroMaximumRanks++;
                    if (zone.MaxRank > ProgressionSnapshotPolicy.SharedFateMaximumAcceptedRank) outOfRangeMaximumRanks++;
                    if (zone.MaxRank != maximumRank) nonCanonicalMaximumRanks++;
                    if (zone.CurrentRank > maximumRank) ranksAboveMaximum++;
                    if (zone.NeededFates == 0 && zone.CurrentRank != maximumRank) unavailableRequirements++;
                    if (zone.NeededFates > 0 && zone.FateProgress > zone.NeededFates) progressAboveRequirement++;
                }
                nativeTabs.Add(zoneEntries);
                tabDiagnostics.Add($"position={position},nativeIndex={tab.TabIndex},populated={zoneEntries.Count},zeroTerritory={zeroTerritories},zeroMaxRank={zeroMaximumRanks},outOfRangeMaxRank={outOfRangeMaximumRanks},nonCanonicalMaxRank={nonCanonicalMaximumRanks},rankAboveMax={ranksAboveMaximum},neededUnavailable={unavailableRequirements},progressAboveNeeded={progressAboveRequirement}");
                position++;
            }
            // FateProgressTab.TabIndex is a UI-facing native value. The API
            // contract is zero-based, while the fixed array already supplies
            // the authoritative display order for its three tabs.
            var tabs = ProgressionSnapshotPolicy.BuildCompleteSharedFateSnapshot(nativeTabs);
            LastAttemptDiagnostic = tabs is null
                ? $"Shared FATE omitted: incomplete native state ({string.Join("; ", tabDiagnostics)})."
                : $"Shared FATE complete: tabs={tabs.Length},zones={tabs.Sum(tab => tab.Zones.Length)} ({string.Join("; ", tabDiagnostics)}).";
            return tabs is null ? null : new SharedFateRead(tabs);
        } catch (Exception error) {
            // The Shared FATE agent is server-loaded UI state. Never turn an
            // unopened or partially loaded window into a complete empty result.
            LastAttemptDiagnostic = $"Shared FATE omitted: native read failed ({error.GetType().Name}).";
            return null;
        }
    }
}

internal sealed record ReputationRead(AlliedSocietyProgress[] Entries);
internal sealed record SharedFateRead(SharedFateTabProgress[] Tabs);

internal static class QuestJournalCollector {
    private static readonly object CatalogLock = new();
    private static IDataManager? catalogSource;
    private static Quest[]? eligibleCatalog;

    public static unsafe QuestJournalRead? Read(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        try {
            var manager = QuestManager.Instance();
            if (manager == null) return null;
            var rows = GetEligibleCatalog(dataManager);
            if (rows == null || rows.Length == 0) return null;
            // The maintained service maps Lumina quest IDs to completion bits.
            var ids = budget.Ids(rows, unlockState.IsQuestCompleted, row => row.RowId);
            Array.Sort(ids);
            var hashInput = string.Join(",", ids);
            var contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)))[..16];
            return new QuestJournalRead(rows.Length, rows.Length, 0, ids, contentHash);
        } catch (Exception error) when (error is not NativeScanPendingException and not NativeScanChangedException) {
            // Never turn a missing/invalid native or catalog state into an empty
            // completion set. The caller omits the resource instead.
            return null;
        }
    }

    private static Quest[]? GetEligibleCatalog(IDataManager dataManager) {
        lock (CatalogLock) {
            if (ReferenceEquals(catalogSource, dataManager) && eligibleCatalog is not null) return eligibleCatalog;
            var sheet = dataManager.GetExcelSheet<Quest>(null, "Quest");
            if (sheet == null) return null;
            var rows = sheet.Where(IsEligibleOneTimeNormalQuest).ToArray();
            if (rows.Length == 0) return null;
            catalogSource = dataManager;
            eligibleCatalog = rows;
            return rows;
        }
    }

    private static bool IsEligibleOneTimeNormalQuest(Quest row) {
        if (row.RowId == 0) return false;
        if (row.IsRepeatable || row.RepeatIntervalType != 0) return false;
        if (row.QuestRepeatFlag.RowId != 0) return false;
        // Exclude all BeastTribe-linked rows conservatively. This prevents daily,
        // repeatable, and tribal-specific records from entering the one-time set.
        if (row.BeastTribe.RowId != 0) return false;
        return true;
    }
}

internal sealed record QuestJournalRead(int EligibleCount, int VerifiedCount, int ExcludedByIdRangeCount, long[] CompletedQuestIds, string ContentHash);

internal static class GlamourPlateCollector {
    // Plates are read-only appearance templates. This never applies, edits, or
    // restores a glamour; site-side saves are independent permanent references.
    public static unsafe object[]? Read() {
        var manager = MirageManager.Instance();
        if (manager == null) return null;
        var result = new List<object>();
        for (var plateIndex = 0; plateIndex < 20; plateIndex++) {
            var plate = manager->GlamourPlates[plateIndex];
            var slots = new List<object>();
            for (var slotIndex = 0; slotIndex < 12; slotIndex++) {
                var itemId = plate.ItemIds[slotIndex];
                if (itemId == 0) continue;
                slots.Add(new { slot = slotIndex, itemId, stain0Id = plate.Stain0Ids[slotIndex], stain1Id = plate.Stain1Ids[slotIndex] });
            }
            if (slots.Count > 0) result.Add(new { plate = plateIndex + 1, slots = slots.ToArray() });
        }
        // MirageManager can remain allocated after the dresser has unloaded
        // its plate data. An empty array in that state is not evidence that
        // the player deliberately cleared every plate. Omit the resource so
        // Gillions retains the last positively loaded snapshot instead.
        return result.Count > 0 ? result.ToArray() : null;
    }

    // PP 12-24 (PC audit 3, REVIEW-3 S1): the login load measure's view of the plates: whether the glamour plate window is open (the
    // player's "open your glamour plates"), the game's loaded flag (logged only: Read doesn't look at it), and the key of what Read
    // would send (LoginLoadKeys.PlatesKey). Every frame: no allocation.
    internal static unsafe LoginPartKey Probe(out bool shown, out bool loadedFlag) {
        var agent = AgentMiragePrismMiragePlate.Instance();
        shown = agent != null && agent->IsAddonShown();
        var manager = MirageManager.Instance();
        loadedFlag = manager != null && manager->GlamourPlatesLoaded;
        if (manager == null) return LoginPartKey.Nothing;
        Span<uint> itemIds = stackalloc uint[LoginLoadKeys.Plates * LoginLoadKeys.PlateSlots];
        Span<byte> stain0 = stackalloc byte[LoginLoadKeys.Plates * LoginLoadKeys.PlateSlots];
        Span<byte> stain1 = stackalloc byte[LoginLoadKeys.Plates * LoginLoadKeys.PlateSlots];
        for (var plateIndex = 0; plateIndex < LoginLoadKeys.Plates; plateIndex++) {
            var plate = manager->GlamourPlates[plateIndex];
            for (var slotIndex = 0; slotIndex < LoginLoadKeys.PlateSlots; slotIndex++) {
                var at = plateIndex * LoginLoadKeys.PlateSlots + slotIndex;
                itemIds[at] = plate.ItemIds[slotIndex];
                stain0[at] = plate.Stain0Ids[slotIndex];
                stain1[at] = plate.Stain1Ids[slotIndex];
            }
        }
        return LoginLoadKeys.PlatesKey(itemIds, stain0, stain1);
    }
}

internal static class NativeInventoryCollector {
    private static readonly object RetainerListingCacheLock = new();
    private static readonly Dictionary<string, RetainerListingRead> RetainerListingCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<uint, (RetainerContext Context, DateTime ObservedAtUtc)> RecentRetainerItems = new();
    private static readonly RetainerContextStability ActiveRetainer = new();
    private static DateTime nextRetainerContextProbe;
    private static DateTime nextBagCapture;
    private static RetainerBagRead? lastBags;
    internal static void InvalidateRetainerBags() => nextBagCapture = DateTime.MinValue;
    internal static void ClearTransientState() {
        lock (RetainerListingCacheLock) { RecentRetainerItems.Clear(); RetainerListingCache.Clear(); ActiveRetainer.Clear(); RetainerEmpties.Bind(null); }
        lastBags = null;
        nextRetainerContextProbe = nextBagCapture = DateTime.MinValue;
    }
    internal static void MaintainTransientState(DateTime now) {
        if (now < nextRetainerContextProbe) return;
        nextRetainerContextProbe = now.AddMilliseconds(250);
        StableActiveRetainerId(now);
    }

    // The active retainer's id once it has been active for the stability
    // window; otherwise null. Framework thread only (reads RetainerManager).
    internal static unsafe string? StableActiveRetainerId(DateTime now) {
        var retainerManager = RetainerManager.Instance();
        var activeRetainer = retainerManager == null ? null : retainerManager->GetActiveRetainer();
        var id = activeRetainer == null || activeRetainer->RetainerId == 0 ? null : activeRetainer->RetainerId.ToString();
        lock (RetainerListingCacheLock) {
            ActiveRetainer.Observe(id, now);
            var stable = ActiveRetainer.IsStable(id, now) ? id : null;
            RetainerEmpties.Bind(stable);
            return stable;
        }
    }

    private static unsafe bool Loaded(InventoryContainer* container) =>
        container != null && container->IsLoaded && container->Items != null && container->Size > 0;

    // #1781: "loaded" is set before the contents arrive (EmptyContainerReads.cs has the rules for an empty container).
    internal static readonly SaddlebagEmptyReads SaddlebagEmpties = new();
    private static readonly RetainerEmptyReads RetainerEmpties = new();

    // The game keeps the last called retainer as the active one after it is sent away. When the list of retainers closes, the next
    // one is called: it starts over, the same one too.
    internal static void RetainerListClosed() { lock (RetainerListingCacheLock) RetainerEmpties.Bind(null); }

    internal static bool RetainerGearCounts(string retainerId, bool empty, bool hasClass) => RetainerEmpties.Counts(retainerId, RetainerPart.Gear, empty, hasClass);

    private static unsafe bool HasItems(InventoryContainer* container) {
        for (var index = 0; index < container->Size; index++) {
            var item = container->Items[index];
            if (item.ItemId != 0 && item.Quantity > 0 && !item.IsSymbolic) return true;
        }
        return false;
    }

    // The saddlebag pages' states now, in the order of InventoryObservationPolicy.CarriedLocations. Every frame: no allocation.
    internal static unsafe void ReadSaddlebagStates(Span<ContainerState> states) {
        var manager = InventoryManager.Instance();
        for (var index = 0; index < states.Length; index++) {
            var container = manager == null || index >= CarriedContainers.Length ? null : manager->GetInventoryContainer(CarriedContainers[index]);
            states[index] = !Loaded(container) ? ContainerState.NotLoaded : HasItems(container) ? ContainerState.Items : ContainerState.Empty;
        }
    }

    // The game sends the bags, armoury, crystals, currencies and worn gear together at login. A character always wears a weapon
    // or tool, so worn gear without any item means that the player's items haven't arrived.
    private static unsafe bool PlayerItemsArrived(InventoryManager* manager) {
        var worn = manager->GetInventoryContainer(InventoryType.EquippedItems);
        return Loaded(worn) && HasItems(worn);
    }

    private static unsafe ulong PlayerContentId() {
        var player = PlayerState.Instance();
        return player != null && player->IsLoaded ? player->ContentId : 0;
    }

    // PP 12-24 (PC finding 1, REVIEW-3 S2): the login load measure's key of a carried container (NativeLoginLoads.SaddlebagLocations),
    // by ReadAllContainers' rules (LoginLoadKeys.BagKey): not loaded, loaded and empty, or the rows the read takes. Every frame: no
    // allocation.
    internal static unsafe LoginPartKey CarriedKey(int index) {
        if (index < 0 || index >= CarriedContainers.Length) return LoginPartKey.Nothing;
        var manager = InventoryManager.Instance();
        return manager == null ? LoginPartKey.Nothing : CarriedKey(manager->GetInventoryContainer(CarriedContainers[index]));
    }

    private static readonly InventoryType[] CarriedContainers = [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];

    private static unsafe LoginPartKey CarriedKey(InventoryContainer* container) {
        if (!Loaded(container)) return LoginLoadKeys.BagKey(false, []);
        Span<BagSlotRaw> slots = container->Size <= 256 ? stackalloc BagSlotRaw[container->Size] : new BagSlotRaw[container->Size];
        for (var index = 0; index < container->Size; index++) {
            var item = container->Items[index];
            slots[index] = new BagSlotRaw(item.ItemId, item.Quantity, item.IsSymbolic, (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0);
        }
        return LoginLoadKeys.BagKey(true, slots);
    }
    // These are player-owned containers resident in normal client state. Retainer
    // bags/listings and specialized storage are intentionally not inferred.
    private static readonly InventoryType[] PlayerContainers = [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.EquippedItems, InventoryType.Crystals,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
        InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs,
        InventoryType.ArmoryFeets, InventoryType.ArmoryEar, InventoryType.ArmoryNeck,
        InventoryType.ArmoryWrist, InventoryType.ArmoryRings, InventoryType.ArmorySoulCrystal,
        InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1,
        InventoryType.PremiumSaddleBag2,
    ];

    public static string GetAvailabilityStatus() => "Native Gillions collector is active: it reads loaded player bags, armoury, currencies, crystals, and saddlebags directly from the client. It does not use Allagan Tools, packet capture, or another download.";

    // GetGil reads the Currency container. Before it loads that read is 0, and
    // a 0 baseline would turn the real balance into a phantom ledger income.
    public static unsafe long? ReadGil() {
        var manager = InventoryManager.Instance();
        return manager == null ? null : CurrencyObservationPolicy.Gil(Loaded(manager->GetInventoryContainer(InventoryType.Currency)) && PlayerItemsArrived(manager), manager->GetGil());
    }

    public static unsafe RetainerBalanceRead? ReadActiveRetainerGil() {
        var manager = InventoryManager.Instance();
        var retainerManager = RetainerManager.Instance();
        var activeRetainer = retainerManager == null ? null : retainerManager->GetActiveRetainer();
        if (manager == null || activeRetainer == null || activeRetainer->RetainerId == 0) return null;
        // Like player gil: an unloaded retainer balance reads 0, which is not a balance.
        // The balance also stays resident after a switch, so it belongs only to a stably active retainer.
        if (!Loaded(manager->GetInventoryContainer(InventoryType.RetainerGil))
            || StableActiveRetainerId(DateTime.UtcNow) != activeRetainer->RetainerId.ToString()) return null;
        var gil = manager->GetRetainerGil();
        if (!RetainerEmpties.Counts(activeRetainer->RetainerId.ToString(), RetainerPart.Gil, gil == 0, activeRetainer->Gil > 0)) return null;
        return new RetainerBalanceRead(activeRetainer->RetainerId.ToString(), activeRetainer->NameString ?? "", activeRetainer->Town.ToString(), gil);
    }

    public static unsafe bool HasActiveRetainer() {
        var retainerManager = RetainerManager.Instance();
        var activeRetainer = retainerManager == null ? null : retainerManager->GetActiveRetainer();
        return activeRetainer is not null && activeRetainer->RetainerId != 0;
    }

    public static unsafe RetainerContext? FindLoadedRetainerItem(uint itemId) {
        var manager = InventoryManager.Instance();
        var retainerManager = RetainerManager.Instance();
        var activeRetainer = retainerManager == null ? null : retainerManager->GetActiveRetainer();
        if (manager == null || activeRetainer == null || activeRetainer->RetainerId == 0) return null;
        foreach (var name in new[] { "RetainerPage1", "RetainerPage2", "RetainerPage3", "RetainerPage4", "RetainerPage5", "RetainerPage6", "RetainerPage7", "RetainerCrystals" }) {
            if (!Enum.TryParse<InventoryType>(name, out var containerType)) continue;
            var container = manager->GetInventoryContainer(containerType);
            if (container == null || !container->IsLoaded || container->Items == null || container->Size <= 0) continue;
            for (var index = 0; index < container->Size; index++) {
                var item = container->Items[index];
                if (item.ItemId == itemId && item.Quantity > 0)
                    return new RetainerContext(activeRetainer->RetainerId.ToString(), activeRetainer->NameString ?? "");
            }
        }
        lock (RetainerListingCacheLock) {
            if (RecentRetainerItems.TryGetValue(itemId, out var cached) && cached.ObservedAtUtc >= DateTime.UtcNow.AddSeconds(-10)
                && cached.Context.RetainerId == activeRetainer->RetainerId.ToString()) return cached.Context;
            RecentRetainerItems.Remove(itemId);
        }
        return null;
    }

    public static bool CaptureLoadedRetainerListings() => CaptureLoadedRetainerListings(out _);

    // readRetainerIds: the retainer whose RetainerMarket was read in this call (RetainerListingReadPolicy), whether or not its
    // listings changed; empty when nothing was read. The return value still means "the cached listings changed".
    internal static bool CaptureLoadedRetainerListings(out string[] readRetainerIds) {
        readRetainerIds = [];
        unsafe {
            // Do not walk retained inventory containers while normal gameplay
            // is active. The manager can keep stale page data resident after
            // leaving a bell or switching retainers; only a stably active
            // retainer is valid data.
            if (StableActiveRetainerId(DateTime.UtcNow) is null) return false;
            var manager = InventoryManager.Instance();
            if (manager == null) return false;
            ReadLoadedRetainerBags(manager);
            var read = ReadActiveRetainerListings(manager);
            readRetainerIds = RetainerListingReadPolicy.ReadRetainerIds(read.Observed, read.RetainerIds);
            if (!read.Observed || read.RetainerIds.Length != 1) return false;
            lock (RetainerListingCacheLock) {
                var retainerId = read.RetainerIds[0];
                if (RetainerListingCache.TryGetValue(retainerId, out var prior)
                    && prior.RetainerIds.SequenceEqual(read.RetainerIds, StringComparer.Ordinal)
                    && prior.Items.SequenceEqual(read.Items)) return false;
                RetainerListingCache[retainerId] = read;
                return true;
            }
        }
    }

    // Null when the player inventory is not a usable read (see
    // InventoryObservationPolicy). Unopened saddlebags are carried from their
    // last loaded contents for this owned character, never reported as empty.
    public static unsafe InventoryRead? ReadAllContainers(IDataManager dataManager, IDictionary<string, InventoryContainerObservation> carried, NativeRowBudget budget,
        IDictionary<string, DateTime> readTimes) {
        var manager = InventoryManager.Instance();
        if (manager == null || !PlayerItemsArrived(manager)) return null;
        var reads = new List<ContainerRead>(PlayerContainers.Length);
        // Testing 0.0.129.5 (#1321): the raw slot of each row read now, by the row object (two equal stacks are two rows).
        var rowSlots = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        foreach (var containerType in PlayerContainers) {
            var container = manager->GetInventoryContainer(containerType);
            var location = containerType.ToString();
            var loaded = Loaded(container);
            budget.RequireShape(location, loaded ? container->Size : -1);
            if (!loaded) { reads.Add(new(location, false, [])); continue; }
            var rows = budget.Read<InventoryRow>(location + ":rows", container->Size, index => {
                var item = container->Items[index];
                if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) return (false, null!);
                var highQuality = (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0;
                var row = new InventoryRow(item.ItemId, highQuality ? 0 : item.Quantity, highQuality ? item.Quantity : 0,
                    containerType == InventoryType.EquippedItems ? item.Quantity : 0, location, InventoryObservationPolicy.NativeSource);
                rowSlots[row] = index;
                return (true, row);
            });
            reads.Add(new(location, true, rows));
        }
        // #1781: an empty saddlebag page counts only once the saddlebag was open with that page loaded.
        reads = SaddlebagEmpties.Apply(reads, PlayerContentId());
        var now = DateTime.UtcNow;
        var assembled = InventoryObservationPolicy.Assemble(reads, carried, now);
        if (assembled is null) return null;
        // 0.0.129.5: the saddlebags read now get a read time; carried ones send their last read time.
        CarriedReadTimePolicy.Record(reads, carried, readTimes, now);
        var carriedAt = CarriedReadTimePolicy.CarriedAt(assembled.CarriedLocations, carried, readTimes, now);
        var retainerBags = ReadLoadedRetainerBags(manager);
        var armoire = ArmoireCollector.Read(dataManager);
        CaptureLoadedRetainerListings(out var readRetainerIds);
        RetainerListingRead retainerListings;
        lock (RetainerListingCacheLock) {
            var cached = RetainerListingCache.Values.ToArray();
            retainerListings = new RetainerListingRead(cached.SelectMany((entry) => entry.Items).ToArray(), cached.Length > 0, cached.SelectMany((entry) => entry.RetainerIds).Distinct(StringComparer.Ordinal).ToArray());
        }
        var inventoryRead = new InventoryRead(assembled.Items, retainerListings.Items, retainerListings.Observed, retainerListings.RetainerIds, retainerBags.Items, retainerBags.Observed, armoire.Items, armoire.Observed,
            assembled.ObservedLocations, assembled.CarriedLocations, assembled.UnobservedLocations, retainerBags.RetainerIds, readRetainerIds);
        return inventoryRead with { CarriedObservedAt = carriedAt,
            RowSlots = [.. assembled.Items.Select(row => rowSlots.TryGetValue(row, out var slot) ? (int?)slot : null)] };
    }

    // Null when the equipped container is not loaded.
    public static unsafe object[]? ReadEquippedItems() {
        var manager = InventoryManager.Instance();
        if (manager == null) return null;
        var container = manager->GetInventoryContainer(InventoryType.EquippedItems);
        if (!Loaded(container) || !HasItems(container)) return null;
        return Enumerable.Range(0, container->Size).Select(index => {
            var item = container->Items[index];
            return (object)new { slot = $"Equipped {index + 1}", itemId = item.ItemId, quantity = item.Quantity, isHq = (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0 };
        }).Where(item => ((dynamic)item).itemId > 0 && ((dynamic)item).quantity > 0).ToArray();
    }

    // Retainer containers only exist after that retainer has been opened in this
    // game session. Enum parsing keeps this patch-tolerant across client names;
    // absent/unloaded containers are deliberately not reported as empty. Pages
    // stay resident after leaving a bell or switching retainers, so they are
    // attributed only to the stably active retainer.
    private static unsafe RetainerBagRead ReadLoadedRetainerBags(InventoryManager* manager) {
        var now = DateTime.UtcNow;
        var retainerId = StableActiveRetainerId(now);
        if (retainerId is null) { lastBags = null; return new RetainerBagRead([], false, []); }
        if (now < nextBagCapture && lastBags?.RetainerIds.FirstOrDefault() == retainerId) return lastBags;
        var result = new List<object>();
        var itemIds = new HashSet<uint>();
        var observed = false;
        foreach (var name in new[] { "RetainerPage1", "RetainerPage2", "RetainerPage3", "RetainerPage4", "RetainerPage5", "RetainerPage6", "RetainerPage7", "RetainerCrystals" }) {
            if (!Enum.TryParse<InventoryType>(name, out var containerType)) continue;
            var container = manager->GetInventoryContainer(containerType);
            if (!Loaded(container)) continue;
            observed = true;
            for (var index = 0; index < container->Size; index++) {
                var item = container->Items[index];
                if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) continue;
                var highQuality = (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0;
                itemIds.Add(item.ItemId);
                result.Add(new { retainerId, itemId = item.ItemId, quantity = highQuality ? 0 : item.Quantity, hqQuantity = highQuality ? item.Quantity : 0, location = containerType.ToString(), slot = index, source = "native_loaded_retainer_state" });
            }
        }
        var retainerManager = RetainerManager.Instance();
        var active = retainerManager == null ? null : retainerManager->GetActiveRetainer();
        if (active == null || active->RetainerId.ToString() != retainerId) return new([], false, []);
        // #1781: no item at all, although the retainer list counts some or the worn gear isn't there either: not arrived.
        observed = observed && RetainerEmpties.Counts(retainerId, RetainerPart.Bags, result.Count == 0, BagsMayBeFilled(manager, active));
        var context = new RetainerContext(retainerId, active->NameString ?? "");
        lock (RetainerListingCacheLock) {
            foreach (var itemId in itemIds) RecentRetainerItems[itemId] = (context, now);
            TransientEvidencePolicy.Prune(RecentRetainerItems, now, TimeSpan.FromSeconds(10), entry => entry.ObservedAtUtc);
        }
        nextBagCapture = now.AddSeconds(1);
        return lastBags = new(result.ToArray(), observed, observed ? [retainerId] : []);
    }

    // RetainerMarket is the native container backing the active retainer's
    // selling-list window. Asking prices are held separately by the inventory
    // manager and are read slot-for-slot; no network or UI action is performed.
    private static unsafe RetainerListingRead ReadActiveRetainerListings(InventoryManager* manager) {
        var retainerManager = RetainerManager.Instance();
        if (retainerManager == null) return new RetainerListingRead([], false, []);
        var activeRetainer = retainerManager->GetActiveRetainer();
        if (activeRetainer == null || activeRetainer->RetainerId == 0) return new RetainerListingRead([], false, []);
        var container = manager->GetInventoryContainer(InventoryType.RetainerMarket);
        if (container == null || !container->IsLoaded || container->Items == null || container->Size <= 0) return new RetainerListingRead([], false, []);

        var result = new List<RetainerListingItem>();
        var retainerId = activeRetainer->RetainerId;
        var retainerName = activeRetainer->NameString ?? "";
        for (var index = 0; index < container->Size; index++) {
            var listing = container->Items[index];
            if (listing.ItemId == 0 || listing.Quantity <= 0 || listing.IsSymbolic) continue;
            var unitPrice = manager->GetRetainerMarketPrice(listing.Slot);
            if (unitPrice == 0) continue;
            result.Add(new RetainerListingItem(
                retainerId.ToString(),
                retainerName,
                listing.ItemId,
                listing.Quantity,
                unitPrice,
                (listing.Flags & InventoryItem.ItemFlags.HighQuality) != 0,
                listing.Slot,
                "native_loaded_retainer_listing_state"));
        }
        if (!RetainerEmpties.Counts(retainerId.ToString(), RetainerPart.Listings, result.Count == 0, activeRetainer->MarketItemCount > 0)) return new RetainerListingRead([], false, []);
        return new RetainerListingRead(result.ToArray(), true, [retainerId.ToString()]);
    }

    // Null when the Currency container is not loaded. A loaded container with
    // no positive balances is a genuine empty list (all balances zero).
    public static unsafe CurrencyRow[]? ReadCurrencyItems() {
        var manager = InventoryManager.Instance();
        if (manager == null) return null;
        var container = manager->GetInventoryContainer(InventoryType.Currency);
        if (!Loaded(container) || !PlayerItemsArrived(manager)) return CurrencyObservationPolicy.Rows(false, []);
        var result = new List<CurrencyRow>();
        for (var index = 0; index < container->Size; index++) {
            var item = container->Items[index];
            if (item.ItemId == 0 || item.Quantity <= 0 || item.IsSymbolic) continue;
            result.Add(new(item.ItemId, item.Quantity, "native_client_state"));
        }
        return CurrencyObservationPolicy.Rows(true, result);
    }

    public static unsafe RetainerInventorySourceRead[] ReadRetainerInventoryCoverage(IEnumerable<RetainerVentureProfile> retainers) {
        var now = DateTime.UtcNow;
        var manager = InventoryManager.Instance();
        var result = new List<RetainerInventorySourceRead>();
        result.Add(ReadCoverageSource(manager, "character_inventory", null, now,
            InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4));
        result.Add(ReadCoverageSource(manager, "chocobo_saddlebag", null, now,
            InventoryType.SaddleBag1, InventoryType.SaddleBag2));
        result.Add(ReadCoverageSource(manager, "premium_saddlebag", null, now,
            InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2));
        result.Add(ReadCoverageSource(manager, "armoury_chest", null, now,
            InventoryType.EquippedItems, InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
            InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets,
            InventoryType.ArmoryEar, InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings, InventoryType.ArmorySoulCrystal));
        result.Add(ReadCoverageSource(manager, "crystals", null, now, InventoryType.Crystals));
        result.Add(ReadCoverageSource(manager, "currency_inventory", null, now, InventoryType.Currency));

        // Retainer pages stay resident after a switch; only a stably active retainer owns them.
        var activeRetainerId = StableActiveRetainerId(now);
        var retainerContainerNames = new[] { "RetainerPage1", "RetainerPage2", "RetainerPage3", "RetainerPage4", "RetainerPage5", "RetainerPage6", "RetainerPage7", "RetainerCrystals" };
        var retainerTypes = retainerContainerNames.Where(name => Enum.TryParse<InventoryType>(name, out _)).Select(name => Enum.Parse<InventoryType>(name)).ToArray();
        foreach (var retainer in retainers.OrderBy(entry => entry.RetainerId, StringComparer.Ordinal)) {
            result.Add(ReadCoverageSource(activeRetainerId == retainer.RetainerId ? manager : null, "retainer_inventory", retainer.RetainerId, now, retainerTypes));
        }
        return result.ToArray();
    }

    private static unsafe bool BagsMayBeFilled(InventoryManager* manager, RetainerManager.Retainer* active) {
        var gear = manager->GetInventoryContainer(InventoryType.RetainerEquippedItems);
        return RetainerEmptyReads.BagsMayBeFilled(active->ItemCount, active->ClassJob != 0, Loaded(gear) && HasItems(gear));
    }

    private static unsafe bool RetainerBagsCount(InventoryManager* manager, string retainerId, bool empty) {
        var retainers = RetainerManager.Instance();
        var active = retainers == null ? null : retainers->GetActiveRetainer();
        return active != null && active->RetainerId.ToString() == retainerId
            && RetainerEmpties.Counts(retainerId, RetainerPart.Bags, empty, BagsMayBeFilled(manager, active));
    }

    private static unsafe RetainerInventorySourceRead ReadCoverageSource(InventoryManager* manager, string source, string? retainerId, DateTime observedAtUtc, params InventoryType[] types) {
        var containers = types.Select(type => {
            var container = manager == null ? null : manager->GetInventoryContainer(type);
            var loaded = container != null && container->IsLoaded && container->Items != null && container->Size >= 0;
            var used = 0;
            if (loaded) for (var index = 0; index < container->Size; index++) {
                var item = container->Items[index];
                if (item.ItemId > 0 && item.Quantity > 0 && !item.IsSymbolic) used++;
            }
            // #1781: an empty saddlebag page by the same rule as in ReadAllContainers.
            if (loaded && used == 0 && Array.IndexOf(CarriedContainers, type) >= 0 && !SaddlebagEmpties.EmptyCounts(PlayerContentId(), type.ToString())) loaded = false;
            return new RetainerInventoryContainerRead(type.ToString(), loaded, used, loaded ? container->Size : 0);
        }).ToArray();
        if (manager != null && (retainerId is null ? source is not ("chocobo_saddlebag" or "premium_saddlebag") && !PlayerItemsArrived(manager)
                : !RetainerBagsCount(manager, retainerId, containers.All(entry => entry.UsedSlots == 0))))
            containers = [.. containers.Select(entry => entry with { Loaded = false, UsedSlots = 0, MaximumSlots = 0 })];
        return new RetainerInventorySourceRead(source, retainerId, observedAtUtc, containers);
    }
}

internal sealed record InventoryRead(InventoryRow[] Items, object[] RetainerListings, bool RetainerListingsObserved, string[] RetainerListingRetainerIds, object[] RetainerBags, bool RetainerBagsObserved, object[] ArmoireItems, bool ArmoireObserved,
    string[] ObservedLocations, string[] CarriedLocations, string[] UnobservedLocations, string[] RetainerBagRetainerIds, string[] RetainerListingsReadRetainerIds) {
    // 0.0.129.5: each carried container's last read time (UTC); see CarriedReadTimePolicy.
    public IReadOnlyDictionary<string, DateTime> CarriedObservedAt { get; init; } = new Dictionary<string, DateTime>(StringComparer.Ordinal);
    // 0.0.129.5 (#1321): the raw slot of each of Items by index, null where unknown (carried rows). Testing uses it.
    public IReadOnlyList<int?> RowSlots { get; init; } = [];
}
internal sealed record RetainerBagRead(object[] Items, bool Observed, string[] RetainerIds);
internal sealed record RetainerContext(string RetainerId, string RetainerName);
internal sealed record RetainerBalanceRead(string RetainerId, string RetainerName, string Town, long Gil);
internal sealed record RetainerListingRead(RetainerListingItem[] Items, bool Observed, string[] RetainerIds);
internal sealed record RetainerListingItem(
    [property: JsonPropertyName("retainerId")] string RetainerId,
    [property: JsonPropertyName("retainerName")] string RetainerName,
    [property: JsonPropertyName("itemId")] uint ItemId,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("unitPrice")] ulong UnitPrice,
    [property: JsonPropertyName("isHq")] bool IsHq,
    [property: JsonPropertyName("slot")] short Slot,
    [property: JsonPropertyName("source")] string Source);
internal static class CurrencyCollector { public static CurrencyRow[]? Read() => NativeInventoryCollector.ReadCurrencyItems(); }

internal static class ArmoireCollector {
    private static IDataManager? catalogSource;
    private static ArmoireCatalogEntry[] catalog = [];

    // Only static definitions are cached; ownership is read anew for every sync.
    private static ArmoireCatalogEntry[] GetCatalog(IDataManager dataManager) {
        if (ReferenceEquals(catalogSource, dataManager)) return catalog;
        var entries = SheetRowCache<Lumina.Excel.Sheets.Cabinet>.Get(dataManager)
            .Select(row => new ArmoireCatalogEntry(row.RowId, row.Item.RowId)).ToArray();
        // An unavailable sheet is retried on the next read, never cached.
        if (entries.Length == 0) return entries;
        catalog = entries;
        catalogSource = dataManager;
        return catalog;
    }

#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // Null unless the armoire and its catalog are loaded.
    internal static unsafe uint[]? OwnedItemIds(IDataManager dataManager) {
        try {
            var uiState = UIState.Instance();
            if (uiState == null || !uiState->Cabinet.IsCabinetLoaded()) return null;
            var cabinet = &uiState->Cabinet;
            var catalog = GetCatalog(dataManager);
            return catalog.Length == 0 ? null : ArmoireSnapshotPolicy.BuildOwnedItemIds(catalog, cabinet->IsItemInCabinet);
        } catch {
            return null;
        }
    }

#endif
    public static unsafe ArmoireRead Read(IDataManager dataManager) {
        try {
            var uiState = UIState.Instance();
            if (uiState == null || !uiState->Cabinet.IsCabinetLoaded()) return new ArmoireRead(false, []);
            var cabinet = &uiState->Cabinet;
            var catalog = GetCatalog(dataManager);
            if (catalog.Length == 0) return new ArmoireRead(false, []);
            var itemIds = ArmoireSnapshotPolicy.BuildOwnedItemIds(catalog, cabinet->IsItemInCabinet);
            return new ArmoireRead(true, itemIds.Select(itemId => (object)new {
                itemId,
                armoireQuantity = 1,
                location = "Armoire",
                source = "native_loaded_armoire_state",
            }).ToArray());
        } catch {
            return new ArmoireRead(false, []);
        }
    }
}
internal sealed record ArmoireRead(bool Observed, object[] Items);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
// Read-only. Dresser slots load only after the player opens a glamour dresser this
// session; MirageManager can stay allocated afterwards with nothing loaded, so an
// unloaded or all-empty read is unobserved, never evidence (the glamour plate rule).
internal static class GlamourDresserCollector {
    public static unsafe GlamourDresserRead Read(IDataManager dataManager) {
        try {
            var manager = MirageManager.Instance();
            if (manager == null || !manager->PrismBoxLoaded) return GlamourDresserRead.Unobserved;
            var ids = manager->PrismBoxItemIds;
            var stain0 = manager->PrismBoxStain0Ids;
            var stain1 = manager->PrismBoxStain1Ids;
            // Outfit pieces: ItemFinderModule's dresser cache, used per slot only where it
            // holds the same item as the loaded dresser at this moment.
            var finder = FFXIVClientStructs.FFXIV.Client.UI.Misc.ItemFinderModule.Instance();
            var cached = finder != null && finder->IsGlamourDresserCached;
            var finderIds = cached ? finder->GlamourDresserItemIds : default;
            var finderBits = cached ? finder->GlamourDresserItemSetUnlockBits : default;
            var slots = new GlamourDresserSlot[ids.Length];
            for (var i = 0; i < ids.Length; i++) {
                ushort? mask = cached && i < finderIds.Length && i < finderBits.Length && finderIds[i] == ids[i] ? finderBits[i] : null;
                slots[i] = new(i, ids[i], i < stain0.Length ? stain0[i] : (byte)0, i < stain1.Length ? stain1[i] : (byte)0, mask);
            }
            var sets = SheetRowCache<MirageStoreSetItem>.Get(dataManager);
            return GlamourDresserSnapshotPolicy.Build(slots, sets.Select(row => row.RowId).ToHashSet());
        } catch {
            return GlamourDresserRead.Unobserved;
        }
    }
}
#endif

internal static class AchievementCollector {
    public static AchievementRead ReadUnlockedIds(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        if (!unlockState.IsAchievementListLoaded) return new AchievementRead(false, []);
        try {
            var rows = SheetRowCache<Lumina.Excel.Sheets.Achievement>.Get(dataManager);
            return rows.Length == 0 ? new AchievementRead(false, []) : new AchievementRead(true, budget.Ids(rows, unlockState.IsAchievementComplete, row => row.RowId));
        } catch (Exception error) when (error is not NativeScanPendingException and not NativeScanChangedException) { return new AchievementRead(false, []); }
    }
}
internal sealed record AchievementRead(bool Loaded, long[] Ids);

internal static class CharacterProgressCollector {
    // Null unless the player state, equipped container and every catalog are
    // loaded: the Site replaces jobs, gear, recipes and fish wholesale.
    public static unsafe CharacterProgressRead? Read(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        var player = PlayerState.Instance();
        if (player == null || !player->IsLoaded) return null;
        var classJobs = SheetRowCache<ClassJob>.Get(dataManager);
        var recipes = SheetRowCache<Recipe>.Get(dataManager);
        var fish = SheetRowCache<FishParameter>.Get(dataManager);
        if (classJobs.Length == 0 || recipes.Length == 0 || fish.Length == 0) return null;
        var crafting = budget.Ids(recipes, unlockState.IsRecipeUnlocked, row => row.RowId);
        var gathering = budget.Ids(fish, row => row.IsInLog && player->IsFishCaught((uint)row.RowId), row => row.RowId);
        var equipped = NativeInventoryCollector.ReadEquippedItems();
        if (equipped is null) return null;
        var jobs = classJobs.Select(row => new { id = (int)row.RowId, name = row.Name.ToString(), abbreviation = row.Abbreviation.ToString(), level = (int)player->GetClassJobLevel((int)row.RowId, false) }).Where(row => row.level > 0).Cast<object>().ToArray();
        return new CharacterProgressRead((uint)player->CurrentClassJobId, jobs, equipped, crafting, gathering);
    }
}
internal sealed record CharacterProgressRead(uint CurrentJobId, object[] Jobs, object[] EquippedItems, long[] CraftingRecipeIds, long[] GatheringLogIds);

internal static class CollectibleCollector {
    internal static unsafe ulong ReadCharacter(IClientState clientState) {
        if (!clientState.IsLoggedIn) return 0;
        var player = PlayerState.Instance();
        return player != null && player->IsLoaded ? player->ContentId : 0;
    }

    public static long[] ReadCards(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        return Read<TripleTriadCard>(dataManager, unlockState.IsTripleTriadCardUnlocked, budget);
    }
    public static long[] ReadMinions(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        return Read<Companion>(dataManager, unlockState.IsCompanionUnlocked, budget);
    }
    public static long[] ReadMounts(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        return Read<Mount>(dataManager, unlockState.IsMountUnlocked, budget);
    }
    // BuddyEquip is the authoritative game-data sheet for the player's chocobo
    // companion equipment. IUnlockState reads its client-owned unlock state;
    // this deliberately does not infer bardings from mounts or item ownership.
    public static long[] ReadBardings(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<BuddyEquip>(dataManager, unlockState.IsBuddyEquipUnlocked, budget);
    public static long[] ReadEmotes(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        return Read<Emote>(dataManager, unlockState.IsEmoteUnlocked, budget);
    }
    private static long[] Read<T>(IDataManager dataManager, Func<T,bool> unlocked, NativeRowBudget budget) where T : struct, Lumina.Excel.IExcelRow<T> => budget.Ids(SheetRowCache<T>.GetRequired(dataManager), unlocked, row => row.RowId);
    public static long[] ReadOrchestrions(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<Orchestrion>(dataManager, unlockState.IsOrchestrionUnlocked, budget);
    public static long[] ReadFashions(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<Ornament>(dataManager, unlockState.IsOrnamentUnlocked, budget);
    public static long[] ReadBlueMageSpells(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<AozAction>(dataManager, unlockState.IsAozActionUnlocked, budget);
    public static long[] ReadSightseeingLog(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<Adventure>(dataManager, unlockState.IsAdventureComplete, budget);
    public static long[] ReadAetherCurrents(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<AetherCurrent>(dataManager, unlockState.IsAetherCurrentUnlocked, budget);
    public static long[] ReadPortraitBackgrounds(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<BannerBg>(dataManager, unlockState.IsBannerBgUnlocked, budget);
    public static unsafe long[] ReadPortraitConditions(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<BannerCondition>(dataManager, row => {
        // IUnlockState returns false for an unavailable native EXD row, too.
        // Check its maintained source before interpreting false as not owned.
        if (ExdModule.GetBannerConditionByIndex(row.RowId) == null) throw new CollectibleSourceUnavailableException(nameof(BannerCondition), row.RowId);
        return unlockState.IsBannerConditionUnlocked(row);
    }, budget);
    public static long[] ReadPortraitDecorations(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<BannerDecoration>(dataManager, unlockState.IsBannerDecorationUnlocked, budget);
    public static long[] ReadPortraitFacials(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<BannerFacial>(dataManager, unlockState.IsBannerFacialUnlocked, budget);
    public static long[] ReadPortraitFrames(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<BannerFrame>(dataManager, unlockState.IsBannerFrameUnlocked, budget);
    public static long[] ReadPortraitPoses(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<BannerTimeline>(dataManager, unlockState.IsBannerTimelineUnlocked, budget);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // Facewear: every unlocked Glasses row (one per style colour), sent as facewearGlassesIds.
    public static long[] ReadFacewear(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<Glasses>(dataManager, unlockState.IsGlassesUnlocked, budget);
    // Hairstyles and face paints: one entry per nonzero CharaMakeCustomize.UnlockLink, the Scribe catalog key.
    // Race, tribe and gender variants share an unlock link, so values are deduplicated.
    public static long[] ReadHairstyleUnlockLinks(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) =>
        CollectibleOwnership.Distinct(budget.Ids(SheetRowCache<CharaMakeCustomize>.GetRequired(dataManager),
            row => row.UnlockLink != 0 && unlockState.IsUnlockLinkUnlocked(row.UnlockLink), row => row.UnlockLink));
    // Outfits: Mirage Store set items held in the glamour dresser, plus any in the armoire. Null (key omitted)
    // until this session has loaded the dresser: an unloaded dresser is never evidence of a missing outfit.
    public static unsafe long[]? ReadOutfitSetIds(IDataManager dataManager) {
        var manager = MirageManager.Instance();
        if (manager == null || !manager->PrismBoxLoaded) return null;
        var sets = SheetRowCache<MirageStoreSetItem>.Get(dataManager);
        if (sets.Length == 0) return null;
        var dresser = new List<uint>(800);
        foreach (var itemId in manager->PrismBoxItemIds) dresser.Add(itemId);
        return CollectibleOwnership.OutfitSetIds(sets.Select(row => row.RowId), dresser, ArmoireCollector.OwnedItemIds(dataManager) ?? []);
    }
    // Titles: every unlocked Title row, sent as titleIds. The game sends the client the title list only when the player asks for
    // it in game; until then the list is left out and named (TitleList), never sent empty, and the Site keeps the last one.
    public static long[] ReadTitles(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) {
        if (!unlockState.IsTitleListLoaded) throw new CollectibleSourceUnavailableException("TitleList");
        return Read<Lumina.Excel.Sheets.Title>(dataManager, unlockState.IsTitleUnlocked, budget);
    }
#endif
    public static long[] ReadMasterRecipeBooks(IDataManager dataManager, IUnlockState unlockState, NativeRowBudget budget) => Read<SecretRecipeBook>(dataManager, unlockState.IsSecretRecipeBookUnlocked, budget);

    // Folklore ownership is read from the authoritative unlock state keyed by
    // GatheringSubCategory, then transmitted as stable tome Item row IDs. A
    // single tome may unlock more than one subcategory, so canonical item IDs
    // are deduplicated before the complete Collectibles snapshot is sent.
    public static unsafe long[] ReadFolkloreBookIds(IDataManager dataManager, NativeRowBudget budget) {
        var player = PlayerState.Instance();
        var books = SheetRowCache<GatheringSubCategory>.GetRequired(dataManager);
        if (player == null || !player->IsLoaded) throw new CollectibleSourceUnavailableException(nameof(PlayerState));
        return budget.Ids(books, row => row.RowId > 0 && row.Item.RowId > 0 && player->IsFolkloreBookUnlocked((uint)row.RowId),
                row => row.Item.RowId)
            .Distinct()
            .Order()
            .ToArray();
    }
}

internal static class SheetRowCache<T> where T : struct, Lumina.Excel.IExcelRow<T> {
    private static readonly object CacheLock = new();
    private static readonly ObservedSheetRows<T> Cache = new();

    public static T[] Get(IDataManager dataManager) {
        lock (CacheLock) {
            return Cache.Get(dataManager, () => dataManager.GetExcelSheet<T>()?.Where(row => row.RowId > 0)) ?? [];
        }
    }

    public static T[] GetRequired(IDataManager dataManager) {
        var rows = Get(dataManager);
        // These supported catalogs contain definitions even for an owner with
        // zero unlocks. Empty definitions cannot prove complete-empty ownership.
        if (rows.Length == 0) throw new CollectibleSourceUnavailableException(typeof(T).Name);
        return rows;
    }
}
