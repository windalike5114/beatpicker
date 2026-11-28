"""Create a per-user Windows Installer package with the Windows Installer API."""
import ctypes as C
import pathlib
import subprocess
import uuid
from ctypes import wintypes as W

ROOT = pathlib.Path(__file__).resolve().parents[1]
WORK = ROOT / "build" / "msi"
WORK.mkdir(exist_ok=True)
MSI = ROOT / "dist" / "beatpicker-1.0.0-windows.msi"
API = C.WinDLL("msi")
HANDLE = W.UINT
P = C.POINTER


def api(name, args, result=W.UINT):
    f = getattr(API, name)
    f.argtypes, f.restype = args, result
    return f


def ok(code):
    if code:
        raise OSError(code, C.FormatError(code))


def guid(name):
    return "{" + str(uuid.uuid5(uuid.NAMESPACE_URL, "beatpicker/windows/" + name)).upper() + "}"


def table(name, cols, types, keys, rows):
    lines = [cols.split(), types.split(), [name] + keys.split()] + [list(map(str, r)) for r in rows]
    (WORK / (name + ".idt")).write_bytes(("\r\n".join("\t".join(r) for r in lines) + "\r\n").encode("ascii"))
    ok(import_table(db, str(WORK), name + ".idt"))


def sequence(name, actions):
    table(name, "Action Condition Sequence", "s72 S255 I2", "Action", [(a, c, n) for a, n, c in actions])


if MSI.exists():
    MSI.unlink()
db = HANDLE()
open_db = api("MsiOpenDatabaseW", [W.LPCWSTR, C.c_void_p, P(HANDLE)])
ok(open_db(str(MSI), 3, C.byref(db)))
import_table = api("MsiDatabaseImportW", [HANDLE, W.LPCWSTR, W.LPCWSTR])
close = api("MsiCloseHandle", [HANDLE])
table("Property", "Property Value", "s72 l0", "Property", [
    ("ProductCode", guid("product-1.0.0")), ("ProductVersion", "1.0.0"), ("ProductName", "beatpicker"),
    ("Manufacturer", "beatpicker"), ("UpgradeCode", guid("upgrade")), ("ProductLanguage", "1033"),
    ("INSTALLLEVEL", "1"), ("ARPNOMODIFY", "1")])
table("Directory", "Directory Directory_Parent DefaultDir", "s72 S72 l255", "Directory", [
    ("TARGETDIR", "", "SourceDir"), ("LocalAppDataFolder", "TARGETDIR", "."),
    ("LocalPrograms", "LocalAppDataFolder", "Programs"), ("INSTALLDIR", "LocalPrograms", "BEATPI~1|beatpicker"),
    ("ProgramMenuFolder", "TARGETDIR", ".")])
table("Feature", "Feature Feature_Parent Title Description Display Level Directory_ Attributes",
      "s38 S38 L64 L255 I2 i2 S72 i2", "Feature", [("Studio", "", "beatpicker", "", 1, 1, "INSTALLDIR", 0)])
table("Component", "Component ComponentId Directory_ Attributes Condition KeyPath", "s72 S38 s72 i2 S255 S72", "Component",
      [("Studio", guid("exe"), "INSTALLDIR", 4, "", "UserKey"), ("Dictionary", guid("categories"), "INSTALLDIR", 0, "", "CategoryFile")])
table("Registry", "Registry Root Key Name Value Component_", "s72 i2 l255 L255 L0 s72", "Registry",
      [("UserKey", 1, "Software\\beatpicker", "InstallDir", "[INSTALLDIR]", "Studio")])
table("FeatureComponents", "Feature_ Component_", "s38 s72", "Feature_ Component_", [("Studio", "Studio"), ("Studio", "Dictionary")])
payload = [("AppFile", "Studio", "BEATPI~1.EXE|beatpicker.exe", "beatpicker.exe", "1.0.0.0"),
           ("CategoryFile", "Dictionary", "CATEGO~1.TSV|categories.tsv", "categories.tsv", "")]
table("File", "File Component_ FileName FileSize Version Language Attributes Sequence", "s72 s72 l255 i4 S72 S20 I2 i2", "File",
      [(key, comp, name, (ROOT / "build" / path).stat().st_size, ver, "", 16384, n)
       for n, (key, comp, name, path, ver) in enumerate(payload, 1)])
table("Media", "DiskId LastSequence DiskPrompt Cabinet VolumeLabel Source", "i2 i4 L64 S255 S32 S72", "DiskId",
      [(1, len(payload), "", "#studio.cab", "", "")])
table("Shortcut", "Shortcut Directory_ Name Component_ Target Arguments Description Hotkey Icon_ IconIndex ShowCmd WkDir",
      "s72 s72 l128 s72 s72 S255 L255 I2 S72 I2 I2 S72", "Shortcut",
      [("StartLink", "ProgramMenuFolder", "BEATPI~1|beatpicker", "Studio", "[#AppFile]", "", "Percussion sample browser", "", "", "", 1, "INSTALLDIR")])
common = [("CostInitialize", 800, ""), ("FileCost", 900, ""), ("CostFinalize", 1000, ""),
          ("InstallValidate", 1400, ""), ("InstallInitialize", 1500, "")]
sequence("InstallExecuteSequence", common + [
    ("ProcessComponents", 1600, ""), ("UnpublishFeatures", 1800, ""), ("RemoveRegistryValues", 2600, ""),
    ("RemoveShortcuts", 3200, ""), ("RemoveFiles", 3500, ""), ("InstallFiles", 4000, ""),
    ("CreateShortcuts", 4500, ""), ("WriteRegistryValues", 5000, ""), ("RegisterUser", 6000, ""),
    ("RegisterProduct", 6100, ""), ("PublishFeatures", 6300, ""), ("PublishProduct", 6400, ""), ("InstallFinalize", 6600, "")])
sequence("InstallUISequence", common[:3] + [("ExecuteAction", 1300, "")])
sequence("AdminExecuteSequence", common + [("InstallAdminPackage", 3900, ""), ("InstallFiles", 4000, ""), ("InstallFinalize", 6600, "")])
sequence("AdminUISequence", common[:3] + [("ExecuteAction", 1300, "")])
ddf = ['.OPTION EXPLICIT', '.Set Cabinet=on', '.Set Compress=on', '.Set CompressionType=MSZIP',
       '.Set CabinetNameTemplate=studio.cab', '.Set DiskDirectory1=.', '.Set MaxDiskSize=0']
ddf += [f'"../../build/{path}" {key}' for key, _, _, path, _ in payload]
(WORK / "studio.ddf").write_text("\n".join(ddf) + "\n", encoding="ascii")
subprocess.run(["makecab.exe", "/F", "studio.ddf"], cwd=WORK, check=True, stdout=subprocess.DEVNULL)
view = HANDLE()
ok(api("MsiDatabaseOpenViewW", [HANDLE, W.LPCWSTR, P(HANDLE)])(db, "INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)", C.byref(view)))
rec = api("MsiCreateRecord", [W.UINT])(2)
ok(api("MsiRecordSetStringW", [HANDLE, W.UINT, W.LPCWSTR])(rec, 1, "studio.cab"))
ok(api("MsiRecordSetStreamW", [HANDLE, W.UINT, W.LPCWSTR])(rec, 2, str(WORK / "studio.cab")))
ok(api("MsiViewExecute", [HANDLE, HANDLE])(view, rec))
close(rec)
close(view)
summary = HANDLE()
ok(api("MsiGetSummaryInformationW", [HANDLE, W.LPCWSTR, W.UINT, P(HANDLE)])(db, None, 12, C.byref(summary)))
set_prop = api("MsiSummaryInfoSetPropertyW", [HANDLE, W.UINT, W.UINT, C.c_int, C.c_void_p, W.LPCWSTR])
for prop, value in {2: "Installation Database", 3: "beatpicker", 4: "beatpicker", 7: "Intel;1033",
                    9: "{" + str(uuid.uuid4()).upper() + "}"}.items():
    ok(set_prop(summary, prop, 30, 0, None, value))
for prop, value in [(14, 200), (15, 10)]:
    ok(set_prop(summary, prop, 3, value, None, None))
ok(api("MsiSummaryInfoPersist", [HANDLE])(summary))
close(summary)
ok(api("MsiDatabaseCommit", [HANDLE])(db))
close(db)
print(MSI)


