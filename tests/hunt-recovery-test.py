"""Run actual managed Hunt presence/authority/sender paths with in-process I/O.

Extract complete methods from today's source into ignored generated files. The
fixture links the complete permissions, retention and preparation modules; it
does not maintain a second implementation of the changed production methods.
No package sources, sockets, native runtime or installed plugin are required.
"""
from pathlib import Path
import hashlib
import json
import subprocess

root = Path(__file__).resolve().parents[1]
project = root / 'tests/GillionsGameSync.HuntRecoveryTests'
generated = project / 'obj/generated'
generated.mkdir(parents=True, exist_ok=True)


def method(source, anchor):
    start = source.index(anchor)
    end = source.index('\n    }', start) + 6
    return source[start:end] + '\n'


source = (root / 'src/Core/Plugin.cs').read_text(encoding='utf-8')
methods = [method(source, anchor) for anchor in [
    '    private async Task SendRetainerPresenceAsync(',
    '    private void ClearRetainerServerAcceptance()',
    '    private bool CoveragePreparedCurrent(',
    '    private void RequireDispatch(',
    '    private void DelayLegacyCoverage(',
    '    private ResourceRetry PrivateRetry(',
    '    private void PrivateFailed(',
    '    private async Task SendPersonalAsync(',
    '    private async Task<GillionsHttpException?> ReadPersonalUploadFailureAsync(',
]]
# 0.0.121 item 3: the frame inputs presence captures before it moves to a worker.
start = source.index('    private readonly record struct PresenceFrameInputs(')
methods.append(source[start:source.index(chr(10), start) + 1])
start = source.index('    private bool PersonalEnabled(')
end = source.index('    private void SetPersonalSync(', start)
methods.append(source[start:end])
# Hunt sync hotfix: the real hunt retry schedule, not a stub.
reliability = (root / 'src/Sync/PluginSyncReliability.cs').read_text(encoding='utf-8')
# 0.0.126.1 A: the journal's queued-line gate, an expression-bodied property.
start = reliability.index('    private bool HuntJournalEnabled => ')
methods.append(reliability[start:reliability.index(';\n', start) + 2])
methods += [method(reliability, anchor) for anchor in [
    '    private bool ClockMeasured(',  # #1967: what a presence answer does to the clock
    '    private TimeSpan HuntRetryDelay(',
    '    private void LogHuntRetry(',
    '    private string? CurrentHuntGrantHash(',
    '    private DateTime HuntFloor(',
    '    private void ObserveHuntGrant(',
    '    private void ClearHuntOutbox(',
    '    private void DropHuntOutboxAtOff(',
]]
(generated / 'PluginPaths.cs').write_text('''// Generated from complete current production methods; do not edit.
using System; using System.Linq; using System.Net.Http; using System.Text; using System.Text.Json;
using System.Diagnostics; using System.Threading; using System.Threading.Tasks;
namespace GillionsGameSync;
public sealed partial class Plugin {
''' + '\n'.join(methods) + '\n}\n', encoding='utf-8')

source = (root / 'src/Sync/SyncOwnership.cs').read_text(encoding='utf-8')
(generated / 'Lifetime.cs').write_text(
    source[:source.index('public sealed partial class OwnedCharacterState')]
    + source[source.index('public enum SyncRequestMode'):], encoding='utf-8')
source = (root / 'src/Sync/SyncTransportPolicy.cs').read_text(encoding='utf-8')
(generated / 'ResponseReader.cs').write_text('''using System; using System.Collections.Generic; using System.IO; using System.Net.Http; using System.Text;
using System.Text.Json; using System.Text.RegularExpressions; using System.Threading; using System.Threading.Tasks;
namespace GillionsGameSync;
public static class SyncResponsePolicy {
 public const int MaximumBytes = 64 * 1024;
 public const int MaximumDepth = 16;
''' + source[source.index('    public static Task<string> ReadAsync('):source.index('    public static bool IsSnapshotReceipt(')]
    + source[source.index('    public static async Task EnsureSuccessfulAsync('):source.index('    private static bool PositiveId(')] + '}\n'
    + source[source.index('public static class SiteRefusalPolicy'):source.index('public static class SyncErrorPolicy')], encoding='utf-8')
source = (root / 'src/Retainers/RetainerPresence.cs').read_text(encoding='utf-8')
(generated / 'PresenceResponse.cs').write_text(
    'using System; using System.Text.Json;\nnamespace GillionsGameSync;\n'
    + source[source.index('public static class RetainerPresenceResponsePolicy'):], encoding='utf-8')
(generated / 'method-hashes.json').write_text(json.dumps({
    m.splitlines()[0].strip(): hashlib.sha256(m.encode()).hexdigest() for m in methods
}, indent=2) + '\n', encoding='utf-8')

config = generated / 'NuGet.Config'
config.write_text('<configuration><packageSources><clear /></packageSources></configuration>', encoding='utf-8')
csproj = project / 'GillionsGameSync.HuntRecoveryTests.csproj'
subprocess.run(['dotnet', 'restore', str(csproj), '--configfile', str(config)], check=True)
subprocess.run(['dotnet', 'build', str(csproj), '-c', 'Release', '--no-restore',
                '-p:UseSharedCompilation=false', '--nologo'], check=True)
subprocess.run(['dotnet', str(project / 'bin/Release/net10.0-windows/GillionsGameSync.HuntRecoveryTests.dll'),
                str(project / 'fixtures')], check=True)
