"""Portrait never-shrink wiring in the Testing build (PP 12-22; R1's nit on #121: the Plugin.cs wiring had no test).
Source only: no network, game state or build. PortraitShrinkGuardTests covers the guard itself; this covers where Plugin.cs
calls it:
  - CollectScopes runs the guard on every read, after the collector and before the snapshots go anywhere; the payload is
    serialized later (PrepareSnapshot), so a list the guard removes is never sent;
  - "every list loaded" counts only Collections lists left out by this read, and the guard's own names join the withheld
    list that the not-ready diagnostic and the section status are built from;
  - the shorter-list log line, compared whole, names the key and the rule, never an id;
  - nothing but the commit writes the kept lists (R1 W5);
  - the kept lists change only after Gillions accepted a send (a valid receipt, in the commit), from the bytes sent;
  - a new session clears the shorter-list candidates; the kept lists persist with the character;
  - all of it is in the Testing build only.
Every check has a mutant below that must make it fail.
"""
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'SyncOwnership.cs')
TEST = '#if GILLIONS_TEST_BUILD'
LOG = ('log.Information("Gillions Game Sync: Collections {Key} read shorter than the list Gillions has, {Reads} times at least {Minutes} '
       'minutes apart; sending the shorter list.",\n                    key, PortraitShrinkGuard.AcceptReads, PortraitShrinkGuard.AcceptSpacing.TotalMinutes')
# Any write to the kept lists: "PortraitKeptLists =" or "??=", never "==" (R1 W5 on a777c322).
KEPT_WRITE = re.compile(r'\bPortraitKeptLists\s*(?:\?\?)?=(?!=)')


def between(text, start, end):
    """The text from start to the first end after it; '' if start is missing (a check then fails, it never raises)."""
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return text[at:stop if stop >= 0 else len(text)]


def testing_only(text, needle):
    """needle occurs once, inside an '#if GILLIONS_TEST_BUILD' block that has no #else before it."""
    if text.count(needle) != 1:
        return False
    at = text.index(needle)
    opening = max(text.rfind('\n#if ', 0, at), text.rfind('\n#endif', 0, at), text.rfind('\n#else', 0, at))
    return opening >= 0 and text.startswith('\n' + TEST + '\n', opening) and text.find('\n#endif', at) >= 0


def ordered(text, *needles):
    """Each needle occurs exactly once, in this order."""
    if any(text.count(n) != 1 for n in needles):
        return False
    places = [text.index(n) for n in needles]
    return places == sorted(places)


def check(files):
    """Returns the names of the failed checks."""
    plugin, owned = files['Plugin.cs'], files['SyncOwnership.cs']
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    collect = between(plugin, 'private GameSnapshot[] CollectScopes(', '\n    }\n')
    need(ordered(collect, 'var withheldBefore = withheld.Count;', 'DirectGameSnapshotCollector.Collect(',
                 'GuardPortraitLists(state, snapshots, withheld, withheldBefore);', 'return snapshots;'),
         'C1 CollectScopes runs the guard after the collector, with the count of entries before this read')
    need(testing_only(plugin, '        GuardPortraitLists(state, snapshots, withheld, withheldBefore);'), 'C2 the guard call is Testing only')

    guard = between(plugin, 'private void GuardPortraitLists(', '\n    }\n')
    need(testing_only(plugin, 'private void GuardPortraitLists('), 'G1 GuardPortraitLists is Testing only')
    need('if (snapshot.ResourceType != CollectibleSnapshotPolicy.Resource || snapshot.Payload is not Dictionary<string, object> payload) continue;' in guard,
         'G2 only the Collections payload is guarded')
    # PC review 12-24 finding 5: titles waiting for their window don't count against it (PortraitShrinkGuard.EveryListLoaded, tested in PcReview123Tests).
    need('var allLoaded = PortraitShrinkGuard.EveryListLoaded(withheld.Skip(withheldBefore));' in guard,
         'G3 every list loaded means no Collections list was left out by this read')
    need('PortraitShrinkGuard.Apply(payload, state.PortraitKeptLists, state.CharacterContentId, GameBuildVersion ?? "", allLoaded,\n                DateTime.UtcNow, portraitShrinkSession);' in guard,
         'G4 Apply gets the kept lists, the character, the game version, every-list-loaded, the time and the session')
    need(ordered(guard, 'var result = PortraitShrinkGuard.Apply(', 'withheld.AddRange(result.Withheld);', 'foreach (var key in result.AcceptedShorter)')
         and len(re.findall(r'\bresult\s*=(?!=)', guard)) == 1, 'G5 the lists the guard left out, from its own result, join the withheld list')
    need(between(guard, 'log.Information(', ');') == LOG and guard.count('log.') == 1,
         'G6 the log line, whole, names the key and the rule, never an id')

    sync = between(plugin, 'private async Task SyncAutomaticallyAsync(', '\n    private GameSnapshot[] CollectScopes(')
    need(ordered(sync, 'var result = CollectScopes(CurrentState, [scope], background, withheld, budget);',
                 'snapshots.Select(snapshot => PrepareSnapshot(snapshot, captured.RecordDiagnostics))'),
         'S1 snapshots are prepared after collection')
    prepare = between(plugin, 'private PreparedSnapshot PrepareSnapshot(GameSnapshot snapshot, bool recordDiagnostics) {', '\n    }\n')
    need('var payloadUtf8 = JsonSerializer.SerializeToUtf8Bytes(snapshot.Payload);' in prepare, 'S2 the payload is serialized when prepared, after the guard')
    need(ordered(sync, 'var result = CollectScopes(CurrentState, [scope], background, withheld, budget);', 'var notReady = WithheldResources(withheld);',
                 'sectionReport = RecordSectionStatuses(laterScopes, sent, withheld, parks, background, notDue, readMilliseconds);'),
         'S3 the not-ready diagnostic and the section status read the withheld list after collection')
    accept = 'state.PortraitKeptLists = PortraitShrinkGuard.AfterAccepted(state.PortraitKeptLists, acceptedVersion, snapshot.PayloadUtf8);'
    need(ordered(sync, 'SnapshotRequest("/api/game-sync/sync", captured.Permit, snapshot.ResourceType, nonce, snapshot.PayloadUtf8);',
                 'throw new InvalidOperationException("Invalid sync receipt.");',
                 'failureStage = "snapshot_commit";\n                await CommitAsync(captured.Permit, state => {',
                 'state.LastPayloadHashes[snapshot.ResourceType] = snapshot.PayloadHash;', accept,
                 'state.LastSyncUtc = DateTime.UtcNow;\n                    AfterAcknowledgedDrain(retired);'),
         'A1 the kept lists change only in the commit after a valid receipt, from the bytes sent')
    need('if (snapshot.ResourceType == CollectibleSnapshotPolicy.Resource && GameBuildVersion is { Length: > 0 } acceptedVersion)\n                        ' + accept in sync,
         'A2 only an accepted Collections send with a known game version sets the kept lists')
    need(testing_only(plugin, accept), 'A3 the kept lists are set in the Testing build only')
    need(len(KEPT_WRITE.findall(plugin)) == 1 and not KEPT_WRITE.search(files.get('others', '')),
         'A4 nothing else writes the kept lists (one write in Plugin.cs, none in the other source files)')

    reset = between(plugin, 'private void ResetSessionContext()', '\n    }\n')
    need('portraitShrinkSession.Reset();' in reset and testing_only(plugin, '        portraitShrinkSession.Reset();'), 'R1 a new session clears the candidates (Testing only)')
    need(testing_only(plugin, 'private readonly PortraitShrinkSession portraitShrinkSession = new();'), 'R2 the session field is Testing only')
    need(testing_only(owned, 'public PortraitKeptLists? PortraitKeptLists { get; set; }'), 'R3 the kept lists persist with the character (Testing only)')
    return failed


def main():
    files = {name: next((ROOT / 'src').rglob(name), ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
    files['others'] = '\n'.join(path.read_text(encoding='utf-8').replace('\r\n', '\n')
                                 for path in sorted((ROOT / 'src').rglob('*.cs')) if path.name not in NAMES)
    failed = check(files)
    if failed:
        raise SystemExit('Portrait never-shrink wiring FAILED: ' + '; '.join(failed))
    call = '        GuardPortraitLists(state, snapshots, withheld, withheldBefore);\n'
    accept = '                        state.PortraitKeptLists = PortraitShrinkGuard.AfterAccepted(state.PortraitKeptLists, acceptedVersion, snapshot.PayloadUtf8);\n'
    # label: (file, old, new, the check that must fail), or (file, [(old, new), ...], the check) for a move
    mutants = {
        'guard not called': ('Plugin.cs', call, '', 'C1'),
        'guard counts from after the read': ('Plugin.cs', '        var withheldBefore = withheld.Count;\n        var snapshots = DirectGameSnapshotCollector.Collect(',
                                             '        var snapshots = DirectGameSnapshotCollector.Collect(', 'C1'),
        'guard call in every build': ('Plugin.cs', '#if GILLIONS_TEST_BUILD\n' + call + '#endif\n', '#if GILLIONS_TEST_BUILD\n#endif\n' + call, 'C2'),
        'guard in every build': ('Plugin.cs', '#if GILLIONS_TEST_BUILD\n    // Portrait lists never shrink (PP 12-22): a portrait list lacking',
                                 '#if GILLIONS_TEST_BUILD || true\n    // Portrait lists never shrink (PP 12-22): a portrait list lacking', 'G1'),
        'every resource guarded': ('Plugin.cs', 'if (snapshot.ResourceType != CollectibleSnapshotPolicy.Resource || snapshot.Payload is not',
                                   'if (snapshot.Payload is not', 'G2'),
        'always every list loaded': ('Plugin.cs', 'var allLoaded = PortraitShrinkGuard.EveryListLoaded(', 'var allLoaded = true || PortraitShrinkGuard.EveryListLoaded(', 'G3'),
        'earlier reads count': ('Plugin.cs', 'EveryListLoaded(withheld.Skip(withheldBefore));', 'EveryListLoaded(withheld);', 'G3'),
        'no game version': ('Plugin.cs', 'state.CharacterContentId, GameBuildVersion ?? "", allLoaded,', 'state.CharacterContentId, "", allLoaded,', 'G4'),
        'a new session every read': ('Plugin.cs', '                DateTime.UtcNow, portraitShrinkSession);', '                DateTime.UtcNow, new PortraitShrinkSession());', 'G4'),
        'left-out lists not named': ('Plugin.cs', '            withheld.AddRange(result.Withheld);\n', '', 'G5'),
        'result thrown away': ('Plugin.cs', '            var result = PortraitShrinkGuard.Apply(',
                               '            var result = new PortraitShrinkResult([], []); _ = PortraitShrinkGuard.Apply(', 'G5'),
        'result replaced after Apply': ('Plugin.cs', '            withheld.AddRange(result.Withheld);\n',
                                        '            result = new PortraitShrinkResult([], []);\n            withheld.AddRange(result.Withheld);\n', 'G5'),
        'ids ahead of the key': ('Plugin.cs', 'Collections {Key} read shorter', 'Collections {Ids} {Key} read shorter', 'G6'),
        'ids in the log': ('Plugin.cs', 'key, PortraitShrinkGuard.AcceptReads, PortraitShrinkGuard.AcceptSpacing.TotalMinutes);',
                           'key, PortraitShrinkGuard.AcceptReads, PortraitShrinkGuard.AcceptSpacing.TotalMinutes, payload[key]);', 'G6'),
        'prepared without the guarded snapshots': ('Plugin.cs', 'snapshots.Select(snapshot => PrepareSnapshot(snapshot, captured.RecordDiagnostics))',
                                                   'captured.Snapshots.Select(snapshot => PrepareSnapshot(snapshot, false))', 'S1'),
        'serialized before the guard': ('Plugin.cs', 'var payloadUtf8 = JsonSerializer.SerializeToUtf8Bytes(snapshot.Payload);',
                                        'var payloadUtf8 = snapshot.SerializedAtCollection;', 'S2'),
        'status from a copy': ('Plugin.cs', 'sectionReport = RecordSectionStatuses(laterScopes, sent, withheld, parks, background, notDue, readMilliseconds);',
                               'sectionReport = RecordSectionStatuses(laterScopes, sent, withheldAtStart, parks, background, notDue, readMilliseconds);', 'S3'),
        'kept before the receipt is checked': ('Plugin.cs', [(accept, ''), ('                failureStage = "snapshot_commit";\n',
                                                         '                failureStage = "snapshot_commit";\n' + accept)], 'A1'),
        'kept from the payload object': ('Plugin.cs', 'AfterAccepted(state.PortraitKeptLists, acceptedVersion, snapshot.PayloadUtf8);',
                                         'AfterAccepted(state.PortraitKeptLists, acceptedVersion, JsonSerializer.SerializeToUtf8Bytes(payload));', 'A1'),
        'kept lists set outside the commit': ('Plugin.cs', '            withheld.AddRange(result.Withheld);\n',
                                              '            withheld.AddRange(result.Withheld);\n            state.PortraitKeptLists = null;\n', 'A4'),
        'kept lists reset elsewhere': ('Plugin.cs', '        portraitShrinkSession.Reset();\n',
                                       '        portraitShrinkSession.Reset();\n        CurrentState.PortraitKeptLists ??= null;\n', 'A4'),
        'kept lists written in another file': ('others', '    internal static readonly string[] Keys = ["portraitBackgrounds"',
                                               '    internal static void Clear(OwnedCharacterState state) => state.PortraitKeptLists = null;\n'
                                               '    internal static readonly string[] Keys = ["portraitBackgrounds"', 'A4'),
        'any resource kept': ('Plugin.cs', 'if (snapshot.ResourceType == CollectibleSnapshotPolicy.Resource && GameBuildVersion is { Length: > 0 } acceptedVersion)',
                              'if (GameBuildVersion is { Length: > 0 } acceptedVersion)', 'A2'),
        'kept in every build': ('Plugin.cs', '#if GILLIONS_TEST_BUILD\n                    // Portrait lists never shrink (PP 12-22): what Gillions accepted',
                                '#if GILLIONS_TEST_BUILD\n#else\n                    // Portrait lists never shrink (PP 12-22): what Gillions accepted', 'A3'),
        'candidates kept across sessions': ('Plugin.cs', '        portraitShrinkSession.Reset();\n', '', 'R1'),
        'session field in every build': ('Plugin.cs', '#if GILLIONS_TEST_BUILD\n    // Portrait lists never shrink (PP 12-22): the shorter lists seen this session',
                                         '#if !GILLIONS_STABLE\n    // Portrait lists never shrink (PP 12-22): the shorter lists seen this session', 'R2'),
        'kept lists not persisted': ('SyncOwnership.cs', 'public PortraitKeptLists? PortraitKeptLists { get; set; }',
                                     'public PortraitKeptLists? PortraitKeptLists { get; private set; }', 'R3'),
    }
    for label, (name, *edit, expect) in mutants.items():
        text = files[name]
        for old, new in (edit[0] if isinstance(edit[0], list) else [edit]):
            if text.count(old) != 1:
                raise SystemExit(f'Portrait never-shrink wiring: mutant "{label}" does not apply (its text is not in {name} exactly once)')
            text = text.replace(old, new)
        hit = check(dict(files, **{name: text}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Portrait never-shrink wiring: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Portrait never-shrink wiring PASS: 18 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
