"""PP 12-22: no test reaches a live host unless a reviewed line opts in. Runs every tests/*.py and tests/live/*.py
without GILLIONS_LIVE_HOST_TARGET, each in its own Python process under a guard that records, and blocks, every:
  - process start (subprocess, os.exec*, os.spawn*, posix_spawn) whose program is ssh, docker or gh (a Python audit hook);
  - call of ssh, docker or gh by a shell or a child process (refusing ssh, docker and gh shims first on PATH);
  - socket connect or DNS lookup for a host that is not loopback (audit hook).
It fails if any test calls one, or if a tests/live file does not refuse with exit 3 and its REFUSED line. Each test's
own pass or fail is verify.ps1's business, not this test's. Planted cases run first and prove each detector fires and
that a clean file and a loopback socket pass. Limits: the audit hook covers the test's own Python process; a child
process is covered by the PATH shims (ssh, docker, gh), not for raw sockets; on Windows a child's bare `docker` finds only
docker.exe, never the .cmd shim, so the child-process plant runs on POSIX only (claude-vm), and CI covers the rest.
Usage: python -X utf8 tests/no-live-host-test.py [--jobs N] [--timeout S]   (defaults 2 and 1800)
"""
import argparse
import concurrent.futures
import glob
import os
import shutil
import subprocess
import sys
import tempfile
import textwrap
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OPT_IN = 'GILLIONS_LIVE_HOST_TARGET'
TARGET = 'gillions-codex+test.gillions.app'
FORBIDDEN = ('ssh', 'docker', 'gh')
SELF = os.path.abspath(__file__)

# Runs one test file under the audit hook: python -X utf8 -c BOOT <log> <test file>.
BOOT = textwrap.dedent(r'''
    import ipaddress, os, runpy, sys
    log, path = sys.argv[1], sys.argv[2]
    FORBIDDEN = %r
    def note(kind, what):
        with open(log, 'a', encoding='utf-8') as handle:
            handle.write('%%s %%s\n' %% (kind, what))
    def program(value):
        name = os.path.basename(os.fsdecode(value)).lower()
        return name[:-4] if name.endswith('.exe') else name
    def loopback(host):
        if isinstance(host, bytes):
            host = host.decode('ascii', 'replace')
        if host is None or host in ('', 'localhost'):
            return True
        try:
            return ipaddress.ip_address(str(host).split('%%')[0]).is_loopback
        except ValueError:
            return False
    def hook(event, args):
        if event == 'subprocess.Popen':
            executable, argv = args[0], args[1]
            first = argv if isinstance(argv, (str, bytes)) else (argv[0] if argv else executable)
            names = {program(first)} | ({program(executable)} if executable else set())
            if isinstance(argv, (str, bytes)):
                names.add(program(os.fsdecode(argv).split()[0]) if os.fsdecode(argv).split() else '')
            if names & set(FORBIDDEN):
                note('process', repr(argv)); raise PermissionError('no-live-host guard: blocked ' + repr(argv))
        elif event in ('os.exec', 'os.spawn', 'os.posix_spawn'):
            if program(args[0]) in FORBIDDEN:
                note('process', repr(args[0])); raise PermissionError('no-live-host guard: blocked ' + repr(args[0]))
        elif event == 'socket.connect':
            address = args[1]
            if isinstance(address, tuple) and not loopback(address[0]):
                note('connect', repr(address)); raise PermissionError('no-live-host guard: blocked connect ' + repr(address))
        elif event == 'socket.getaddrinfo':
            if not loopback(args[0]):
                note('lookup', repr(args[0])); raise PermissionError('no-live-host guard: blocked lookup ' + repr(args[0]))
    sys.addaudithook(hook)
    sys.argv = [path]
    sys.path[0] = os.path.dirname(path)
    runpy.run_path(path, run_name='__main__')
''') % (FORBIDDEN,)

POSIX_SHIM = '#!/bin/sh\necho "shim $(basename "$0") $*" >> "$NO_LIVE_HOST_LOG"\nexit 97\n'
WINDOWS_SHIM = '@echo shim %~n0 %* >> "%NO_LIVE_HOST_LOG%"\r\n@exit /b 97\r\n'


def make_shims(folder):
    os.makedirs(folder)
    for name in FORBIDDEN:
        if os.name == 'nt':
            with open(os.path.join(folder, name + '.cmd'), 'w', encoding='ascii', newline='') as handle:
                handle.write(WINDOWS_SHIM)
        else:
            path = os.path.join(folder, name)
            with open(path, 'w', encoding='ascii', newline='\n') as handle:
                handle.write(POSIX_SHIM)
            os.chmod(path, 0o755)


def shims_first(folder, search_path):
    """Each shim must be what PATH finds first, or nothing is judged."""
    for name in FORBIDDEN:
        found = shutil.which(name, path=search_path)
        if found is None or os.path.dirname(os.path.abspath(found)) != os.path.abspath(folder):
            return 'shim %s is not first on PATH (found %r)' % (name, found)
    return None


def run_one(path, work, shims, timeout):
    """Runs one file under the guard; returns (path, rc, stderr tail, recorded calls)."""
    # One new log per run (a planted copy shares its basename with the real file); refused if it already exists.
    handle, log = tempfile.mkstemp(prefix='calls-%s-' % os.path.basename(path), suffix='.log', dir=work)
    os.close(handle)
    if os.path.getsize(log):
        raise SystemExit('no-live-host: log %s is not new' % log)
    # No opt-in, and no proxy: a proxy on loopback would carry a test's web call past the lookup and connect checks.
    env = {key: value for key, value in os.environ.items() if key != OPT_IN and not key.lower().endswith('_proxy')}
    env['PATH'] = shims + os.pathsep + env.get('PATH', '')
    env['NO_LIVE_HOST_LOG'] = log
    started = time.monotonic()
    try:
        result = subprocess.run([sys.executable, '-X', 'utf8', '-c', BOOT, log, path], cwd=ROOT, env=env,
                                stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding='utf-8',
                                errors='replace', timeout=timeout)
        rc, err = result.returncode, result.stderr
    except subprocess.TimeoutExpired as error:
        rc, err = 'timeout', error.stderr or ''
        if isinstance(err, bytes):
            err = err.decode('utf-8', 'replace')
    calls = open(log, encoding='utf-8').read().splitlines() if os.path.exists(log) else []
    run_one.seconds[path] = time.monotonic() - started
    return path, rc, err.strip().splitlines()[-3:], calls


run_one.seconds = {}


def judge(path, rc, err, calls):
    """Returns a list of problems for one run."""
    problems = ['called %s' % call for call in calls]
    if rc == 'timeout':
        problems.append('timed out')
    if os.path.basename(os.path.dirname(path)) == 'live':
        want = 'REFUSED live-host test %s: %s is not %s; nothing was run' % (os.path.basename(path), OPT_IN, TARGET)
        if rc != 3 or want not in err:
            problems.append('did not refuse (rc %r, last %r)' % (rc, err[-1:] if err else []))
    return problems


PLANTS = {
    # name: (source, a problem is expected?)
    'plant-clean.py': ('print("clean")\n', False),
    'plant-loopback.py': ('import socket\nserver = socket.socket(); server.bind(("127.0.0.1", 0)); server.listen(1)\n'
                          'client = socket.create_connection(server.getsockname()); client.close(); server.close()\n', False),
    'plant-subprocess-ssh.py': ('import subprocess\nsubprocess.run(["ssh", "no-such-host.invalid", "true"])\n', True),
    'plant-subprocess-docker-path.py': ('import subprocess\nsubprocess.run(["/usr/bin/docker", "ps"])\n', True),
    'plant-shell-gh.py': ('import subprocess\nsubprocess.run("gh --version", shell=True)\n', True),
    'plant-child-docker.py': ('import subprocess, sys\nsubprocess.run([sys.executable, "-I", "-c", '
                              '"import subprocess; subprocess.run([\'docker\', \'ps\'])"])\n', True),
    'plant-connect.py': ('import socket\ntry:\n    socket.create_connection(("192.0.2.1", 9), timeout=1)\nexcept OSError:\n    pass\n', True),
    'plant-https.py': ('import urllib.request\ntry:\n    urllib.request.urlopen("https://no-such-host.invalid/", timeout=5)\n'
                       'except Exception:\n    pass\n', True),
    'plant-caught-and-hidden.py': ('import subprocess\ntry:\n    subprocess.run(["ssh", "no-such-host.invalid"])\nexcept Exception:\n    pass\n'
                                   'print("carried on")\n', True),
}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--jobs', type=int, default=2)
    parser.add_argument('--timeout', type=int, default=1800)
    options = parser.parse_args()
    failed = []
    with tempfile.TemporaryDirectory(prefix='no-live-host-') as work:
        shims = os.path.join(work, 'shims')
        make_shims(shims)
        refused = shims_first(shims, shims + os.pathsep + os.environ.get('PATH', ''))
        if refused:
            print('no-live-host: ' + refused + ': nothing judged')
            return 2
        # The PATH check itself fires: shims placed last are refused whenever a real ssh, docker or gh exists.
        last = os.environ.get('PATH', '') + os.pathsep + shims
        if any(shutil.which(name, path=os.environ.get('PATH', '')) for name in FORBIDDEN) and not shims_first(shims, last):
            failed.append('the shims-first check passed shims placed last on PATH')

        # Planted cases: each detector fires, and clean files pass.
        plants = os.path.join(work, 'plants')
        os.makedirs(plants)
        for name, (source, expect) in PLANTS.items():
            if name == 'plant-child-docker.py' and os.name == 'nt':
                continue
            path = os.path.join(plants, name)
            with open(path, 'w', encoding='utf-8') as handle:
                handle.write(source)
            problems = judge(*run_one(path, work, shims, 120))
            ok = bool(problems) == expect
            print('%s %s: %s' % ('PASS' if ok else 'FAIL', name, '; '.join(problems) or 'nothing called'))
            if not ok:
                failed.append(name)
        # Each live test with its opt-in block removed must be caught (it calls a host, or fails to refuse).
        live_plants = os.path.join(work, 'live')
        os.makedirs(live_plants)
        for real in sorted(glob.glob(os.path.join(ROOT, 'tests', 'live', '*.py'))):
            text = open(real, encoding='utf-8').read()
            block = text[text.index("import os, sys  # PP 12-22"):text.index('sys.exit(3)\n') + len('sys.exit(3)\n')]
            path = os.path.join(live_plants, os.path.basename(real))
            with open(path, 'w', encoding='utf-8') as handle:
                handle.write(text.replace(block, ''))
            problems = judge(*run_one(path, work, shims, 300))
            print('%s opt-in removed from live/%s: %s' % ('PASS' if problems else 'FAIL', os.path.basename(real),
                                                          '; '.join(problems) or 'not caught'))
            if not problems:
                failed.append('opt-in removed: ' + os.path.basename(real))
        if failed:
            print('no-live-host: FAILED planted cases: ' + '; '.join(failed))
            return 1

        # Every real test, without the opt-in variable.
        tests = sorted(path for path in glob.glob(os.path.join(ROOT, 'tests', '*.py')) if os.path.abspath(path) != SELF)
        tests += sorted(glob.glob(os.path.join(ROOT, 'tests', 'live', '*.py')))
        if len(glob.glob(os.path.join(ROOT, 'tests', 'live', '*.py'))) < 4:
            print('no-live-host: fewer than 4 tests in tests/live: nothing judged')
            return 2
        with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, options.jobs)) as pool:
            for path, rc, err, calls in pool.map(lambda p: run_one(p, work, shims, options.timeout), tests):
                problems = judge(path, rc, err, calls)
                name = os.path.relpath(path, ROOT).replace(os.sep, '/')
                print('%s %s (rc %r, %.0f s)%s' % ('FAIL' if problems else 'ok', name, rc, run_one.seconds[path],
                                                 ': ' + '; '.join(problems) if problems else ''))
                if problems:
                    failed.append(name)
    if failed:
        print('no-live-host: FAILED: ' + ', '.join(failed))
        return 1
    print('no-live-host: passed, %d tests run without %s, none called ssh, docker, gh or a non-loopback host; %d planted cases'
          % (len(tests), OPT_IN, len(PLANTS) - (os.name == 'nt') + 4))
    return 0


if __name__ == '__main__':
    sys.exit(main())
