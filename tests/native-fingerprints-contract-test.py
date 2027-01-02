"""A95 native fingerprints: reviewed file sets, every native reader assigned, LF-normalized, Testing-only report; no network."""
from pathlib import Path
import hashlib
import re

r = Path(__file__).resolve().parents[1]
sets = [line.split() for line in (r / 'src/Native/native-fingerprints.txt').read_text(encoding='utf-8').splitlines()
        if line.strip() and not line.lstrip().startswith('#')]
names = [s[0] for s in sets]
assert names.count('core') == 1 and len(set(names)) == len(names), 'one core set and unique family names'
families = {s[0]: s[1:] for s in sets if s[0] != 'core'}
core = next(s[1:] for s in sets if s[0] == 'core')
# The Site accepts only these family keys (SITE_DESIGN.md); at most 8.
assert set(families) <= {'hunt', 'travel', 'fate', 'submarine', 'appearance', 'desynthesis'} and len(families) <= 8
assert {'src/Native/NativeCompatibility.cs', 'src/Native/NativeCompatibility.Runtime.cs', 'packages.lock.json'} <= set(core), 'pins and the family table are in every family'
listed = set(core).union(*map(set, families.values()))
for name in listed:
    assert (r / name).is_file(), 'listed fingerprint file is missing: ' + name

# Every plugin source with ClientStructs or unsafe code is assigned to a set, or
# explicitly outside: local-only families without upload; Plugin.cs (its only native read
# is the non-Dalamud-build ContentId path; Testing uses IPlayerState); and
# DirectGameSnapshotCollector.cs, ordinary sync, whose unsafe reads include the armoire
# (UIState Cabinet), glamour plates and the glamour dresser (MirageManager.PrismBox, and
# ItemFinderModule's dresser cache for outfit pieces). Ordinary sync is not fingerprinted:
# TEST admits it by exact client version.
# DeviceCredential.cs uses Windows DPAPI buffers and reads no game memory.
# GcMissionsLocal.cs (Testing 0.0.128.0) reads the GC missions; from 0.0.129.0 they go up through ordinary sync
# (gc_missions), which is not fingerprinted, as for DirectGameSnapshotCollector.cs. Its exact-runtime gate and layout
# are pinned by the packaged native compatibility test instead.
# HousingStorageLocal.cs (Testing 0.0.129.3, Forgejo #1350) is local only: housing storage diagnostics go to the sync log,
# never uploaded; it runs only on GC's exact runtimes, and the packaged native compatibility test pins what it reads.
# ItemOrderLocal.cs (Testing 0.0.129.5, Forgejo #1321) reads the bags' display order; the positions go up through ordinary
# sync (inventory), which is not fingerprinted, as for DirectGameSnapshotCollector.cs. It runs only on GC's exact runtimes.
# SpecialCurrencyLocal.cs (Forgejo #1847) reads the currencies outside the Currency container; the rows go up through ordinary
# sync (currencies), which is not fingerprinted either. It runs only on GC's exact runtimes.
# PluginAchievementsWindow.cs (Testing, Forgejo #1968) reads nothing: a click opens the game's own Achievements window, only on GC's
# exact runtimes (earned-achievements-contract-test.py).
outside = {'Plugin.cs', 'DirectGameSnapshotCollector.cs', 'BeastmasterLocalView.cs', 'DashboardLocalView.cs', 'DeviceCredential.cs', 'GcMissionsLocal.cs', 'HousingStorageLocal.cs',
           'ItemOrderLocal.cs', 'SpecialCurrencyLocal.cs', 'PluginAchievementsWindow.cs'}
# The project compiles every .cs file outside tests/, so one left at the top would ship without the source checks seeing it.
stray = sorted(path.name for path in r.glob('*.cs'))
assert not stray, 'move these sources to a folder in src/: ' + ', '.join(stray)
placed = sorted((r / 'src').rglob('*.cs'))
assert placed and all(path.parent.parent == r / 'src' for path in placed), 'every source sits directly in one folder of src/'
assert len({path.name.lower() for path in placed}) == len(placed), 'source file names are unique across the folders of src/'
for path in placed:
    text = path.read_text(encoding='utf-8')
    if 'FFXIVClientStructs' in text or re.search(r'\bunsafe\b', text):
        assert path.relative_to(r).as_posix() in listed or path.name in outside, 'new native reader needs a fingerprint set: ' + path.name


def fingerprint(family):
    text = 'family:' + family + '\n'
    for name in sorted(set(core + families[family]), key=lambda n: n.rsplit('/', 1)[-1]):
        data = (r / name).read_bytes().replace(b'\r\n', b'\n')
        text += name.rsplit('/', 1)[-1] + '\n' + hashlib.sha256(data).hexdigest() + '\n'
    return hashlib.sha256(text.encode('utf-8')).hexdigest()


# Same result for CRLF and LF checkouts; the build's generated table must agree.
expected = {family: fingerprint(family) for family in families}
for generated in r.glob('obj/*/NativeFingerprints.g.cs'):
    found = dict(re.findall(r'\["([a-z]+)"\] = "([0-9a-f]{64})"', generated.read_text(encoding='utf-8')))
    assert found == expected, 'generated fingerprints differ from the reviewed file sets: ' + str(generated)

plugin = (r / 'src/Core/Plugin.cs').read_text(encoding='utf-8').replace('\r\n', '\n')
presence = plugin.split('private void SendCurrentRetainerPresence', 1)[1].split('private void OnFrameworkUpdate', 1)[0]
assert '#if GILLIONS_TEST_BUILD\n' in presence and 'NativeFingerprints = NativeFingerprints.ByFamily' in presence.split('#if GILLIONS_TEST_BUILD\n', 1)[1].split('#endif', 1)[0], \
    'fingerprints are reported by the Testing build only'
document = (r / 'src/Retainers/RetainerPresence.cs').read_text(encoding='utf-8')
assert 'JsonPropertyName("nativeFingerprints"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)' in document, \
    'top-level and omitted when absent (never inside capabilities)'
print('Native fingerprint sets, assignment, normalization and Testing-only report passed:', ', '.join(f'{k} {v[:12]}' for k, v in expected.items()))
