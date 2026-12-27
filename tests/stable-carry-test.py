"""Every fix of the last Stable is still in this source, by contents (PP 12-24, Forgejo #1615 item 14).

  python -I -B tests/stable-carry-test.py            check this source against every data/stable-carry/*.json
  python -I -B tests/stable-carry-test.py --self-test the same, then firing cases on a scratch copy of the pinned files

Each data/stable-carry/<tag>.json (scripts/make-stable-carry.py) lists every line that Stable added outside its release files.
A line counts as present when its file holds it exactly, as a whole line (a CRLF checkout counts the same as LF). Each license
file it names must be a non-empty file. A source that lacks any of them fails: scripts/package.ps1 runs this before every
Stable package, and verify.ps1 runs it with its self-test. A change that replaces a pinned line on purpose also changes the list
(a waiver with its reason), in the same reviewed commit.
"""
import json
import os
import pathlib
import shutil
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent


def lines_of(path):
    return set(path.read_bytes().decode('utf-8').replace('\r\n', '\n').split('\n'))


def check(root):
    """Problems of the source at root, one string each; empty when it carries every pinned line and license file."""
    problems, lists = [], sorted((root / 'data' / 'stable-carry').glob('*.json'))
    if not lists:
        return ['no data/stable-carry/*.json']
    for carry in lists:
        doc = json.loads(carry.read_text(encoding='utf-8'))
        for name in doc['licenseFiles']:
            f = root / name
            if not f.is_file() or f.stat().st_size == 0:
                problems.append(f"{doc['release']}: license file {name} missing or empty")
        for rel, wanted in doc['files'].items():
            f = root / rel
            if not f.is_file():
                problems.append(f"{doc['release']}: {rel} missing ({len(wanted)} pinned lines)")
                continue
            have = lines_of(f)
            missing = [line for line in wanted if line not in have]
            if missing:
                problems.append(f"{doc['release']}: {rel} lacks {len(missing)} of {len(wanted)} pinned lines, first: {missing[0][:120]!r}")
    return problems


def report(root):
    problems = check(root)
    for p in problems:
        print('FAIL ' + p)
    return problems


def self_test():
    """Firing cases on a scratch copy: each change must make check() fail on its own file, and the control must pass."""
    docs = [json.loads(p.read_text(encoding='utf-8')) for p in sorted((ROOT / 'data' / 'stable-carry').glob('*.json'))]
    doc = docs[0]
    rel = next(r for r, w in doc['files'].items() if r.endswith('.cs'))
    line = doc['files'][rel][0]
    results = []
    with tempfile.TemporaryDirectory(prefix='stable-carry-') as tmp:
        def copy():
            base = pathlib.Path(tempfile.mkdtemp(dir=tmp))
            shutil.copytree(ROOT / 'data' / 'stable-carry', base / 'data' / 'stable-carry')
            for d in docs:
                for name in list(d['files']) + d['licenseFiles']:
                    src = ROOT / name
                    if src.is_file() and not (base / name).exists():
                        (base / name).parent.mkdir(parents=True, exist_ok=True)
                        shutil.copy2(src, base / name)
            return base
        def case(name, change, want):
            base = copy()
            change(base)
            got = check(base)
            ok = (not got) if want is None else any(want in p for p in got)
            results.append(ok)
            print(('PASS ' if ok else 'FAIL ') + f'self-test {name}: {got[:1] or "no problem"}')
        case('control: the pinned files as they are', lambda b: None, None)
        case('control: a CRLF checkout of a pinned file', lambda b: (b / rel).write_bytes((b / rel).read_bytes().replace(b'\r\n', b'\n').replace(b'\n', b'\r\n')), None)
        def drop(b):
            text = (b / rel).read_bytes().decode('utf-8').replace('\r\n', '\n').split('\n')
            (b / rel).write_bytes('\n'.join(t for t in text if t != line).encode('utf-8'))
        case('one pinned line removed', drop, f'{rel} lacks 1 of')
        case('a pinned line changed by one character', lambda b: (b / rel).write_bytes((b / rel).read_bytes().replace(line.encode('utf-8'), (line + ' ').encode('utf-8'), 1)), f'{rel} lacks 1 of')
        case('a pinned file removed', lambda b: (b / rel).unlink(), f'{rel} missing')
        case('THIRD-PARTY-NOTICES.txt removed', lambda b: (b / 'THIRD-PARTY-NOTICES.txt').unlink(), 'license file THIRD-PARTY-NOTICES.txt missing')
        case('HUNT-POINTS-WIKI-LICENSE.txt emptied', lambda b: (b / 'HUNT-POINTS-WIKI-LICENSE.txt').write_bytes(b''), 'license file HUNT-POINTS-WIKI-LICENSE.txt missing or empty')
        for later in docs[1:]:
            path, wanted = next((r, w) for r, w in later['files'].items() if r.endswith('.cs'))
            def drop_later(b):
                text = (b / path).read_bytes().decode('utf-8').replace('\r\n', '\n').split('\n')
                (b / path).write_bytes('\n'.join(t for t in text if t != wanted[0]).encode('utf-8'))
            case(f"one line of {later['release']} removed", drop_later, f"{later['release']}: {path} lacks 1 of")
        case('no carry list', lambda b: shutil.rmtree(b / 'data' / 'stable-carry'), 'no data/stable-carry')
    return all(results), len(results)


def main():
    problems = report(ROOT)
    total = sum(len(json.loads(p.read_text(encoding='utf-8'))['files']) for p in (ROOT / 'data' / 'stable-carry').glob('*.json'))
    ok = not problems
    print(f"stable carry: {'OK' if ok else 'FAIL'}, {total} pinned files checked")
    if '--self-test' in sys.argv[1:]:
        passed, n = self_test()
        print(f"stable carry self-test: {'OK' if passed else 'FAIL'}, {n} cases")
        ok = ok and passed
    sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
