"""Forgejo #1847: the currencies outside the Currency container (scrips, Bicolor Gemstones, society currencies): source boundaries.

  C1 Both builds: the rules, the reader, the upload and the wait at the login compile into Testing and Stable alike; only the chat
     check stays in Testing.
  C2 Read-only: no write, no hook and no call of a CurrencyManager function except Instance.
  C3 Gated: nothing of CurrencyManager is touched unless the exact-runtime gate passes; every list's count comes before its entries.
  C4 The upload: today's rows and the new ones in one list, with the additive state; the area list is never part of it.
  C5 The chat check sends nothing and writes nothing to the log.
  C6 Nothing is read while the login's quiet time runs; a sync in that time is followed by one more when it ends. The quiet
     time ends with automatic sync off as well, so Sync now reads them.
  C9 With automatic sync off, a Sync now in that time is followed by the currencies once, when it ends, before that return.
  C7 Outside the native fingerprint sets; the verifier runs the fixtures and this check.

  python -I tests/special-currency-contract-test.py             check, then prove that each fault below is caught
"""
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
NAMES = {'policy': 'src/Items/SpecialCurrency.cs', 'local': 'src/Items/SpecialCurrencyLocal.cs', 'check': 'src/Items/PluginSpecialCurrency.cs',
         'collector': 'src/Sync/DirectGameSnapshotCollector.cs', 'plugin': 'src/Core/Plugin.cs', 'sends': 'src/Sync/EventSends.cs', 'sets': 'src/Native/native-fingerprints.txt',
         'outside': 'tests/native-fingerprints-contract-test.py', 'verify': 'scripts/verify.ps1'}
sources = {key: (root / name).read_text(encoding='utf-8') for key, name in NAMES.items()}

UPLOAD = '''#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
            else {
                // Forgejo #1847: with the currencies the game keeps outside the Currency container. specialCurrencies is
                // additive: "read", or "not_read" when only the container's rows are in this upload. "read" lets the Site
                // replace every stored amount of the others.
                var special = SpecialCurrencyLocal.Read(dataManager, currencies, loginSettled);
                yield return new GameSnapshot("currencies", new { character = identity, items = special.Rows, specialCurrencies = special.State });
            }
#else
            else yield return new GameSnapshot("currencies", new { character = identity, items = currencies });
#endif
'''
SETTLED = 'var loginSettled = !eventSends.Quiet(SiteClock.UtcNow);'
WAIT = ('        if (background && !loginSettled && scopes.Contains("currencies", StringComparer.Ordinal)) {\n'
        '            withheld.Add("currencies:" + NativeAvailability.NotLoaded);\n'
        '            scopes = [.. scopes.Where(scope => scope != "currencies")];\n'
        '            if (scopes.Length == 0) return [];\n        }\n')
MARK = '        if (!background && !loginSettled && scopes.Contains("currencies", StringComparer.Ordinal)) eventSends.LeftOut("currencies");\n'
FOLLOW = ('        if (!configuration.AutomaticSync && !syncInFlight && !betweenAreas && !characterRefusals.Waiting(now) && eventSends.DueLeftOut(now) is { } leftOut) {\n'
          '            _ = SyncAutomaticallyAsync([leftOut], SyncRequestMode.Manual);\n            return;\n        }\n')
AFTER = ('        eventSends.InWorld(now, "currencies");\n'
         '        // Forgejo #1847: with automatic sync off nothing below runs. A Sync now pressed during the quiet time is completed here, once\n'
         '        // it ends: the currencies again, with the scrips. It is a part of that Sync now: a request of automatic sync isn\'t allowed while\n'
         '        // automatic sync is off.\n' + FOLLOW + '#endif\n        if (!configuration.AutomaticSync) return;\n')
IN_WORLD = ('    internal void InWorld(DateTime now, string? after = null) {\n        Arm(now);\n'
            '        if (after is not null && Quiet(now) && schedules.ContainsKey(after)) duringQuiet.Add(after);\n    }\n')
# An automatic sync sends a section only when its contents differ from what Gillions took last.
UNCHANGED = ('                if (!force && snapshot.SentResultFingerprints.Count == 0 && captured.PayloadHashes.TryGetValue(snapshot.ResourceType, out var previousHash)\n'
             '                    && previousHash == snapshot.PayloadHash) continue;\n')
AUTOMATIC = 'await SyncAsync(force: false, background: true, scopes: scopes, mode: mode);'
COMMAND = 'else if (arguments.Trim().Equals("currencies", StringComparison.OrdinalIgnoreCase)) SpecialCurrencyCheck();'


BOTH, TESTING = 'GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD', 'GILLIONS_TEST_BUILD'


def code(text):
    return '\n'.join(line.split('//', 1)[0] for line in text.split('\n'))


def whole_file_under(text, expression):
    lines = text.strip().split('\n')
    return lines[0].strip() == '#if ' + expression and lines[-1].strip() == '#endif' and sum(1 for l in lines if re.match(r'\s*#\s*if\b', l)) == 1


def in_block(text, needle, expression=BOTH):
    before = text[:text.index(needle)]
    opened = [m.group(1).strip() for m in re.finditer(r'#\s*if\s+([^\n]*)', before)]
    return len(opened) > len(re.findall(r'#\s*endif\b', before)) and opened[-1] == expression


def problems(s):
    found = []

    def need(ok, what):
        if not ok: found.append(what)
    policy, local, check = code(s['policy']), code(s['local']), code(s['check'])
    need(whole_file_under(s['policy'], BOTH + ' || GILLIONS_SPECIAL_CURRENCY_TESTS') and whole_file_under(s['local'], BOTH)
         and whole_file_under(s['check'], TESTING), 'C1 the rules and the reader are in both builds, the chat check only in Testing')
    need(s['plugin'].count(COMMAND) == 1 and in_block(s['plugin'], COMMAND, TESTING), 'C1 the command is Testing only')
    need(s['collector'].count(UPLOAD) == 1 and s['collector'].count('GameSnapshot("currencies"') == 2, 'C1 C4 the upload block, the same in both builds')
    write = re.compile(r'Marshal\.|Hook|Signature|Callback|ExecuteCommand|SetItemData|\.Remove\(|\.TryAdd|\.Clear\(|->\w+(\.\w+)*\s*[-+*/|&^]?=[^=]|(^|[;{(])\s*\*\s*\w+\s*=[^=]', re.MULTILINE)
    for name, text in (('policy', policy), ('local', local), ('check', check)):
        need(not write.search(text), 'C2 read-only: ' + name)
    need(set(re.findall(r'CurrencyManager\.(\w+)', local)) == {'Instance'}
         and set(re.findall(r'manager->(\w+)', local)) == {'SpecialItemBucket', 'ItemBucket', 'ContentItemBucket'}, 'C2 only the three lists are read')
    order = [local.find(x) for x in ('SpecialCurrencyCompatibility.SupportsRuntime(game.Version)', 'if (!settled) return SpecialCurrencyPolicy.Unread(currencies, "login");', 'CurrencyManager.Instance()', 'manager == null',
             'manager->SpecialItemBucket.LongCount is < 0 or > SpecialCurrencyPolicy.MaxEntries', 'manager->ItemBucket.LongCount is < 0 or > SpecialCurrencyPolicy.MaxEntries',
             'manager->ContentItemBucket.LongCount is < 0 or > SpecialCurrencyPolicy.MaxEntries', 'in manager->SpecialItemBucket)', 'in manager->ItemBucket)', 'in manager->ContentItemBucket)')]
    need(-1 not in order and order == sorted(order), 'C3 gate, null, counts, then entries')
    need(local.count('.Count >= SpecialCurrencyPolicy.MaxEntries) return SpecialCurrencyPolicy.Unread(currencies, "count");') == 3, 'C3 no walk goes past the limit')
    need(all(local.count(f'if (manager->{b}.LongCount > 0) foreach (ref readonly var pair in manager->{b}) {{') == 1 for b in ('SpecialItemBucket', 'ItemBucket', 'ContentItemBucket'))
         and local.count('foreach (ref') == 3, 'C3 an empty list is not walked')
    need('internal static bool SupportsRuntime(string? game) => GcMissionsCompatibility.SupportsRuntime(game);' in local, 'C3 the GC missions exact runtimes')
    need('[[.. scrips], [.. others]], [.. area],' in local and policy.count('area.') == 2 and '[.. area.Where(entry => entry.Count > 0).Select(entry => entry.ItemId)]);' in policy
         and not re.search(r'foreach \(var \w+ in area\)', policy), 'C4 the area list is only counted')
    need('id => items.GetRowOrDefault(id)?.ItemUICategory.RowId == CurrencyCategory);' in local and 'CurrencyCategory = 100;' in local, 'C4 only items of the Currency category')
    need(s['plugin'].count(SETTLED) == 1 and -1 < s['plugin'].find(SETTLED) < s['plugin'].find(WAIT) < s['plugin'].find('DirectGameSnapshotCollector.Collect(') and 'state.InventoryContainerReadTimes, loginSettled).ToArray();' in s['plugin']
         and s['collector'].count('bool loginSettled = false)') == 1, 'C6 the quiet time is asked before the read and passed on')
    need(s['plugin'].count(WAIT) == 1 and in_block(s['plugin'], WAIT), 'C6 an automatic sync leaves the currencies out during the login')
    need(s['plugin'].count(AFTER) == 1 and in_block(s['plugin'], AFTER) and s['plugin'].count('eventSends.InWorld(') == 1
         and s['sends'].count(IN_WORLD) == 1, 'C6 the quiet time ends with automatic sync off as well, and the currencies follow it')
    need(s['plugin'].count(MARK) == 1 and in_block(s['plugin'], MARK) and s['plugin'].find(WAIT) < s['plugin'].find(MARK) < s['plugin'].find('DirectGameSnapshotCollector.Collect(')
         and s['plugin'].count('eventSends.LeftOut(') == 1, 'C9 a Sync now without the scrips is remembered')
    need(s['plugin'].count(FOLLOW) == 1 and in_block(s['plugin'], FOLLOW) and s['plugin'].count('eventSends.DueLeftOut(') == 1
         and AFTER in s['plugin'], 'C9 the scrips follow it with automatic sync off')
    send = s['plugin'][s['plugin'].index('foreach (var snapshot in preparedSnapshots) {'):]
    need(-1 < send.find(UNCHANGED) < send.find('SnapshotRequest(') and s['plugin'].count(AUTOMATIC) == 1
         and s['plugin'].count('state.LastPayloadHashes[snapshot.ResourceType] = snapshot.PayloadHash;') == 1, 'C8 unchanged amounts are not uploaded')
    need('SpecialCurrencyLocal.Read(dataManager, currencies, !eventSends.Quiet(SiteClock.UtcNow));' in check, 'C6 the chat check waits as well')
    need(not re.search(r'JournalAdd|RecordDiagnostic|GameSnapshot|SyncAsync|log\.|http', check), 'C5 the chat check only prints')
    need('SpecialCurrency' not in s['sets'] and "'SpecialCurrencyLocal.cs'" in s['outside'], 'C7 outside the fingerprint sets, and listed as such')
    need('tests/GillionsGameSync.SpecialCurrencyTests/GillionsGameSync.SpecialCurrencyTests.csproj' in s['verify']
         and 'tests/special-currency-contract-test.py' in s['verify'], 'C7 verify.ps1 runs both checks')
    return found


assert not problems(sources), problems(sources)

FAULTS = [
    ('reader missing from Stable', 'local', '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD', '#if GILLIONS_TEST_BUILD', 'C1'),
    ('rules missing from Stable', 'policy', '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD ||', '#if GILLIONS_TEST_BUILD ||', 'C1'),
    ('upload missing from Stable', 'collector', UPLOAD, UPLOAD.replace(' || GILLIONS_PUBLIC_BUILD', '', 1), 'C1'),
    ('the login is ignored in Stable', 'plugin', '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        // Forgejo #1847, #1884: the scrips', '#if GILLIONS_TEST_BUILD\n        // Forgejo #1847, #1884: the scrips', 'C6'),
    ('nothing follows in Stable', 'plugin', '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD\n        // Forgejo #1847, #1884: the login', '#if GILLIONS_TEST_BUILD\n        // Forgejo #1847, #1884: the login', 'C6'),
    ('chat check in Stable', 'check', '#if GILLIONS_TEST_BUILD', '#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD', 'C1'),
    ('command outside the Testing block', 'plugin', '        ' + COMMAND + '\n#endif\n', '#endif\n        ' + COMMAND + '\n', 'C1'),
    ('state missing from the upload', 'collector', ', specialCurrencies = special.State', '', 'C4'),
    ('the upload without the reader changed', 'collector', '#else\n            else yield return new GameSnapshot("currencies", new { character = identity, items = currencies });',
     '#else\n            else yield return new GameSnapshot("currencies", new { character = identity, items = currencies, specialCurrencies = "not_read" });', 'C1'),
    ('a game function is called', 'local', 'pair.Item2.Count, pair.Item2.MaxCount, false', 'manager->GetItemCount(pair.Item1), pair.Item2.MaxCount, false', 'C2'),
    ('no runtime gate', 'local', ' || !SpecialCurrencyCompatibility.SupportsRuntime(game.Version)', '', 'C3'),
    ('other runtimes', 'local', '=> GcMissionsCompatibility.SupportsRuntime(game);', '=> game is not null;', 'C3'),
    ('the login is ignored', 'plugin', 'state.InventoryContainerReadTimes, loginSettled).ToArray();', 'state.InventoryContainerReadTimes, true).ToArray();', 'C6'),
    ('settled by default', 'collector', 'bool loginSettled = false)', 'bool loginSettled = true)', 'C6'),
    ('read during the login', 'local', '        if (!settled) return SpecialCurrencyPolicy.Unread(currencies, "login");\n', '', 'C3'),
    ('currencies sent without scrips during the login', 'plugin', WAIT, '', 'C6'),
    ('Sync now leaves the currencies out', 'plugin', 'if (background && !loginSettled && scopes', 'if (!loginSettled && scopes', 'C6'),
    ('no send after the login', 'plugin', 'eventSends.InWorld(now, "currencies");', 'eventSends.InWorld(now);', 'C6'),
    ('automatic sync off never settles', 'plugin', '        eventSends.InWorld(now, "currencies");\n', '', 'C6'),
    ('the wait starts after the return', 'plugin', AFTER, '#endif\n        if (!configuration.AutomaticSync) return;\n        eventSends.InWorld(now, "currencies");\n', 'C6'),
    ('Sync now is not remembered', 'plugin', MARK, '', 'C9'),
    ('an automatic sync is remembered as well', 'plugin', 'if (!background && !loginSettled && scopes', 'if (!loginSettled && scopes', 'C9'),
    ('a Sync now with the scrips is remembered', 'plugin', 'if (!background && !loginSettled && scopes', 'if (!background && scopes', 'C9'),
    ('nothing follows', 'plugin', FOLLOW, '', 'C9'),
    ('it follows after the return', 'plugin', FOLLOW + '#endif\n        if (!configuration.AutomaticSync) return;\n', '#endif\n        if (!configuration.AutomaticSync) return;\n' + FOLLOW, 'C9'),
    ('a second way with automatic sync on', 'plugin', 'if (!configuration.AutomaticSync && !syncInFlight', 'if (!syncInFlight', 'C9'),
    ('it asks as automatic sync, which is off', 'plugin', '([leftOut], SyncRequestMode.Manual)', '([leftOut])', 'C9'),
    ('it starts during another sync', 'plugin', '!configuration.AutomaticSync && !syncInFlight && ', '!configuration.AutomaticSync && ', 'C9'),
    ('it starts in a loading screen', 'plugin', ' && !betweenAreas && !characterRefusals', ' && !characterRefusals', 'C9'),
    ('a refusal is not waited for', 'plugin', ' && !characterRefusals.Waiting(now) && eventSends.DueLeftOut', ' && eventSends.DueLeftOut', 'C9'),
    ('InWorld starts nothing', 'sends', IN_WORLD, IN_WORLD.replace('        Arm(now);\n', ''), 'C6'),
    ('a send after the quiet time as well, on every frame', 'sends', 'after is not null && Quiet(now) && ', 'after is not null && ', 'C6'),
    ('unchanged amounts are sent', 'plugin', UNCHANGED, '', 'C8'),
    ('unchanged amounts are sent by automatic sync', 'plugin', AUTOMATIC, AUTOMATIC.replace('force: false', 'force: true'), 'C8'),
    ('an empty list is walked', 'local', 'if (manager->ItemBucket.LongCount > 0) foreach', 'foreach', 'C3'),
    ('a count unchecked', 'local', '                || manager->ItemBucket.LongCount is < 0 or > SpecialCurrencyPolicy.MaxEntries\n', '', 'C3'),
    ('an endless walk', 'local', '                if (others.Count >= SpecialCurrencyPolicy.MaxEntries) return SpecialCurrencyPolicy.Unread(currencies, "count");\n', '', 'C3'),
    ('area currencies sent', 'local', '[[.. scrips], [.. others]], [.. area],', '[[.. scrips], [.. others], [.. area]], [.. area],', 'C4'),
    ('any category', 'local', 'items.GetRowOrDefault(id)?.ItemUICategory.RowId == CurrencyCategory', 'items.GetRowOrDefault(id) is not null', 'C4'),
    ('the chat check logs', 'check', 'var zero = read.ZeroIds.ToHashSet();', 'var zero = read.ZeroIds.ToHashSet(); RecordDiagnostic("x");', 'C5'),
]
for name, key, old, new, expected in FAULTS:
    assert sources[key].count(old) >= 1, 'fault no longer applies: ' + name
    hits = problems({**sources, key: sources[key].replace(old, new, 1)})
    assert any(hit.startswith(expected) or expected in hit.split() for hit in hits), 'fault not caught for its own reason: ' + name + ' ' + str(hits)
print(f'Special currency source PASS: both builds, read-only, exact-runtime gate, counts before entries, one list with its state, area list never sent; {len(FAULTS)} faults caught.')
