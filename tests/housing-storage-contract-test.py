"""Testing 0.0.129.3 (Forgejo #1350 items 1-5, owner 12-12 "Test build first"): housing storage diagnostics source boundaries.

Read-only, local only, no address, Testing only, no colours:
  1. The three housing files compile only into Testing (and the policy into its own test project), never into Stable.
  2. Nothing is uploaded: the housing files name no transport, sync scope, snapshot or Site route, and no upload path names housing.
  3. Read-only: the reader calls no game action, request, hook, callback or window event, and never changes a container.
  4. No address: the reader never touches the world, ward, plot, division, room number or territory of a house id; the
     sync log writes only the allowed housing keys.
  5. No colours baked in: the housing files hold no colour, vector or ImGui call.
  6. The verifier runs the policy fixtures and this check.

  python -I tests/housing-storage-contract-test.py
"""
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
read = lambda name: next((root / 'src').rglob(name), root / name).read_text(encoding='utf-8')
policy, local, wiring = read('HousingStorage.cs'), read('HousingStorageLocal.cs'), read('PluginHousingStorage.cs')
housing = {'HousingStorage.cs': policy, 'HousingStorageLocal.cs': local, 'PluginHousingStorage.cs': wiring}


def code(text):
    """The text without // comments, so a rule is checked against code only."""
    return '\n'.join(line.split('//', 1)[0] for line in text.split('\n'))


# 1. Testing only: each file is one #if block from its first line to its last.
def whole_file_under(text, expression):
    lines = [l for l in text.strip().split('\n')]
    return lines[0].strip() == '#if ' + expression and lines[-1].strip() == '#endif' \
        and sum(1 for l in lines if re.match(r'\s*#\s*if\b', l)) == 1
assert whole_file_under(policy, 'GILLIONS_TEST_BUILD || GILLIONS_HOUSING_TESTS'), 'HousingStorage.cs: Testing and its test project only'
assert whole_file_under(local, 'GILLIONS_TEST_BUILD'), 'HousingStorageLocal.cs: Testing only'
assert whole_file_under(wiring, 'GILLIONS_TEST_BUILD'), 'PluginHousingStorage.cs: Testing only'
plugin = read('Plugin.cs')
for needle in ['private readonly HousingStorageLocal housingStorageLocal;',
               'housingStorageLocal = new HousingStorageLocal(framework, clientState, dataManager, addonLifecycle, ReportHousing, ReportHousingWindow);',
               'housingStorageLocal.Dispose();']:
    assert plugin.count(needle) == 1, 'Plugin.cs wiring: ' + needle
    before = plugin[:plugin.index(needle)]
    opened = [m.group(1).strip() for m in re.finditer(r'#\s*if\s+([^\n]*)', before)]
    depth = len(re.findall(r'#\s*if\b', before)) - len(re.findall(r'#\s*endif\b', before))
    assert depth > 0 and opened[-1] == 'GILLIONS_TEST_BUILD', 'Plugin.cs: the housing wiring sits in a Testing-only block: ' + needle
assert len(re.findall(r'\bhousingStorageLocal\b', plugin)) == 3, 'Plugin.cs: the reader is only declared, built and disposed'

# 2. Local only.
transport = re.compile(r'HttpClient|HttpRequest|SendAsync|PostAsync|PutAsync|GillionsEndpoints|SyncScopes|GameSnapshot|SyncCategory|'
                       r'QueueSync|Upload|Outbox|PersonalSync|/api/|https?://', re.IGNORECASE)
for name, text in housing.items():
    assert not transport.search(code(text)), name + ': no transport, scope, snapshot or Site route'
for name in ['DirectGameSnapshotCollector.cs', 'PersonalSync.cs', 'SyncTransportPolicy.cs', 'PluginUploadRetries.cs', 'PluginSyncReliability.cs']:
    assert not re.search(r'housing_?storage|HousingRead|HousingContainerRead|"housing', read(name), re.IGNORECASE), name + ': no housing section'
users = sorted(p.name for p in (root / 'src').rglob('*.cs') if re.search(r'\bHousing(Read|ContainerRead|StorageLocal|StoragePolicy|LogGate)\b', p.read_text(encoding='utf-8')))
assert users == ['HousingStorage.cs', 'HousingStorageLocal.cs', 'Plugin.cs', 'PluginHousingStorage.cs'], 'housing types used only by the housing files and the wiring: ' + str(users)

# 3. Read-only: no game action, request, hook, callback, window event or container change.
forbidden = re.compile(r'MoveToEntry|RequestWardInfo|SetInventoryType|\.Clear\(\)|Callback|FireCallback|SendEvent|ReceiveEvent|ExecuteCommand|'
                       r'UseAction|Hook|Signature|GameInteropProvider|Marshal\.Write|\*\s*\w+\s*=[^=]|->\w+(\[[^\]]*\])?(\.\w+)*\s*[-+*/|&^]?=[^=]|AddonEvent\.(Pre|Post)ReceiveEvent', re.IGNORECASE)
for name in ['HousingStorageLocal.cs', 'PluginHousingStorage.cs']:
    hit = forbidden.search(code(housing[name]))
    assert not hit, name + ': read-only, found ' + (hit.group(0) if hit else '')
assert 'AddonEvent.PostSetup' in local and 'AddonEvent.PreFinalize' in local and local.count('RegisterListener(') == 2, 'reader: only window set-up and close are watched'

# 4. No address.
address = re.compile(r'WardIndex|PlotIndex|WorldId|ApartmentDivision|TerritoryTypeId|GetCurrentWard|GetCurrentPlot|GetCurrentDivision|GetCurrentRoom|'
                     r'Unit\b|Data2|Unk1|GetCurrentIndoorHouseId|HouseUnit')
for name, text in housing.items():
    hit = address.search(code(text))
    assert not hit, name + ': no address field, found ' + (hit.group(0) if hit else '')
assert re.findall(r'\bid\.(\w+)', code(local)) and set(re.findall(r'\bid\.(\w+)', code(local))) == {'Id', 'IsApartment', 'RoomNumber'}, 'reader: the house id gives only its key, apartment and has-a-room'
assert 'id.RoomNumber > 0' in local, 'reader: the room number is only ever "has a room"'
journal = read('SyncJournal.cs')
blocks = [journal[m.start():journal.index('\n        }\n', m.start())] for m in re.finditer(r'if \(e\.Route is JournalHousing(Container|Window)? \w+\) \{', journal)]
assert len(blocks) == 3, 'journal: three housing writers'
keys = set(k for b in blocks for k in re.findall(r'w\.Write(?:String|Boolean|Number|StartArray)\("(\w+)"', b))
assert keys == {'where', 'own', 'perm', 'apt', 'room', 'house', 'containers', 'error', 'cont', 'loaded', 'absent', 'size', 'used', 'known', 'items', 'addon', 'when'}, 'journal: housing keys ' + str(sorted(keys))
assert 'w.WriteBoolean("room", true)' in journal and 'SafeToken(house.House)' in journal and 'SafeToken(stored.House)' in journal, 'journal: room is a flag; house only as a safe token'
assert 'HMACSHA256.HashData(sessionKey' in policy and 'NewSessionKey()' in local and 'sessionKey = HousingStoragePolicy.NewSessionKey()' in local, 'token: keyed by a per-session key'
assert not re.search(r'File\.|Directory\.|configuration|Save', code(local) + code(policy)), 'token: the session key is never written'

# 5. No colours baked in.
for name, text in housing.items():
    assert not re.search(r'Vector4|ImGui|Colou?r|0x[0-9A-Fa-f]{8}', code(text)), name + ': no colour'

# 6. The verifier runs it.
verify = read('scripts/verify.ps1')
assert 'tests/GillionsGameSync.HousingStorageTests/GillionsGameSync.HousingStorageTests.csproj' in verify, 'verify.ps1 runs the housing policy fixtures'
assert "tests/housing-storage-contract-test.py" in verify, 'verify.ps1 runs this check'

print('Housing storage diagnostics source PASS: Testing only, local only (no transport, scope or snapshot), read-only, '
      'no address (key, apartment and has-a-room only; a keyed per-session token), allowed sync-log keys, no colours.')
