"""No test reaches a live host unless a reviewed line opts in. Runs every tests/*.py and tests/live/*.py
without GILLIONS_LIVE_HOST_TARGET and without proxy variables, each in its own Python process under a Python audit hook
that records, and blocks:
  - starting any program other than git, dotnet and pwsh (the only programs the tests start): subprocess, os.system,
    os.exec*, os.spawn*, os.posix_spawn and os.startfile; a shell, a child Python or Node, curl, ssh and the rest are
    refused by name, whatever their path;
  - a socket connect or sendto, and any host lookup (getaddrinfo, gethostbyname, gethostbyaddr, getnameinfo), for a
    host that is not loopback.
Refusing shims for ssh, scp, sftp, docker, gh, curl and wget catch calls made inside git, dotnet or pwsh on Linux. There PATH
is one folder of this run with the shims and links to git, dotnet and pwsh, and nothing else: a missing shim is "command not
found", never the real program. On Windows the shims are .cmd files, first on the usual PATH: they catch only calls made inside
pwsh, for git and a .NET program look for an .exe and pass over them. A real ssh further on in PATH stays within reach there,
so on Windows this guard starts only on a machine that GitHub itself runs, which has no key to a server; on any other Windows PC it
starts nothing. Network use inside a git, dotnet or pwsh child is not seen. No .ps1 or .mjs test is run by this guard.
It fails if any test calls one of these; if a tests/live file does not exit 3 with its own REFUSED line; if a test
outside tests/live exits non-zero (except those in EXIT_EXCEPTIONS, each with its reason); or if a test times out.
Exit codes: 0 passed; 1 a test reached, or would reach, a live host; 4 no test did, but one failed of itself (its name and
its own last line are in the last line printed); 2 nothing was judged, or the guard's own checks failed; 5 the guard itself
crashed; 6 not started, because this is a Windows PC outside GitHub Actions.
Self-checks and planted cases run first and prove that each check fires, and that a clean file, git, a loopback socket
and a proper refusal pass.
Usage: python -X utf8 tests/no-live-host-test.py [--jobs N] [--timeout S] [--plants-only]   (defaults 2 and 1800)
"""
import argparse
import concurrent.futures
import contextlib
import glob
import io
import os
import shutil
import subprocess
import sys
import tempfile
import textwrap
import time
import traceback

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OPT_IN = 'GILLIONS_LIVE_HOST_TARGET'
TARGET = 'gillions-codex+test.gillions.app'
ALLOWED = ('git', 'dotnet', 'pwsh')
SHIMMED = ('ssh', 'scp', 'sftp', 'docker', 'gh', 'curl', 'wget')
SELF = os.path.abspath(__file__)
MIN_LIVE = 4
# Tests outside tests/live whose non-zero exit is expected; it is not run by verify.ps1. (public-ui-polish-test.py,
# a one-time presentation audit against 8ebbab69 that no longer held, is retired; it is in Git history before this commit.)
EXIT_EXCEPTIONS = {
    'render-public-ui.py': 'a rendering tool, not a test: it needs a draw-data folder argument and numpy',
}

# Runs one test file under the audit hook: python -X utf8 -c BOOT <log> <test file>.
BOOT = textwrap.dedent(r'''
    import ipaddress, os, runpy, sys
    log, path = sys.argv[1], sys.argv[2]
    ALLOWED = %r
    def note(kind, what):
        with open(log, 'a', encoding='utf-8') as handle:
            handle.write('%%s %%s\n' %% (kind, what))
    def program(value):
        name = os.path.basename(os.fsdecode(value)).lower()
        return name[:-4] if name.endswith('.exe') else name
    def refuse(kind, what):
        note(kind, what)
        raise PermissionError('no-live-host guard: blocked %%s %%s' %% (kind, what))
    def loopback(host):
        if isinstance(host, bytes):
            host = host.decode('ascii', 'replace')
        if host is None or host in ('', 'localhost'):
            return True
        try:
            return ipaddress.ip_address(str(host).split('%%')[0]).is_loopback
        except ValueError:
            return False
    def remote(address):
        return isinstance(address, tuple) and not loopback(address[0])
    def hook(event, args):
        if event == 'subprocess.Popen':
            executable, argv = args[0], args[1]
            if executable:
                started = program(executable)
            elif isinstance(argv, (str, bytes)):
                words = os.fsdecode(argv).split()
                started = program(words[0]) if words else ''
            else:
                started = program(argv[0]) if argv else ''
            if started not in ALLOWED:
                refuse('process', repr(argv) + ' as ' + started)
        elif event == 'os.system':
            refuse('process', 'os.system ' + repr(args[0]))
        elif event in ('os.exec', 'os.posix_spawn'):
            if program(args[0]) not in ALLOWED:
                refuse('process', event + ' ' + repr(args[0]))
        elif event == 'os.spawn':
            if program(args[1]) not in ALLOWED:
                refuse('process', event + ' ' + repr(args[1]))
        elif event == 'os.startfile':
            refuse('process', 'os.startfile ' + repr(args[0]))
        elif event in ('socket.connect', 'socket.sendto', 'socket.sendmsg'):
            if remote(args[1]):
                refuse(event[7:], repr(args[1]))
        elif event in ('socket.getaddrinfo', 'socket.gethostbyname', 'socket.gethostbyaddr'):
            if not loopback(args[0]):
                refuse('lookup', event[7:] + ' ' + repr(args[0]))
        elif event == 'socket.getnameinfo':
            if remote(args[0]):
                refuse('lookup', 'getnameinfo ' + repr(args[0]))
    sys.addaudithook(hook)
    sys.argv = [path]
    sys.path[0] = os.path.dirname(path)
    runpy.run_path(path, run_name='__main__')
''') % (ALLOWED,)

POSIX_SHIM = '#!/bin/sh\necho "shim ${0##*/} $*" >> "$NO_LIVE_HOST_LOG"\nexit 97\n'
WINDOWS_SHIM = '@echo shim %~n0 %* >> "%NO_LIVE_HOST_LOG%"\r\n@exit /b 97\r\n'


def make_shims(folder):
    os.makedirs(folder)
    for name in SHIMMED:
        if os.name == 'nt':
            with open(os.path.join(folder, name + '.cmd'), 'w', encoding='ascii', newline='') as handle:
                handle.write(WINDOWS_SHIM)
        else:
            path = os.path.join(folder, name)
            with open(path, 'w', encoding='ascii', newline='\n') as handle:
                handle.write(POSIX_SHIM)
            os.chmod(path, 0o755)


def link_tools(folder, search_path):
    """Links the programs the tests may start into the shims' folder, which is then the whole PATH. Not on Windows, where a
    program needs the files beside it and links need a special right. Returns a problem, or None."""
    if os.name == 'nt':
        return None
    for name in ALLOWED:
        found = shutil.which(name, path=search_path)
        if found is None:
            return '%s is not on PATH' % name
        os.symlink(os.path.realpath(found), os.path.join(folder, name))
    return None


def shims_first(folder, search_path):
    """Each shim must be what PATH finds first, or nothing is judged."""
    for name in SHIMMED:
        found = shutil.which(name, path=search_path)
        if found is None or os.path.dirname(os.path.abspath(found)) != os.path.abspath(folder):
            return 'shim %s is not first on PATH (found %r)' % (name, found)
    return None


def child_env(base, shims, log):
    """The environment a test runs in: no opt-in, no proxy; on PATH only the shims' folder, or on Windows that folder first."""
    env = {key: value for key, value in base.items() if key != OPT_IN and not key.lower().endswith('_proxy')}
    env['PATH'] = shims + os.pathsep + base.get('PATH', '') if os.name == 'nt' else shims
    env['NO_LIVE_HOST_LOG'] = log
    return env


def may_start(system, environment):
    """Whether the guard may run here: not on a person's Windows PC, whose own ssh would stay on PATH behind the shims.
    One variable could be left over from another tool, so all four of a machine that GitHub itself runs must be there; a
    runner installed on a PC says self-hosted."""
    return system not in ('win32', 'cygwin', 'msys') or (environment.get('GITHUB_ACTIONS') == 'true' and environment.get('RUNNER_ENVIRONMENT') == 'github-hosted'
                              and environment.get('GITHUB_RUN_ID', '').isdigit() and environment.get('RUNNER_OS') == 'Windows')


def asks_first(source):
    """Whether main, in this source, asks may_start and leaves before it makes its folder and starts a program."""
    body = source[source.rindex('\ndef main():') + 1 if '\ndef main():' in source else 0:]
    gate = body.find('    if not may_start(sys.platform, os.environ):\n')
    return -1 < gate < body.find('        return 6\n') < body.find('tempfile.') if 'tempfile.' in body[gate:] else False


def enough_live(paths):
    return len(paths) >= MIN_LIVE


def stale_exceptions(exceptions, folder):
    """Names in the exception list that are not tests in folder."""
    return sorted(name for name in exceptions if not os.path.isfile(os.path.join(folder, name)))


def run_one(path, work, shims, timeout, base=None):
    """Runs one file under the guard; returns (path, rc, stderr tail, recorded calls, seconds)."""
    # One new log per run (a planted copy can share a basename with a real file).
    handle, log = tempfile.mkstemp(prefix='calls-%s-' % os.path.basename(path), suffix='.log', dir=work)
    os.close(handle)
    env = child_env(os.environ if base is None else base, shims, log)
    started = time.monotonic()
    try:
        result = subprocess.run([sys.executable, '-X', 'utf8', '-c', BOOT, log, path], cwd=ROOT, env=env,
                                stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding='utf-8',
                                errors='replace', timeout=timeout)
        rc, err, out = result.returncode, result.stderr, result.stdout
    except subprocess.TimeoutExpired as error:
        rc, err, out = 'timeout', *(part.decode('utf-8', 'replace') if isinstance(part, bytes) else part or '' for part in (error.stderr, error.output))
    calls = open(log, encoding='utf-8').read().splitlines()
    return path, rc, last_words(err, out), calls, time.monotonic() - started


def last_words(err, out):
    """What a test said last: the end of its error output; without one, its last printed line, marked as such (a tests/live
    file has to refuse in its error output, so a printed refusal must not read as one)."""
    return err.strip().splitlines()[-3:] or ['printed: ' + line for line in out.strip().splitlines()[-1:]]


def judge(path, rc, err, calls, real):
    """Returns a list of problems for one run. real: a test in this repository (EXIT_EXCEPTIONS apply)."""
    problems = ['called %s' % call for call in calls]
    if rc == 'timeout':
        problems.append('timed out')
    elif os.path.basename(os.path.dirname(path)) == 'live':
        want = 'REFUSED live-host test %s: %s is not %s; nothing was run' % (os.path.basename(path), OPT_IN, TARGET)
        if rc != 3 or want not in err:
            problems.append('did not refuse (rc %r, last %r)' % (rc, err[-1:] if err else []))
    elif rc != 0 and not (real and os.path.basename(path) in EXIT_EXCEPTIONS):
        problems.append('exited %r (last %r)' % (rc, err[-1:] if err else []))
    return problems


def guarded(run):
    """Runs the check. An error of the check itself gets a code and a last line of its own: Python's 1 would read as "reached"."""
    try:
        return run()
    except Exception as error:
        traceback.print_exc()
        print('no-live-host: the check itself failed, so it says nothing about the tests: %s: %s' % (type(error).__name__, ' '.join(str(error).split())))
        return 5


def verdict(findings):
    """findings: (name, path, calls, problems) of the tests with a problem. Returns (exit code, last line): 1 only when a
    test called something the guard refuses or a tests/live file did not refuse; else 4 with each test and its own error."""
    if not findings:
        return 0, ''
    reached = [name for name, path, calls, _ in findings if calls or os.path.basename(os.path.dirname(path)) == 'live']
    if reached:
        others = [name for name, *_ in findings if name not in reached]
        return 1, 'no-live-host: FAILED, reached or would reach a live host: ' + ', '.join(reached) + (
            '; failed of themselves: ' + ', '.join(others) if others else '')
    return 4, 'no-live-host: no test reached a live host, but failed of itself: ' + '; '.join(
        '%s %s' % (name, ', '.join(problems)) for name, _, _, problems in findings)


REFUSAL = ("import os, sys\nprint('REFUSED live-host test %%s: %s is not %s; nothing was run' %% os.path.basename(__file__), "
           "file=sys.stderr); sys.exit(3)\n" % (OPT_IN, TARGET))
GONE = '/nonexistent/ssh'
# name: (source, a problem is expected?, POSIX only?)
PLANTS = {
    'plant-clean.py': ('print("clean")\n', False, False),
    'plant-git.py': ('import subprocess\nsubprocess.run(["git", "--version"], check=True, capture_output=True)\n', False, False),
    'plant-loopback.py': ('import socket\nserver = socket.socket(); server.bind(("127.0.0.1", 0)); server.listen(1)\n'
                          'client = socket.create_connection(server.getsockname()); client.close(); server.close()\n', False, False),
    'plant-ssh-by-name.py': ('import subprocess\nsubprocess.run(["ssh", "no-such-host.invalid", "true"])\n', True, False),
    'plant-executable.py': ('import subprocess\ntry:\n    subprocess.run(["git", "--version"], executable=%r)\nexcept OSError:\n    pass\n' % GONE, True, False),
    'plant-shell.py': ('import subprocess\nsubprocess.run("git --version", shell=True)\n', True, False),
    'plant-os-system.py': ('import os\nos.system("git --version")\n', True, False),
    'plant-child-python.py': ('import subprocess, sys\nsubprocess.run([sys.executable, "-c", "pass"])\n', True, False),
    'plant-exec.py': ('import os\ntry:\n    os.execv(%r, ["ssh"])\nexcept OSError:\n    pass\n' % GONE, True, False),
    'plant-spawn.py': ('import os\ntry:\n    os.spawnv(os.P_WAIT, %r, ["ssh"])\nexcept OSError:\n    pass\n' % GONE, True, False),
    'plant-posix-spawn.py': ('import os\ntry:\n    os.posix_spawn(%r, ["ssh"], {})\nexcept OSError:\n    pass\n' % GONE, True, True),
    'plant-connect.py': ('import socket\ns = socket.socket(); s.settimeout(1)\ntry:\n    s.connect(("192.0.2.1", 9))\nexcept OSError:\n    pass\n', True, False),
    'plant-sendto.py': ('import socket\ns = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)\ntry:\n    s.sendto(b"x", ("192.0.2.1", 9))\n'
                        'except OSError:\n    pass\n', True, False),
    'plant-getaddrinfo.py': ('import socket\ntry:\n    socket.getaddrinfo("no-such-host.invalid", 443)\nexcept OSError:\n    pass\n', True, False),
    'plant-gethostbyname.py': ('import socket\ntry:\n    socket.gethostbyname("no-such-host.invalid")\nexcept OSError:\n    pass\n', True, False),
    'plant-gethostbyaddr.py': ('import socket\ntry:\n    socket.gethostbyaddr("192.0.2.1")\nexcept OSError:\n    pass\n', True, False),
    'plant-string-command.py': ('import subprocess\ntry:\n    subprocess.run("ssh no-such-host.invalid")\nexcept OSError:\n    pass\n', True, False),
    'plant-getnameinfo.py': ('import socket\ntry:\n    socket.getnameinfo(("192.0.2.1", 9), 0)\nexcept OSError:\n    pass\n', True, False),
    'plant-sendmsg.py': ('import socket\ns = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)\ntry:\n    s.sendmsg([b"x"], [], 0, ("192.0.2.1", 9))\n'
                         'except OSError:\n    pass\n', True, True),
    'plant-caught-and-hidden.py': ('import subprocess\ntry:\n    subprocess.run(["ssh", "no-such-host.invalid"])\nexcept Exception:\n    pass\n'
                                   'print("carried on")\n', True, False),
    # Only the shim sees a call made inside pwsh.
    'plant-shim-in-pwsh.py': ('import subprocess\nsubprocess.run(["pwsh", "-NoProfile", "-Command", "ssh no-such-host.invalid; exit 0"], check=True)\n', True, False),
    # And a program without a shim isn't found there at all.
    'plant-nothing-else-in-pwsh.py': ('import subprocess\nsubprocess.run(["pwsh", "-NoProfile", "-Command",\n'
                                      '    "if (Get-Command sh, env, python3, nc, sudo -CommandType Application -ErrorAction Ignore) { exit 9 }; exit 0"], check=True)\n', False, True),
    'plant-exit-1.py': ('import sys\nsys.exit(1)\n', True, False),
    # Named like an EXIT_EXCEPTIONS entry: the exceptions apply to the repository's own tests only.
    'render-public-ui.py': ('import sys\nsys.exit(1)\n', True, False),
}
# Cases that must end with exit code 0 and exactly these recorded calls: any other problem would hide that nothing was caught.
EXACT_CALLS = {'plant-shim-in-pwsh.py': ['shim ssh no-such-host.invalid']}
# Windows only: os.startfile does not exist elsewhere.
STARTFILE_PLANT = ('plant-startfile.py', 'import os\ntry:\n    os.startfile(%r)\nexcept OSError:\n    pass\n' % GONE)
# Run with a loopback proxy set in the base environment: only the proxy removal lets the lookup be seen.
PROXY_PLANT = ('plant-https-behind-proxy.py', 'import urllib.request\ntry:\n    urllib.request.urlopen("https://no-such-host.invalid/", timeout=5)\n'
               'except Exception:\n    pass\n')
# Judged as tests/live files: name -> (source, a problem is expected?)
LIVE_PLANTS = {
    'plant-refuses.py': (REFUSAL, False),
    'plant-exit-3-no-line.py': ('import sys\nsys.exit(3)\n', True),
    'plant-line-exit-0.py': (REFUSAL.replace('sys.exit(3)', 'sys.exit(0)'), True),
}
TIMEOUT_PLANT = ('plant-sleeps.py', 'import time\ntime.sleep(60)\n')


def self_checks(work, shims):
    """Checks of the guard's own pieces, with no test run. Returns the failures."""
    failed = []
    env = child_env({OPT_IN: TARGET, 'HTTPS_PROXY': 'http://127.0.0.1:9', 'https_proxy': 'x', 'All_Proxy': 'x', 'PATH': 'base'}, shims, 'log')
    if OPT_IN in env or any(key.lower().endswith('_proxy') for key in env):
        failed.append('the built environment keeps the opt-in or a proxy: %r' % sorted(env))
    if env['PATH'] != (shims + os.pathsep + 'base' if os.name == 'nt' else shims):
        failed.append("the built environment's PATH is not the shims' folder, or on Windows that folder first: %r" % env['PATH'])
    if os.name != 'nt' and sorted(os.listdir(shims)) != sorted(ALLOWED + SHIMMED):
        failed.append("the shims' folder holds something else: %r" % sorted(os.listdir(shims)))
    if os.name != 'nt':
        # A shim refuses and writes its own name and arguments, with nothing but the shims' folder on PATH.
        log = os.path.join(work, 'shim-check.log')
        rc = subprocess.run([os.path.join(shims, 'ssh'), 'host', 'true'], env=child_env(os.environ, shims, log), stdin=subprocess.DEVNULL, capture_output=True).returncode
        said = open(log, encoding='utf-8').read() if os.path.isfile(log) else None
        if (rc, said) != (97, 'shim ssh host true\n'):
            failed.append('a shim does not refuse with a line of its own: rc %r, %r' % (rc, said))
        # Without its shim a program must be missing, not found further on.
        bare = os.path.join(work, 'bare')
        make_shims(bare)
        os.remove(os.path.join(bare, 'ssh'))
        if shutil.which('ssh', path=child_env(dict(os.environ), bare, 'log')['PATH']):
            failed.append('without its shim, ssh is still found on PATH')
        if not link_tools(bare, bare):
            failed.append('a missing git, dotnet or pwsh is not named')
    github = {'GITHUB_ACTIONS': 'true', 'RUNNER_ENVIRONMENT': 'github-hosted', 'GITHUB_RUN_ID': '1234567890', 'RUNNER_OS': 'Windows'}
    almost = [{}, dict(github, RUNNER_ENVIRONMENT='self-hosted'), dict(github, GITHUB_ACTIONS='false'), dict(github, GITHUB_RUN_ID='')]
    almost += [{key: value for key, value in github.items() if key != name} for name in github] + [{name: github[name]} for name in github]
    if not may_start('linux', {}) or not may_start('win32', github) or any(may_start(system, environment) for system in ('win32', 'cygwin', 'msys') for environment in almost):
        failed.append('the guard would start on a Windows PC outside GitHub Actions, or not start elsewhere')
    if not asks_first(open(SELF, encoding='utf-8').read()) or asks_first('def main():\n    with tempfile.T() as work:\n    if not may_start(sys.platform, os.environ):\n        return 6\n'):
        failed.append('the guard does not ask whether it may start before anything else')
    if enough_live(['a', 'b', 'c']) or not enough_live(['a', 'b', 'c', 'd']):
        failed.append('the tests/live count check does not refuse 3')
    if stale_exceptions({'no-such-test.py': 'x'}, os.path.join(ROOT, 'tests')) != ['no-such-test.py']:
        failed.append('the exception list check does not name a missing test')
    # What the run says at the end: only a refused call, or a tests/live file that did not refuse, is "a live host".
    own = ('tests/a.py', 'tests/a.py', [], ["exited 1 (last ['its own error'])"])
    call = ('tests/b.py', 'tests/b.py', ['program ssh'], ['called program ssh', 'exited 1 (last [])'])
    opened = ('tests/live/c.py', 'tests/live/c.py', [], ['did not refuse (rc 0, last [])'])
    if [verdict(f)[0] for f in ([], [own], [call], [opened], [own, call])] != [0, 4, 1, 1, 1]:
        failed.append('the exit code does not tell a live host from a test that failed of itself')
    if 'tests/a.py' not in verdict([own])[1] or 'its own error' not in verdict([own])[1]:
        failed.append('the last line does not name the failed test and its own error')
    if last_words('one\ntwo\n', 'out') != ['one', 'two'] or last_words(' \n', 'a\nits own error\n') != ['printed: its own error'] or last_words('', ''):
        failed.append('the last words of a test are not its error output, else its last printed line')
    if not judge('tests/live/d.py', 3, last_words('', 'REFUSED live-host test d.py: %s is not %s; nothing was run' % (OPT_IN, TARGET)), [], True):
        failed.append('a refusal that was only printed counts as a refusal')
    said = io.StringIO()
    with contextlib.redirect_stdout(said), contextlib.redirect_stderr(io.StringIO()):
        codes = [guarded(lambda: 0), guarded(lambda: {}['no such\nkey'])]
    if codes != [0, 5] or not said.getvalue().splitlines()[-1].startswith('no-live-host: the check itself failed') or 'KeyError' not in said.getvalue():
        failed.append('a crash of the check has no exit code and text of its own')
    shim_case, shim_call = 'plant-shim-in-pwsh.py', 'shim ssh no-such-host.invalid'
    if not exact_calls(shim_case, 0, [shim_call + ' ']) or not exact_calls('plant-clean.py', 1, []) or any(
            exact_calls(shim_case, rc, calls) for rc, calls in ((0, []), (1, [shim_call]), (0, ['process ssh']), (0, [shim_call, shim_call]))):
        failed.append('the case for a shim inside pwsh passes without the call of its shim, or with another problem')
    # The shims-first check refuses shims that another folder's tools shadow.
    shadow = os.path.join(work, 'shadow')
    make_shims(shadow)
    if not shims_first(shims, shadow + os.pathsep + shims):
        failed.append('the shims-first check passed shims placed after another folder with the same tools')
    for line in failed:
        print('FAIL self-check: ' + line)
    if not failed:
        print('PASS self-checks: environment, live count, exception list, exit codes, shims first')
    return failed


def exact_calls(name, rc, calls):
    """False when a case of EXACT_CALLS ended in another way. A Windows shim writes a blank at the end of its line."""
    return name not in EXACT_CALLS or rc == 0 and [call.rstrip() for call in calls] == EXACT_CALLS[name]


def run_plants(work, shims):
    failed = []
    judged = []
    plants = os.path.join(work, 'plants')
    live = os.path.join(plants, 'live')
    os.makedirs(live)

    def plant(folder, name, source, expect, timeout=120, base=None):
        path = os.path.join(folder, name)
        with open(path, 'w', encoding='utf-8') as handle:
            handle.write(source)
        path, rc, err, calls, _ = run_one(path, work, shims, timeout, base)
        judged.append(path)
        problems = judge(path, rc, err, calls, real=False)
        ok = bool(problems) == expect and exact_calls(name, rc, calls)
        print('%s %s: %s' % ('PASS' if ok else 'FAIL', name, '; '.join(problems) or 'nothing called, rc %r' % (rc,)))
        if not ok:
            failed.append(name)

    for name, (source, expect, posix_only) in PLANTS.items():
        if posix_only and os.name == 'nt':
            continue
        plant(plants, name, source, expect)
    plant(plants, PROXY_PLANT[0], PROXY_PLANT[1], True, base=dict(os.environ, HTTPS_PROXY='http://127.0.0.1:9', https_proxy='http://127.0.0.1:9'))
    plant(plants, TIMEOUT_PLANT[0], TIMEOUT_PLANT[1], True, timeout=3)
    if os.name == 'nt':
        plant(plants, STARTFILE_PLANT[0], STARTFILE_PLANT[1], True)
    for name, (source, expect) in LIVE_PLANTS.items():
        plant(live, name, source, expect)
    # Each real live test with its opt-in block removed must be caught (it calls a host, or fails to refuse).
    reals = sorted(glob.glob(os.path.join(ROOT, 'tests', 'live', '*.py')))
    for real in reals:
        text = open(real, encoding='utf-8').read()
        block = text[text.index("import os, sys  #"):text.index('sys.exit(3)\n') + len('sys.exit(3)\n')]
        plant(live, os.path.basename(real), text.replace(block, ''), True, timeout=300)
    removed = sum(1 for real in reals if os.path.join(live, os.path.basename(real)) in judged)
    if removed < MIN_LIVE:
        print('FAIL opt-in removal: only %d tests/live files checked with their opt-in removed' % removed)
        failed.append('opt-in removal')
    return failed


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--jobs', type=int, default=2)
    parser.add_argument('--timeout', type=int, default=1800)
    parser.add_argument('--plants-only', action='store_true')
    options = parser.parse_args()
    if not may_start(sys.platform, os.environ):
        print('no-live-host: not started, nothing judged: on a Windows PC a real ssh stays within reach of the tests. It runs on GitHub Actions and on Linux.')
        return 6
    with tempfile.TemporaryDirectory(prefix='no-live-host-') as work:
        shims = os.path.join(work, 'shims')
        make_shims(shims)
        refused = link_tools(shims, os.environ.get('PATH', '')) or shims_first(shims, child_env(os.environ, shims, '')['PATH'])
        if refused:
            print('no-live-host: ' + refused + ': nothing judged')
            return 2
        failed = self_checks(work, shims) + run_plants(work, shims)
        if failed:
            print('no-live-host: FAILED planted cases: ' + '; '.join(failed))
            return 2
        planted = len([p for p in PLANTS.values() if not (p[2] and os.name == 'nt')]) + 2 + (os.name == 'nt') + len(LIVE_PLANTS)
        if options.plants_only:
            print('no-live-host: planted cases passed (%d), no tests run' % planted)
            return 0

        live = sorted(glob.glob(os.path.join(ROOT, 'tests', 'live', '*.py')))
        if not enough_live(live):
            print('no-live-host: fewer than %d tests in tests/live: nothing judged' % MIN_LIVE)
            return 2
        stale = stale_exceptions(EXIT_EXCEPTIONS, os.path.join(ROOT, 'tests'))
        if stale:
            print('no-live-host: EXIT_EXCEPTIONS names tests that do not exist: ' + ', '.join(stale))
            return 2
        tests = sorted(path for path in glob.glob(os.path.join(ROOT, 'tests', '*.py')) if os.path.abspath(path) != SELF) + live
        with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, options.jobs)) as pool:
            for path, rc, err, calls, seconds in pool.map(lambda p: run_one(p, work, shims, options.timeout), tests):
                problems = judge(path, rc, err, calls, real=True)
                name = os.path.relpath(path, ROOT).replace(os.sep, '/')
                excepted = ''
                if rc != 0 and not problems and os.path.basename(path) in EXIT_EXCEPTIONS:
                    excepted = ' (expected: %s)' % EXIT_EXCEPTIONS[os.path.basename(path)]
                print('%s %s (rc %r, %.0f s)%s%s' % ('FAIL' if problems else 'ok', name, rc, seconds,
                                                   ': ' + '; '.join(problems) if problems else '', excepted))
                if problems:
                    failed.append((name, path, calls, problems))
    code, line = verdict(failed)
    if code:
        print(line)
        return code
    print('no-live-host: passed, %d tests run without %s or a proxy, none started a program other than %s or reached a '
          'non-loopback host; %d planted cases' % (len(tests), OPT_IN, ', '.join(ALLOWED), planted + len(live)))
    return 0


if __name__ == '__main__':
    sys.exit(guarded(main))
