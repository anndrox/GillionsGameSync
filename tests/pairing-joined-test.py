"""PC audit 12-24 findings 1 and 2, PC review 12-24 finding 2 (PP 12-24): joined tests of the real pairing and the real account block, in process.

Extracts from today's Plugin.cs, into ignored generated files: PairAsync whole, IsAccountAccessBlocked, OperationFailureMessage,
EnsureSuccessfulResponse, the account-block branch of the sync failure path and the block-clearing branch of an accepted sync;
and from EventSends.cs SyncNowQueue.CanPress, where the window model calls it (Testing).
The fixture links the real SyncTransportPolicy (refusals and their messages) and the real PluginWindowModel; the framework thread,
the permit and the session type are stand-ins (Harness.cs). No sockets, Dalamud, game or installed plugin.
The same file on Stable 1.0.31.25 and Testing 0.0.129.8.
"""
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
project = root / 'tests/GillionsGameSync.PairingTests'
generated = project / 'obj/generated'
generated.mkdir(parents=True, exist_ok=True)


def method(source, anchor):
    assert source.count(anchor) == 1, anchor
    start = source.index(anchor)
    end = source.index('\n    }', start) + 6
    return source[start:end] + '\n'


def line(source, anchor):
    assert source.count(anchor) == 1, anchor
    start = source.rindex('\n', 0, source.index(anchor)) + 1
    end = source.index('\n', source.index(anchor) + len(anchor))
    return source[start:end] + '\n'


def block(source, start_text, end_text):
    assert source.count(start_text) == 1, start_text
    start = source.rindex('\n', 0, source.index(start_text)) + 1
    end = source.index(end_text, start)
    return source[start:end]


plugin = (root / 'src/Core/Plugin.cs').read_text(encoding='utf-8').replace('\r\n', '\n')
pair = method(plugin, '    private async Task PairAsync() {')
helpers = [line(plugin, 'private static bool IsAccountAccessBlocked(string code) =>'),
           line(plugin, 'private static string OperationFailureMessage(Exception error) =>')]
ensure = block(plugin, 'private static Task EnsureSuccessfulResponse(HttpResponseMessage response, CancellationToken cancellation = default) =>', '\n\n') + '\n'
blocked = block(plugin, 'if (error is GillionsSyncRejectedException rejection && IsAccountAccessBlocked(rejection.Code)) {', '                } else if (background && ownsSync) {')
accepted = block(plugin, 'if (submitted > 0 && !string.IsNullOrEmpty(configuration.SyncBlockedCode)) {', '                // Only an upload that was actually accepted proves the character is linked.')
assert blocked.count('configuration.AutomaticSync = false') == 1 and accepted.count('configuration.AutomaticSync = true') == 1
assert blocked.count('configuration.SyncBlockedAutomaticWasOn = ') == 1 and accepted.count('configuration.SyncBlockedAutomaticWasOn') == 2
(generated / 'PluginPaths.cs').write_text('''// Generated from complete current production code; do not edit.
using System; using System.Net.Http; using System.Text.Json; using System.Threading; using System.Threading.Tasks;
namespace GillionsGameSync;
public sealed partial class Plugin {
''' + pair + ''.join(helpers) + ensure
    + '    // The account-block branch of the sync failure path.\n    internal void Rejected(Exception error) {\n' + blocked + '                }\n    }\n'
    + '    // The block-clearing branch of an accepted sync.\n    internal void Accepted(int submitted) {\n' + accepted + '    }\n}\n', encoding='utf-8')

# Testing 0.0.129.8's window model asks SyncNowQueue whether Sync now can be pressed: the real line, when it does.
model = (root / 'src/Ui/PluginWindowModel.cs').read_text(encoding='utf-8')
queue = generated / 'SyncNowQueue.cs'
if 'SyncNowQueue.CanPress(' in model:
    sends = (root / 'src/Sync/EventSends.cs').read_text(encoding='utf-8').replace('\r\n', '\n')
    queue.write_text('namespace GillionsGameSync;\ninternal static class SyncNowQueue {\n'
                     + line(sends, 'internal static bool CanPress(bool paired, bool loggedIn, bool queued) =>') + '}\n', encoding='utf-8')
elif queue.exists():
    queue.unlink()  # this script's own generated file, from a run on the other head's sources

config = generated / 'NuGet.Config'
config.write_text('<configuration><packageSources><clear /></packageSources></configuration>', encoding='utf-8')
csproj = project / 'GillionsGameSync.PairingTests.csproj'
subprocess.run(['dotnet', 'restore', str(csproj), '--configfile', str(config)], check=True)
subprocess.run(['dotnet', 'build', str(csproj), '-c', 'Release', '--no-restore', '-p:UseSharedCompilation=false', '--nologo'], check=True)
subprocess.run(['dotnet', str(project / 'bin/Release/net10.0-windows/GillionsGameSync.PairingTests.dll')], check=True)
