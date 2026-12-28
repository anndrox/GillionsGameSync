using GillionsGameSync;

// #1666: the update window's model. Opens only after an update, never on a new install; notes of this channel, newest
// first, after the version last shown; the real notes files and data/credits.json parse, with the owner's approved names.
// Usage: dotnet run -- <repository root>
string root = args.Length == 1 ? Path.GetFullPath(args[0]) : throw new ArgumentException("Exact repository root required.");
int assertions = 0, passed = 0, failed = 0;
void Check(bool value, string message) { assertions++; if (!value) throw new Exception(message); }
void Case(string name, Action run) {
    try { run(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
}
void Refused(string text, string name, string expected) {
    try { UpdateNotes.Parse(name, text, new Version(0, 0, 130, 0)); }
    catch (FormatException e) { Check(e.Message.Contains(expected, StringComparison.Ordinal), "refused for another reason: " + e.Message); return; }
    throw new Exception("accepted a file it must refuse (" + expected + ")");
}
ReleaseNote Note(string version, string channel = "Testing", string summary = "One line.") =>
    UpdateNotes.Parse(version, "# " + version + "\nChannel: " + channel + "\nDate: 2026-12-27\nSummary: " + summary + "\n\n## New\n- A line.\n", new Version(0, 0, 0, 0));
var v128 = Note("0.0.128.0"); var v129 = Note("0.0.129.0"); var v130 = Note("0.0.130.0"); var v131 = Note("0.0.131.0");
var testing = UpdateNotes.Channel([v128, v130, v129, v131, Note("1.0.31.26", "Stable")], "Testing");
var running = new Version(0, 0, 130, 0);

Case("a new install opens nothing and saves the running version", () => {
    var (shown, save) = UpdateNotes.AtLoad(fresh: true, "", running, testing);
    Check(shown.Length == 0, "a new install opened the window");
    Check(save == "0.0.130.0", "a new install did not save the running version: " + save);
});
Case("an update shows every version after the one last shown, newest first, not later ones", () => {
    var (shown, save) = UpdateNotes.AtLoad(fresh: false, "0.0.128.0", running, testing);
    Check(shown.Select(n => n.Label).SequenceEqual(["0.0.130.0", "0.0.129.0"]), "shown: " + string.Join(", ", shown.Select(n => n.Label)));
    Check(save == "0.0.130.0", "the update did not save the running version");
    Check(UpdateNotes.UpdatesBadge(shown.Length) == "2 new updates", "the badge for two versions is wrong");
});
Case("the same version again opens nothing", () => {
    Check(UpdateNotes.AtLoad(false, "0.0.130.0", running, testing).Shown.Length == 0, "the same version opened the window");
});
Case("a rollback opens nothing and keeps the saved version, so updating again shows nothing twice", () => {
    var (shown, save) = UpdateNotes.AtLoad(false, "0.0.131.0", running, testing);
    Check(shown.Length == 0, "a rollback opened the window");
    Check(save == "0.0.131.0", "a rollback lowered the saved version to " + save);
    Check(UpdateNotes.AtLoad(false, save, new Version(0, 0, 131, 0), testing).Shown.Length == 0, "updating again after a rollback showed 0.0.131.0 twice");
});
Case("an update from before the window shows the running version's notes only", () => {
    var shown = UpdateNotes.AtLoad(false, "", running, testing).Shown;
    Check(shown.Length == 1 && shown[0].Label == "0.0.130.0", "shown: " + string.Join(", ", shown.Select(n => n.Label)));
    Check(UpdateNotes.UpdatesBadge(1) == "", "one version has a badge");
});
Case("a saved version of null, in a file edited by hand, counts as before the window", () => {
    var (shown, save) = UpdateNotes.AtLoad(false, null, running, testing);
    Check(shown.Length == 1 && shown[0].Label == "0.0.130.0" && save == "0.0.130.0", "shown " + shown.Length + ", saved " + save);
    Check(UpdateNotes.AtLoad(false, null, new Version(0, 0, 0, 0), testing) is { Shown.Length: 0, Save: "" }, "a 0.0.0.0 run did not save an empty version");
});
Case("a saved version that is not a version counts as before the window", () => {
    var shown = UpdateNotes.AtLoad(false, "unavailable", running, testing).Shown;
    Check(shown.Length == 1 && shown[0].Label == "0.0.130.0", "shown: " + string.Join(", ", shown.Select(n => n.Label)));
});
Case("a development build (0.0.0.0) opens nothing, its next.md included", () => {
    var dev = new Version(0, 0, 0, 0);
    var next = UpdateNotes.Parse("next", "# next\nChannel: Testing\nSummary: S.\n\n## New\n- N.\n", dev);
    var notes = UpdateNotes.Channel([next, v128], "Testing");
    Check(UpdateNotes.AtLoad(false, "", dev, notes).Shown.Length == 0, "a 0.0.0.0 build opened the window");
    var (shown, save) = UpdateNotes.AtLoad(false, "0.0.129.0", dev, notes);
    Check(shown.Length == 0 && save == "0.0.129.0", "a 0.0.0.0 run changed the saved version to " + save);
    Check(UpdateNotes.AtLoad(false, save, new Version(0, 0, 130, 0), testing).Shown.Select(n => n.Label).SequenceEqual(["0.0.130.0"]),
        "after a 0.0.0.0 run the next real build did not show only its own new notes");
    Check(UpdateNotes.AtLoad(true, "", dev, notes).Save == "", "a 0.0.0.0 new install saved a version");
});
Case("an update with no notes of its own opens nothing and still saves", () => {
    var (shown, save) = UpdateNotes.AtLoad(false, "0.0.130.0", new Version(0, 0, 130, 5), testing);
    Check(shown.Length == 0 && save == "0.0.130.5", "shown " + shown.Length + ", saved " + save);
});
Case("only this channel's notes, at most ten", () => {
    Check(testing.All(n => n.Channel == "Testing") && testing.Length == 4, "the Stable note reached the Testing list");
    var many = UpdateNotes.Channel(Enumerable.Range(1, 14).Select(i => Note("0.0." + (100 + i) + ".0")), "Testing");
    Check(UpdateNotes.AtLoad(false, "0.0.100.0", new Version(0, 0, 114, 0), many).Shown.Length == 10, "more than ten versions shown");
    Check(UpdateNotes.UpdatesBadge(UpdateNotes.AtLoad(false, "0.0.100.0", new Version(0, 0, 114, 0), many).Shown.Length) == "10 or more new updates"
        && UpdateNotes.UpdatesBadge(9) == "9 new updates", "the badge claims a number it did not count");
    Check(UpdateNotes.OnRequest(new Version(0, 0, 130, 0), testing).Select(n => n.Label).SequenceEqual(["0.0.130.0", "0.0.129.0", "0.0.128.0"]),
        "What's new did not show this channel up to the running version, newest first");
});
Case("two files for one version are refused", () => {
    try { UpdateNotes.Channel([v130, Note("0.0.130.0")], "Testing"); } catch (FormatException) { return; }
    throw new Exception("two files for 0.0.130.0 were accepted");
});
Case("next.md takes the version being built", () => {
    var next = UpdateNotes.Parse("next", "# next\nChannel: Testing\nSummary: S.\n\n## Fixed\n- F.\n", new Version(0, 0, 132, 0));
    Check(next.Label == "0.0.132.0" && next.Date == "", "next.md is " + next.Label);
});
Case("the parser reads wrapped lines and shows bold as plain text", () => {
    var n = UpdateNotes.Parse("0.0.130.0", "# 0.0.130.0\r\nChannel: Stable\r\nSummary: **Bold** summary.\r\n\r\n## New\r\n- **Sync now** is queued\r\n  and runs next.\r\n## Improved\r\n- I.\r\n## Fixed\r\n- F.\r\n", running);
    Check(n.Summary == "Bold summary.", "summary: " + n.Summary);
    Check(n.Sections.Select(s => s.Heading).SequenceEqual(UpdateNotes.Headings), "headings: " + string.Join(",", n.Sections.Select(s => s.Heading)));
    Check(n.Sections[0].Lines.Single() == "Sync now is queued and runs next.", "line: " + n.Sections[0].Lines.Single());
});
Case("the parser refuses what it does not know, naming the line", () => {
    string ok = "Channel: Testing\nSummary: S.\n\n## New\n- N.\n";
    Refused("# 0.0.129.0\n" + ok, "0.0.130.0", "line 1 must be");
    Refused("# 0.0.130\n" + ok, "0.0.130", "not a 4-part version");
    Refused("# 0.0.130.0\nChannel: Beta\nSummary: S.\n## New\n- N.\n", "0.0.130.0", "Testing or Stable");
    Refused("# 0.0.130.0\nChannel: Testing\nDate: 27/12/2026\nSummary: S.\n## New\n- N.\n", "0.0.130.0", "yyyy-MM-dd");
    Refused("# 0.0.130.0\nChannel: Testing\nSummary: S.\n## Changed\n- N.\n", "0.0.130.0", "New, Improved or Fixed");
    Refused("# 0.0.130.0\nChannel: Testing\nSummary: S.\n## Fixed\n- F.\n## New\n- N.\n", "0.0.130.0", "in the order New, Improved, Fixed");
    Refused("# 0.0.130.0\nChannel: Testing\nSummary: S.\n## New\n## Fixed\n- F.\n", "0.0.130.0", "at least one line");
    Refused("# 0.0.130.0\nChannel: Testing\nSummary: S.\n## New\n* N.\n", "0.0.130.0", "expected a '## ' heading");
    Refused("# 0.0.130.0\nChannel: Testing\nSummary: S.\n", "0.0.130.0", "at least one heading");
    Refused("# 0.0.130.0\nChannel: Testing\n", "0.0.130.0", "expected 'Summary: ...'");
    Refused("# 0.0.130.0\nChannel: Testing", "0.0.130.0", "ends early");
});
Case("every notes file in docs/releases/notes parses, one next.md at most", () => {
    var files = Directory.GetFiles(Path.Combine(root, "docs/releases/notes"), "*.md");
    Check(files.Length > 0, "no notes files");
    var notes = files.Select(f => UpdateNotes.Parse(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f), new Version(0, 0, 999, 0))).ToArray();
    foreach (var channel in UpdateNotes.Channels) UpdateNotes.Channel(notes, channel);
    Check(files.Count(f => Path.GetFileName(f) == "next.md") <= 1, "more than one next.md");
});
Case("data/credits.json parses, with the owner's approved names (12-24)", () => {
    var credits = Credits.Parse(File.ReadAllText(Path.Combine(root, "data/credits.json")));
    Check(credits.Groups.Select(g => g.Title).SequenceEqual(["Gillions", "Built on", "Resources Gillions uses"]), "groups");
    Check(credits.Groups[0].Rows.Select(r => r.Name).SequenceEqual(["Gillions Game Sync", "gillions.app"]), "the Gillions rows");
    Check(credits.Groups[1].Rows.Select(r => r.Name + " " + r.Detail).SequenceEqual(["Dalamud AGPL-3.0", "FFXIVClientStructs MIT", "Lumina WTFPL",
        "Dear ImGui MIT", "Newtonsoft.Json MIT", "DalamudPackager EUPL-1.2", "DotNet.ReproducibleBuilds MIT"]), "the seven libraries");
    Check(credits.Groups[2].Rows.Select(r => r.Name).SequenceEqual(["Console Games Wiki", "FFXIV Teamcraft", "XIVAPI", "The Lodestone", "xivpf.com",
        "Universalis", "The Balance", "Garland Tools", "FFXIV Collect", "Infiziert90's data files"]), "the ten resources");
    Check(credits.Discord.Url == "https://discord.gg/H3yjyuXQuF" && credits.GitHub.Url == "https://github.com/anndrox/GillionsGameSync"
        && credits.Support.Url == "https://www.patreon.com/c/Gillions", "the three header links are not the site footer's");
    Check(credits.Disclaimer == "Gillions is an independent fan-made project and is not affiliated with or endorsed by Square Enix. FFXIV is a registered trademark of Square Enix.",
        "the last line is not the site footer's");
});
Case("credits refuse an address that is not https, and an empty group", () => {
    string good = File.ReadAllText(Path.Combine(root, "data/credits.json"));
    foreach (var (bad, why) in new[] { (good.Replace("https://xivapi.com", "http://xivapi.com"), "not an https address"),
                                       (good.Replace("\"thanks\": \"Thank", "\"thanks\": \"\", \"x\": \"Thank"), "thanks is empty") }) {
        try { Credits.Parse(bad); throw new Exception("accepted credits with " + why); }
        catch (FormatException e) { Check(e.Message.Contains(why, StringComparison.Ordinal), "refused for another reason: " + e.Message); }
    }
});
Case("credits that are broken JSON, miss a field or are empty are refused as a credits fault", () => {
    string good = File.ReadAllText(Path.Combine(root, "data/credits.json"));
    foreach (var (bad, why) in new[] { (good[..(good.Length / 2)], "broken JSON"), (good.Replace("\"disclaimer\":", "\"disclaimed\":"), "a missing field"),
                                       ("", "an empty file"), (good.Replace("\"thanks\": \"Thank", "\"thanks\": 1, \"thanks-text\": \"Thank"), "a number where a text belongs") }) {
        try { Credits.Parse(bad); throw new Exception("accepted credits with " + why); }
        catch (FormatException e) { Check(e.Message.StartsWith("credits.json", StringComparison.Ordinal), why + ": " + e.Message); }
    }
});
Console.WriteLine($"Update notes tests: {passed}/{passed + failed} passed, {assertions} assertions.");
if (failed > 0) Environment.Exit(1);
