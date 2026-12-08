"""
Clean My Windows mark: from the Blender renders (brand.py) to the shipped files (plain python3 + Pillow, run with
python3 -I). Called by tools/render-art.sh --brand.

  python3 -I tools/blender/brandkit.py RENDERS ART_OUT ICO_OUT [SHEET.png]

RENDERS holds mark.png, mark-holiday.png and tile.png (1024 px, from brand.py). Writes:
  ART_OUT/mark.png, mark-holiday.png        512 px app mark (About, tray header, onboarding)
  ICO_OUT/Spruce.ico, Spruce-holiday.ico     app icon: 16 20 24 32 40 48 64 256
  ICO_OUT/tray.ico, tray-holiday.ico         white glyph for a dark taskbar
  ICO_OUT/tray-dark.ico, tray-dark-holiday.ico   dark glyph for a light taskbar
  SHEET.png (optional)                       preview: the mark at 256/48/32/24/16 and the tray glyphs, light and dark

40 px and up are the 3D render scaled down. 16-32 px draw the same glyph (brandgeo.py) snapped to whole pixels on
the rendered tile, so the window frame and title bar stay crisp at 16 px. The tray glyph is flat and one colour, as
Windows draws its own notification-area icons. ICO entries are 32-bit BMP below 256 px (System.Drawing.Icon and
LoadImage read them everywhere) and PNG at 256.
"""
import io
import math
import os
import struct
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import brandgeo as G  # noqa: E402

SIZES = (16, 20, 24, 32, 40, 48, 64, 256)
SS = 8                      # supersampling for the hinted drawings
PANE = (0x4C, 0x24, 0xB4)   # the pane at small sizes (the 3D pane's mid tone)
WHITE = (255, 255, 255)
DARK = (0x1C, 0x1C, 0x1E)   # glyph on a light taskbar
HAT = (0xE0, 0x30, 0x48)
WIN_W = G.WIN[2] - G.WIN[0]
WIN_H = G.WIN[3] - G.WIN[1]


def down(im, size):
    """Premultiplied Lanczos downscale (no dark fringe on the soft edge)."""
    return im.convert('RGBa').resize((size, size), Image.LANCZOS).convert('RGBA')


def alpha_bbox(im, threshold=128):
    a = im.getchannel('A').point(lambda v: 255 if v >= threshold else 0)
    return a.getbbox()


def mask(size):
    return Image.new('L', (size * SS, size * SS), 0)


def finish(m, size):
    return m.resize((size, size), Image.BOX)


def window_geometry(box):
    """Whole-pixel window parts inside box = (x0, y0, x1, y1) (y down): frame, bar, radius, and a mapper from tile
    units to pixels for the streaks."""
    x0, y0, x1, y1 = box
    w, h = x1 - x0, y1 - y0
    t = max(1, round(w * G.FRAME / WIN_W))
    bar = max(t + 1, round(h * G.BAR / WIN_H))
    r = max(1.0, w * G.WIN_R / WIN_W)
    pane = (x0 + t, y0 + bar, x1 - t, y1 - t)

    def to_px(u, v):
        # the streaks are placed on the pane, so map from the pane rect in tile units to the snapped pane in pixels
        px0, py0, px1, py1 = G.pane_rect()
        return (pane[0] + (u - px0) / (px1 - px0) * (pane[2] - pane[0]),
                pane[1] + (py1 - v) / (py1 - py0) * (pane[3] - pane[1]))
    return t, bar, r, pane, to_px


def streak_bands(px_width):
    """Bolder, fewer streaks as the pane gets small: at least ~1.5 px wide, one streak under 10 px of pane."""
    bands = []
    pane_w = G.pane_rect()[2] - G.pane_rect()[0]
    scale = px_width / pane_w   # pixels per tile unit
    for i, (across, l0, l1, w) in enumerate(G.STRIPES):
        if i > 0 and px_width < 14:
            continue
        w = max(w, (2.0 if px_width < 14 else 1.5) / scale)
        if i == 0 and px_width < 14:
            across, l0, l1 = across * 0.7, l0 * 0.85, l1 * 0.85
        bands.append((across, l0, l1, w))
    return bands


def glyph_masks(size, box):
    """(window frame + bar, pane, streaks) coverage masks at `size`."""
    t, bar, r, pane, to_px = window_geometry(box)
    x0, y0, x1, y1 = box
    win, pn, st = mask(size), mask(size), mask(size)
    s = SS
    ImageDraw.Draw(win).rounded_rectangle((x0 * s, y0 * s, x1 * s - 1, y1 * s - 1), radius=r * s, fill=255)
    pr = max(0.0, r - t)
    ImageDraw.Draw(pn).rounded_rectangle((pane[0] * s, pane[1] * s, pane[2] * s - 1, pane[3] * s - 1), radius=pr * s,
                                         fill=255, corners=(False, False, True, True))
    d = ImageDraw.Draw(st)
    for poly in G.stripes(streak_bands(pane[2] - pane[0])):
        d.polygon([tuple(c * s for c in to_px(u, v)) for u, v in poly], fill=255)
    return finish(win, size), finish(pn, size), finish(st, size)


def solid(size, rgb, m):
    im = Image.new('RGBA', (size, size), rgb + (255,))
    im.putalpha(m)
    return im


def hinted_mark(tile1024, size):
    """The tile render at `size` with the glyph drawn on whole pixels."""
    tile = down(tile1024, size)
    bx0, by0, bx1, by1 = alpha_bbox(tile)
    bw, bh = bx1 - bx0, by1 - by0
    cx, cy = (bx0 + bx1) / 2, (by0 + by1) / 2
    w = round(bw * WIN_W / 2)
    h = round(bh * WIN_H / 2)
    wy = cy - bh * (G.WIN[1] + G.WIN[3]) / 4      # window centre is slightly above the tile centre
    x0 = round(cx - w / 2)
    y0 = round(wy - h / 2)
    win, pn, st = glyph_masks(size, (x0, y0, x0 + w, y0 + h))
    out = tile.copy()
    # a one-pixel soft shadow under the window so it lifts off the tile like the 3D one
    shadow = win.filter(ImageFilter.GaussianBlur(max(0.6, size / 40)))
    sh = Image.new('RGBA', (size, size), (0x2A, 0x0C, 0x6A, 0))
    sh.putalpha(shadow.point(lambda v: int(v * 0.45)))
    out.alpha_composite(sh, (0, 1 if size >= 24 else 0))
    out.alpha_composite(solid(size, WHITE, win))
    out.alpha_composite(solid(size, PANE, pn))
    out.alpha_composite(solid(size, WHITE, st))
    # keep the result inside the tile's own alpha (the shadow must not spill past the rounded corners)
    a = out.getchannel('A')
    out.putalpha(Image.composite(a, tile.getchannel('A'), tile.getchannel('A').point(lambda v: 255 if v > 0 else 0)))
    return out


HAT_CONE = [(-0.50, 0.00), (-0.36, -0.50), (-0.10, -0.86), (0.25, -0.98), (0.58, -0.84), (0.74, -0.58),
            (0.46, -0.66), (0.22, -0.58), (0.10, -0.34), (0.44, 0.00)]


def draw_hat(size, anchor, h, fur):
    """A small Santa hat sitting on the window's top-left corner. anchor = brim centre (px), h = hat height (px)."""
    ang = math.radians(-16)
    ca, sa = math.cos(ang), math.sin(ang)

    def tr(x, y):
        return (anchor[0] + (x * ca - y * sa) * h) * SS, (anchor[1] + (x * sa + y * ca) * h) * SS
    cone, band, pom = mask(size), mask(size), mask(size)
    ImageDraw.Draw(cone).polygon([tr(x, y) for x, y in HAT_CONE], fill=255)
    bpts = []
    for i in range(24):  # a capsule from (-0.58, 0.02) to (0.52, 0.02), 0.3 tall
        a = math.pi / 2 + math.pi * i / 23
        bpts.append((-0.43 + 0.15 * math.cos(a), 0.02 + 0.15 * math.sin(a)))
    for i in range(24):
        a = -math.pi / 2 + math.pi * i / 23
        bpts.append((0.37 + 0.15 * math.cos(a), 0.02 + 0.15 * math.sin(a)))
    ImageDraw.Draw(band).polygon([tr(x, y) for x, y in bpts], fill=255)
    px, py = tr(0.72, -0.60)
    pr = 0.17 * h * SS
    ImageDraw.Draw(pom).ellipse((px - pr, py - pr, px + pr, py + pr), fill=255)
    out = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    out.alpha_composite(solid(size, HAT, finish(cone, size)))
    out.alpha_composite(solid(size, fur, finish(band, size)))
    out.alpha_composite(solid(size, fur, finish(pom, size)))
    return out


def tray_glyph(size, rgb, holiday=False):
    """The flat one-colour glyph: window frame and bar, open pane, the shine streaks."""
    m = max(1, round(size / 16))
    if holiday:
        w = size - 2 * m - round(size * 0.12)
        x0 = size - m - w
    else:
        w = size - 2 * m
        x0 = m
    h = round(w * WIN_H / WIN_W)
    y0 = size - m - h if holiday else (size - h + 1) // 2
    win, pn, st = glyph_masks(size, (x0, y0, x0 + w, y0 + h))
    full = ImageChops.lighter(ImageChops.subtract(win, pn), st)
    out = solid(size, rgb, full)
    if holiday:
        fur = WHITE if rgb == WHITE else (0xB8, 0xB8, 0xBE)
        out.alpha_composite(draw_hat(size, (x0 + w * 0.2, y0 + 0.5), w * 0.42, fur))
    return out


def bmp_entry(im):
    w, h = im.size
    px = im.convert('RGBA').load()
    rows = []
    for y in range(h - 1, -1, -1):
        row = bytearray()
        for x in range(w):
            r, g, b, a = px[x, y]
            row += bytes((b, g, r, a))
        rows.append(bytes(row))
    stride = ((w + 31) // 32) * 4
    andmask = bytearray()
    for y in range(h - 1, -1, -1):
        bits = bytearray(stride)
        for x in range(w):
            if px[x, y][3] == 0:
                bits[x // 8] |= 0x80 >> (x % 8)
        andmask += bits
    header = struct.pack('<IiiHHIIiiII', 40, w, h * 2, 1, 32, 0, len(b''.join(rows)) + len(andmask), 0, 0, 0, 0)
    return header + b''.join(rows) + bytes(andmask)


def write_ico(path, images):
    """images: {size: RGBA image}. BMP below 256, PNG at 256."""
    entries = []
    for size in sorted(images):
        im = images[size]
        if size >= 256:
            buf = io.BytesIO()
            im.save(buf, 'PNG', optimize=True)
            data = buf.getvalue()
        else:
            data = bmp_entry(im)
        entries.append((size, data))
    out = bytearray(struct.pack('<HHH', 0, 1, len(entries)))
    offset = 6 + 16 * len(entries)
    for size, data in entries:
        d = 0 if size >= 256 else size
        out += struct.pack('<BBBBHHII', d, d, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    for _, data in entries:
        out += data
    with open(path, 'wb') as f:
        f.write(out)


def mark_set(mark1024, tile1024=None):
    out = {}
    for s in SIZES:
        if tile1024 is not None and s <= 32:
            out[s] = hinted_mark(tile1024, s)
        else:
            im = down(mark1024, s)
            if s <= 48:
                im = im.filter(ImageFilter.UnsharpMask(radius=0.6, percent=45, threshold=1))
            out[s] = im
    return out


def sheet(path, marks, holiday, trays):
    """Preview: mark at 256/48/32/24/16 (+ 2x zoom of the small ones), holiday mark, tray glyphs; light and dark."""
    show = (256, 48, 32, 24, 16)
    W, rowh = 1180, 400
    img = Image.new('RGBA', (W, rowh * 2), (255, 255, 255, 255))
    img.paste((32, 33, 36, 255), (0, rowh, W, rowh * 2))
    for row in range(2):
        y = row * rowh + 20
        x = 20
        for s in show:
            img.alpha_composite(marks[s], (x, y))
            x += s + 18
        x += 10
        for s in (32, 24, 16):  # 4x nearest-neighbour zoom of the hinted sizes
            img.alpha_composite(marks[s].resize((s * 4, s * 4), Image.NEAREST), (x, y))
            x += s * 4 + 14
        x = 20
        y2 = y + 300
        for s in (48, 32, 16):
            img.alpha_composite(holiday[s], (x, y2 + 48 - s))
            x += s + 14
        x += 30
        tray = trays['tray' if row == 1 else 'tray-dark']
        trayh = trays['tray-holiday' if row == 1 else 'tray-dark-holiday']
        for s in (16, 20, 24, 32):
            img.alpha_composite(tray[s], (x, y2 + 48 - s))
            x += s + 12
        for s in (16, 24, 32):
            img.alpha_composite(trayh[s], (x, y2 + 48 - s))
            x += s + 12
        x += 20
        for t, s in ((tray, 16), (trayh, 16)):
            img.alpha_composite(t[s].resize((s * 4, s * 4), Image.NEAREST), (x, y2 - 16))
            x += s * 4 + 14
    img.convert('RGB').save(path)


def main():
    renders, art_out, ico_out = sys.argv[1:4]
    sheet_path = sys.argv[4] if len(sys.argv) > 4 else None
    mark = Image.open(os.path.join(renders, 'mark.png')).convert('RGBA')
    mark_h = Image.open(os.path.join(renders, 'mark-holiday.png')).convert('RGBA')
    tile = Image.open(os.path.join(renders, 'tile.png')).convert('RGBA')
    os.makedirs(art_out, exist_ok=True)
    os.makedirs(ico_out, exist_ok=True)
    down(mark, 512).save(os.path.join(art_out, 'mark.png'), optimize=True)
    down(mark_h, 512).save(os.path.join(art_out, 'mark-holiday.png'), optimize=True)

    marks = mark_set(mark, tile)
    holiday = mark_set(mark_h)
    write_ico(os.path.join(ico_out, 'Spruce.ico'), marks)
    write_ico(os.path.join(ico_out, 'Spruce-holiday.ico'), holiday)
    trays = {}
    for name, rgb, hol in (('tray', WHITE, False), ('tray-holiday', WHITE, True),
                           ('tray-dark', DARK, False), ('tray-dark-holiday', DARK, True)):
        trays[name] = {s: tray_glyph(s, rgb, hol) for s in SIZES}
        write_ico(os.path.join(ico_out, name + '.ico'), trays[name])
    if sheet_path:
        sheet(sheet_path, marks, holiday, trays)
    print('brand: marks, 6 icons' + (f', sheet {sheet_path}' if sheet_path else ''))


if __name__ == '__main__':
    main()
