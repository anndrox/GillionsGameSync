using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GillionsGameSync;

// #1666 (owner 12-24): the update window. One notes file per version, docs/releases/notes/<version>.md, is the source of
// the window's text; next.md holds the version being built until the release step gives it its number. The build embeds
// every file. No Dalamud here, so the tests link this file as it is.
//
// A notes file:
//   # 0.0.130.0            (or "# next")
//   Channel: Testing        (Testing or Stable)
//   Date: 2026-12-27        (optional; next.md has none)
//   Summary: one line for "What's new"
//   ## New / ## Improved / ## Fixed, each followed by "- " lines. A line may wrap onto indented lines.
public sealed record ReleaseNoteSection(string Heading, string[] Lines);

public sealed record ReleaseNote(Version Version, string Channel, string Date, string Summary, ReleaseNoteSection[] Sections) {
    public string Label => Version.ToString(4);
}

public static class UpdateNotes {
    public const string NextName = "next";
    public static readonly string[] Headings = ["New", "Improved", "Fixed"];
    public static readonly string[] Channels = ["Testing", "Stable"];
    public const int MaximumShown = 10;

    // name: the file name without ".md" ("next" or a 4-part version). building: the version this build carries; "next"
    // takes it. Throws FormatException naming the file and line for anything it does not know.
    public static ReleaseNote Parse(string name, string text, Version building) {
        string where = name + ".md";
        Version version;
        if (name == NextName) version = building;
        else if (!TryVersion(name, out version)) throw new FormatException(where + ": the file name is not a 4-part version or next");
        var lines = text.Replace("\r\n", "\n").Split('\n');
        int at = 0;
        string Next() => at < lines.Length ? lines[at++] : throw new FormatException(where + ": ends early at line " + (at + 1));
        string title = Next();
        if (title != "# " + name) throw new FormatException(where + ": line 1 must be '# " + name + "'");
        string channel = Field(Next(), "Channel", where, at);
        if (!Channels.Contains(channel)) throw new FormatException(where + ": line " + at + ": the channel must be Testing or Stable");
        string date = "", summary;
        string line = Next();
        if (line.StartsWith("Date: ", StringComparison.Ordinal)) {
            date = Field(line, "Date", where, at);
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out _))
                throw new FormatException(where + ": line " + at + ": the date must be yyyy-MM-dd");
            line = Next();
        }
        summary = Field(line, "Summary", where, at);
        var sections = new List<ReleaseNoteSection>();
        List<string>? current = null; string? heading = null;
        void Close() { if (heading is not null) sections.Add(new(heading, current!.ToArray())); }
        while (at < lines.Length) {
            line = lines[at++];
            if (line.Trim().Length == 0) continue;
            if (line.StartsWith("## ", StringComparison.Ordinal)) {
                Close();
                heading = line[3..];
                int order = Array.IndexOf(Headings, heading);
                if (order < 0) throw new FormatException(where + ": line " + at + ": a heading must be New, Improved or Fixed");
                if (sections.Any(s => Array.IndexOf(Headings, s.Heading) >= order))
                    throw new FormatException(where + ": line " + at + ": headings come once each, in the order New, Improved, Fixed");
                current = [];
            } else if (line.StartsWith("- ", StringComparison.Ordinal) && current is not null) {
                current.Add(Plain(line[2..]));
            } else if (line.StartsWith("  ", StringComparison.Ordinal) && current is { Count: > 0 }) {
                current[^1] += " " + Plain(line.Trim());
            } else {
                throw new FormatException(where + ": line " + at + ": expected a '## ' heading or a '- ' line");
            }
        }
        Close();
        if (sections.Count == 0 || sections.Any(s => s.Lines.Length == 0))
            throw new FormatException(where + ": every heading needs at least one line, and a file at least one heading");
        return new(version, channel, date, Plain(summary), sections.ToArray());
    }

    // The window shows bold as plain text.
    private static string Plain(string text) => text.Replace("**", "", StringComparison.Ordinal).Trim();

    private static string Field(string line, string name, string where, int at) {
        string prefix = name + ": ";
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || line.Length == prefix.Length)
            throw new FormatException(where + ": line " + at + ": expected '" + prefix + "...'");
        return line[prefix.Length..].Trim();
    }

    // null: a configuration file edited by hand.
    public static bool TryVersion(string? text, out Version version) {
        version = new Version(0, 0, 0, 0);
        if (text is null || text.Count(c => c == '.') != 3 || !Version.TryParse(text, out var parsed)) return false;
        version = parsed; return true;
    }

    // The notes of this channel, newest first; a version with two files is a fault.
    public static ReleaseNote[] Channel(IEnumerable<ReleaseNote> all, string channel) {
        var mine = all.Where(n => n.Channel == channel).OrderByDescending(n => n.Version).ToArray();
        for (int i = 1; i < mine.Length; i++)
            if (mine[i].Version == mine[i - 1].Version) throw new FormatException("two notes files for " + mine[i].Label);
        return mine;
    }

    // What opens at load. fresh: no saved configuration (a new install). lastSeen: the saved version, "" before #1666.
    // Returns the notes to show (newest first; none = no window) and the version to save. The saved version never goes
    // down (R1 and PP 12-26): a rollback or a 0.0.0.0 development run keeps it, so the same notes never show twice.
    public static (ReleaseNote[] Shown, string Save) AtLoad(bool fresh, string? lastSeen, Version running, ReleaseNote[] channelNotes) {
        bool known = TryVersion(lastSeen, out var seen);
        bool development = running == new Version(0, 0, 0, 0);
        string save = development || known && seen > running ? lastSeen ?? "" : running.ToString(4);
        // A development build is 0.0.0.0, and next.md takes that version: it opens nothing.
        if (fresh || development) return ([], save);
        // After the version last shown, up to the running one: the same version again, or a rollback, shows nothing.
        // Before #1666 nothing was saved: show the running version's own notes only.
        var shown = channelNotes.Where(n => n.Version <= running && (known ? n.Version > seen : n.Version == running))
            .Take(MaximumShown).ToArray();
        return (shown, save);
    }

    // "What's new" on Support: this channel's notes up to the running version, newest first.
    public static ReleaseNote[] OnRequest(Version running, ReleaseNote[] channelNotes) =>
        channelNotes.Where(n => n.Version <= running).Take(MaximumShown).ToArray();

    public static string UpdatesBadge(int count) => count switch { <= 1 => "", >= MaximumShown => MaximumShown + " or more new updates", _ => count + " new updates" };
}

// The Credits tab and the header links, from data/credits.json. The names live in that one file (owner 12-24).
public sealed record CreditRow(string Name, string Detail, string Url);
public sealed record CreditGroup(string Title, CreditRow[] Rows);
public sealed record CreditLink(string Url, string Tooltip);
public sealed record Credits(CreditGroup[] Groups, string Thanks, string Disclaimer, CreditLink Discord, CreditLink GitHub, CreditLink Support) {
    // Any fault in the file, broken JSON, a missing field, an empty file or a value of the wrong kind, is a FormatException
    // naming the file, so the window logs it and the plugin goes on (PC review 12-26).
    public static Credits Parse(string json) {
        try { return ParseDocument(json); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) {
            throw new FormatException("credits.json could not be read: " + error.Message, error);
        }
    }
    private static Credits ParseDocument(string json) {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        static string Text(JsonElement e, string name) {
            var value = e.GetProperty(name).GetString();
            if (string.IsNullOrWhiteSpace(value)) throw new FormatException("credits.json: " + name + " is empty");
            return value;
        }
        static string Https(JsonElement e, string name) {
            string url = Text(e, name);
            if (!url.StartsWith("https://", StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out _))
                throw new FormatException("credits.json: " + url + " is not an https address");
            return url;
        }
        var groups = root.GetProperty("groups").EnumerateArray().Select(g => new CreditGroup(Text(g, "title"),
            g.GetProperty("rows").EnumerateArray().Select(r => new CreditRow(Text(r, "name"), Text(r, "detail"), Https(r, "url"))).ToArray())).ToArray();
        if (groups.Length == 0 || groups.Any(g => g.Rows.Length == 0)) throw new FormatException("credits.json: an empty group");
        var links = root.GetProperty("links");
        CreditLink Link(string name) { var l = links.GetProperty(name); return new(Https(l, "url"), Text(l, "tooltip")); }
        return new(groups, Text(root, "thanks"), Text(root, "disclaimer"), Link("discord"), Link("github"), Link("support"));
    }
}
