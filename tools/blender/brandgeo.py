"""
Clean My Windows mark: the shared 2D geometry (plain python, no bpy), used by brand.py (the 3D render) and
brandkit.py (the hinted small sizes, the tray glyphs and the .ico files), so every size draws the same shape.

The mark is an app tile in the house magenta-to-violet with one bold glyph: a window (title bar + frame) whose pane
carries two diagonal shine stripes, i.e. a freshly cleaned window. Our own drawing: not MacPaw's monitor, not the
four-pane Windows logo, no sparkles.

Units: the tile spans -1..1 on both axes, +v is up.
"""
import math

TILE_R = 0.46            # tile corner radius
TILE_TOP = '#F24FB6'     # magenta, top left (house Button1 #BE2EDA lifted toward pink)
TILE_MID = '#B23ADF'
TILE_BOT = '#4F2ED6'     # violet, bottom right (house Tile2 #7440D2, deeper)

# the window
WIN = (-0.64, -0.52, 0.64, 0.56)   # x0, y0, x1, y1
WIN_R = 0.16
BAR = 0.23               # title bar height (top band of the frame)
FRAME = 0.085            # side / bottom frame thickness

# the shine: two rounded streaks on the pane, running up and to the right at 45 degrees. Each is
# (across, along0, along1, width) from the pane centre: across along n = (1, -1) / sqrt 2 (negative = toward the top
# left), along d = (1, 1) / sqrt 2.
STRIPES = ((-0.22, -0.36, 0.20, 0.13), (0.0, -0.13, 0.11, 0.075))


def rounded_rect(x0, y0, x1, y1, r, n=10, corners=(True, True, True, True)):
    """Counter-clockwise points; corners = (top-right, top-left, bottom-left, bottom-right) rounded or square."""
    pts = []
    cs = [(x1 - r, y1 - r, 0, (x1, y1)), (x0 + r, y1 - r, 90, (x0, y1)), (x0 + r, y0 + r, 180, (x0, y0)),
          (x1 - r, y0 + r, 270, (x1, y0))]
    for k, (cx, cy, start, sharp) in enumerate(cs):
        if not corners[k]:
            pts.append(sharp)
            continue
        for i in range(n + 1):
            a = math.radians(start + 90 * i / n)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def window_outer():
    return rounded_rect(*WIN, WIN_R)


def pane_rect():
    x0, y0, x1, y1 = WIN
    return (x0 + FRAME, y0 + FRAME, x1 - FRAME, y1 - BAR)


def pane():
    x0, y0, x1, y1 = pane_rect()
    r = max(0.02, WIN_R - FRAME)
    return rounded_rect(x0, y0, x1, y1, r, corners=(False, False, True, True))


def stripes(bands=STRIPES, n=8):
    """The shine streaks as closed outlines (capsules)."""
    x0, y0, x1, y1 = pane_rect()
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    k = 1 / math.sqrt(2)
    out = []
    for across, l0, l1, w in bands:
        # a horizontal capsule from l0 to l1, then rotated 45 degrees and moved across
        cap = rounded_rect(l0, -w / 2, l1, w / 2, w / 2 * 0.999, n)
        ox, oy = cx + across * k, cy - across * k
        out.append([(ox + (u - v) * k, oy + (u + v) * k) for u, v in cap])
    return out
