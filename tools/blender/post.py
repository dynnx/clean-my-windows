"""
Post pass for the 3D art (plain python3 + Pillow, run with python3 -I):

  python3 -I tools/blender/post.py glow IN.png MASK.png        soft warm glow around the fairy-light bulbs (in place)
  python3 -I tools/blender/post.py webp IN.png OUT.webp SIZE  resized WebP copy (quality 85) when cwebp is missing
  python3 -I tools/blender/post.py icon IN.png OUT.png SIZE   high-quality downscale for the sidebar glyphs
  python3 -I tools/blender/post.py edges IN.png               fade the alpha to 0 at the frame edge (in place)

Cycles has no bloom, and a transparent film drops any glow the compositor makes outside the objects. heroes.py renders
a second fast pass with only the bulb cores visible (everything else a holdout, so hidden bulbs stay hidden); its
alpha is the glow mask. The mask is blurred twice (tight core + wide halo) and added to both colour and alpha.
"""
import sys

from PIL import Image, ImageChops, ImageFilter


def glow(src, mask_path):
    im = Image.open(src).convert('RGBA')
    r, g, b, a = im.split()
    m = Image.open(mask_path).convert('RGBA').split()[3].point(lambda v: 255 if v > 40 else int(v * 6))
    w, h = im.size
    hits = sum(m.histogram()[129:])
    if hits == 0:
        return 0
    s = w / 1024.0
    core = m.filter(ImageFilter.GaussianBlur(4 * s))
    halo = m.filter(ImageFilter.GaussianBlur(14 * s))
    amt = ImageChops.add(core.point(lambda v: min(255, int(v * 1.4))), halo.point(lambda v: min(255, int(v * 0.8))))
    warm = Image.new('RGB', im.size, (255, 214, 150))
    glow_rgb = ImageChops.multiply(warm, Image.merge('RGB', (amt, amt, amt)))
    rgb = Image.merge('RGB', (r, g, b))
    # where the art is transparent, the glow colour must stand alone (premultiplied-style add)
    rgb = ImageChops.screen(rgb, glow_rgb)
    alpha = ImageChops.lighter(a, amt.point(lambda v: int(v * 0.85)))
    # pixels that were fully transparent get the pure glow colour where the glow reaches, black elsewhere (straight
    # alpha: keep hidden colour black so later resampling does not bleed a warm fringe)
    base_a = a.point(lambda v: 255 if v > 0 else 0)
    glow_only = Image.composite(warm, Image.new('RGB', im.size, (0, 0, 0)), amt.point(lambda v: 255 if v else 0))
    pure = Image.composite(rgb, glow_only, base_a)
    out = Image.merge('RGBA', (*pure.split(), alpha))
    out.save(src)
    return hits


def webp(src, dst, size):
    im = Image.open(src).convert('RGBA')
    im = im.resize((size, size), Image.LANCZOS)
    im.save(dst, 'WEBP', quality=85, method=6, alpha_quality=90)


def icon(src, dst, size):
    im = Image.open(src).convert('RGBA')
    # premultiply before resampling so the soft edge does not pick up dark fringes
    r, g, b, a = im.split()
    pre = Image.merge('RGB', (ImageChops.multiply(r, a), ImageChops.multiply(g, a), ImageChops.multiply(b, a)))
    pre = pre.resize((size, size), Image.LANCZOS)
    a2 = a.resize((size, size), Image.LANCZOS)
    pr, pg, pb = pre.split()

    def unpre(c):
        cp, ap = c.load(), a2.load()
        o = Image.new('L', (size, size))
        op = o.load()
        for y in range(size):
            for x in range(size):
                av = ap[x, y]
                op[x, y] = min(255, int(cp[x, y] * 255 / av)) if av else 0
        return o

    out = Image.merge('RGBA', (unpre(pr), unpre(pg), unpre(pb), a2))
    out.save(dst)


def edges(src, band=0.035, floor=6):
    """Shadow catcher and haze leave a little alpha all the way to the frame edge (up to ~35/255), which shows as a
    faint square behind the art on a dark background. Fade alpha to 0 over the outer `band` of the frame (smoothstep)
    and drop the near-transparent noise below `floor`."""
    im = Image.open(src).convert('RGBA')
    w, h = im.size
    bw, bh = max(1, int(w * band)), max(1, int(h * band))

    def ramp(n, b):
        out = []
        for i in range(n):
            d = min(i, n - 1 - i)
            t = min(1.0, d / b)
            out.append(t * t * (3 - 2 * t))
        return out

    rx, ry = ramp(w, bw), ramp(h, bh)
    mask = Image.new('L', (w, h))
    mask.putdata([int(255 * rx[x] * ry[y]) for y in range(h) for x in range(w)])
    a = ImageChops.multiply(im.getchannel('A'), mask).point(lambda v: 0 if v < floor else v)
    im.putalpha(a)
    im.save(src, optimize=True)


if __name__ == '__main__':
    cmd = sys.argv[1]
    if cmd == 'glow':
        n = glow(sys.argv[2], sys.argv[3])
        print(f'glow: {n} bulb pixels')
    elif cmd == 'edges':
        edges(sys.argv[2])
    elif cmd == 'webp':
        webp(sys.argv[2], sys.argv[3], int(sys.argv[4]))
    elif cmd == 'icon':
        icon(sys.argv[2], sys.argv[3], int(sys.argv[4]))
