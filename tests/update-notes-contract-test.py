"""#1666 (owner 12-24): the update window's wiring. It opens once after an update, never on a new install; its text comes
from the embedded notes files and data/credits.json; its links open only on a click; it sends and reads nothing.
The model itself is tested in tests/GillionsGameSync.UpdateNotesTests."""
from pathlib import Path
import hashlib
import re

root = Path(__file__).resolve().parents[1]
read = lambda path: (root / path).read_text(encoding='utf-8').replace('\r\n', '\n')
csproj = read('GillionsGameSync.csproj')
plugin = read('src/Core/Plugin.cs')
window = read('src/Ui/PluginUpdateNotes.cs')
ui = read('src/Ui/PluginPublicUi.cs')
surfaces = read('src/Ui/PublicGameSyncUi.cs')
verify = read('scripts/verify.ps1')

# The build embeds the notes, the credits and the three icons under the names the window reads.
assert '<EmbeddedResource Include="docs/releases/notes/*.md" LogicalName="GillionsGameSync.Notes.%(Filename).md" />' in csproj
assert '<EmbeddedResource Include="data/credits.json" LogicalName="GillionsGameSync.Credits.json" />' in csproj
assert '<EmbeddedResource Include="assets/icons/*.png" LogicalName="GillionsGameSync.Icons.%(Filename).png" />' in csproj
assert 'private const string NotesResourcePrefix = "GillionsGameSync.Notes.";' in window
assert '"GillionsGameSync.Credits.json"' in window and '"GillionsGameSync.Icons." + name + ".png"' in window

# A new install opens nothing: the fresh flag is read before the configuration is replaced by a new one.
assert 'var savedConfiguration = pluginInterface.GetPluginConfig() as PluginConfiguration;\n        bool freshInstall = savedConfiguration is null;' in plugin
assert 'configuration = savedConfiguration ?? new PluginConfiguration();' in plugin
ctor = plugin.index('publicUi = new PublicGameSyncUi(')
add = plugin.index('publicUi.AddUpdateNotes(DrawUpdateNotes, IsTesting);')
opened = plugin.index('OpenUpdateNotesAfterUpdate(freshInstall);')
assert ctor < add < opened, 'the window is added after the Gillions windows and opened after it is added'
assert plugin.count('OpenUpdateNotesAfterUpdate(') == 1
assert 'public string LastNotesVersion { get; set; } = "";' in plugin

# At load the running version is saved first, so the window opens once per update however it is closed.
load = window.split('private void OpenUpdateNotesAfterUpdate(bool fresh) {', 1)[1].split('\n    }\n', 1)[0]
assert load.index('configuration.LastNotesVersion = save; RequestConfigurationSave();') < load.index('if (shown.Length == 0) return;') < load.index('publicUi.ShowUpdateNotes();')
assert 'UpdateNotes.AtLoad(fresh, configuration.LastNotesVersion, RunningVersion, ReadEmbeddedNotes())' in load
# A notes fault never stops the plugin.
assert 'catch (Exception error) when (error is FormatException or InvalidOperationException or IOException)' in load

# A credits fault never stops the plugin (PC and R1 12-26): every JSON fault leaves Credits.Parse as a FormatException,
# which the draw catch logs.
model = read('src/Ui/UpdateNotes.cs')
assert 'catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) {\n            throw new FormatException("credits.json could not be read: " + error.Message, error);' in model
draw = window.split('private void DrawUpdateNotes() {', 1)[1].split('\n    }\n', 1)[0]
assert 'DrawUpdateNotesContent(CreditsOnce());' in draw and 'catch (Exception error) when (error is FormatException or InvalidOperationException or IOException)' in draw

# Credits that cannot be read never hide the notes: read once, logged once, and only the links and the Credits tab go without.
once = window.split('private Credits? CreditsOnce() {', 1)[1].split('\n    }\n', 1)[0]
assert once.index('if (updateCreditsRead) return updateCredits;') < once.index('updateCreditsRead = true;') < once.index('try { updateCredits = ReadEmbeddedCredits(); }')
assert 'catch (Exception error) when (error is FormatException or InvalidOperationException or IOException)' in once
assert window.count('ReadEmbeddedCredits()') == 2 and 'credits is null ? [] :' in window
assert ('if (updateNotesCreditsTab && credits is null) DimLine("The credits could not be read.");\n'
        '            else if (updateNotesCreditsTab) DrawUpdateCredits(credits!);\n            else DrawUpdateChangelog();') in window

# Support's "What's new" opens it on request.
assert 'if(ImGui.Button("What\'s new")) OpenUpdateNotesOnRequest(); // #1666' in ui
assert 'internal void AddUpdateNotes(Action drawNotes, bool testing) {' in surfaces and '###GillionsUpdateNotes' in surfaces

# Links open only on a click: every Util.OpenLink sits in the branch of an ImGui click.
links = [line.strip() for line in window.splitlines() if 'Util.OpenLink(' in line]
assert len(links) == 3, links
assert all(re.match(r'(\} else )?if \(ImGui\.(ImageButton|Button|Selectable)\(', line) for line in links), links
# Nothing is sent, and nothing is read from the game, in the window.
assert not re.search(r'Http|SendAsync|personalHttp|clientState|objects\.|gameGui|dataManager|PlayerState|chatGui', window)
# The Gillions windows have no tab bar (design v9.1): two page buttons.
assert 'BeginTabBar' not in window and 'BeginTabItem' not in window

# The three icons are the site footer's, as drawn on 2026-12-26 (assets/icons/SOURCE.md); a change is deliberate.
icons = {name: hashlib.sha256((root / 'assets/icons' / (name + '.png')).read_bytes()).hexdigest() for name in ('discord', 'github', 'patreon')}
assert icons == {
    'discord': 'e0cb587e32cb50eb4aa17bdc12730fdb8eaefbb2393bbb5269549c1afcef2267',
    'github': '5f47ed2eccf06fd8fd5494686d6ac54d6d6a7d4fd5fb08a591c53ba98eab6e04',
    'patreon': '9ae463364f7e85013f03f82f8a78e057b64ee6e1fc4c81edf76713fef87216ae',
}, icons
assert sorted(p.name for p in (root / 'assets/icons').glob('*.png')) == ['discord.png', 'github.png', 'patreon.png']

# verify.ps1 runs the model tests and this test.
assert "tests/GillionsGameSync.UpdateNotesTests/GillionsGameSync.UpdateNotesTests.csproj" in verify
assert "tests/update-notes-contract-test.py" in verify
assert "tests/GillionsGameSync.WindowPlacementTests/GillionsGameSync.WindowPlacementTests.csproj" in verify
assert "tests/window-placement-mutation-test.py" in verify
# GitHub's check names the Dalamud folder in DALAMUD_HOME: every test project that uses Dalamud must read it there.
projects = {p.name: p.read_text(encoding='utf-8') for p in (root / 'tests').glob('*/*.csproj')}
using = {name for name, text in projects.items() if 'DalamudLibPath' in text}
assert 'GillionsGameSync.PublicUiTests.csproj' in using and len(using) >= 6, using
deaf = sorted(name for name in using if ">$(DALAMUD_HOME)</DalamudLibPath>" not in projects[name])
assert not deaf, 'these test projects do not read DALAMUD_HOME: ' + ', '.join(deaf)
print('Update window contract PASS: embedded notes, credits and icons; opens once after an update, never on a new install; links on a click only; nothing sent or read.')
