"""Read the embedded cabinet through MSI, expand it and compare the shipped files."""
import ctypes as C
import hashlib
import pathlib
import subprocess
import sys
import uuid
from ctypes import wintypes as W

root = pathlib.Path(__file__).resolve().parents[1]
package = root / "dist" / "beatpicker-1.0.0-windows.msi"
msi = C.WinDLL("msi")


def ok(code):
    if code:
        raise OSError(code, C.FormatError(code))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def query(db, sql):
    view, record = W.UINT(), W.UINT()
    ok(msi.MsiDatabaseOpenViewW(db, sql, C.byref(view)))
    ok(msi.MsiViewExecute(view, 0))
    ok(msi.MsiViewFetch(view, C.byref(record)))
    msi.MsiCloseHandle(view)
    return record


def verify():
    target = root / "build" / ("verify-" + uuid.uuid4().hex[:8])
    target.mkdir()
    db = W.UINT()
    ok(msi.MsiOpenDatabaseW(str(package), None, C.byref(db)))
    rec = query(db, "SELECT `Data` FROM `_Streams` WHERE `Name`='studio.cab'")
    buf = C.create_string_buffer(65536)
    with (target / "studio.cab").open("wb") as cabinet:
        while True:
            size = W.UINT(len(buf))
            ok(msi.MsiRecordReadStream(rec, 1, buf, C.byref(size)))
            cabinet.write(buf.raw[:size.value])
            if size.value != len(buf):
                break
    msi.MsiCloseHandle(rec)
    msi.MsiCloseHandle(db)
    subprocess.run(["expand.exe", "-F:*", str(target / "studio.cab"), str(target)], check=True,
                   stdout=subprocess.DEVNULL)
    for key, name in [("AppFile", "beatpicker.exe"), ("CategoryFile", "categories.tsv")]:
        if sha(target / key) != sha(root / "build" / name):
            sys.exit("MSI file mismatch: " + name)
        print("MSI embedded payload verified:", name, sha(target / key))


verify()
