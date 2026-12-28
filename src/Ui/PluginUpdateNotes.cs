using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Utility;

namespace GillionsGameSync;

// #1666: the update window. It opens by itself once after an update
// (UpdateNotes.AtLoad) and from Support's "What's new". Text comes from the embedded notes files and data/credits.json;
// links open only on a click. Nothing is sent or read from the game here.
public sealed partial class Plugin {
    // From the channel constant, so the window adds no channel-only lines (channel-equivalence-test).
    private const string NotesChannel = IsTesting ? "Testing" : "Stable";
    private const string NotesResourcePrefix = "GillionsGameSync.Notes.";
    private ReleaseNote[] updateNotesShown = [];
    private int updateNotesBadgeCount;
    private bool updateNotesCreditsTab;
    private Credits? updateCredits;
    private bool updateCreditsRead;
    private string? updateNotesFault;

    private static Version RunningVersion => typeof(Plugin).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);

    // Every embedded notes file of this build's channel, newest first. A file that does not parse is a build fault: the
    // tests refuse it, and here the window says so instead of showing part of it.
    private static ReleaseNote[] ReadEmbeddedNotes() {
        var assembly = typeof(Plugin).Assembly;
        var notes = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(NotesResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.Ordinal))
            .Select(n => {
                using var stream = assembly.GetManifestResourceStream(n)!;
                using var reader = new StreamReader(stream);
                return UpdateNotes.Parse(n[NotesResourcePrefix.Length..^3], reader.ReadToEnd(), RunningVersion);
            });
        return UpdateNotes.Channel(notes, NotesChannel);
    }

    private static Credits ReadEmbeddedCredits() {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("GillionsGameSync.Credits.json")
            ?? throw new InvalidOperationException("Embedded credits missing.");
        using var reader = new StreamReader(stream);
        return Credits.Parse(reader.ReadToEnd());
    }

    // Plugin load, after the configuration is read. fresh: there was no saved configuration (a new install).
    private void OpenUpdateNotesAfterUpdate(bool fresh) {
        try {
            var (shown, save) = UpdateNotes.AtLoad(fresh, configuration.LastNotesVersion, RunningVersion, ReadEmbeddedNotes());
            if (configuration.LastNotesVersion != save) { configuration.LastNotesVersion = save; RequestConfigurationSave(); }
            if (shown.Length == 0) return;
            updateNotesShown = shown; updateNotesBadgeCount = shown.Length; updateNotesCreditsTab = false;
            publicUi.ShowUpdateNotes();
        } catch (Exception error) when (error is FormatException or InvalidOperationException or IOException) {
            // Never stops the plugin; the log says what was wrong.
            log.Warning("Gillions update notes not shown: {Message}", error.Message);
        }
    }

    // Support's "What's new".
    private void OpenUpdateNotesOnRequest() {
        try {
            updateNotesShown = UpdateNotes.OnRequest(RunningVersion, ReadEmbeddedNotes());
            updateNotesFault = null;
        } catch (Exception error) when (error is FormatException or InvalidOperationException or IOException) {
            updateNotesShown = []; updateNotesFault = "The notes for this version could not be read.";
            log.Warning("Gillions update notes not shown: {Message}", error.Message);
        }
        updateNotesBadgeCount = 0; updateNotesCreditsTab = false;
        publicUi.ShowUpdateNotes();
    }

    private void DrawUpdateNotes() {
        PushAccents();
        BeginPolishedSpacing();
        try {
            DrawUpdateNotesContent(CreditsOnce());
        } catch (Exception error) when (error is FormatException or InvalidOperationException or IOException) {
            DimLine("The update notes could not be read.");
            if (updateNotesFault is null) log.Warning("Gillions update notes not drawn: {Message}", error.Message);
            updateNotesFault = error.Message;
        } finally { EndPolishedSpacing(); PopAccents(); }
    }

    // Null: the credits could not be read. The notes are shown all the same; the log says once what was wrong.
    private Credits? CreditsOnce() {
        if (updateCreditsRead) return updateCredits;
        updateCreditsRead = true;
        try { updateCredits = ReadEmbeddedCredits(); }
        catch (Exception error) when (error is FormatException or InvalidOperationException or IOException) {
            log.Warning("Gillions credits not shown: {Message}", error.Message);
        }
        return updateCredits;
    }

    private void DrawUpdateNotesContent(Credits? credits) {
        float s = UiScale;
        DrawUpdateNotesBanner(credits, s);
        var newest = updateNotesShown.FirstOrDefault();
        ImGui.TextUnformatted("Gillions Game Sync");
        ImGui.SameLine();
        string chip = "v" + PluginVersion + " " + NotesChannel;
        string badge = UpdateNotes.UpdatesBadge(updateNotesBadgeCount);
        float right = ImGui.CalcTextSize(chip).X + (badge.Length > 0 ? ImGui.CalcTextSize(badge).X + ImGui.GetStyle().ItemSpacing.X : 0);
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - right));
        ImGui.TextDisabled(chip);
        if (badge.Length > 0) { ImGui.SameLine(); ImGui.TextColored(UiGold, badge); }
        ImGui.TextColored(UiGold, "Update notes");
        if (newest is not null) {
            ImGui.TextColored(UiGold, "What's new"); ImGui.SameLine();
            ImGui.TextWrapped(newest.Summary);
        }
        ImGui.Spacing();
        // Two page buttons, as the Gillions window's nav (no tab bar).
        float half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
        if (UpdateNotesTab("Changelog", !updateNotesCreditsTab, half)) updateNotesCreditsTab = false;
        ImGui.SameLine();
        if (UpdateNotesTab("Credits", updateNotesCreditsTab, half)) updateNotesCreditsTab = true;
        float footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2;
        if (ImGui.BeginChild("##GillionsUpdateNotesBody", new Vector2(0, -footer), true)) {
            if (updateNotesCreditsTab && credits is null) DimLine("The credits could not be read.");
            else if (updateNotesCreditsTab) DrawUpdateCredits(credits!);
            else DrawUpdateChangelog();
        }
        ImGui.EndChild();
        string got = "Got it!";
        float width = ImGui.CalcTextSize(got).X + ImGui.GetStyle().FramePadding.X * 6;
        ImGui.SetCursorPosX(Math.Max(0f, (ImGui.GetWindowContentRegionMax().X - width) / 2));
        ImGui.PushStyleColor(ImGuiCol.Button, Colour(UiGold, .85f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Colour(UiGold));
        ImGui.PushStyleColor(ImGuiCol.Text, Colour(UiNavy));
        if (ImGui.Button(got, new Vector2(width, 0))) publicUi.CloseUpdateNotes();
        ImGui.PopStyleColor(3);
    }

    private static bool UpdateNotesTab(string label, bool active, float width) {
        ImGui.PushStyleColor(ImGuiCol.Button, active ? Colour(UiGold, .22f) : 0u);
        ImGui.PushStyleColor(ImGuiCol.Text, active ? Colour(UiGold) : DimColour);
        bool pressed = ImGui.Button(label, new Vector2(width, 0));
        ImGui.PopStyleColor(2);
        return pressed;
    }

    private void DrawUpdateNotesBanner(Credits? credits, float s) {
        var start = ImGui.GetCursorScreenPos();
        var band = new Vector2(ImGui.GetContentRegionAvail().X, 72 * s);
        var ink = ImGui.GetWindowDrawList();
        ink.AddRectFilled(start, start + band, Colour(UiNavy));
        ink.AddLine(start + new Vector2(0, band.Y), start + band, Colour(UiGoldLine), s);
        if (textureProvider?.GetFromManifestResource(typeof(Plugin).Assembly, "GillionsGameSync.Branding.png").TryGetWrap(out var icon, out _) == true) {
            ImGui.SetCursorScreenPos(start + new Vector2(10, 8) * s);
            ImGui.Image(icon.Handle, new Vector2(56 * s, 56 * s));
        }
        ink.AddText(ImGui.GetFont(), 30 * s, start + new Vector2(76, 10) * s, Colour(UiGold), "Gillions");
        ink.AddText(ImGui.GetFont(), 14 * s, start + new Vector2(78, 46) * s, Colour(UiTeal), "GAME SYNC");
        // Discord, GitHub, Support: the site footer's icons (assets/icons/SOURCE.md); each link opens only on a click.
        (string, CreditLink)[] links = credits is null ? [] : [("discord", credits.Discord), ("github", credits.GitHub), ("patreon", credits.Support)];
        float size = 22 * s, gap = 6 * s;
        var at = start + new Vector2(band.X - links.Length * (size + gap * 2) - 4 * s, 8 * s);
        foreach (var (name, link) in links) {
            ImGui.SetCursorScreenPos(at);
            ImGui.PushID(name);
            if (textureProvider?.GetFromManifestResource(typeof(Plugin).Assembly, "GillionsGameSync.Icons." + name + ".png").TryGetWrap(out var glyph, out _) == true) {
                if (ImGui.ImageButton(glyph.Handle, new Vector2(size, size))) Util.OpenLink(link.Url);
            } else if (ImGui.Button(name[..1].ToUpperInvariant(), new Vector2(size + gap * 2, size + gap * 2))) Util.OpenLink(link.Url);
            if (ImGui.IsItemHovered()) Tooltip(link.Tooltip);
            ImGui.PopID();
            at.X += size + gap * 2 + 2 * s;
        }
        ImGui.SetCursorScreenPos(start); ImGui.Dummy(band);
    }

    private void DrawUpdateChangelog() {
        if (updateNotesShown.Length == 0) {
            DimLine(updateNotesFault ?? "No notes for this version.");
            return;
        }
        for (int i = 0; i < updateNotesShown.Length; i++) {
            var note = updateNotesShown[i];
            ImGui.SetNextItemOpen(i == 0, ImGuiCond.Appearing);
            bool open = ImGui.CollapsingHeader(note.Label + "##note" + note.Label);
            string when = note.Date.Length > 0 ? note.Channel + " · " + note.Date : note.Channel;
            ImGui.SameLine(Math.Max(0f, ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(when).X - 4 * UiScale));
            ImGui.TextDisabled(when);
            if (!open) continue;
            foreach (var section in note.Sections) {
                ImGui.TextColored(section.Heading switch { "New" => UiGreen, "Improved" => UiTeal, _ => UiGold }, section.Heading);
                foreach (var line in section.Lines) { ImGui.Bullet(); ImGui.SameLine(); ImGui.TextWrapped(line); }
            }
            ImGui.Spacing();
        }
    }

    private static void DrawUpdateCredits(Credits credits) {
        foreach (var group in credits.Groups) {
            ImGui.TextColored(UiGold, group.Title);
            if (ImGui.BeginTable("##credits" + group.Title, 2, ImGuiTableFlags.SizingStretchProp)) {
                foreach (var row in group.Rows) {
                    ImGui.TableNextRow(); ImGui.TableNextColumn();
                    if (ImGui.Selectable(row.Name + "##" + group.Title)) Util.OpenLink(row.Url);
                    if (ImGui.IsItemHovered()) Tooltip(row.Url);
                    ImGui.TableNextColumn();
                    float width = ImGui.CalcTextSize(row.Detail).X;
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, ImGui.GetContentRegionAvail().X - width));
                    ImGui.TextDisabled(row.Detail);
                }
                ImGui.EndTable();
            }
            ImGui.Spacing();
        }
        ImGui.TextWrapped(credits.Thanks);
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.TextWrapped(credits.Disclaimer);
        ImGui.PopStyleColor();
    }
}
