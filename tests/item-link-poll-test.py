"""0.0.126.1 item 1 (PP 12-07): run the real item-link poll with the real sync-reliability glue, in process.

Extracts complete methods from today's source into ignored generated files: Plugin.PollItemLinkRequestsAsync and
BackoffItemLinkPoll, and PluginSyncReliability's SyncFailed, SyncSucceeded, ContactProven and ClearTransportWaits.
The fixture links the real ContactMonitor, BehindTracker, SyncHealth and journal types. No package sources, sockets,
Dalamud, game or installed plugin are required.
"""
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
project = root / 'tests/GillionsGameSync.ItemLinkPollTests'
generated = project / 'obj/generated'
generated.mkdir(parents=True, exist_ok=True)


def method(source, anchor):
    assert source.count(anchor) == 1, anchor
    start = source.index(anchor)
    end = source.index('\n    }', start) + 6
    return source[start:end] + '\n'


plugin = (root / 'src/Core/Plugin.cs').read_text(encoding='utf-8')
reliability = (root / 'src/Sync/PluginSyncReliability.cs').read_text(encoding='utf-8')
methods = [method(plugin, anchor) for anchor in [
    '    private async Task PollItemLinkRequestsAsync() {',
    '    private void BackoffItemLinkPoll(TimeSpan delay) {',
]] + [method(reliability, anchor) for anchor in [
    '    private SyncFailureKind SyncFailed(SyncCategory category, Exception? error, TimeSpan wait) {',
    '    private void SyncSucceeded(SyncCategory category) {',
    '    private void ContactProven(long now) {',
    '    private SyncCategory[] ClearTransportWaits() {',
]]
(generated / 'PluginPaths.cs').write_text('''// Generated from complete current production methods; do not edit.
using System; using System.Collections.Generic; using System.Linq; using System.Net; using System.Net.Http;
using System.Text.Json; using System.Threading; using System.Threading.Tasks;
namespace GillionsGameSync;
public sealed partial class Plugin {
''' + ''.join(methods) + '}\n', encoding='utf-8')
links = (root / 'src/Items/ItemLinkRequests.cs').read_text(encoding='utf-8')
(generated / 'ItemLinkTypes.cs').write_text(
    'using System; using System.Text.Json.Serialization;\nnamespace GillionsGameSync;\n'
    + links[links.index('internal sealed record ItemLinkPollResponse('):links.index('internal static class ItemLinkPollPolicy')],
    encoding='utf-8')

config = generated / 'NuGet.Config'
config.write_text('<configuration><packageSources><clear /></packageSources></configuration>', encoding='utf-8')
csproj = project / 'GillionsGameSync.ItemLinkPollTests.csproj'
subprocess.run(['dotnet', 'restore', str(csproj), '--configfile', str(config)], check=True)
subprocess.run(['dotnet', 'build', str(csproj), '-c', 'Release', '--no-restore',
                '-p:UseSharedCompilation=false', '--nologo'], check=True)
subprocess.run(['dotnet', str(project / 'bin/Release/net10.0-windows/GillionsGameSync.ItemLinkPollTests.dll')], check=True)
