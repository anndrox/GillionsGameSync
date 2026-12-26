"""PC audit 1 (2026-12-24) finding 5, Testing 0.0.129.8 only: /gillionssync sync answers in chat, after the sync, with the line the
window shows. Source only. The check has mutants below that must make it fail on it.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CHAT_COMMAND = 'else if (arguments.Trim().Equals("sync", StringComparison.OrdinalIgnoreCase)) { settingsMessage = ""; _ = SyncFromChatAsync(); }'
CHAT_ANSWER = ('    private async Task SyncFromChatAsync() {\n        await SyncAsync();\n'
               '        await framework.RunOnFrameworkThread(() => { if (!disposed) chatGui.Print(PublicConnectionPresentation.ChatLine(settingsMessage), "Gillions"); });\n'
               '    }\n')


def check(files):
    plugin = files['Plugin.cs']
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    need(CHAT_COMMAND in plugin and CHAT_ANSWER in plugin and plugin.count('SyncFromChatAsync()') == 2,
         'C1 /gillionssync sync answers in chat after the sync, with the line the window shows')
    return failed


def main():
    files = {'Plugin.cs': (ROOT / 'src/Core/Plugin.cs').read_text(encoding='utf-8').replace('\r\n', '\n')}
    failed = check(files)
    if failed:
        raise SystemExit('PC audit 5 chat FAILED: ' + '; '.join(failed))
    mutants = {
        'chat says nothing': ('Plugin.cs', CHAT_COMMAND, 'else if (arguments.Trim().Equals("sync", StringComparison.OrdinalIgnoreCase)) _ = SyncAsync();', 'C1'),
        'chat answers before the sync': ('Plugin.cs', '        await SyncAsync();\n        await framework.RunOnFrameworkThread(() => { if (!disposed) chatGui.Print(',
                                         '        _ = SyncAsync();\n        await framework.RunOnFrameworkThread(() => { if (!disposed) chatGui.Print(', 'C1'),
        'chat line unfiltered': ('Plugin.cs', 'chatGui.Print(PublicConnectionPresentation.ChatLine(settingsMessage), "Gillions")', 'chatGui.Print(settingsMessage, "Gillions")', 'C1'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'PC audit 5 chat: mutant "{label}" does not apply')
        hit = check(dict(files, **{name: files[name].replace(old, new)}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'PC audit 5 chat: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'PC audit 5 chat PASS: 1 check; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
