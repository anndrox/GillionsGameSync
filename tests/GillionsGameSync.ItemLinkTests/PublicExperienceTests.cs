using GillionsGameSync;

internal static class PublicExperienceTests {
    internal static void Run() {
        int checks=0;
        void Check(bool ok,string why) { checks++; if(!ok) throw new Exception(why); }
        var state=new HuntProgressState();
        HuntProgressSnapshot Snapshot(long clock,int kills=1,bool coverage=true,uint territory=100) =>
            new(territory,"Current area","",coverage,[new("bill:order:target","An exceptionally long localized-like target name",kills,3)],clock+6000);
        state.Update(false,100,Snapshot(0),0); Check(!state.Visible,"default OFF never auto-shows");
        state.Update(true,100,Snapshot(0),0); Check(state.Visible,"enable current-area auto-show");
        Check(state.Display.Rows.Single().Remaining==2,"remaining is primary, no subtraction needed");
        state.Close(); state.Update(true,100,Snapshot(1000,2),1000); Check(!state.Visible,"progress never defeats manual close");
        state.Update(true,100,Snapshot(2000,2),2000); Check(!state.Visible,"reconnect/UI refresh cannot defeat manual close");
        state.Update(true,101,Snapshot(3000,2,true,101),3000); Check(state.Visible,"new territory re-enables auto-show");
        state.Update(true,101,Snapshot(4000,3,true,101),4000);
        Check(state.Display.Rows.Single().Complete,"new completion holds a text row");
        Check(state.Display.Status=="All Hunt targets in this zone are done.","all complete needs verified coverage");
        state.Update(true,101,Snapshot(6400,3,true,101),6400); Check(state.Visible,"completion is held for 2.5 seconds");
        state.Update(true,101,Snapshot(6500,3,true,101),6500); Check(!state.Visible && state.Display.Rows.Length==0,"completed row removed and auto-window hidden");
        state.Open(); state.Update(true,101,Snapshot(7000,3,true,101),7000); Check(state.Visible,"manual reopen remains open");
        state.Update(true,101,Snapshot(7100,3,false,101),7100); Check(state.Display.Status == "The Hunt targets you can see here are complete."&&!state.Display.Status.Contains("All Hunt targets"),"fresh completed rows do not imply full current coverage or an outstanding read");
        state.Update(true,101,new(101,"Current area","",false,[],13200),7200);
        Check(state.Visible&&state.Display.Status=="None of your Hunt targets are in this zone."&&state.Display.Rows.Length==0,"manual open with fresh empty current-area rows is explicit, not updating or no bills");
        state.Update(true,101,new(101,"Current area","No current Hunt targets could be verified from this read. Bill state is unknown.",false,[],13300),7300);
        Check(state.Display.Status.Contains("Bill state is unknown")&&!state.Display.Status.Contains("updating"),"no admitted source observations are unknown, not an indefinitely pending update");
        state.Update(true,101,Snapshot(7400,1,false,101),7400);
        Check(state.Display.Status.Length==0&&state.Display.Rows.Single().Current==1,"current-area rows recover after a source gap without stale completion");
        state.Update(true,101,Snapshot(7400,1,false,102),7500);
        Check(state.Display.Status.Contains("updating")&&state.Display.Rows.Length==0,"different territory observations cannot masquerade as fresh current-area coverage");
        state.Update(true,101,Snapshot(0,2,true,101),8000); Check(state.Display.Rows.Length==0,"expired sample never displays stale numbers");
        state.Update(true,101,HuntProgressSnapshot.Unavailable,8000); Check(state.Display.Status.Contains("unavailable"),"unavailable is explicit");
        state.Update(false,101,Snapshot(8000,2,true,101),8000); Check(!state.Visible,"disable hides without local-history mutation");
        state.Update(true,100,Snapshot(8100),8100);state.Close();state.Invalidate();
        state.Update(true,100,Snapshot(8200,2),8200);Check(!state.Visible,"session reconnect preserves same-territory manual suppression");
        state.Invalidate(endTerritorySession:true);
        state.Update(true,100,Snapshot(8300,3),8300);Check(!state.Visible&&state.Display.Rows.Length==0,"new character cannot inherit a completion transition");
        state.Update(true,100,Snapshot(8400),8400);Check(state.Visible,"new character current incomplete observations may auto-show");
        state.Update(true,100,HuntProgressSnapshot.Unavailable,8500);
        state.Update(true,100,Snapshot(8600,3),8600);Check(state.Display.Rows.Length==0&&!state.Display.Status.Contains("complete"),"unavailable gap cannot prove a completion transition");
        state.Update(true,100,Snapshot(8700),8700);state.Update(true,100,Snapshot(8800,3),8800);
        state.Update(true,100,new(100,"Current area","",false,[new("new-bill","New target",0,1)],15000),8900);
        Check(state.Display.Rows.Length==1&&state.Display.Rows[0].Key=="new-bill","removed or replaced bill cannot retain a completion row");
        CheckHuntOrdering(Check);
        CheckSiteHuntOrdering(Check);
        CheckHuntProgressMerge(Check);
        CheckHuntRowHold(Check);
        CheckFollowedKey(Check);
        var gate=new HuntProgressWindowGate();
        Check(gate.Prepare(true,0),"visible model may open standard window");
        Check(gate.Observe(true,false,0),"post-draw user close invokes model dismissal once");
        Check(!gate.Prepare(true,0),"queued close cannot reopen on the next UI frame");
        Check(!gate.Observe(false,false,0),"programmatic auto-hide is not a manual dismissal");
        Check(gate.Prepare(true,2),"explicit model reopen releases window latch");
        Check(!gate.Observe(true,true,2),"normal drawing never closes model");
        Check(!gate.Prepare(false,2)&&gate.Prepare(true,2),"automatic hiding permits later incomplete target in same territory");
        gate.Observe(true,false,state.InteractionRevision);state.Close();
        state.Update(true,102,Snapshot(9000,1,true,102),9000);
        Check(gate.Prepare(state.Visible,state.InteractionRevision),"territory reset releases actual window dismissal latch");
        Check(PublicHealth.ConnectionState(false,false,"")=="Not connected","unpaired UX");
        Check(PublicHealth.ConnectionState(true,false,"DEVICE_INVALID").Contains("revoked"),"revocation UX");
        Check(PublicHealth.ConnectionState(true,false,"VERSION_UNSUPPORTED")=="Update required","version UX");
        Check(PublicHealth.ConnectionState(false,true,"")=="Connecting","pairing UX");
        // "Connected" only while the last accepted presence is within two heartbeats.
        var beat=TimeSpan.FromSeconds(15); var at=new DateTime(2026,11,29,10,55,50,DateTimeKind.Utc);
        string since=at.ToLocalTime().ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture);
        Check(PublicHealth.Contact(true,at,at.AddSeconds(29),beat,false)=="Connected"
            && PublicHealth.Contact(true,at,at.AddSeconds(30),beat,true)=="Connected","recent presence is Connected, even right after one failed retry");
        Check(PublicHealth.Contact(true,at,at.AddSeconds(31),beat,false)==$"Not in touch with Gillions since {since}, retrying"
            && PublicHealth.Contact(true,at,at.AddMinutes(36),beat,true)==$"Not in touch with Gillions since {since}, retrying","stale presence names when contact was last made");
        Check(PublicHealth.Contact(true,null,at,beat,false)=="Connecting" && PublicHealth.Contact(true,null,at,beat,true)=="Not in touch with Gillions, retrying",
            "no presence yet: Connecting, or not in touch once one has failed");
        Check(PublicHealth.Contact(false,at,at.AddSeconds(5),beat,false)==PublicHealth.PausedLoggedOut
            && PublicHealth.Contact(false,null,at,beat,true)==PublicHealth.PausedLoggedOut,"logged out says paused, never Connected");
        foreach(string shown in new[]{PublicHealth.PausedLoggedOut,"Not in touch with Gillions, retrying",$"Not in touch with Gillions since {since}, retrying"})
            Check(new PublicHealth(shown,"c","Ready","Ready","Ready","Ready",null,"Testing","0.0.116.0","2026.11.03.0000.0000").SupportSummary().Contains("\nConnection: "+shown+"\n"),"support summary keeps: "+shown);
        foreach(string refused in new[]{"Not in touch with Gillions since 1:00, retrying","Not in touch with Gillions since 10:00, retrying synthetic-bearer","Paused: not logged in synthetic-token"})
            Check(new PublicHealth(refused,"c","Ready","Ready","Ready","Ready",null,"Testing","0.0.116.0","2026.11.03.0000.0000").SupportSummary().Contains("\nConnection: Temporarily unavailable\n"),"support summary refuses: "+refused);
        foreach(string marker in new[]{"synthetic-bearer","synthetic-pairing","synthetic-cookie","synthetic-header","private-hunt-json","private-market-json","account-id-123"}) {
            var health=new PublicHealth(marker,marker,marker,marker,marker,marker,null,marker,marker,marker);
            Check(!health.SupportSummary().Contains(marker),"copy summary whitelist: "+marker);
            Check(PublicConnectionPresentation.ActionMessage(marker).Length==0,"action feedback excludes raw secret: "+marker);
        }
        Check(PublicConnectionPresentation.PairingUrl("https://example.invalid/")=="https://example.invalid/gillions-sync#pairing","saved next origin is the exact displayed/clicked pairing recipient");
        Check(PublicConnectionPresentation.PairingUrl("https://test.gillions.app")=="https://test.gillions.app/gillions-sync#pairing","Testing origin never silently links to production");
        Check(PublicConnectionPresentation.PairingUrl("https://secret@example.invalid").Length==0,"invalid origin cannot expose credentials in a link");
        Check(PublicConnectionPresentation.PairingUrl("http://example.invalid").Length==0,"invalid origin cannot enable plaintext pairing");
        Check(PublicConnectionPresentation.ActionMessage("Gillions could not complete the request. Pending records were kept; please try again.",true).Contains("fresh one-time code"),"pairing failure provides a safe recovery remedy");
        Check(PublicConnectionPresentation.ActionMessage("Sync completed.")=="Sync completed.","manual sync result remains visible");
        // PP 12-22: the queued line, and the result with the time it finished, stay visible; nothing else rides on a time.
        var stampAt=new DateTime(2026,12,22,21,43,58);
        Check(PublicConnectionPresentation.ActionMessage(SyncSectionReport.Queued)=="Sync now is queued: sending when the current sync finishes.","a queued Sync now is shown");
        Check(SyncSectionReport.Stamped("Sync completed.",true,stampAt)=="Sync completed. Sent at 21:43:58." && SyncSectionReport.Stamped("Your supported data is already current.",false,stampAt)=="Your supported data is already current. Checked at 21:43:58.","the stamp");
        Check(PublicConnectionPresentation.ActionMessage(SyncSectionReport.Stamped("Sync completed.",true,stampAt))=="Sync completed. Sent at 21:43:58.","a stamped result is shown");
        Check(PublicConnectionPresentation.ActionMessage(SyncSectionReport.Stamped("Your supported data is already current.",false,stampAt)).EndsWith("Checked at 21:43:58."),"a stamped unchanged result is shown");
        var held=SyncSectionReport.Stamped("Not ready yet, kept unchanged on Gillions: Collections. Try again in a moment.",true,stampAt);
        Check(SyncSectionReport.IsMessage("Not ready yet, kept unchanged on Gillions: Collections. Try again in a moment.") && PublicConnectionPresentation.ActionMessage(held)==held,"a stamped held-back result names the section: "+held);
        foreach(var stampedMarker in new[]{"secret-token Sent at 21:43:58.","Sync completed. Sent at 25:43:58.","Sync completed. Sent at 21:43:58. Sent at 21:43:58.","Sync completed. Sent at 21:43:58","Sync completed.\nSent at 21:43:58.",new string('x',3000)+" Sent at 21:43:58."})
            Check(PublicConnectionPresentation.ActionMessage(stampedMarker).Length==0,"a time never carries another message: "+stampedMarker[..Math.Min(60,stampedMarker.Length)]);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        for(int i=0;i<10000;i++) state.Update(true,100,Snapshot(i),i);
        Console.WriteLine($"Public UX/Hunt Progress PASS: {checks} assertions; 10,000 synthetic model updates {watch.Elapsed.TotalMilliseconds:F2} ms (not in-game frame cost).");
    }

    // 0.0.127 (design v9.1 sections 2 and 7): one overlay row per target.
    private static void CheckHuntProgressMerge(Action<bool, string> check) {
        HuntProgressRow[] rows = [
            new("2:20:0:5", "Shared target", 1, 3),
            new("1:10:0:5", "Shared target", 2, 3),
            new("1:10:1:6", "Other target", 0, 2),
            new("1:10:2:0", "Unnamed target", 0, 1),
        ];
        HuntProgressBill[] bills = [
            new("1:10:0:5", 5, 101, 0, false, 2),
            new("2:20:0:5", 5, 101, 0, true, 0),
            new("1:10:1:6", 6, 101, 0, false, 2),
            new("1:10:2:0", 0, 0, 0, false, 2),
        ];
        var merged = HuntProgressMerge.Merge(rows, bills);
        check(merged.Length == 3, "two bills for one (TargetId, MapId) are one row; others stay");
        check(merged[0].Key == "1:10:0:5", "the merged row keeps the ordinal-first bill key");
        check(merged[0].Current == 1 && merged[0].Required == 3 && merged[0].Remaining == 2, "the merged row shows the bill with the most left");
        check(merged[0].TargetId == 5 && merged[0].MapId == 101, "the merged row carries its target and map");
        check(merged[0].Bills == "Daily bill, Tier 2: 2/3\nWeekly bill: 1/3", "the merged row's tooltip names each bill, dailies first");
        check(merged[1].Key == "1:10:1:6" && merged[1].Bills.Length == 0 && merged[1].TargetId == 6, "a single-bill row has no bill tooltip");
        check(merged[2].Key == "1:10:2:0" && merged[2].TargetId == 0, "a row the bill read does not name stays as it is");
        var oneDone = HuntProgressMerge.Merge([rows[0], rows[1] with { Current = 3 }], bills);
        check(oneDone.Single() is { Complete: false, Current: 1 }, "complete only when every bill is: one done bill does not finish the row");
        var bothDone = HuntProgressMerge.Merge([rows[0] with { Current = 3 }, rows[1] with { Current = 3 }], bills);
        check(bothDone.Single().Complete, "every bill done: the row is complete");
        check(HuntProgressMerge.Merge([], bills).Length == 0, "no rows: none");
    }

    // 0.0.127 (design v9.1 sections 2 and 7): the rows hold still under the mouse and for 1 s after a click.
    private static void CheckHuntRowHold(Action<bool, string> check) {
        var hold = new HuntRowHold<HuntProgressRow>(row => row.Key);
        HuntProgressRow a = new("a", "A", 0, 3), b = new("b", "B", 0, 3), c = new("c", "C", 0, 3);
        check(hold.Rows([a, b], "zone 1", false, 0).Select(row => row.Key).SequenceEqual(["a", "b"]), "first list is taken");
        var held = hold.Rows([b with { Current = 1 }, a, c], "zone 1", true, 10);
        check(held.Select(row => row.Key).SequenceEqual(["a", "b"]), "pointer on the list: order and members hold");
        check(held[1].Current == 1, "held rows still take their live values by key");
        check(hold.Rows([b], "zone 1", true, 20).Select(row => row.Key).SequenceEqual(["a", "b"]) , "a row gone from the live list stays while held");
        check(hold.Rows([c, b], "zone 2", true, 30).Select(row => row.Key).SequenceEqual(["c", "b"]), "another context is taken at once, even under the pointer");
        check(hold.Rows([b, c], "zone 2", false, 40).Select(row => row.Key).SequenceEqual(["b", "c"]), "pointer off and no click: the live list at once");
        check(hold.Click("b", 1000), "a click counts");
        check(hold.Rows([c, b], "zone 2", false, 1500).Select(row => row.Key).SequenceEqual(["b", "c"]), "a click holds the list for 1 s");
        check(!hold.Click("b", 1999), "a second click on the same row within 1 s is ignored");
        check(hold.Click("c", 1999), "a click on another row counts");
        check(hold.Rows([c, b], "zone 2", false, 3000).Select(row => row.Key).SequenceEqual(["c", "b"]), "after the hold the live list is taken");
        check(hold.Click("b", 3000), "the same row again after 1 s counts");
    }

    // 0.0.127 (design v9.1 section 2): the followed route target is on top; Followed names it only while it is the active row.
    private static void CheckFollowedKey(Action<bool, string> check) {
        var state = new HuntProgressState();
        var a = new HuntProgressRow("a", "A", 0, 3) { NpcNameId = 11 };
        var b = new HuntProgressRow("b", "B", 0, 3) { NpcNameId = 22 };
        var c = new HuntProgressRow("c", "C", 0, 3) { NpcNameId = 33 };
        var sample = new HuntProgressSnapshot(100, "Zone", "", true, [a, b, c], 100000);
        state.Update(true, 100, sample, 0);
        check(state.Followed is null, "nothing followed: none");
        state.Update(true, 100, sample, 100, targetNpcNameId: 11, siteMarkKey: "b", followedKey: "c");
        check(state.Display.Rows[0].Key == "c" && state.Followed == "c", "the followed key outranks a game target and a Site mark");
        var cDone = sample with { Rows = [a, b, c with { Current = 3 }] };
        state.Update(true, 100, cDone, 200, targetNpcNameId: 11, followedKey: "c");
        check(state.Display.Rows[0].Key == "a" && state.Followed is null, "a completed followed target gives way; Followed is cleared");
        state.Update(true, 100, sample, 300, followedKey: "x");
        check(state.Followed is null, "an unknown followed key is never named");
    }

    private static void CheckSiteHuntOrdering(Action<bool, string> check) {
        var state = new HuntProgressState();
        var sample = new HuntProgressSnapshot(100, "Mare Lamentorum", "", false, [
            new("wanderer", "Wanderer", 0, 2) { NpcNameId = 11 },
            new("trimmer", "Trimmer", 0, 2),
            new("mousse", "Mousse", 0, 2),
            new("scraper", "Scraper", 0, 3)
        ], 6000);
        state.Update(true, 100, sample, 0, siteMarkKey: "wanderer");
        check(state.Display.Rows[0].Key == "wanderer", "Wanderer starts on top");
        state.Update(true, 100, sample, 250, siteMarkKey: "mousse");
        check(state.Display.Rows.Select(row => row.Key).SequenceEqual(
            ["mousse", "wanderer", "trimmer", "scraper"]),
            "A new Site map target moves to the top without a kill or game target");
        var orderedRows = state.Display.Rows;
        state.Update(true, 100, sample, 500, siteMarkKey: "mousse");
        check(ReferenceEquals(orderedRows, state.Display.Rows), "Unchanged guidance reuses the order");
        state.Update(true, 100, sample, 750);
        check(state.Display.Rows[0].Key == "wanderer", "Expired guidance falls back to bill order");

        state.Update(true, 100, sample, 1000, targetNpcNameId: 11, siteMarkKey: "mousse");
        check(state.Display.Rows[0].Key == "wanderer", "A game target takes priority over Site guidance");

        var progressed = sample with {
            Rows = [sample.Rows[0], sample.Rows[1] with { Current = 1 }, sample.Rows[2], sample.Rows[3]]
        };
        state.Update(true, 100, progressed, 1250, siteMarkKey: "mousse");
        check(state.Display.Rows[0].Key == "mousse" && state.Display.Rows.Single(row => row.Key == "trimmer").Current == 1,
            "The Site mark takes priority over a newly changed unfinished kill count");

        var completed = progressed with {
            Rows = [progressed.Rows[0], progressed.Rows[1], progressed.Rows[2] with { Current = 2 }, progressed.Rows[3]]
        };
        state.Update(true, 100, completed, 1500, siteMarkKey: "mousse");
        check(state.Display.Rows.Select(row => row.Key).SequenceEqual(
            ["trimmer", "wanderer", "scraper", "mousse"]),
            "A completed Site mark cannot outrank unfinished marks during its completion hold");
    }

    private static void CheckHuntOrdering(Action<bool, string> check) {
        var state = new HuntProgressState();
        var leafkin = new HuntProgressRow("leafkin", "Blue Leafkin", 0, 3) { NpcNameId = 11 };
        var moth = new HuntProgressRow("moth", "Ja Tiika Moth", 0, 3) { NpcNameId = 22 };
        var necrosis = new HuntProgressRow("necrosis", "Necrosis", 0, 3) { NpcNameId = 33 };
        void Update(long clock, uint targetNpcNameId = 0, uint territory = 100) =>
            state.Update(true, territory, new(territory, "Yak T'el", "", false, [leafkin, moth, necrosis], clock + 6000),
                clock, targetNpcNameId);
        void Order(string why, params string[] expected) =>
            check(state.Display.Rows.Select(row => row.Key).SequenceEqual(expected), why);

        Update(0);
        Order("An initial snapshot uses bill order", "leafkin", "moth", "necrosis");
        Update(250, 33);
        Order("Targeted Necrosis moves ahead of the other bill marks", "necrosis", "leafkin", "moth");
        var targetedRows = state.Display.Rows;
        Update(500, 33);
        check(ReferenceEquals(targetedRows, state.Display.Rows), "An equivalent refreshed snapshot reuses the ordering");

        moth = moth with { Current = 1 };
        Update(750, 33);
        Order("The selected mark takes priority over a different mark's count change", "necrosis", "leafkin", "moth");
        Update(1000, 99);
        Order("A non-bill target falls back to the most recently changed count", "moth", "leafkin", "necrosis");
        var recentRows = state.Display.Rows;
        Update(1250);
        check(ReferenceEquals(recentRows, state.Display.Rows), "Losing an unrelated target does not reorder the same active mark");

        necrosis = necrosis with { Current = 1 };
        Update(1500);
        Order("A newer count change moves its mark ahead of the earlier one", "necrosis", "leafkin", "moth");
        moth = moth with { Current = 2 };
        necrosis = necrosis with { Current = 2 };
        Update(1750);
        Order("Count changes from one snapshot tie in bill order", "moth", "leafkin", "necrosis");

        moth = moth with { Current = 3 };
        Update(2000, 22);
        Order("A targeted completed mark stays below every unfinished mark", "necrosis", "leafkin", "moth");
        leafkin = leafkin with { Current = 3 };
        Update(2250, 11);
        Order("Completion holds retain their observation order", "necrosis", "moth", "leafkin");
        var finishedRows = state.Display.Rows;
        Update(4499);
        check(ReferenceEquals(finishedRows, state.Display.Rows), "Unchanged ordering is reused before either completion hold expires");
        Update(4500);
        Order("The first completed mark disappears after 2.5 seconds while hunting continues", "necrosis", "leafkin");
        Update(4749);
        Order("The later completion keeps its own hold", "necrosis", "leafkin");
        Update(4750);
        Order("The later completed mark disappears after its own 2.5 seconds", "necrosis");
        Update(5000, territory: 101);
        Order("Already completed marks do not get a new hold when entering an area", "necrosis");
        necrosis = necrosis with { Current = 0 };
        leafkin = leafkin with { Current = 0 };
        moth = moth with { Current = 0 };
        Update(5250, territory: 102);
        Order("A fresh set of marks starts in bill order", "leafkin", "moth", "necrosis");

        necrosis = necrosis with { Current = 1 };
        Update(5500, territory: 102);
        Order("New progress in the current area starts a new history", "necrosis", "leafkin", "moth");
        Update(5750, territory: 103);
        Order("A territory change clears recent progress even when the observed counts are identical", "leafkin", "moth", "necrosis");

        necrosis = necrosis with { Current = 2 };
        Update(6000, territory: 103);
        Order("Progress can promote the mark again after the territory reset", "necrosis", "leafkin", "moth");
        state.Update(true, 103, HuntProgressSnapshot.Unavailable, 6250);
        Update(6500, territory: 103);
        Order("Recovery cannot infer a recent kill from the first available count", "leafkin", "moth", "necrosis");
    }
}
