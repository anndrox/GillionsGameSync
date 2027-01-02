"""A temporary folder for tests that build in it. On Windows the compiler server or the virus scanner can still hold a file there
just after the build (WinError 145), so deleting it is tried a few times and never turns a green test red."""
from contextlib import contextmanager
import shutil
import tempfile
import time
from pathlib import Path


@contextmanager
def build_folder(prefix, waits=(0, 1, 2, 5, 10)):
    folder = Path(tempfile.mkdtemp(prefix=prefix))
    try:
        yield folder
    finally:
        for wait in waits:
            time.sleep(wait)
            shutil.rmtree(folder, ignore_errors=True)
            if not folder.exists():
                break
        else:
            print(f'Could not delete the temporary folder {folder.name}; the test result stands.')
