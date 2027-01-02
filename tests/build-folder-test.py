"""The tests' temporary folder (build_folder.py): a file held for a moment, as on Windows, never turns a green test red."""
import shutil

import build_folder as made

delete, tries = shutil.rmtree, []


def held(times):
    """Deleting does nothing the first so many times."""
    def rmtree(folder, ignore_errors=False):
        tries.append(folder)
        if len(tries) > times:
            delete(folder, ignore_errors=ignore_errors)
    tries.clear()
    shutil.rmtree = rmtree


def used(waits):
    with made.build_folder('gillions-build-folder-', waits) as folder:
        (folder / 'obj').mkdir()
        (folder / 'obj/held.dll').write_text('x', encoding='utf-8')
    return folder


held(0)
assert not used((0,)).exists() and len(tries) == 1, 'deleted at once'
held(2)
assert not used((0, 0, 0, 0)).exists() and len(tries) == 3, 'tried until the file is free'
held(9)
left = used((0, 0))
assert left.exists() and len(tries) == 2, 'given up without an error'
delete(left)
held(1)
try:
    with made.build_folder('gillions-build-folder-', (0, 0)) as folder:
        raise SystemExit('the test itself failed')
except SystemExit as failure:
    assert str(failure) == 'the test itself failed' and not folder.exists(), 'a real failure stays one'
else:
    raise AssertionError('a real failure was lost')
shutil.rmtree = delete
print('Temporary build folder PASS: 4 cases.')
