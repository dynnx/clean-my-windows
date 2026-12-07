#!/usr/bin/env python3
"""Checks that every Loc.T("Key") / Loc.F("Key", ...) used in src/Spruce.App has an entry in
Strings/en-US/Strings.resw, and lists entries no code uses. Exit code 1 when a key is missing.
Usage: python3 src/Spruce.App/Strings/check-strings.py"""
import pathlib, re, sys, xml.etree.ElementTree as ET

app = pathlib.Path(__file__).resolve().parent.parent
used = set()
for f in app.rglob("*.cs"):
    if any(p in ("bin", "obj") for p in f.parts):
        continue
    used |= set(re.findall(r'Loc\.[TF]\("([A-Za-z0-9]+)"', f.read_text(encoding="utf-8")))
resw = app / "Strings" / "en-US" / "Strings.resw"
defined = {d.get("name") for d in ET.parse(resw).getroot().iter("data")}
missing = sorted(used - defined)
unused = sorted(defined - used)
print(f"{len(used)} keys used, {len(defined)} defined")
if unused:
    print("unused: " + ", ".join(unused))
if missing:
    print("MISSING: " + ", ".join(missing))
    sys.exit(1)
