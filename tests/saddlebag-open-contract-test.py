"""Testing 0.0.129.5 (PP 12-13, Forgejo #1349): opening the saddlebag window asks for one ordinary inventory capture.

  1. Testing only: PluginSaddlebagOpen.cs is wholly Testing-gated, and Plugin.cs wires it only inside Testing blocks.
  2. The window is the game's saddlebag addon, InventoryBuddy, on PostSetup and PostShow; both listeners are removed
     on dispose with the same events and name.
  3. The handler only schedules the ordinary inventory upload, with the ordinary inventory debounce, and only when
     automatic sync is on and the device is linked. It reads nothing native and writes nothing else.

  python -I tests/saddlebag-open-contract-test.py
"""
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
read = lambda name: next((root / 'src').rglob(name), root / name).read_text(encoding='utf-8')
partial, plugin = read('PluginSaddlebagOpen.cs'), read('Plugin.cs')


def code(text):
    return '\n'.join(line.split('//', 1)[0] for line in text.split('\n'))


def in_testing_block(text, needle):
    assert text.count(needle) == 1, 'exactly once: ' + needle
    stack = []
    for line in text[:text.index(needle)].split('\n'):
        m = re.match(r'\s*#\s*if\s+(.*)', line)
        if m: stack.append(m.group(1).strip())
        elif re.match(r'\s*#\s*endif\b', line): stack.pop()
    return 'GILLIONS_TEST_BUILD' in stack


lines = partial.strip().split('\n')
assert lines[0].strip() == '#if GILLIONS_TEST_BUILD' and lines[-1].strip() == '#endif' \
    and sum(1 for l in lines if re.match(r'\s*#\s*if\b', l)) == 1, 'PluginSaddlebagOpen.cs is wholly Testing-only'
assert in_testing_block(plugin, '        WatchSaddlebagOpen(addonLifecycle);\n'), 'the watch is wired in Testing only'
assert in_testing_block(plugin, '        UnwatchSaddlebagOpen();\n'), 'the unwatch is wired in Testing only'
c = code(partial)
assert re.search(r'const string SaddlebagAddon = "InventoryBuddy";', c), 'the saddlebag addon name'
for kind in ('PostSetup', 'PostShow'):
    assert c.count(f'RegisterListener(AddonEvent.{kind}, SaddlebagAddon, OnSaddlebagOpened)') == 1, 'listens on ' + kind
    assert c.count(f'UnregisterListener(AddonEvent.{kind}, SaddlebagAddon, OnSaddlebagOpened)') == 1, 'removes ' + kind
assert len(re.findall(r'\bRegisterListener\(', c)) == 2, 'no other listener'
handler = c[c.index('private void OnSaddlebagOpened'):]
assert re.search(r'if \(disposing \|\| !configuration\.AutomaticSync \|\| string\.IsNullOrWhiteSpace\(configuration\.DeviceToken\)\) return;', handler), \
    'only when automatic sync is on and linked, never while disposing'
assert handler.count('inventoryUploads.Changed(DateTime.UtcNow, TimeSpan.FromMilliseconds(InventoryChangeDebounceMilliseconds));') == 1, \
    'the ordinary inventory upload with the ordinary debounce'
body = re.sub(r'\s+', ' ', handler)
for banned in ('unsafe', 'Instance()', 'Save', 'File.', 'inventoryRevision', 'Requeue', 'TryDispatch', 'Reset('):
    assert banned not in body, 'the handler only schedules: ' + banned
assert 'unsafe' not in c and 'FFXIVClientStructs' not in c, 'nothing native is read'
print('Saddlebag-open contract: PASS (Testing only, InventoryBuddy PostSetup/PostShow, ordinary debounced inventory upload)')
