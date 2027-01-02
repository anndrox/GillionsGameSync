"""#1967: one clock. No source but SiteClock.cs reads the PC's clock, everything with a time waits for the settled clock, the
presence answer sets the clock before anything else of it is used, and no text asks a player to change Windows.

Each rule is a function over the sources, so that the same rules are shown to fire on planted faults below.
"""
from pathlib import Path
import re

root = Path(__file__).resolve().parents[1]
sources = {p.relative_to(root).as_posix(): p.read_text(encoding='utf-8') for p in sorted((root / 'src').rglob('*.cs'))}
CLOCK, PLUGIN, RELIABILITY = 'src/Sync/SiteClock.cs', 'src/Core/Plugin.cs', 'src/Sync/PluginSyncReliability.cs'
WALL = re.compile(r'\bDateTime(?:Offset)?\s*\.\s*(?:UtcNow|Now|Today)\b|\bTimeProvider\b|GetSystemTime|ToUniversalTime\(\)\s*;\s*//\s*now')
# A time held in a collection is not reached by ClockRepair.EndWaits. Each of these is emptied by ResetSessionContext, or is
# written only by a sender that waits for the settled clock, or only says what was.
COLLECTIONS = {
    'kept': 'SectionJournal: cleared with its character', 'legacyAlerts': 'ResetHuntAwareness', 'siteAlerts': 'ResetHuntAwareness',
    'throttled': 'huntDefer.Reset()', 'sonarFates': 'ResetHuntAwareness', 'timedOccurrences': 'fateLocal.ClearAuthorization()',
    'permissionFreshFrom': 'ResetSessionContext', 'permissionGranted': 'ResetSessionContext',
    'sectionLastSent': 'cleared with its character', 'emittedRetainerChatEvidence': 'ClearTransientState',
    'RecentRetainerItems': 'DirectGameSnapshotCollector.ClearTransientState', 'steps': 'gilBurst.Clear',
    'Candidates': 'portraitShrinkSession.Reset()', 'attempts': 'written by a send', 'recent': 'written by an accepted send',
    'requestAttempts': 'written by a send', 'InventoryContainerReadTimes': 'RepairTimes', 'timesAtStart': 'what was, never a wait',
}


def body(text, start, end='\n    }\n'):
    assert text.count(start) == 1, f'{start!r}: {text.count(start)}'
    i = text.index(start)
    return text[i:text.index(end, i)]


def wall_clock(s):
    return [f'{p}: {m.group(0)}' for p, t in s.items() if p != CLOCK for m in WALL.finditer(t)] \
        + ([] if len(WALL.findall(s[CLOCK])) == 1 else ['SiteClock.cs: reads the PC clock in more than one place'])


PRESS = 'if (pressed && activeRetainerCharacterContentId == character && activeGeneration == generation) syncNowQueue.Press();'
def ordered(text, *parts):
    at = -1
    for part in parts:
        at = text.find(part, at + 1)
        if at < 0: return False
    return True


def gates(s):
    plugin, missing = s[PLUGIN], []
    def need(label, ok):
        if not ok: missing.append(label)
    need('contact', '=> SiteClock.Shared.Settled && contact.Ready(category, Environment.TickCount64);' in s[RELIABILITY])
    need('sync', 'if (!SiteClock.Shared.Settled) {' in body(plugin, 'private GameSnapshot[] CollectScopes('))
    need('scopes', 'ClockBoundScopes = ["inventory", GcMissionsPolicy.Resource, RetainerClientPolicy.ResourceType];' in plugin)
    need('gil', '!SiteClock.Shared.Settled ? [] : state.PendingGilLedgerEvents.Select(' in plugin)
    need('submarines', 'if (!SiteClock.Shared.Settled || !ContactReady(SyncCategory.Submarine) && !prompt) return;' in body(plugin, 'private void TickPersonalSync('))
    need('sync now', 'syncNowQueue.Ready(syncInFlight || ClockPending, betweenAreas)' in plugin and 'if (syncInFlight || ClockPending && force && mode == SyncRequestMode.Manual) {' in plugin
         and ordered(body(s[RELIABILITY], 'private bool ClockMeasured('), 'ResetSessionContext(character, samePairing: true);', '        RefreshSessionContext();', PRESS))
    need('market', '!SiteClock.Shared.Settled' in body(plugin, 'private MarketContributionSession? CaptureMarketSession('))
    need('party finder', '!SiteClock.Shared.Settled' in body(plugin, 'private GillionsPartyFinderSession? CapturePartyFinderSession('))
    need('portraits', 'if (SiteClock.Shared.Settled && TakeAppearanceUpload(now) is' in s['src/Collections/PluginAppearance.cs'])
    need('desynthesis', '!SiteClock.Shared.Settled' in body(s['src/Items/PluginDesynthesis.cs'], 'private void TickDesynthesis('))
    for category, where in (('Hunt', 'private void TickHuntSplit('), ):
        need(category, f'!ContactReady(SyncCategory.{category})' in body(s['src/Hunts/PluginHuntSplit.cs'], where))
    for category in ('Travel', 'Hunt', 'HuntMap', 'ItemLink', 'Retainer', 'Fate'):
        need(category, f'ContactReady(SyncCategory.{category})' in plugin)
    return missing


def presence(s):
    send, missing = body(s[PLUGIN], 'private async Task SendRetainerPresenceAsync('), []
    def need(label, ok):
        if not ok: missing.append(label)
    commit = send[send.index('await CommitAsync(permit, _ => {'):]
    first = commit.find('if (answered is { } clock && !ClockMeasured(SiteClock.Shared.Observe(clock.Time, clock.Sent, clock.Received))) return;')
    need('measured', first >= 0)
    need('first of all', 0 <= first < min(commit.index(x) for x in ('ApplyPermissions(', 'CommandResponseClock(', 'SiteClock.UtcNow', 'SyncSucceeded(')))
    need('exact origin', 'answered = (SiteTime.Read(response, permit.Origin), clockSent, SiteClock.Shared.Elapsed);' in send and 'Headers.Date' not in send
         and 'if (response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority) != origin) return null;' in s[CLOCK]
         and send.index('answered = (SiteTime') < send.index('EnsureSuccessfulResponse('))
    need('refusal', 'if (answered is { Time: { } time } clock) ClockMeasured(SiteClock.Shared.Observe(time, clock.Sent, clock.Received));\n                ObserveConnectionFailure(error);' in send)
    measure = s[PLUGIN].find('if (!SiteClock.Shared.Settled && !presenceInFlight && now >= nextRetainerPresenceUtc)\n            Observe("presence", now, static (plugin, at) =>\n'
                             '                plugin.SendCurrentRetainerPresence(plugin.activeRetainerCharacterContentId, at, SyncRequestMode.Personal));')
    need('off', 0 <= measure < s[PLUGIN].find('        if (!configuration.AutomaticSync) return;\n        if (!presenceInFlight'))
    measured = body(s[RELIABILITY], 'private bool ClockMeasured(')
    need('repair', 'configuration.RepairTimes(change, now);' in measured and 'GcMissionsStore.Repair(change, now);' in measured)
    need('kept', 0 <= measured.find('change = change with { Kept = timesAtStart };') < measured.index('if (!change.First'))
    start = s[PLUGIN].find('        configuration = savedConfiguration ?? new PluginConfiguration();\n')
    need('at start', 0 <= start < s[PLUGIN].find('try { timesAtStart = configuration.TimesAtStart(); }') < s[PLUGIN].find('configuration.UpgradeDevicePairing()')
         and sum(text.count('timesAtStart =') for text in s.values()) == 2)
    need('start over', 'ResetSessionContext(character, samePairing: true);' in measured
         and measured.index('ResetSessionContext(') < measured.index('ClockRepair.EndWaits(now, [this, typeof(NativeInventoryCollector)], configuration);'))
    need('jump', 'if (SiteClock.Shared.Jumped() && HasPairedSession) nextRetainerPresenceUtc = now;' in body(s[RELIABILITY], 'private void TickReliability('))
    return missing


def texts(s):
    """String literals only: comments may explain. The self-check's "(corrected)" line is for Support."""
    bad = []
    for path, text in s.items():
        for literal in re.findall(r'"(?:[^"\\\n]|\\.)*"', re.sub(r'(?m)^\s*//.*$', '', text)):
            if re.search(r"help/pc-clock|windows clock|pc.?s? clock|set time automatically|clock is ahead", literal, re.I) and literal != '"; PC clock "':
                bad.append(f'{path}: {literal}')
    return bad


def collections(s):
    found = set()
    for path, text in s.items():
        for m in re.finditer(r'^\s*(?:private|internal|public)[^;=(\n]*?(?:Dictionary|List|Queue|HashSet|Stack)<[^;=\n]*DateTime[^;=\n]*>+\s+(\w+)\s*(?:=|\{|;)', text, re.M):
            found.add(m.group(1))
    return sorted(found - COLLECTIONS.keys() - {'CarriedObservedAt', 'CarriedAt'}), found


assert not wall_clock(sources), wall_clock(sources)
assert not gates(sources), gates(sources)
assert not presence(sources), presence(sources)
assert not texts(sources), texts(sources)
assert 'pc-clock' not in (root / 'README.md').read_text(encoding='utf-8')
unknown, found = collections(sources)
assert not unknown, f'a new collection of times: say how a clock that went back ends its waits: {unknown}'
assert len(found) >= 14, sorted(found)


def planted(rule, path, before, after):
    assert sources[path].count(before) >= 1, (path, before)
    changed = dict(sources); changed[path] = sources[path].replace(before, after)
    result = rule(changed)
    assert result and result != rule(sources), f'planted fault survived: {before!r} -> {after!r}'


fired = 0
for rule, path, before, after in [
        (wall_clock, 'src/Travel/TravelContext.cs', 'namespace GillionsGameSync;', 'namespace GillionsGameSync; static class X { static object t = DateTime.UtcNow; }'),
        (wall_clock, PLUGIN, 'var clockSent = SiteClock.Shared.Elapsed;', 'var clockSent = DateTimeOffset.Now;'),
        (gates, RELIABILITY, 'SiteClock.Shared.Settled && contact.Ready(', 'contact.Ready('),
        (gates, PLUGIN, '!SiteClock.Shared.Settled ? [] : state.Pending', 'state.Pending'),
        (gates, PLUGIN, '!SiteClock.Shared.Settled || !ContactReady(SyncCategory.Submarine)', '!ContactReady(SyncCategory.Submarine)'),
        (gates, PLUGIN, '!SiteClock.Shared.Settled || !MarketEnabled', '!MarketEnabled'),
        (gates, PLUGIN, '!SiteClock.Shared.Settled || !framework.IsInFrameworkUpdateThread || !PartyFinder', '!framework.IsInFrameworkUpdateThread || !PartyFinder'),
        (gates, 'src/Collections/PluginAppearance.cs', 'SiteClock.Shared.Settled && ', ''),
        (gates, 'src/Items/PluginDesynthesis.cs', '!SiteClock.Shared.Settled || ', ''),
        (gates, PLUGIN, 'if (syncInFlight || ClockPending && force', 'if (syncInFlight && force'),
        (gates, RELIABILITY, PRESS, ''),
        (gates, RELIABILITY, '        RefreshSessionContext();\n        if (pressed', '        if (pressed'),
        (presence, CLOCK, 'GetLeftPart(UriPartial.Authority) != origin) return null;', 'GetLeftPart(UriPartial.Authority) is null) return null;'),
        (presence, PLUGIN, 'if (answered is { Time: { } time } clock) ClockMeasured(', 'if (false) ClockMeasured('),
        (presence, PLUGIN, 'at, SyncRequestMode.Personal));', 'at));'),
        (presence, RELIABILITY, 'configuration.RepairTimes(change, now);', ''),
        (presence, RELIABILITY, 'GcMissionsStore.Repair(change, now);', ''),
        (presence, RELIABILITY, 'change = change with { Kept = timesAtStart };', 'change = change with { Kept = new HashSet<DateTime>() };'),
        (presence, PLUGIN, 'timesAtStart = configuration.TimesAtStart();', 'timesAtStart = [];'),
        (presence, RELIABILITY, 'if (SiteClock.Shared.Jumped() && HasPairedSession) nextRetainerPresenceUtc = now;', ''),
        (texts, 'src/Travel/LocationUploadPresentation.cs', 'Location: not accepted this time, trying again', "Location: not accepted, your PC's clock is ahead")]:
    planted(rule, path, before, after); fired += 1
extra = dict(sources); extra[PLUGIN] += '\n    private readonly Dictionary<uint, DateTime> newWaits = new();\n'
assert collections(extra)[0] == ['newWaits'], 'planted collection survived'
print(f'Site clock contract PASS: {len(sources)} sources, one clock; {fired + 1} planted faults fired.')
