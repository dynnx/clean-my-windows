"""
Spruce sidebar icons: small 3D glyphs in pale frosted plastic (white to light lavender), no tile behind, no shadow.

  blender -b --factory-startup -P tools/blender/sidebar.py -- --key smart --out file.png [--res 384] [--samples 96]

Rendered large and scaled down to 96 px by post.py (icon), so the soft edges stay clean.
Keys: smart cleanup protection performance applications clutter lens tweaks recommendations settings.
"""
import math
import os
import sys

sys.dont_write_bytecode = True  # keep tools/blender free of __pycache__
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import spruce3d as K  # noqa: E402
import heroes as H  # noqa: E402


def mats():
    body = K.plastic('icon', '#ffffff', '#d8cbff', rough=0.3, coat=0.6, sss=0.35, lo=0.0, hi=1.0)
    deep = K.plastic('icon_deep', '#efe8ff', '#bba8f5', rough=0.3, coat=0.6, sss=0.3)
    glass = K.frosted('icon_glass', '#f4eeff', rough=0.3)
    return body, deep, glass


def smart(b, d, g):
    K.rbox('screen', (2.0, 0.2, 1.35), (0, 0, 1.2), r=0.14, mat=b)
    K.rbox('face', (1.72, 0.05, 1.07), (0, -0.1, 1.2), r=0.08, mat=d)
    K.rbox('neck', (0.36, 0.14, 0.5), (0, 0.06, 0.38), r=0.06, mat=b)
    K.rbox('foot', (1.0, 0.45, 0.12), (0, 0.06, 0.08), r=0.06, mat=b)


def cleanup(b, d, g):
    K.sphere('ball', 0.9, (0, 0, 0.9), mat=b)
    K.sphere('ball2', 0.36, (0.95, -0.25, 1.62), mat=d)
    K.sphere('ball3', 0.2, (-0.95, -0.2, 1.65), mat=d)


def protection(b, d, g):
    S = 1.05
    K.extrude('shield', [(x * S, y * S) for x, y in H.shield_pts()], 0.42, (0, 0, 1.1), rot=(90, 0, 0), bevel=0.18,
              mat=b)
    K.extrude('face', [(x * S * 0.7, y * S * 0.7) for x, y in H.shield_pts()], 0.1, (0, -0.21, 1.1), rot=(90, 0, 0),
              bevel=0.045, mat=d)


def performance(b, d, g):
    R = 1.0
    K.cyl('dial', R, 0.36, (0, 0, R), rot=(90, 0, 0), mat=b, bevel=0.15)
    K.cyl('face', R * 0.74, 0.05, (0, -0.18, R), rot=(90, 0, 0), mat=d, bevel=0.02)
    needle = [(0, -0.08), (0.62, -0.025), (0.66, 0), (0.62, 0.025), (0, 0.08), (-0.1, 0)]
    K.extrude('needle', needle, 0.08, (0, -0.25, R), rot=(90, -40, 0), bevel=0.03, mat=b)
    K.cyl('hub', 0.13, 0.12, (0, -0.27, R), rot=(90, 0, 0), mat=b, bevel=0.05)


def applications(b, d, g):
    for i, (x, z) in enumerate(((-0.52, 1.55), (0.52, 1.55), (-0.52, 0.5), (0.52, 0.5))):
        K.squircle(f'tile{i}', 0.9, 0.9, 0.24, (x, 0, z), rot=(90, 0, 0), mat=b if i != 1 else d)


def clutter(b, d, g):
    K.rbox('back', (2.0, 0.16, 1.4), (0, 0.1, 0.8), r=0.07, mat=d)
    K.rbox('tab', (0.75, 0.16, 0.4), (-0.6, 0.1, 1.5), r=0.07, mat=d)
    K.rbox('paper', (1.75, 0.04, 1.3), (0.02, -0.02, 0.85), rot=(0, 2, 0), r=0.03, mat=K.plastic('paper', '#ffffff'))
    K.rbox('front', (2.0, 0.16, 1.08), (0, -0.14, 0.62), rot=(-6, 0, 0), r=0.07, mat=b)


def lens(b, d, g):
    parts = [K.torus('rim', 0.62, 0.15, (0, 0, 0), mat=b),
             K.cyl('glass', 0.6, 0.1, (0, 0, 0), mat=g, bevel=0.04),
             K.cyl('handle', 0.15, 0.85, (0.98, 0, 0), rot=(0, 90, 0), mat=b, bevel=0.12)]
    K.group('mg', parts, (-0.2, 0, 1.15), (90, 40, 0))


def tweaks(b, d, g):
    for i, v in enumerate((0.7, 0.3, 0.55)):
        z = 1.75 - i * 0.62
        K.rbox(f'track{i}', (2.0, 0.16, 0.2), (0, 0.05, z), r=0.09, mat=d)
        K.cyl(f'knob{i}', 0.24, 0.3, (-1.0 + 2.0 * v, -0.05, z), rot=(90, 0, 0), mat=b, bevel=0.09)


def recommendations(b, d, g):
    K.sphere('bulb', 0.78, (0, 0, 1.45), mat=b)
    K.cyl('neck', 0.38, 0.4, (0, 0, 0.62), mat=b, bevel=0.06)
    for i in range(3):
        K.torus(f'ring{i}', 0.38, 0.06, (0, 0, 0.32 + 0.14 * i), mat=d)
    K.sphere('tip', 0.18, (0, 0, 0.16), scale=(1, 1, 0.6), mat=d)


def settings(b, d, g):
    gm = b
    pts = []
    teeth = 9
    R = 1.0
    for i in range(teeth * 4):
        a = 2 * math.pi * i / (teeth * 4)
        r = R if (i % 4) in (1, 2) else R * 0.78
        pts.append((r * math.cos(a), r * math.sin(a)))
    K.extrude('gear', pts, 0.36, (0, 0, R), rot=(90, 0, 0), bevel=0.1, mat=gm)
    K.cyl('hub', 0.34, 0.42, (0, 0, R), rot=(90, 0, 0), mat=d, bevel=0.1)


ICONS = {'smart': smart, 'cleanup': cleanup, 'protection': protection, 'performance': performance,
         'applications': applications, 'clutter': clutter, 'lens': lens, 'tweaks': tweaks,
         'recommendations': recommendations, 'settings': settings}


def main():
    argv = sys.argv[sys.argv.index('--') + 1:]
    a = dict(zip(argv[0::2], argv[1::2]))
    K.reset(int(a.get('--res', 384)), int(a.get('--samples', 96)))
    K.world(strength=0.45)
    b, d, g = mats()
    ICONS[a['--key']](b, d, g)
    K.studio(rim='#c9b8ff', rim_power=700, target=(0, 0, 1.0))
    cam = K.camera(az=-14, el=10, target=(0, 0, 1.0), lens=85)
    K.frame(cam, fill=0.86)
    K.no_glass_shadows()
    K.render(a['--out'])


if __name__ == '__main__':
    main()
