"""Write data/stable-carry/<tag>.json: every line a Stable release added outside its release files.

  python -I -B scripts/make-stable-carry.py <tag> <base commit> <release head> <output>

Forgejo #1615 item 14: Stable 1.0.31.25 carried fixes that `main` did not have yet. Until a Testing version that has
them is on `main`, a Stable cut from this source must not lose them, and git history cannot prove it: after the landing, git
counts the release commits as already on `main`. So this pins contents. tests/stable-carry-test.py checks that every pinned line
is in its file. The list is made once per Stable from `git diff <base> <release head>`, in the release's own repository.

A Stable cut from `main` itself, as 1.0.31.27, needs no list of its own: its source is `main`, so nothing it adds can be missing there.

RELEASE_FILES are the release's own files (version, feed, checksum, notes, history, version checks), which every source has in
its own form. WAIVED lines are left out with the reason: those starting with a prefix (or one of several), or (commit:<sha>) exactly the lines that
one commit added to that file; RENAMED maps a release path to where this source keeps it.
"""
import json
import pathlib
import subprocess
import sys

RELEASE_FILES = {
    'data/GillionsGameSync.json', 'docs/CHANGELOG.md', 'docs/release-and-setup-history.md',
    'tests/public-candidate-contract-test.py', 'tests/stable-readiness-contract-test.ps1',
}
RELEASE_PREFIXES = ('data/releases/', 'docs/releases/')
# For each Stable, why lines of a file are not pinned.
WAIVED = {
    'v1.0.31.25': {
        'GillionsGameSync.csproj': ('<Version>', 'each channel keeps its own version number'),
        # The PC's review of f1faae27 (c): only the lines 9c3d60d added, not the whole file (the wiki file tests S1, S3, W1 are pinned).
        'tests/GillionsGameSync.HuntRouteTests/Program.cs': ('commit:9c3d60d', "9c3d60d's clock-proof route cases; Testing has the same fix in its "
                                                             'own form (77b29fd, #122: an ample planner budget, the shipped 50 ms in its own case)'),
        'tests/hunt-sighting-mutation-test.py': ('TOLERATED = ', "9c3d60d's empty tolerance list; Testing's copy tolerates nothing (no such list)"),
    },
    'v1.0.31.26': {
        'GillionsGameSync.csproj': ('<Version>', 'each channel keeps its own version number'),
        'docs/native-compatibility.md': (('Appearance, Desynthesis and Beastmaster); Dashboard stays September-only.', 'three December tuples and no mix of them.'),
                                         'the same sentence, longer: it now says who else uses GcMissionsCompatibility'),
    },
}
RENAMED = {'tests/hunt-sighting-mutation-test.py': 'tests/hunt-cheapest-first-mutation-test.py'}


ROOT = pathlib.Path(__file__).resolve().parent.parent


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, check=True).stdout.decode('utf-8')


def place(path):
    """Where this source keeps a release file. A release from before the move to src/ has its sources at the top."""
    found = [] if '/' in path else sorted((ROOT / 'src').glob('*/' + path))
    return found[0].relative_to(ROOT).as_posix() if len(found) == 1 else path


def main():
    if len(sys.argv) != 5:
        raise SystemExit('usage: make-stable-carry.py <tag> <base> <release head> <output>')
    tag, base, head, output = sys.argv[1:]
    files, waived = {}, {}
    for row in git('diff', '--name-status', '-M', base, head).splitlines():
        # A file that moved but kept its name is compared with its old place, so only its new lines count as added.
        was, path = row.split('\t')[1], row.split('\t')[-1]
        was = was if was.rsplit('/', 1)[-1] == path.rsplit('/', 1)[-1] else path
        if path in RELEASE_FILES or path.startswith(RELEASE_PREFIXES):
            continue
        added = []
        for line in git('diff', '-U0', '-M', base, head, '--', was, path).splitlines():
            if line.startswith('+') and not line.startswith('+++'):
                text = line[1:]
                if text.strip() and text not in added:
                    added.append(text)
        rule = WAIVED.get(tag, {}).get(path)
        if rule:
            prefix, reason = rule
            if isinstance(prefix, str) and prefix.startswith('commit:'):
                own = {line[1:] for line in git('show', '--format=', '-U0', prefix[len('commit:'):], '--', path).splitlines()
                       if line.startswith('+') and not line.startswith('+++')}
                skip = [t for t in added if t in own]
            else:
                skip = [t for t in added if t.strip().startswith(prefix)]
            if not skip:
                raise SystemExit(f'STOP waiver for {path} matches no added line')
            waived[path] = {'reason': reason, 'lines': len(skip)}
            added = [t for t in added if t not in skip]
        if added:
            files[place(RENAMED.get(path, path))] = added
    document = {
        'release': tag, 'base': git('rev-parse', base).strip(), 'releaseHead': git('rev-parse', head).strip(),
        'meaning': 'Every line this Stable added outside its release files. tests/stable-carry-test.py fails a source that lacks one.',
        'licenseFiles': ['THIRD-PARTY-NOTICES.txt', 'HUNT-POINTS-WIKI-LICENSE.txt'],
        'files': files, 'waived': waived,
    }
    with open(output, 'w', encoding='utf-8', newline='\n') as out:
        json.dump(document, out, ensure_ascii=True, indent=1)
        out.write('\n')
    print(f'{tag}: {sum(len(v) for v in files.values())} lines in {len(files)} files; waived {len(waived)} files')


if __name__ == '__main__':
    main()
