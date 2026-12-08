using System.Net.Http;
using System.Text.Json;
using GillionsGameSync;

// 0.0.126.1 item 1 (PP 12-07): after an outage that caught an item-link poll, "Behind: Item links" and the amber dot stayed
// until a restart: nothing called SyncSucceeded(ItemLink). These replays run the real poll and the real reliability glue.
var results = new List<object>(); int assertions = 0, passed = 0, failed = 0;
void Check(bool value, string message) { assertions++; if (!value) throw new Exception(message); }
async Task Case(string name, Func<Task> run) {
    try { await run(); results.Add(new { name, result = "PASS" }); passed++; }
    catch (Exception e) { results.Add(new { name, result = "FAIL", error = e.Message }); failed++; }
}
const long Later = 61_000; // past BehindTracker.AfterMilliseconds
bool ItemLinksBehind(Plugin p) => p.BehindLine(Later)?.Contains("Item links", StringComparison.Ordinal) == true;

// Lost on an item-link poll (as at 08:26:19Z), then the field's 0 s flap: an in-flight success 3 ms later proved contact
// and cleared the item-link wait (skipped_waits [itemlink]); then lost again on a Hunt upload, back after the outage.
async Task<Plugin> Outage() {
    var p = new Plugin();
    p.Handler.Throw = new HttpRequestException("connection reset");
    await p.Poll();
    Check(p.ContactLost && p.ItemLinkFailures == 1 && ItemLinksBehind(p), "the failed poll did not mark contact lost and Item links behind");
    p.Succeeded(SyncCategory.Hunt);
    var flap = p.Entries.Last(e => e.Event == JournalEvent.Back);
    Check(!p.ContactLost && flap.Skipped?.Contains(SyncCategory.ItemLink) == true && p.ItemLinkFailures == 0, "the 0 s flap did not clear the item-link wait");
    p.Failed(SyncCategory.Hunt, new HttpRequestException("blocked"));
    Check(p.ContactLost, "the second loss");
    p.Reported(Later); // the once-a-second tick after 60 s reports the categories behind
    p.Succeeded(SyncCategory.Hunt);
    Check(!p.ContactLost && ItemLinksBehind(p), "fixture: Item links should still be behind before its own poll is answered");
    p.Handler.Throw = null;
    return p;
}

await Case("IL1 the field sequence: the first item-link poll Gillions answers after the outage clears the Item links marker and the amber dot", async () => {
    using var p = await Outage();
    Check(p.Level(Later) == SyncHealthLevel.Amber, "fixture: the dot is amber while Item links is behind");
    await p.Poll();
    Check(p.Handler.Calls == 2, "the answered poll was not sent");
    Check(!ItemLinksBehind(p), "an answered item-link poll left \"" + p.BehindLine(Later) + "\"");
    Check(p.Entries.Any(e => e.Event == JournalEvent.CaughtUp && e.Category == SyncCategory.ItemLink), "no itemlink caughtup line in the journal");
    Check(p.Level(Later) == SyncHealthLevel.Green, "the dot stayed " + p.Level(Later));
    Check(p.ItemLinkFailures == 0, "the item-link backoff count survived a success");
});

await Case("IL2 only a Gillions answer clears it: a portal page, ok:false or a 503 leave Item links behind", async () => {
    foreach (var (name, status, body) in new[] {
        ("a 200 portal page", System.Net.HttpStatusCode.OK, "<html>captive portal</html>"),
        ("ok:false", System.Net.HttpStatusCode.OK, """{"ok":false,"request":null}"""),
        ("a 503", System.Net.HttpStatusCode.ServiceUnavailable, "busy"),
    }) {
        using var p = await Outage();
        p.Handler.Status = status; p.Handler.Body = body;
        await p.Poll();
        Check(ItemLinksBehind(p), name + " cleared the Item links marker");
        Check(!p.Entries.Any(e => e.Event == JournalEvent.CaughtUp && e.Category == SyncCategory.ItemLink), name + " wrote a caughtup line");
    }
});

await Case("IL3 a poll answered with a request still clears it before the request is processed", async () => {
    using var p = await Outage();
    p.Handler.Body = """{"ok":true,"request":{"requestId":"r","itemId":5,"expiresAt":"2030-01-01T00:00:00Z","claimToken":"c"}}""";
    await p.Poll();
    Check(p.ProcessorCalls == 1, "the request was not processed");
    Check(!ItemLinksBehind(p) && p.Level(Later) == SyncHealthLevel.Green, "an answered poll with a request left Item links behind");
});

await Case("IL4 an answered poll with nothing behind writes no caughtup line", async () => {
    using var p = new Plugin();
    await p.Poll();
    Check(p.BehindLine(Later) is null && !p.Entries.Any(e => e.Event == JournalEvent.CaughtUp), "a plain answered poll wrote a line");
    Check(p.Level(Later) == SyncHealthLevel.Green, "a plain answered poll changed the dot");
});

Console.WriteLine(JsonSerializer.Serialize(new { fixtureOnly = true, passed, failed, assertions, results }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Item-link poll fixtures: {passed}/{passed + failed} passed");
return failed == 0 ? 0 : 1;
