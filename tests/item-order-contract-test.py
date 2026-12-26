"""Testing 0.0.129.5 (Forgejo #1321 item 1, PP 12-13): item order (display tab and slot) source boundaries.

  1. Testing only: the policy compiles into Testing and its test project, the reader and the command into Testing only;
     the payload block and the command branch sit in Testing-only blocks.
  2. Read-only: the reader never saves, writes, reads a file, sorts or changes the item order module or a container.
  3. Gated: no item order is read unless the exact-runtime gate passes; a sorter's type and entry count are checked
     before any entry is read.
  4. Fail-closed and agreed wire shape: positions only from a checked map; displayTab/displaySlot always together;
     raw retainer fields untouched; crystals and armoury never located.
  5. The sync log line holds item ids, fixed words and numbers only, never the name typed.
  6. Native fingerprints: the reader is explicitly outside the sets (ordinary sync, admitted by exact version), and no
     fingerprinted file changes for it. The verifier runs the fixtures and this check.

  python -I tests/item-order-contract-test.py
"""
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
read = lambda name: next((root / 'src').rglob(name), root / name).read_text(encoding='utf-8')
policy, local, wiring = read('ItemOrder.cs'), read('ItemOrderLocal.cs'), read('PluginItemOrder.cs')


def code(text):
    return '\n'.join(line.split('//', 1)[0] for line in text.split('\n'))


def whole_file_under(text, expression):
    lines = text.strip().split('\n')
    return lines[0].strip() == '#if ' + expression and lines[-1].strip() == '#endif' \
        and sum(1 for l in lines if re.match(r'\s*#\s*if\b', l)) == 1


def in_testing_block(text, needle):
    assert text.count(needle) == 1, 'exactly once: ' + needle
    before = text[:text.index(needle)]
    opened = [m.group(1).strip() for m in re.finditer(r'#\s*if\s+([^\n]*)', before)]
    closed = len(re.findall(r'#\s*endif\b', before))
    return len(opened) > closed and opened[-1] == 'GILLIONS_TEST_BUILD'


# 1. Testing only.
assert whole_file_under(policy, 'GILLIONS_TEST_BUILD || GILLIONS_ITEMORDER_TESTS'), 'ItemOrder.cs: Testing and its test project only'
assert whole_file_under(local, 'GILLIONS_TEST_BUILD'), 'ItemOrderLocal.cs: Testing only'
assert whole_file_under(wiring, 'GILLIONS_TEST_BUILD'), 'PluginItemOrder.cs: Testing only'
collector, plugin = read('DirectGameSnapshotCollector.cs'), read('Plugin.cs')
assert in_testing_block(collector, 'inventoryPayload = ItemOrderPolicy.With(inventoryPayload, inventory.RowSlots, ItemOrderLocal.Maps(order), orderRetainerId);'), 'collector: the payload block is Testing only'
assert in_testing_block(collector, 'var order = ItemOrderLocal.Read(dataManager, orderRetainerId);'), 'collector: the read is Testing only'
assert in_testing_block(plugin, 'ItemOrderWhere(arguments.TrimStart()[6..].Trim());'), 'Plugin.cs: the where command is Testing only'
users = sorted(p.name for p in (root / 'src').rglob('*.cs') if re.search(r'\bItemOrder(Policy|Local|Map|Section|Compatibility)\b', p.read_text(encoding='utf-8')))
assert users == ['DirectGameSnapshotCollector.cs', 'ItemOrder.cs', 'ItemOrderLocal.cs', 'PluginItemOrder.cs'], 'item order types used only by its files and the collector: ' + str(users)

# 2. Read-only.
forbidden = re.compile(r'SaveFile|WriteFile|ReadFile|SetCharacterContentId|GetActiveRetainerSorter|\bSort\w*\(|SortFunction|PreviousOrder|'
                       r'IsSavePending|HasChanges|Marshal\.Write|Hook|Signature|Callback|ExecuteCommand|MoveItem|'
                       r'->\w+(\[[^\]]*\])?(\.\w+)*\s*[-+*/|&^]?=[^=]|(^|[;{(])\s*\*\s*\w+\s*=[^=]', re.IGNORECASE | re.MULTILINE)
for name, text in [('ItemOrderLocal.cs', local), ('PluginItemOrder.cs', wiring), ('ItemOrder.cs', policy)]:
    hit = forbidden.search(code(text))
    assert not hit, name + ': read-only, found ' + (hit.group(0) if hit else '')

# 3. Gated, and checked before reading.
body = code(local)
assert body.index('ItemOrderCompatibility.SupportsRuntime(game.Version)') < body.index('ItemOrderModule.Instance()'), 'reader: the runtime gate comes before the module is touched'
assert 'internal static bool SupportsRuntime(string? game) => GcMissionsCompatibility.SupportsRuntime(game);' in local, 'gate: the GC missions exact runtimes'
sorter = body[body.index('ReadSorter(ItemOrderSection section'):]
assert sorter.index('sorter->InventoryType != first') < sorter.index('sorter->Items.LongCount') < sorter.index('sorter->Items[index]'), 'reader: type, then count, then entries'
assert 'if (count != section.Slots) return (null, "count");' in local, 'reader: a wrong count reads no entry'
assert 'ItemOrderPolicy.Map(section, entries, sorter->ItemsPerPage, out var reason)' in local, 'reader: positions only through the checked map'
assert 'RetainerSorter.TryGetValuePointer(id' in local and 'ItemOrderLocal.Read(dataManager, orderRetainerId)' in collector \
    and 'var orderRetainerId = inventory.RetainerBagRetainerIds.FirstOrDefault();' in collector, 'retainer: only the retainer whose bag was read'

# 4. Wire shape.
p = code(policy)
assert p.count('row["displayTab"] = shown.Tab;') == 2 and p.count('row["displaySlot"] = shown.Slot;') == 2, 'pair: tab and slot written together'
assert re.search(r'row\["slot"\] = slot;\s*row\["displayTab"\]', p), 'player rows: slot with the pair'
assert p.count('row["slot"]') == 2 and 'row["location"]' not in p and 'row["retainerId"] =' not in p, 'retainer raw fields are read, never written'
assert re.search(r'Inventory = new\("inventory", "Inventory", 4, 35\)', p) and re.search(r'Retainer = new\("retainer", "RetainerPage", 7, 25\)', p), 'sections: the agreed layouts'
assert not re.search(r'Crystal|Armory|Equipped', p), 'crystals, armoury and equipped are never a section'

# 5. The sync log line.
journal = read('SyncJournal.cs')
record = journal[journal.index('internal sealed record JournalItemOrderWhere('):]
record = record[:record.index(': JournalFact;')]
assert 'Name' not in record and re.search(r'uint\[\] ItemIds', record), 'journal: item ids, never the typed name'
block = journal[journal.index('if (e.Route is JournalItemOrderWhere where) {'):]
block = block[:block.index('\n        }\n')]
keys = set(re.findall(r'w\.Write(?:String|Number|StartArray|StartObject)\("(\w+)"', block))
assert keys == {'items', 'grids', 'at', 'sec', 'cont', 'slot', 'tab', 'row', 'col'}, 'journal: where keys ' + str(sorted(keys))
assert 'SafeLocationName(stack.Container)' in block and '"other"' in block, 'journal: free text becomes fixed words'
assert 'new JournalItemOrderWhere(ids,' in wiring and 'name' not in wiring[wiring.index('new JournalItemOrderWhere('):wiring.index('});', wiring.index('new JournalItemOrderWhere('))], 'wiring: the typed name never reaches the log'

# 6. Fingerprints and verifier.
sets = read('native-fingerprints.txt')
assert not re.search(r'ItemOrder', sets), 'item order is outside the fingerprint sets'
assert "'ItemOrderLocal.cs'" in read('tests/native-fingerprints-contract-test.py'), 'the fingerprint check lists the reader as outside'
verify = read('scripts/verify.ps1')
assert 'tests/GillionsGameSync.ItemOrderTests/GillionsGameSync.ItemOrderTests.csproj' in verify and 'tests/item-order-contract-test.py' in verify, 'verify.ps1 runs the fixtures and this check'

print('Item order source PASS: Testing only, read-only, exact-runtime gate, type and count before entries, checked map only, '
      'pair-or-none, raw retainer fields untouched, no crystals or armoury, item ids only in the log, outside the fingerprint sets.')
