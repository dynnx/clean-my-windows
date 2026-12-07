# Packs the PNGs from make-icons.mjs into multi-size .ico files next to this script.
import sys, os
from PIL import Image
src = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
for name in ["Spruce", "Spruce-holiday", "tray", "tray-holiday", "tray-dark", "tray-dark-holiday"]:
    img = Image.open(os.path.join(src, name + ".png")).convert("RGBA")
    img.save(os.path.join(here, name + ".ico"), sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (256, 256)])
print("ok")
