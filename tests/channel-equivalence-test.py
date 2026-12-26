"""Stable 1.0.31.23 (PP 12-12): the Stable build is the Testing build minus Testing's diagnostics and channel identity.

Source-level proof, no build: every plugin source file is run through the C# preprocessor twice, once with Testing's
symbols (GILLIONS_TEST_BUILD) and once with Stable's (GILLIONS_PUBLIC_BUILD). Where the two differ, the lines are the
channel's own and must match tests/channel-equivalence-expected.txt exactly: per file, how many lines only Testing
compiles and how many only Stable compiles, and a SHA-256 of each side's lines. A new difference, or a changed one,
fails until that file is updated after review. Any change to a Testing-only block shows here.

  python -I tests/channel-equivalence-test.py            check
  python -I tests/channel-equivalence-test.py --show     print every differing line, for review
  python -I tests/channel-equivalence-test.py --write    rewrite the expected file (after review only)
  python -I tests/channel-equivalence-test.py --base <commit>
        also prove the Testing build is unchanged from <commit>: same preprocessed text, whole-line comments aside
"""
import difflib
import hashlib
import re
import subprocess
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[1]
expected_path = root / 'tests' / 'channel-equivalence-expected.txt'
TESTING = {'GILLIONS_TEST_BUILD'}
STABLE = {'GILLIONS_PUBLIC_BUILD'}


def evaluate(expr, symbols):
    tokens = re.findall(r'\|\||&&|!|\(|\)|[A-Za-z_][A-Za-z0-9_]*', expr)
    if ''.join(tokens) != re.sub(r'\s+', '', expr):
        raise ValueError(f'unsupported #if expression: {expr}')
    words = []
    for t in tokens:
        if t == '||': words.append('or')
        elif t == '&&': words.append('and')
        elif t == '!': words.append('not')
        elif t in '()': words.append(t)
        elif t == 'true': words.append('True')
        elif t == 'false': words.append('False')
        else: words.append('True' if t in symbols else 'False')
    return bool(eval(' '.join(words), {'__builtins__': {}}))


def preprocess(text, symbols, name):
    """The lines the compiler sees, with directive lines dropped. #region/#pragma/#nullable lines are kept as text."""
    out, stack = [], []  # stack entries: [parent_active, this_branch_active, any_branch_taken]
    active = True
    for line in text.replace('\r\n', '\n').split('\n'):
        s = line.strip()
        # #define/#undef change the symbols this checker assumes per channel; fail closed (R1 nit, 1.0.31.23).
        if re.match(r'#\s*(define|undef)\b', s):
            raise ValueError(f'{name}: #define/#undef is not supported by this check')
        m = re.match(r'#\s*(if|elif|else|endif)\b(.*)', s)
        if m:
            kind, rest = m.group(1), m.group(2).split('//', 1)[0].strip()
            if kind == 'if':
                taken = active and evaluate(rest, symbols)
                stack.append([active, taken, taken]); active = taken
            elif kind == 'elif':
                parent, _, any_taken = stack[-1]
                taken = parent and not any_taken and evaluate(rest, symbols)
                stack[-1][1] = taken; stack[-1][2] = any_taken or taken; active = taken
            elif kind == 'else':
                parent, _, any_taken = stack[-1]
                taken = parent and not any_taken
                stack[-1][1] = taken; stack[-1][2] = True; active = taken
            else:
                parent, _, _ = stack.pop(); active = parent
            continue
        if active:
            out.append(line.rstrip())
    if stack:
        raise ValueError(f'{name}: unbalanced #if')
    return out


def sources():
    # The project compiles src/ and any .cs file at the top.
    return sorted([*root.glob('*.cs'), *(root / 'src').rglob('*.cs')], key=lambda p: p.name)


def channel_diff(text, name):
    t, s = preprocess(text, TESTING, name), preprocess(text, STABLE, name)
    only_t, only_s = [], []
    for tag, i1, i2, j1, j2 in difflib.SequenceMatcher(a=t, b=s, autojunk=False).get_opcodes():
        if tag in ('replace', 'delete'): only_t += t[i1:i2]
        if tag in ('replace', 'insert'): only_s += s[j1:j2]
    return only_t, only_s


def digest(lines):
    return hashlib.sha256('\n'.join(lines).encode('utf-8')).hexdigest()[:16]


def summary():
    rows, detail = [], {}
    for path in sources():
        only_t, only_s = channel_diff(path.read_text(encoding='utf-8-sig'), path.name)
        if only_t or only_s:
            rows.append(f'{path.name} testing-only {len(only_t)} {digest(only_t)} stable-only {len(only_s)} {digest(only_s)}')
            detail[path.name] = (only_t, only_s)
    return rows, detail


def base_check(base):
    """The Testing build's preprocessed source is unchanged from base, apart from whole-line comments."""
    # Pair files by bare name: before the move to src/ they were at the top. tests/ sources are not in the plugin build.
    listed = subprocess.check_output(['git', 'ls-tree', '-r', '--name-only', base], cwd=root, text=True).splitlines()
    before = {name.rsplit('/', 1)[-1]: name for name in listed if name.endswith('.cs') and ('/' not in name or name.startswith('src/'))}
    after = {path.name: path for path in sources()}
    if not before or not after:
        sys.exit(f'No plugin sources found in {base if not before else "this checkout"}: nothing compared.')
    changed, bad = [], []
    for name in sorted(before.keys() | after.keys()):
        old_text = subprocess.check_output(['git', 'show', f'{base}:{before[name]}'], cwd=root).decode('utf-8-sig') if name in before else ''
        new_text = after[name].read_text(encoding='utf-8-sig') if name in after else ''
        if name in before and name in after and old_text.replace('\r\n', '\n') == new_text:
            continue
        changed.append(name)
        strip = lambda lines: [l for l in lines if l.strip() and not l.strip().startswith('//')]
        if strip(preprocess(old_text, TESTING, name)) != strip(preprocess(new_text, TESTING, name)):
            bad.append(name)
    if bad:
        sys.exit('Testing build changed from ' + base + ' in: ' + ', '.join(bad))
    print(f'Testing build unchanged from {base[:12]}: {len(changed)} changed .cs files, the same compiled text for Testing.')


args = sys.argv[1:]
rows, detail = summary()
if '--show' in args:
    for name, (only_t, only_s) in detail.items():
        print(f'== {name}')
        for line in only_t: print('  T| ' + line)
        for line in only_s: print('  S| ' + line)
if '--write' in args:
    expected_path.write_text('\n'.join(rows) + '\n', encoding='utf-8', newline='\n')
    print(f'wrote {expected_path.name}: {len(rows)} files differ by channel')
    sys.exit(0)
if '--base' in args:
    base_check(args[args.index('--base') + 1])
expected = [l for l in expected_path.read_text(encoding='utf-8').splitlines() if l.strip()]
if rows != expected:
    missing = [r for r in expected if r not in rows]
    extra = [r for r in rows if r not in expected]
    sys.exit('Channel difference changed. Not in the reviewed list:\n  ' + '\n  '.join(extra)
             + '\nReviewed but no longer true:\n  ' + '\n  '.join(missing))
print(f'Channel equivalence PASS: Stable compiles the Testing source except {len(rows)} reviewed per-file channel differences '
      '(Testing diagnostics and channel identity).')
