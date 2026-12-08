#!/usr/bin/env python3
"""Checks that every string key the code uses has an entry in Strings/en-US/Strings.resw, and lists entries no code
uses. Exit code 1 when a key is missing.

Keys are used as:
  - Loc.T("Key") / Loc.F("Key", ...)        in src/Spruce.App
  - L.T("Key") / L.T("Key", ...)            in src/Spruce.Presentation (ILocalizer)
  - L.Plural("Key", n, ...)                 in src/Spruce.Presentation: needs Key_one and Key_other (CLDR plural
                                            categories; a translation may add Key_zero/_two/_few/_many)
Usage: python3 src/Spruce.App/Strings/check-strings.py"""
import pathlib, re, sys, xml.etree.ElementTree as ET

app = pathlib.Path(__file__).resolve().parent.parent
presentation = app.parent / "Spruce.Presentation"
PLURAL_SUFFIXES = ("_zero", "_one", "_two", "_few", "_many", "_other")


def sources(root):
    for f in root.rglob("*.cs"):
        if any(p in ("bin", "obj") for p in f.parts):
            continue
        yield f.read_text(encoding="utf-8")


used, plural = set(), set()
for text in sources(app):
    used |= set(re.findall(r'\bLoc\.[TF]\("([A-Za-z0-9_]+)"', text))
for text in sources(presentation):
    used |= set(re.findall(r'\bL\.T\("([A-Za-z0-9_]+)"', text))
    plural |= set(re.findall(r'\bL\.Plural\("([A-Za-z0-9_]+)"', text))

resw = app / "Strings" / "en-US" / "Strings.resw"
defined = {d.get("name") for d in ET.parse(resw).getroot().iter("data")}

missing = sorted(used - defined)
missing += sorted(f"{k}{s}" for k in plural for s in ("_one", "_other") if f"{k}{s}" not in defined)


def is_used(name):
    if name in used:
        return True
    for s in PLURAL_SUFFIXES:
        if name.endswith(s) and name[: -len(s)] in plural:
            return True
    return False


unused = sorted(d for d in defined if not is_used(d))
print(f"{len(used)} keys and {len(plural)} plural keys used, {len(defined)} defined")
if unused:
    print("unused: " + ", ".join(unused))
if missing:
    print("MISSING: " + ", ".join(missing))
    sys.exit(1)
