"""Validate the local module and its optional Windows archive. No network or game required."""
import hashlib
import json
from pathlib import Path
import re
import stat
import string
import sys
from xml.etree import ElementTree
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
PROPS = ElementTree.parse(ROOT / "Directory.Build.props")
feature = PROPS.findtext("PropertyGroup/AuroraFeature")
version = PROPS.findtext("PropertyGroup/Version")
if not re.fullmatch(r"[A-Za-z0-9]{1,48}", feature or "") or not re.fullmatch(r"\d+\.\d+\.\d+", version or ""):
    raise ValueError("Invalid module identity")
module = "Aurora" + feature
core = module + ".Core.dll"
boot = "Aurora.Bootstrapper.dll"
locales = "zh_CN zh_TW en_GB fr_FR it_IT de_DE es_ES ja_JP ko_KR pt_PT pt_BR ru_RU tr_TR".split()


def need(value, note):
    if not value:
        raise ValueError(note)


def placeholders(value):
    fields = []
    for _, name, spec, conversion in string.Formatter().parse(value):
        if name is None:
            continue
        need(name.isascii() and name.isdigit() and not spec and not conversion, "Bad placeholder")
        fields.append(int(name))
    return sorted(fields)


def validate(table):
    header, *rows = table.splitlines()
    need(header.split("\t") == ["key"] + locales, "Unexpected language columns")
    seen = set()
    for row in rows:
        key, *values = row.split("\t")
        need(re.fullmatch(r"[a-z][a-z0-9_.]*", key) and key not in seen, "Invalid or duplicate key " + key)
        need(len(values) == len(locales) and all(v.strip() for v in values), "Empty translation " + key)
        expected = placeholders(values[2])
        need(not expected or set(expected) == set(range(max(expected) + 1)), "Sparse positions " + key)
        for code, value in zip(locales, values):
            need(placeholders(value) == expected, f"Placeholder mismatch {key} {code}")
        seen.add(key)
    need({"title", "close"} <= seen, "Missing essential label")
    return seen


def inventory(root, allowed):
    found = set()
    for path in root.rglob("*"):
        relative = path.relative_to(root)
        if relative.parts[0] == ".git":
            continue
        need(not path.is_symlink() and not getattr(path, "is_junction", lambda: False)(), "Linked file")
        if any(s in {"bin", "obj", "artifacts", "dist", "__pycache__"} for s in relative.parts):
            continue
        if path.is_file():
            found.add(relative.as_posix())
    need(found == allowed, "Unexpected or missing sources: " + str(sorted(found ^ allowed)))


def archive_names(archive, names):
    info = archive.infolist()
    need(len(info) == len(names) and {e.filename for e in info} == names, "Unexpected archive entries")
    for entry in info:
        need(not entry.is_dir() and not stat.S_ISLNK(entry.external_attr >> 16), "Invalid archive entry")


def package(folder, filename):
    names = {"install.cmd", "uninstall.cmd", "manage.ps1", "README.md", "README.zh-CN.md", "LICENSE",
             core, boot, "payload.json", "media/cover.png"}
    need(filename.name == f"Melvor2Aurora-{feature}-{version}-win64.zip", "Unexpected ZIP name")
    entries = list(folder.rglob("*"))
    need(all(not p.is_symlink() and not getattr(p, "is_junction", lambda: False)() for p in entries),
         "Linked path in distribution")
    need({p.relative_to(folder).as_posix() for p in entries} == names | {"media"}, "Additional files in distribution")
    with ZipFile(filename) as archive:
        archive_names(archive, names)
        files = {}
        for entry in archive.infolist():
            path = folder / entry.filename
            need(not path.is_symlink() and entry.file_size == path.stat().st_size, "Unexpected ZIP size")
            data = archive.read(entry)
            need(data == path.read_bytes(), "Distribution differs from ZIP")
            files[entry.filename] = data
    for name in names - {core, boot, "payload.json"}:
        original = ROOT / "installer" / name if name in {"manage.ps1", "install.cmd", "uninstall.cmd"} else ROOT / name
        need(files[name] == original.read_bytes(), "Distribution source mismatch: " + name)
    manifest = json.loads(files["payload.json"])
    need(manifest["module"] == module and set(manifest) == {"module", "version", "core", "runtime"}, "Bad payload")
    runtime = ElementTree.parse(ROOT / "src/Aurora.Bootstrapper/Aurora.Bootstrapper.csproj")
    need(manifest["version"] == runtime.findtext("PropertyGroup/Version") + ".0", "Unexpected loader version")
    for key, name in [("core", core), ("runtime", boot)]:
        need(hashlib.sha256(files[name]).hexdigest().upper() == manifest[key], "Assembly digest mismatch")
        need(files[name].startswith(b"MZ"), "Missing Windows assembly")
    print("Verified", filename.name)


def check():
    allowed = (ROOT / "tests/source-files.txt").read_text("utf8").splitlines()
    need(allowed == sorted(set(allowed)), "Unsorted or duplicate paths")
    inventory(ROOT, set(allowed))
    for name in allowed:
        if name == "media/cover.png" or re.fullmatch(r"media/screenshots/[a-z]{2}_[A-Z]{2}\.png", name):
            need((ROOT / name).read_bytes().startswith(b"\x89PNG\r\n\x1a\n"), "Expected PNG image")
            continue
        body = (ROOT / name).read_text("utf-8-sig")
        need("\x00" not in body and "\ufffd" not in body and not re.search(r"[\u202a-\u202e\u2066-\u2069]", body),
             "Invalid text " + name)
    for name in ["README.md", "README.zh-CN.md"]:
        readme = (ROOT / name).read_text("utf-8")
        need("install.cmd" in readme and "uninstall.cmd" in readme and feature in readme, "Incomplete guide")
    keys = validate((ROOT / f"src/{module}.Core/Words.tsv").read_text("utf-8"))
    print(f"Checked {len(allowed)} files, {len(keys)} keys and {len(locales)} languages")


if __name__ == "__main__":
    check()
    if len(sys.argv) == 3:
        package(Path(sys.argv[1]), Path(sys.argv[2]))
    elif len(sys.argv) != 1:
        raise SystemExit("Expected no arguments or a distribution directory and a ZIP")
