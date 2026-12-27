using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;

namespace GillionsGameSync;

public sealed partial class Plugin {
    private readonly PermissionAuthority permissionAuthority = new();
    private readonly Dictionary<string, string> permissionTransitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> permissionFreshFrom = new(StringComparer.Ordinal);
    // P3: the last granted decision per key and when it began, so a lapse and re-grant
    // of the same decision (an outage longer than the lease) keeps its fresh-from time.
    private readonly Dictionary<string, (string Identity, DateTime From)> permissionGranted = new(StringComparer.Ordinal);
    private bool SitePermissionOrigin => NativeProduct.TransportOrigin(configuration.ActiveSession?.Origin);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private bool nativeVersionReported;
    private volatile bool inDuty = false;
#endif
    private DateTime nextPermissionMaintenanceUtc;
    private bool PermissionEnabled(string key, bool historical) => !SitePermissionOrigin ? historical
        : HasPairedSession && activeOwnedState is not null && permissionAuthority.Allows(key, historical, Environment.TickCount64);
    private bool ExplicitPermission(string key) => SitePermissionOrigin && permissionAuthority.Explicit(key, Environment.TickCount64);
    private bool ItemLinksEnabled => PermissionEnabled("itemLinks", configuration.EnableItemLinkRequests);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    private bool PartyFinderLinksEnabled => SitePermissionOrigin
        ? HasPairedSession && activeOwnedState is not null && permissionAuthority.PartyFinderLinks(configuration.EnableItemLinkRequests,
            configuration.EnablePartyFinderLinkRequests, Environment.TickCount64)
        : configuration.EnableItemLinkRequests && configuration.EnablePartyFinderLinkRequests;
#endif
    private bool WebsiteLinksEnabled => ItemLinksEnabled
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        || MapFlagsEnabled
        || PartyFinderLinksEnabled
#endif
        ;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // Site already classifies/filters automatic vs explicit commands and validates
    // focus at poll/consume. The unchanged wire shape has no invented mode field.
    private bool HuntReceivingEnabled => !inDuty && SitePermissionOrigin && HasPairedSession && activeOwnedState is not null
        && permissionAuthority.HuntReceiving(configuration.AutomaticallyShowHuntMap, Environment.TickCount64);
    private bool MarketEnabled => NativeProduct.TransportOrigin(configuration.ActiveSession?.Origin)
        && PermissionEnabled("marketContribution", configuration.ContributeObservedMarketData);
    private bool TravelEnabled => PermissionEnabled("huntRoutingLocation", configuration.ShareHuntRoutingLocation);
    private static string PersonalPermission(string resource) => resource == "hunt_bills" ? "personalHunts" : "personalSubmarines";
    private DateTime FreshFrom(string key) => permissionFreshFrom.GetValueOrDefault(key, DateTime.MaxValue);
    private string PermissionIdentity(string key) => permissionAuthority.Identity(key, Environment.TickCount64);
    // Existing durable denial field stores only a bounded fingerprint for an
    // explicit decision, never the Site generation. Legacy uses its unchanged
    // enrollment key so old authorization stops remain effective after upgrade.
    private string ContributionAuthority(string key) => ExplicitPermission(key)
        ? PersonalSyncPolicy.Hash(configuration.ActiveSession!.Generation + ":" + PermissionIdentity(key))
        : configuration.ActiveSession!.Generation;
    private bool RecordContributionDenial(string key, string enrollment, string captured, string existingStop) {
        var known = permissionAuthority.KnownIdentity(key);
        var current = configuration.ActiveSession?.Generation;
        var knownAuthority = known is null ? null : known == "legacy" ? current
            : PersonalSyncPolicy.Hash(current + ":" + known);
        return ContributionDenialPolicy.Record(enrollment, current, captured, knownAuthority, existingStop);
    }
#endif
    private bool ApplyPermissions(string json, SyncRequestPermit permit, HttpResponseMessage response, TimeSpan roundTrip) {
        if (!NativeProduct.TransportOrigin(permit.Origin)) return false;
        // Observe expired old authority before a same-decision renewal can hide
        // its loss in the regular 250ms maintenance gap. This is command/queue
        // maintenance only; it performs no additional gameplay reads.
        ReconcilePermissions(force: true);
        permissionAuthority.Bind(permit.Session!.Generation + ":" + permit.ContentId, permit.Session.DeviceId);
        // Only the exact authenticated, non-redirected origin supplies issuer time.
        var now = DateTime.UtcNow;
        if (response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) != permit.Origin
            || roundTrip < TimeSpan.Zero || roundTrip > TimeSpan.FromSeconds(30)) { permissionAuthority.Invalidate(); return false; }
        if (response.Headers.Date is { } date) {
            if ((date.UtcDateTime - now).Duration() > TimeSpan.FromSeconds(30)) { permissionAuthority.Invalidate(); return false; }
            now = date.UtcDateTime.AddSeconds(1).Add(roundTrip);
        }
        var accepted = permissionAuthority.Apply(json, now, Environment.TickCount64);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        nativeVersionReported = true;
#endif
        ReconcilePermissions(force: true);
        return accepted;
    }
    private void ReconcilePermissions(bool force = false) {
        NoteLocalConsent();
        var now = DateTime.UtcNow;
        if (!force && now < nextPermissionMaintenanceUtc) return;
        nextPermissionMaintenanceUtc = now.AddMilliseconds(250);
        var clock = Environment.TickCount64;
        foreach (var key in PermissionAuthority.Keys) {
            try {
                ReconcilePermission(key, clock, now);
            } catch (Exception error) {
                backgroundObservation.Report(key, error);
            }
        }
        // 0.0.126: kills held while a lease lapsed are dropped, unwritten, once the decision they were read under ends
        // (an answer from Gillions, another decision, a new pairing or character).
        huntLocal.DropHeldIfEnded();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        Observe("market permission", now, static (plugin, _) => plugin.marketContributor.SetEnabled(plugin.MarketEnabled));
        Observe("travel permission", now, static (plugin, _) => {
            plugin.travelLocal.SetEnabled(plugin.TravelEnabled);
            // Release B: permission off drops the pending travel sample even while travel upload is paused.
            if (!plugin.TravelEnabled) plugin.ClearTravelPending();
        });
#endif
        Observe("Party Finder permission", now, static (plugin, _) => plugin.partyFinderContributor.SetEnabled(plugin.PartyFinderContributionEnabled));
    }

    // Reviewer 12-05 (consent): a kept fresh-from (P3) must never outlive a local consent change.
    // While the lease has lapsed the identity reads "unavailable" whatever the local toggle, so a
    // local OFF -> ON then makes no transition, and the re-grant would match the old entry and
    // reopen the old floor. Every frame, before the 250 ms gate, a change in a key's local toggles
    // drops that key's kept grant, whichever setter made it (a double-click included).
    // Cost: about 12 field reads and int compares per frame, no allocation.
    private readonly int[] localConsentSeen = Enumerable.Repeat(-1, PermissionAuthority.Keys.Length).ToArray();
    private static int Bit(bool on, int shift = 0) => on ? 1 << shift : 0;
    private int LocalConsent(string key) => key switch {
        "itemLinks" => Bit(configuration.EnableItemLinkRequests),
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        "marketContribution" => Bit(configuration.ContributeObservedMarketData),
        "partyFinderContribution" => Bit(configuration.EnableGillionsPartyFinderContributions),
        "personalHunts" => Bit(configuration.SyncPersonalHunts) | Bit(configuration.HuntBills.LocalRetentionEnabled, 1),
        "personalSubmarines" => Bit(configuration.SyncPersonalSubmarines) | Bit(configuration.SubmarineVoyages.LocalRetentionEnabled, 1),
        "huntRoutingLocation" => Bit(configuration.ShareHuntRoutingLocation),
        "partyFinderLinks" => Bit(configuration.EnableItemLinkRequests) | Bit(configuration.EnablePartyFinderLinkRequests, 1),
        "automaticHuntMaps" => Bit(configuration.AutomaticallyShowHuntMap),
        "mapFlags" => Bit(configuration.EnableMapFlagRequests),
#else
        "partyFinderContribution" => Bit(configuration.EnablePartyFinderContributions),
#endif
        _ => 0, // desynthesisResults: Site-only, no local toggle.
    };
    private void NoteLocalConsent() {
        var keys = PermissionAuthority.Keys;
        for (var i = 0; i < keys.Length; i++) {
            var consent = LocalConsent(keys[i]);
            if (localConsentSeen[i] == consent) continue;
            var first = localConsentSeen[i] < 0; // the value loaded at start is not a change
            localConsentSeen[i] = consent;
            if (!first) LocalConsentChanged(keys[i], consent);
        }
    }

    private void LocalConsentChanged(string key, int consent) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // 0.0.126.1 (PP 12-07, consent): under an explicit Site decision for Hunts, the retention box and the local Hunts
        // flag are not consent (uploads read the Site's decision alone), so a change keeps the grant and its floor. A box
        // changed during an outage no longer pushes the floor past kills held or kept meanwhile. The Site's own decisions
        // still move the floor (another identity), and a legacy decision keeps the rule below (T7b).
        if (key == "personalHunts" && permissionAuthority.KnownIdentity(key)?.StartsWith("explicit:", StringComparison.Ordinal) == true) return;
#endif
        permissionGranted.Remove(key);     // the next grant starts a new floor
        permissionTransitions.Remove(key); // and runs the full transition (in-flight cancelled, prepared copies withdrawn)
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // Defect 3 during a lapse: local consent going off drops the pending hunt counts even though
        // no transition can be seen. Local retention is part of consent only for a legacy decision.
        var explicitGrant = permissionAuthority.KnownIdentity(key)?.StartsWith("explicit:", StringComparison.Ordinal) == true;
        if (key == "personalHunts" && ((consent & 1) == 0 || (consent & 2) == 0 && !explicitGrant)) ClearHuntOutbox();
#endif
    }

    private void ReconcilePermission(string key, long clock, DateTime now) {
        var identity = SitePermissionOrigin ? permissionAuthority.Identity(key, clock) : "historical";
        if (key == "itemLinks") identity += ":" + ItemLinksEnabled;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        identity += ":" + (key switch {
            "marketContribution" => MarketEnabled,
            "partyFinderContribution" => PartyFinderContributionEnabled,
            "personalHunts" => PersonalEnabled("hunt_bills"),
            "personalSubmarines" => PersonalEnabled("submarine_personal"),
            "huntRoutingLocation" => TravelEnabled,
            "partyFinderLinks" => PartyFinderLinksEnabled,
            "automaticHuntMaps" => HuntReceivingEnabled,
            _ => false,
        });
#endif
        if (permissionTransitions.GetValueOrDefault(key) == identity) return;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (key == DesynthesisResults.Permission) DesynthesisPermissionChanged();
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (key == MapFlagPolicy.PermissionKey) requestLifetime.InvalidateItemLinks();
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (key == "marketContribution") { marketContributor.SetEnabled(false); marketContributor.RefreshSession(null); }
        if (key == "partyFinderContribution") partyFinderContributor.SetEnabled(false);
        if (key == "huntRoutingLocation") { ClearTravelPending(); travelLocal.ClearSession(); travelRetries.Clear(); }
        if (key is "personalHunts" or "personalSubmarines") {
            var resource = key == "personalHunts" ? "hunt_bills" : "submarine_personal";
            privateRetries?.Remove(resource);
            if (personalCancellation.Remove(resource, out var previous)) { previous.Cancel(); previous.Dispose(); }
            if (key == "personalHunts") {
                huntCoverageSync.Clear();
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                ResetHuntSplit();
#endif
            }
            if (HasPairedSession && activeOwnedState is not null) {
                var owner = PersonalSyncPolicy.Owner(configuration.ActiveSession!.Generation,
                    HuntBillRetentionPolicy.CharacterKey(activeRetainerCharacterContentId));
                // Retained history is not erased. Obsolete prepared contribution
                // copies/nonces are withdrawn so OFF -> ON cannot replay them.
                if (PersonalSyncPolicy.Withdraw(configuration.PersonalSync, owner, resource) > 0)
                    RequestConfigurationSave();
            }
            nextPersonalUtc = DateTime.MinValue;
            if (key == "personalHunts") DropHuntOutboxAtOff(identity);
            if (!PersonalEnabled(resource)) ForgetSyncCategory(key == "personalHunts" ? SyncCategory.Hunt : SyncCategory.Submarine);
        }
        if (key == "huntRoutingLocation" && !TravelEnabled) ForgetSyncCategory(SyncCategory.Travel);
#endif
        permissionTransitions[key] = identity;
        var granted = !identity.StartsWith("unavailable", StringComparison.Ordinal);
        if (granted && permissionGranted.TryGetValue(key, out var last) && last.Identity == identity) permissionFreshFrom[key] = last.From;
        else {
            permissionFreshFrom[key] = now;
            if (granted) permissionGranted[key] = (identity, now);
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (key == "personalHunts") ObserveHuntGrant();
#endif
    }
}
