"""
Contact sheet for the 3D art: each hero PNG at ~330 px on a CleanMyMac-like violet gradient, optionally next to a
reference crop, so the set can be judged side by side.  Plain python3 + Pillow (run with python3 -I).

  python3 -I tools/blender/contact_sheet.py OUT.png [--ref ref.png --ref-box x0,y0,x1,y1] [--size 330] [--cols 4]
         [--bg module] IMG [IMG ...]

--bg module tints each cell with that picture's own module gradient (DESIGN.md §3) instead of the violet one.
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

MODULE_BG = {
    'smart': ('#3B1E8F', '#C2378B'), 'cleanup': ('#0B6E4F', '#35C27E'), 'protection': ('#7A1230', '#F0525E'),
    'privacy': ('#7A1230', '#F0525E'), 'performance': ('#1A2A8C', '#7B5CFF'), 'applications': ('#0B4F9C', '#27B4E8'),
    'clutter': ('#0E5A6B', '#3FD1C1'), 'lens': ('#8A3B0B', '#F5A524'), 'tweaks': ('#2B2F3A', '#5B6578'),
}
MODULE_BG_HOLIDAY = {
    'smart': ('#0F3D2E', '#B3122E'), 'cleanup': ('#0B4A36', '#2E9C6A'), 'protection': ('#5E0B1D', '#D7263D'),
    'privacy': ('#5E0B1D', '#D7263D'), 'performance': ('#0D1B4C', '#3D63DD'), 'applications': ('#123A63', '#5AB6E6'),
    'clutter': ('#103F44', '#58C9B9'), 'lens': ('#6B2A06', '#E8A33D'), 'tweaks': ('#22262E', '#4A5160'),
}


def hexrgb(h):
    h = h.lstrip('#')
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def gradient(w, h, a='#5a1d8c', b='#12043c'):
    """Linear gradient top-left -> bottom-right."""
    A, B = hexrgb(a), hexrgb(b)
    small = Image.new('RGB', (64, 64))
    px = small.load()
    for y in range(64):
        for x in range(64):
            t = (x + y) / 126
            px[x, y] = tuple(int(A[i] + (B[i] - A[i]) * t) for i in range(3))
    return small.resize((w, h), Image.BILINEAR)


def main():
    args = sys.argv[1:]
    out = args.pop(0)
    ref, box, size, cols, bg = None, None, 330, 4, 'violet'
    imgs = []
    while args:
        a = args.pop(0)
        if a == '--ref':
            ref = args.pop(0)
        elif a == '--ref-box':
            box = tuple(int(v) for v in args.pop(0).split(','))
        elif a == '--size':
            size = int(args.pop(0))
        elif a == '--cols':
            cols = int(args.pop(0))
        elif a == '--bg':
            bg = args.pop(0)
        else:
            imgs.append(a)
    cell = int(size * 1.25)
    cells = []
    if ref:
        r = Image.open(ref).convert('RGB')
        if box:
            r = r.crop(box)
        r.thumbnail((cell, cell))
        cells.append((r, 'reference'))
    for p in imgs:
        name = os.path.basename(p).rsplit('.', 1)[0]
        key = name.replace('-holiday', '')
        if bg == 'module' and key in MODULE_BG:
            c = (MODULE_BG_HOLIDAY if name.endswith('-holiday') else MODULE_BG)[key]
            g = gradient(cell, cell, c[0], c[1])
        else:
            g = gradient(cell, cell)
        im = Image.open(p).convert('RGBA')
        im = im.resize((size, size), Image.LANCZOS)
        g.paste(im, ((cell - size) // 2, (cell - size) // 2), im)
        cells.append((g, name))
    rows = (len(cells) + cols - 1) // cols
    sheet = Image.new('RGB', (cols * cell, rows * (cell + 22)), (20, 10, 40))
    d = ImageDraw.Draw(sheet)
    for i, (im, name) in enumerate(cells):
        x, y = (i % cols) * cell, (i // cols) * (cell + 22)
        sheet.paste(im, (x + (cell - im.width) // 2, y + (cell - im.height) // 2))
        d.text((x + 8, y + cell + 4), name, fill=(230, 220, 255))
    sheet.save(out)


if __name__ == '__main__':
    main()
