"""
Spruce hero art: one big glossy 3D picture per module (DESIGN.md §4), plus a holiday version (§7).

  blender -b --factory-startup -P tools/blender/heroes.py -- --key smart [--holiday] --out file.png
          [--res 1024] [--samples 160]

Keys: smart cleanup protection performance applications clutter lens tweaks privacy.
All subjects are our own (no MacPaw art, no Apple or Microsoft marks). Shared kit: spruce3d.py.
"""
import math
import os
import random
import sys

sys.dont_write_bytecode = True  # keep tools/blender free of __pycache__
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import spruce3d as K  # noqa: E402

# per-module palette: body top/bottom, accent, light accent, rim light
PAL = {
    'smart': dict(top='#f58ad8', bot='#c23aa4', acc='#9a2fc0', soft='#ffd2f1', rim='#b9a4ff'),
    'cleanup': dict(top='#8ce8bb', bot='#22a86b', acc='#178a57', soft='#dcfbe9', rim='#a8f0ff'),
    'protection': dict(top='#ff9aa6', bot='#e0405a', acc='#c72d48', soft='#ffd6dc', rim='#ffb3d9'),
    'performance': dict(top='#b3a6ff', bot='#6a54ea', acc='#4b36d6', soft='#e6e1ff', rim='#9fd0ff'),
    'applications': dict(top='#9fd8ff', bot='#2f8fe0', acc='#1f6fc0', soft='#dff2ff', rim='#b6c8ff'),
    'clutter': dict(top='#94ece2', bot='#1fae9f', acc='#11897d', soft='#dcfaf6', rim='#a8e4ff'),
    'lens': dict(top='#ffd27a', bot='#ee9122', acc='#c96c0c', soft='#fff0d2', rim='#ffc6a0'),
    'tweaks': dict(top='#dfe5f0', bot='#8794ad', acc='#55648a', soft='#f4f6fa', rim='#b9c8ff'),
    'privacy': dict(top='#ffb0cb', bot='#d84a7e', acc='#b8346a', soft='#ffe0eb', rim='#c9b0ff'),
}

TILE_COLORS = [('#ffc85e', '#f29a26'), ('#7fe0ae', '#27ad6c'), ('#7cc4ff', '#2f86ea'), ('#ff8fa8', '#e8466c'),
               ('#b9a2ff', '#7a58ee'), ('#ffdc7a', '#eeae2a')]


def white_glyph_mat():
    return K.plastic('glyph', '#ffffff', rough=0.25, coat=0.8, sss=0.35)


def app_tile(name, size, loc, rot, colors, glyph='circle', depth=None):
    """A glossy rounded app tile with a soft white glyph on its face (local +Z = face)."""
    depth = depth or size * 0.2
    body = K.plastic(name + '_m', colors[0], colors[1], rough=0.28, coat=0.9, sss=0.2, axis='Y')
    t = K.squircle(name, size, size, depth, (0, 0, 0), mat=body)
    g = white_glyph_mat()
    z = depth / 2 + size * 0.01
    s = size
    parts = [t]
    if glyph == 'circle':
        parts.append(K.cyl(name + '_g', s * 0.2, s * 0.06, (0, 0, z), mat=g, bevel=s * 0.025))
    elif glyph == 'ring':
        parts.append(K.torus(name + '_g', s * 0.19, s * 0.05, (0, 0, z), mat=g, scale=(1, 1, 0.6)))
    elif glyph == 'bars':
        for i, h in enumerate((0.22, 0.38, 0.3)):
            parts.append(K.rbox(f'{name}_g{i}', (s * 0.11, s * h, s * 0.06), ((i - 1) * s * 0.17, (h - 0.38) * s / 2,
                                                                                  z), r=s * 0.045, mat=g))
    elif glyph == 'play':
        pts = [(-0.12 * s, -0.16 * s), (0.18 * s, 0), (-0.12 * s, 0.16 * s)]
        parts.append(K.extrude(name + '_g', pts, s * 0.06, (s * 0.02, 0, z), bevel=s * 0.025, mat=g,
                               smooth_curve=False))
    elif glyph == 'note':
        parts.append(K.rbox(name + '_g', (s * 0.36, s * 0.42, s * 0.05), (0, 0, z), r=s * 0.05, mat=g))
        line = K.plastic(name + '_ln', colors[1], rough=0.3, coat=0.5, sss=0)
        for i in range(3):
            parts.append(K.rbox(f'{name}_l{i}', (s * (0.24 if i < 2 else 0.15), s * 0.04, s * 0.02),
                                (-(0.0 if i < 2 else 0.045) * s, (0.1 - 0.09 * i) * s, z + s * 0.028), r=s * 0.015,
                                mat=line))
    elif glyph == 'heart':
        # two round lobes and a square turned 45°, the classic heart construction (no cusp artefacts)
        for i, x in enumerate((-0.085, 0.085)):
            parts.append(K.cyl(f'{name}_g{i}', s * 0.12, s * 0.06, (x * s, 0.045 * s, z), mat=g, bevel=s * 0.025))
        parts.append(K.rbox(name + '_g2', (s * 0.24, s * 0.24, s * 0.06), (0, -0.04 * s, z), rot=(0, 0, 45),
                            r=s * 0.03, mat=g))
    return K.group(name + '_grp', parts, loc, rot)


def bubbles(prefix, spots, film=480):
    m = K.glass(prefix + '_film', '#ffffff', rough=0.0, ior=1.33, thin=True, film=film)
    return [K.sphere(f'{prefix}{i}', r, loc, mat=m) for i, (loc, r) in enumerate(spots)]


def santa_hat(name, s, loc, rot=(0, 0, 0)):
    """A soft floppy Santa hat: a metaball cone that bends over to one side, fur rim and pompom."""
    red = K.plastic(name + '_red', '#e8344a', '#b3122e', rough=0.6, coat=0.05, sss=0.1, sheen=0.6)
    fur = K.snow_mat()
    balls = []
    n = 16
    for i in range(n):
        t = i / (n - 1)
        ang = t * t * math.radians(115)
        x = 0.55 * s * math.sin(ang) * t
        z = 0.12 * s + 0.75 * s * t - 0.25 * s * t ** 3
        r = 0.36 * s * (1 - t) + 0.05 * s
        balls.append((x, 0, z, r))
    cone = K.blobs(name + '_cone', balls, red, resolution=0.01 * s / 0.6 if s < 0.6 else 0.015, threshold=0.6)
    rim = K.torus(name + '_rim', 0.38 * s, 0.11 * s, (0, 0, 0.08 * s), mat=fur)
    tip = balls[-1]
    pom = K.sphere(name + '_pom', 0.12 * s, (tip[0] + 0.04 * s, 0, tip[2] - 0.08 * s), mat=fur)
    return K.group(name + '_g', [cone, rim, pom], loc, rot)


# ======================================================================================================================
# subjects. Each returns (camera kwargs, holiday hook). Ground is z = 0; subjects are about 3 units wide.


def smart(p, holiday):
    # Deep, saturated magenta like CleanMyMac's 2024 art: hot pink on top running to violet-magenta below, little
    # subsurface (it whitens pastels), strong clear coat for the glossy depth.
    body = K.plastic('body', '#ff4cbf', '#86189a', rough=0.26, coat=1.0, sss=0.06, lo=0.0, hi=1.0)
    back = K.plastic('back', '#d94bb8', '#6a1584', rough=0.3, coat=0.8, sss=0.06)
    screen = K.plastic('screen', '#f45ccc', '#9424a6', rough=0.08, coat=1.0, sss=0.05, axis='Z', lo=0.0, hi=1.0)
    acrylic = K.frosted('acrylic', '#f3e6ff', rough=0.12)
    base_m = K.plastic('base', '#fff0fa', '#e7b4dc', rough=0.22, coat=0.9, sss=0.25)
    W, H, Z0 = 3.0, 2.0, 0.72
    zc = Z0 + H / 2
    K.rbox('monitor', (W, 0.2, H), (0, 0, zc), r=0.1, mat=body)
    K.rbox('monitor_back', (W * 0.74, 0.34, H * 0.7), (0, 0.14, zc - 0.05), r=0.16, mat=back)
    K.rbox('screen', (W - 0.2, 0.04, H - 0.2), (0, -0.09, zc), r=0.07, mat=screen, seg=6)
    # stand: clear acrylic neck + soft oval foot
    K.rbox('neck', (0.7, 0.14, Z0 + 0.3), (0, 0.24, (Z0 + 0.3) / 2 + 0.02), rot=(-5, 0, 0), r=0.06, mat=acrylic)
    K.cyl('foot', 1.0, 0.1, (0, 0.2, 0.05), mat=base_m, bevel=0.05)
    K.SUBJECT[-1].scale = (1.0, 0.56, 1.0)
    # app tiles floating in front of the screen
    zt = zc + 0.05
    app_tile('t1', 0.62, (-0.7, -0.36, zt + 0.25), (80, 0, -10), TILE_COLORS[1], 'bars')
    app_tile('t2', 0.7, (0.12, -0.45, zt - 0.12), (84, 0, 5), TILE_COLORS[2], 'ring')
    app_tile('t3', 0.54, (0.82, -0.34, zt + 0.42), (78, 0, 14), TILE_COLORS[0], 'note')
    # props at the base, clustered in front of the foot
    app_tile('t4', 0.5, (-1.05, -0.62, 0.26), (76, 0, 16), TILE_COLORS[3], 'heart')
    app_tile('t5', 0.42, (-0.42, -0.85, 0.05), (4, -2, -20), TILE_COLORS[4], 'play', depth=0.1)
    bubbles('bub', [((-1.45, -0.42, 0.2), 0.2), ((-1.58, -0.88, 0.1), 0.1), ((0.55, -0.95, 0.08), 0.08)])
    broom((1.38, -0.5, 0.0), lean_to=(1.32, -0.08, zc + H / 2 - 0.1), s=1.5)
    if holiday:
        lights_path = []
        xs = [-1.5, -0.95, -0.38, 0.2, 0.78, 1.36]
        zt_ = zc + H / 2
        for i, x in enumerate(xs):
            lights_path.append((x, -0.13, zt_ + 0.03))
            if i < len(xs) - 1:
                lights_path.append(((x + xs[i + 1]) / 2, -0.2, zt_ - 0.26 - 0.06 * (i % 2)))
        lights_path += [(1.55, -0.05, zt_ - 0.3), (1.56, -0.2, zt_ - 0.8), (1.48, -0.24, zt_ - 1.3),
                        (1.56, -0.16, zt_ - 1.7), (1.2, -0.55, 0.45), (0.75, -0.8, 0.03), (0.1, -1.0, 0.02)]
        K.fairy_lights('fl', lights_path, bulbs=36, seed=4)
        K.snow_cap('snow_top', -W / 2 + 0.06, W / 2 - 0.06, 0.0, zc + H / 2, depth=0.24, thick=0.08, seed=2)
        santa_hat('hat', 0.95, (-W / 2 + 0.38, 0.0, zc + H / 2 + 0.03), rot=(0, -14, 0))
        K.gingerbread('gb', 0.45, (-0.95, -1.05, 0.36), rot=(78, 0, 10))
        K.bauble('bb1', 0.17, (-1.7, -1.05, 0.17), '#d7263d')
        K.bauble('bb2', 0.13, (1.85, -0.95, 0.13), '#e8b84a')
        K.fir_sprig('fir', 0.9, (-1.95, -0.25, 0.0), rot=(0, 0, -30))
    return dict(az=-14, el=20, target=(0, 0, 1.2), fill=0.92)


def broom(foot, lean_to, s=1.0):
    """A broom: pale handle leaning on the monitor, a straw-yellow bristle head standing on the ground."""
    import bpy
    from mathutils import Vector
    handle_m = K.plastic('broom_handle', '#fff6fb', '#e6d2f5', rough=0.22, coat=0.9, sss=0.3)
    band_m = K.plastic('broom_band', '#9b7bf0', '#6b4bd8', rough=0.25, coat=0.9, sss=0.1)
    straw = K.plastic('broom_straw', '#ffe3a1', '#e6a64a', rough=0.5, coat=0.2, sss=0.35, lo=0.0, hi=1.0)
    f = Vector(foot)
    top = Vector(lean_to)
    axis = (top - f).normalized()
    head_len = 0.62 * s
    h0 = f + axis * (head_len - 0.04)
    K.tube('handle', [tuple(h0), tuple(top + axis * 0.05)], 0.045 * s, handle_m, smooth=False, bevel_res=6)
    K.sphere('handle_cap', 0.065 * s, tuple(top + axis * 0.07), mat=band_m)
    # bristles: a fan of thin rounded strands, merged into one mesh
    import bmesh
    from mathutils import Matrix
    rng = random.Random(11)
    bm = bmesh.new()
    n = 70
    for i in range(n):
        u = (i + rng.random()) / n * 2 - 1  # -1..1 across the fan
        w = rng.uniform(-1, 1)
        spread = 0.34 * s
        base = Vector((u * 0.12 * s, w * 0.05 * s, head_len * 0.75))
        tip = Vector((u * spread, w * 0.11 * s, 0.015))
        d = tip - base
        ln = d.length
        res = bmesh.ops.create_cone(bm, cap_ends=True, segments=8, radius1=0.016 * s, radius2=0.012 * s, depth=ln)
        m = Matrix.Translation((base + tip) / 2) @ d.to_track_quat('Z', 'Y').to_matrix().to_4x4()
        bmesh.ops.transform(bm, matrix=m, verts=res['verts'])
    me = bpy.data.meshes.new('bristles')
    bm.to_mesh(me)
    bm.free()
    br = bpy.data.objects.new('bristles', me)
    bpy.context.scene.collection.objects.link(br)
    K._finish(br, straw)
    collar = K.rbox('broom_collar', (0.3 * s, 0.14 * s, 0.2 * s), (0, 0, head_len * 0.78), r=0.06 * s, mat=band_m)
    ferrule = K.cyl('broom_ferrule', 0.06 * s, 0.16 * s, (0, 0, head_len * 0.95), mat=band_m, bevel=0.02 * s)
    # orient the head along the handle axis (rotate local Z to axis), keep the fan roughly facing the camera
    q = axis.to_track_quat('Z', 'Y')
    e = K.group('broom_head', [br, collar, ferrule], tuple(f), (0, 0, 0))
    e.rotation_euler = q.to_euler()
    e.rotation_euler.z += math.radians(0)
    return e



def check_badge(name, r, loc, rot, color=('#8fe3b9', '#2fae72')):
    m = K.plastic(name + '_m', color[0], color[1], rough=0.25, coat=0.9, sss=0.2, axis='Y')
    disc = K.cyl(name, r, r * 0.38, (0, 0, 0), mat=m, bevel=r * 0.16)
    g = white_glyph_mat()
    tick = K.tube(name + '_tick', [(-0.42 * r, 0.02 * r, r * 0.2), (-0.12 * r, -0.3 * r, r * 0.2),
                                   (0.45 * r, 0.32 * r, r * 0.2)], r * 0.1, g, smooth=False)
    return K.group(name + '_g', [disc, tick], loc, rot)


def key_prop(name, s, loc, rot, color='#f2d08a'):
    m = K.metal(name + '_m', color, rough=0.2, coat=0.6)
    ring = K.torus(name + '_ring', 0.22 * s, 0.07 * s, (0, 0, 0), mat=m, scale=(1, 1, 0.9))
    shaft = K.cyl(name + '_shaft', 0.055 * s, 0.75 * s, (0.6 * s, 0, 0), rot=(0, 90, 0), mat=m, bevel=0.02 * s)
    t1 = K.rbox(name + '_t1', (0.09 * s, 0.2 * s, 0.07 * s), (0.82 * s, -0.11 * s, 0), r=0.025 * s, mat=m)
    t2 = K.rbox(name + '_t2', (0.09 * s, 0.14 * s, 0.07 * s), (0.66 * s, -0.08 * s, 0), r=0.025 * s, mat=m)
    return K.group(name + '_g', [ring, shaft, t1, t2], loc, rot)


def padlock(name, s, loc, rot, body_top='#fffaf6', body_bot='#f1dbe4', acc='#c72d48', open_=False):
    body_m = K.plastic(name + '_body', body_top, body_bot, rough=0.22, coat=1.0, sss=0.35)
    sh_m = K.metal(name + '_sh', '#ece6f6', rough=0.16, coat=0.5)
    hole_m = K.plastic(name + '_hole', acc, rough=0.3, coat=0.8, sss=0.1)
    body = K.rbox(name + '_b', (1.0 * s, 0.42 * s, 0.82 * s), (0, 0, 0), r=0.2 * s, mat=body_m)
    lift = 0.25 * s if open_ else 0
    pts = []
    for i in range(13):
        a = math.pi * i / 12
        pts.append((0.3 * s * math.cos(a), 0, 0.42 * s + lift + 0.3 * s * math.sin(a)))
    pts = [(0.3 * s, 0, 0.1 * s + lift)] + pts + [(-0.3 * s, 0, 0.1 * s)]
    sh = K.tube(name + '_shk', pts, 0.085 * s, sh_m, smooth=False)
    kh1 = K.cyl(name + '_kh1', 0.095 * s, 0.06 * s, (0, -0.21 * s, 0.07 * s), rot=(90, 0, 0), mat=hole_m,
                bevel=0.02 * s)
    kh2 = K.rbox(name + '_kh2', (0.08 * s, 0.06 * s, 0.24 * s), (0, -0.21 * s, -0.07 * s), r=0.03 * s, mat=hole_m)
    return K.group(name + '_g', [body, sh, kh1, kh2], loc, rot)



def shield_pts(w=0.95, top=1.0, bottom=1.08, rc=0.2, n=10):
    """A classic shield outline: flat top with rounded corners, straight upper sides, curved sides to a point."""
    right = []
    # top edge from the centre to the right corner
    for i in range(n):
        x = (w - rc) * i / n
        right.append((x, top + 0.035 * (1 - (x / w) ** 2)))
    for i in range(n + 1):
        a = math.radians(90 - 90 * i / n)
        right.append((w - rc + rc * math.cos(a), top - rc + rc * math.sin(a)))
    ym = 0.12
    right.append((w, ym + 0.2))
    # quadratic bezier (w, ym) -> control (w, -0.62) -> tip (0, -bottom)
    for i in range(1, 3 * n + 1):
        t = i / (3 * n)
        p0, p1, p2 = (w, ym), (w * 0.96, -bottom * 0.58), (0, -bottom)
        x = (1 - t) ** 2 * p0[0] + 2 * (1 - t) * t * p1[0] + t * t * p2[0]
        y = (1 - t) ** 2 * p0[1] + 2 * (1 - t) * t * p1[1] + t * t * p2[1]
        right.append((x, y))
    left = [(-x, y) for x, y in reversed(right[:-1])]
    pts = right + left[:-1]
    # outline must go one way round: right side runs clockwise, so reverse the whole list
    return list(reversed(pts))


def protection(p, holiday):
    body = K.plastic('shield', p['top'], p['bot'], rough=0.28, coat=0.6, sss=0.15, axis='Y', lo=0.05, hi=0.95)
    face = K.plastic('face', p['soft'], '#f27286', rough=0.2, coat=0.8, sss=0.15, axis='Y')
    S = 1.3
    zc = 1.5
    K.extrude('shield', [(x * S, y * S) for x, y in shield_pts()], 0.46, (0, 0, zc), rot=(90, 0, 0), bevel=0.2,
              mat=body)
    K.extrude('shield_face', [(x * S * 0.78, y * S * 0.78 - 0.02) for x, y in shield_pts()], 0.12, (0, -0.22, zc),
              rot=(90, 0, 0), bevel=0.055, mat=face)
    padlock('lock', 1.0, (0, -0.5, zc - 0.02), (0, 0, 0), acc=p['acc'])
    # ground props
    key_prop('key', 0.95, (-1.3, -0.8, 0.065), (0, 0, 28))
    check_badge('badge', 0.34, (1.3, -0.62, 0.35), (78, 0, -18))
    bubbles('bub', [((1.72, -0.15, 0.15), 0.15), ((-1.72, -0.1, 0.12), 0.12)])
    plinth = K.plastic('plinth', '#fff1f3', '#f2bcc6', rough=0.25, coat=0.7, sss=0.15)
    K.cyl('plinth', 0.9, 0.18, (0, 0.05, 0.09), mat=plinth, bevel=0.08)
    K.SUBJECT[-1].scale = (1, 0.62, 1)
    if holiday:
        top = zc + 1.0 * S
        path = K.helix_path((0, 0.0, 0), 1.35, 0.5, 0.35, top - 0.05, turns=1.75, phase=-1.9, n=46, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=36, seed=6)
        K.snow_cap('snow', -1.05, 1.05, 0.0, top + 0.02, depth=0.4, thick=0.08, seed=3)
        K.gingerbread('gb', 0.45, (1.6, -0.9, 0.36), rot=(78, 0, -16))
        K.bauble('bb1', 0.16, (-1.85, -0.8, 0.16), '#e8b84a')
        K.fir_sprig('fir', 0.85, (-1.9, 0.3, 0.0), rot=(0, 0, -50))
    return dict(az=-14, el=12, target=(0, 0, 1.2))


def cleanup(p, holiday):
    foam_m = K.plastic('sponge', '#ffe58f', '#f2b23c', rough=0.8, coat=0.0, sss=0.3)
    K.add_bump(foam_m, 9, 0.9, 'voronoi')
    scrub = K.plastic('scrub', '#57c98c', '#1f8f5a', rough=0.75, coat=0.05, sss=0.15)
    K.add_bump(scrub, 70, 0.5)
    soap_b = K.plastic('soap_b', '#e6fff2', p['top'], rough=0.12, coat=1.0, sss=0.6, lo=0.0, hi=1.0)
    soap = K.plastic('soap', '#ffffff', '#d4f7e6', rough=0.15, coat=1.0, sss=0.5)
    sponge = [K.rbox('sponge', (1.75, 1.05, 0.62), (0, 0, 0.31), r=0.16, mat=foam_m),
              K.rbox('scrub', (1.75, 1.05, 0.2), (0, 0, 0.7), r=0.08, mat=scrub)]
    K.group('sponge_g', sponge, (0.55, 0.45, 0), (0, 0, 14))
    soap_parts = [K.rbox('soap', (1.4, 0.88, 0.52), (0, 0, 0.26), r=0.25, mat=soap_b),
                  K.cyl('soap_mark', 0.36, 0.05, (0, 0, 0.52), mat=soap, bevel=0.02)]
    K.SUBJECT[-1].scale = (1.35, 0.75, 1)
    K.group('soap_g', soap_parts, (-0.5, -0.55, 0), (0, 0, -16))
    snow = K.plastic('foam', '#ffffff', rough=0.4, coat=0.2, sss=0.6)
    rng = random.Random(4)
    balls = [(-0.75 + rng.uniform(-0.35, 0.3), -0.45 + rng.uniform(-0.2, 0.2), 0.55 + rng.uniform(0, 0.08),
              rng.uniform(0.1, 0.18)) for _ in range(10)]
    balls += [(0.5 + rng.uniform(-0.55, 0.5), 0.45 + rng.uniform(-0.3, 0.3), 0.82 + rng.uniform(0, 0.06),
               rng.uniform(0.1, 0.17)) for _ in range(12)]
    K.blobs('foam', balls, snow, resolution=0.015)
    bubbles('bub', [((-0.15, -0.75, 1.1), 0.38), ((0.6, -0.4, 1.55), 0.27), ((-0.9, -0.45, 1.5), 0.2),
                    ((1.15, -0.25, 1.15), 0.17), ((0.15, -0.65, 1.95), 0.13), ((-1.35, -0.8, 0.95), 0.12),
                    ((1.55, -0.6, 0.17), 0.17), ((-1.5, -0.95, 0.12), 0.12), ((0.9, -1.0, 0.09), 0.09)])
    drop = K.glass('drop', '#ffffff', rough=0.02, ior=1.33)
    for i, (x, y) in enumerate([(-1.15, -1.15), (0.35, -1.2), (1.75, 0.05)]):
        K.sphere(f'drop{i}', 0.07, (x, y, 0.035), scale=(1, 1, 0.5), mat=drop)
    if holiday:
        path = K.helix_path((0.05, -0.05, 0), 1.3, 1.0, 0.1, 0.95, turns=1.3, phase=-2.4, n=40, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=30, seed=2)
        K.gingerbread('gb', 0.42, (-1.6, -0.3, 0.34), rot=(80, 0, 20))
        K.bauble('bb1', 0.17, (1.7, -0.95, 0.17), '#d7263d')
        K.candy_cane('cc', 0.85, (1.5, 0.55, 0.05), rot=(0, -62, -40))
        K.fir_sprig('fir', 0.8, (-1.7, 0.7, 0.0), rot=(0, 0, -30))
    return dict(az=-20, el=22, target=(0, 0, 0.8))


def performance(p, holiday):
    body = K.plastic('gauge', p['top'], p['bot'], rough=0.28, coat=0.85, sss=0.25, axis='Z', lo=0.05, hi=0.95)
    face_m = K.plastic('face', '#ffffff', '#ebe6ff', rough=0.2, coat=1.0, sss=0.3, axis='Z')
    tick_m = K.plastic('tick', '#b8aef0', rough=0.3, coat=0.6, sss=0.1)
    needle_m = K.plastic('needle', '#ff8fa8', '#ec4f74', rough=0.22, coat=1.0, sss=0.2)
    hub_m = K.plastic('hub', p['acc'], rough=0.25, coat=1.0, sss=0.1)
    R = 1.3
    zc = 1.5
    K.cyl('gauge', R, 0.42, (0, 0.05, zc), rot=(90, 0, 0), mat=body, bevel=0.17)
    K.cyl('face', R * 0.8, 0.06, (0, -0.19, zc), rot=(90, 0, 0), mat=face_m, bevel=0.025)
    y = -0.235
    a0, a1 = 215, -35
    for i in range(13):
        a = math.radians(a0 + (a1 - a0) * i / 12)
        big = i % 3 == 0
        rr = R * (0.64 if big else 0.67)
        K.rbox(f'tick{i}', (0.05, 0.03, 0.17 if big else 0.1), (rr * math.cos(a), y, zc + rr * math.sin(a)),
               rot=(0, 90 - math.degrees(a), 0), r=0.018, mat=tick_m)
    # coloured speed band
    cols = [('#8fe3b9', '#3fbf82'), ('#ffe39a', '#f2b544'), ('#ff9fb4', '#ec5b7c')]
    for k in range(3):
        s0 = a0 + (a1 - a0) * k / 3 + 2
        s1 = a0 + (a1 - a0) * (k + 1) / 3 - 2
        pts = [(R * 0.76 * math.cos(math.radians(s0 + (s1 - s0) * t / 10)), y + 0.01,
                zc + R * 0.76 * math.sin(math.radians(s0 + (s1 - s0) * t / 10))) for t in range(11)]
        K.tube(f'band{k}', pts, 0.045, K.plastic(f'band{k}', *cols[k], rough=0.25, coat=0.9, sss=0.2))
    na = math.radians(35)
    L = R * 0.66
    needle = [(0, -0.07), (L, -0.018), (L + 0.02, 0), (L, 0.018), (0, 0.07), (-0.16, 0.03), (-0.16, -0.03)]
    K.extrude('needle', needle, 0.06, (0, -0.29, zc), rot=(90, -35, 0), bevel=0.025, mat=needle_m)
    K.cyl('hub', 0.16, 0.12, (0, -0.31, zc), rot=(90, 0, 0), mat=hub_m, bevel=0.05)
    K.cyl('hubcap', 0.07, 0.05, (0, -0.38, zc), rot=(90, 0, 0), mat=face_m, bevel=0.02)
    # foot
    foot = K.plastic('foot', p['top'], '#a89af5', rough=0.25, coat=0.9, sss=0.25)
    K.rbox('foot', (1.5, 0.75, 0.22), (0, 0.05, 0.11), r=0.1, mat=foot)
    K.rbox('neck', (0.5, 0.3, 0.4), (0, 0.08, 0.32), r=0.12, mat=foot)
    # bolt prop
    bolt_m = K.plastic('bolt', '#ffe39a', '#f2a93b', rough=0.22, coat=1.0, sss=0.25, axis='Y')
    bolt = [(0.1, 0.6), (-0.28, -0.05), (-0.02, -0.05), (-0.14, -0.6), (0.3, 0.1), (0.04, 0.1), (0.2, 0.6)]
    K.extrude('bolt', bolt, 0.18, (1.55, -0.45, 0.6), rot=(85, 14, -18), bevel=0.06, mat=bolt_m)
    bubbles('bub', [((-1.6, -0.5, 0.16), 0.16), ((-1.25, -0.95, 0.08), 0.08)])
    check_badge('badge', 0.26, (-1.45, -0.2, 0.27), (80, 0, 20), (TILE_COLORS[2][0], TILE_COLORS[2][1]))
    if holiday:
        path = K.helix_path((0, 0.0, 0), 1.45, 0.5, 0.35, 2.75, turns=1.6, phase=-2.0, n=48, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=34, seed=9)
        K.snow_arc('snow', (0, 0.05, zc), R, 40, 140, thick=0.08, depth=0.4, seed=6)
        K.gingerbread('gb', 0.4, (-1.75, -0.65, 0.32), rot=(80, 0, 18))
        K.bauble('bb1', 0.15, (1.0, -0.95, 0.15), '#d7263d')
        K.fir_sprig('fir', 0.8, (1.2, 0.5, 0.0), rot=(0, 0, 200))
    return dict(az=-14, el=12, target=(0, 0, 1.3))


def open_box(name, w, d, h, wall, mat, loc, rot):
    import bmesh
    import bpy
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co.x *= w
        v.co.y *= d
        v.co.z = (v.co.z + 0.5) * h
    top = [f for f in bm.faces if f.normal.z > 0.9]
    bmesh.ops.delete(bm, geom=top, context='FACES')
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    sol = o.modifiers.new('sol', 'SOLIDIFY')
    sol.thickness = wall
    sol.offset = -1
    bev = o.modifiers.new('bev', 'BEVEL')
    bev.width = wall * 0.45
    bev.segments = 6
    bev.limit_method = 'ANGLE'
    bev.angle_limit = math.radians(40)
    K._place(o, loc, rot)
    return K._finish(o, mat)


def applications(p, holiday):
    box_m = K.plastic('box', p['top'], p['bot'], rough=0.28, coat=0.85, sss=0.25, axis='Z', lo=0.0, hi=1.0)
    inner = K.plastic('box_in', p['soft'], p['top'], rough=0.3, coat=0.6, sss=0.25)
    open_box('box', 2.3, 1.35, 0.95, 0.12, box_m, (0, 0.1, 0), (0, 0, 0))
    K.rbox('box_floor', (2.1, 1.15, 0.05), (0, 0.1, 0.14), r=0.02, mat=inner)
    tiles = [(-0.62, 0.32, 1.25, (-8, 0, -14), 0, 'note'), (0.05, 0.38, 1.42, (-4, 0, 2), 2, 'ring'),
             (0.66, 0.3, 1.2, (-10, 0, 15), 1, 'bars'), (-0.28, -0.05, 1.0, (8, 0, -6), 3, 'heart'),
             (0.42, -0.08, 0.98, (10, 0, 9), 4, 'play')]
    for i, (x, y, z, r, c, g) in enumerate(tiles):
        app_tile(f'tile{i}', 0.72 if i < 3 else 0.6, (x, y, z), (90 + r[0], r[1], r[2]), TILE_COLORS[c], g)
    app_tile('tile_g1', 0.55, (-1.5, -0.65, 0.28), (74, 0, 22), TILE_COLORS[5], 'circle')
    app_tile('tile_g2', 0.48, (1.45, -0.85, 0.05), (2, 0, -18), TILE_COLORS[1], 'note', depth=0.1)
    bubbles('bub', [((1.75, -0.1, 0.14), 0.14), ((-1.9, -0.25, 0.09), 0.09)])
    if holiday:
        path = K.helix_path((0, 0.1, 0), 1.3, 0.85, 0.12, 0.95, turns=1.15, phase=-2.6, n=40, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=30, seed=5)
        K.snow_cap('snow_f', -1.12, 1.12, -0.52, 0.96, depth=0.12, thick=0.05, seed=3)
        K.snow_cap('snow_b', -1.12, 1.12, 0.72, 0.96, depth=0.12, thick=0.05, seed=9)
        K.gingerbread('gb', 0.4, (1.55, -0.45, 0.32), rot=(80, 0, -20))
        K.bauble('bb1', 0.15, (-1.85, -0.95, 0.15), '#d7263d')
        K.bauble('bb2', 0.11, (-1.05, -1.05, 0.11), '#e8b84a')
        K.fir_sprig('fir', 0.85, (-1.75, 0.6, 0.0), rot=(0, 0, -40))
    return dict(az=-18, el=18, target=(0, 0, 0.9))


def folder(name, w, h, d, col, loc, rot, papers=2, photo=False):
    """An upright file folder seen from the front: back plate with a tab, papers peeking out, a shorter front cover."""
    back_m = K.plastic(name + '_bm', col[1], col[2], rough=0.3, coat=0.6, sss=0.15)
    front_m = K.plastic(name + '_fm', col[0], col[1], rough=0.28, coat=0.7, sss=0.15)
    paper_m = K.plastic('paper', '#ffffff', '#eef0f6', rough=0.4, coat=0.3, sss=0.2)
    line_m = K.plastic(name + '_ln', col[1], rough=0.3, coat=0.4, sss=0.1)
    parts = [K.rbox(name + '_back', (w, d, h), (0, 0, h / 2), r=min(0.1, d * 0.48), mat=back_m),
             K.rbox(name + '_tab', (w * 0.36, d, 0.4), (-w / 2 + w * 0.2, 0, h + 0.02), r=min(0.1, d * 0.48),
                    mat=back_m)]
    for i in range(papers):
        ph = h * (0.98 - 0.08 * i)
        y = -d / 2 - 0.03 - 0.035 * i
        parts.append(K.rbox(f'{name}_p{i}', (w * (0.88 - 0.05 * i), 0.025, ph),
                            ((0.05 if i % 2 else -0.04) * w, y, ph / 2 + 0.06), rot=(0, (-3 if i % 2 else 2.5), 0),
                            r=0.012, mat=paper_m))
        for j in range(3):
            parts.append(K.rbox(f'{name}_p{i}l{j}', (w * (0.5 - 0.12 * (j % 2)), 0.012, 0.045),
                                ((0.05 if i % 2 else -0.04) * w - 0.08 * w, y - 0.018, ph - 0.12 - 0.1 * j),
                                rot=(0, (-3 if i % 2 else 2.5), 0), r=0.01, mat=line_m))
    yf = -d / 2 - 0.06 - 0.035 * papers - d / 2
    parts.append(K.rbox(name + '_front', (w, d, h * 0.74), (0, yf, h * 0.37), rot=(-4, 0, 0), r=min(0.1, d * 0.48),
                        mat=front_m))
    if photo:
        frame_m = K.plastic('photo_f', '#ffffff', rough=0.3, coat=0.7, sss=0.15)
        pic = K.plastic('photo_p', '#ffd27a', '#5fb2f5', rough=0.2, coat=0.9, sss=0.1)
        sun = K.plastic('photo_s', '#fff6d8', rough=0.2, coat=0.6, sss=0.2)
        parts.append(K.rbox(name + '_ph', (0.72, 0.035, 0.6), (w * 0.2, yf - 0.06, h * 0.74 + 0.05), rot=(0, -10, 0),
                            r=0.025, mat=frame_m))
        parts.append(K.rbox(name + '_pp', (0.6, 0.02, 0.46), (w * 0.2, yf - 0.085, h * 0.74 + 0.07),
                            rot=(0, -10, 0), r=0.012, mat=pic))
        parts.append(K.sphere(name + '_sun', 0.07, (w * 0.2 + 0.13, yf - 0.1, h * 0.74 + 0.17), scale=(1, 0.3, 1),
                              mat=sun))
    return K.group(name + '_g', parts, loc, rot)


def clutter(p, holiday):
    cols = [(p['top'], '#5fd8c9', p['bot']), ('#e4dcff', '#b9a8f5', '#8a72e8'), ('#a6dcff', '#5cb0f0', '#2f86ea')]
    folder('f1', 2.0, 1.6, 0.16, cols[2], (0.55, 0.65, 0.0), (0, 0, 10), papers=1)
    folder('f2', 2.0, 1.75, 0.16, cols[1], (-0.45, 0.25, 0.0), (0, 0, -8), papers=2)
    folder('f3', 2.15, 1.55, 0.18, cols[0], (0.05, -0.3, 0.0), (0, 0, 3), papers=2, photo=True)
    clip_m = K.metal('clip', '#e7e2f3', rough=0.18)
    clip = [(0, 0), (0.5, 0), (0.56, 0.06), (0.5, 0.12), (0.06, 0.12), (0.02, 0.09), (0.06, 0.04), (0.42, 0.04)]
    K.tube('clip', [(x * 1.3 - 1.45, y * 1.3 - 1.0, 0.025) for x, y in clip], 0.022, clip_m)
    doc_m = K.plastic('doc', '#ffffff', '#eef0f6', rough=0.4, coat=0.3, sss=0.2)
    K.rbox('doc', (0.7, 0.9, 0.03), (1.35, -0.95, 0.015), rot=(0, 0, -18), r=0.02, mat=doc_m)
    bubbles('bub', [((-1.6, -0.55, 0.14), 0.14), ((1.8, -0.3, 0.09), 0.09)])
    if holiday:
        path = K.helix_path((0.05, 0.15, 0), 1.35, 0.85, 0.15, 1.75, turns=1.4, phase=-2.2, n=44, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=32, seed=8)
        K.snow_cap('snow1', -1.4, -0.2, 0.3, 1.92, depth=0.2, thick=0.07, seed=5)
        K.snow_cap('snow2', -0.2, 1.4, 0.7, 1.62, depth=0.2, thick=0.06, seed=6)
        K.gingerbread('gb', 0.42, (-1.65, -0.75, 0.34), rot=(80, 0, 18))
        K.bauble('bb1', 0.16, (1.75, -0.75, 0.16), '#d7263d')
        K.fir_sprig('fir', 0.8, (-1.75, 0.9, 0.0), rot=(0, 0, -30))
    return dict(az=-16, el=16, target=(0, 0, 0.9))


def sector(name, r0, r1, a0, a1, h, mat, z=0.0):
    n = max(6, int(abs(a1 - a0) / 4))
    pts = [(r1 * math.cos(math.radians(a0 + (a1 - a0) * i / n)), r1 * math.sin(math.radians(a0 + (a1 - a0) * i / n)))
           for i in range(n + 1)]
    pts += [(r0 * math.cos(math.radians(a1 - (a1 - a0) * i / n)), r0 * math.sin(math.radians(a1 - (a1 - a0) * i / n)))
            for i in range(n + 1)]
    return K.extrude(name, pts, h, (0, 0, z + h / 2), bevel=min(0.05, h * 0.4, (r1 - r0) * 0.3), mat=mat)


def lens(p, holiday):
    pal = [('#fff1d6', '#ffd99a'), ('#ffd166', '#f2a12a'), ('#ffb060', '#ea7a24'), ('#ffe3a3', '#f5bd4f'),
           ('#ff9f7a', '#e86a42')]
    mats = [K.plastic(f'ring{i}', a, b, rough=0.26, coat=0.6, sss=0.15) for i, (a, b) in enumerate(pal)]
    rng = random.Random(3)
    K.cyl('core', 0.42, 0.55, (0, 0, 0.275), mat=mats[0], bevel=0.1)
    rings = [(0.5, 0.88, 4, 0.42), (0.94, 1.32, 7, 0.28), (1.38, 1.74, 11, 0.17)]
    for ri, (r0, r1, n, h) in enumerate(rings):
        a = rng.uniform(0, 40)
        for k in range(n):
            a1 = a + 360 / n - 3.5
            hh = h * rng.uniform(0.7, 1.3)
            sector(f's{ri}_{k}', r0, r1, a, a1, hh, mats[1 + (k + ri) % 4])
            a = a1 + 3.5
    # magnifying glass hovering over the rings (built lying in XY, handle along +X, then tilted)
    rim_m = K.plastic('rim', '#ffffff', '#efe6ff', rough=0.2, coat=0.9, sss=0.2)
    handle_m = K.plastic('handle', p['top'], p['bot'], rough=0.25, coat=0.9, sss=0.15)
    lens_m = K.glass('lens', '#ffffff', 0.02, 1.45)
    parts = [K.torus('mg_rim', 0.82, 0.12, (0, 0, 0), mat=rim_m),
             K.cyl('mg_glass', 0.8, 0.1, (0, 0, 0), mat=lens_m, bevel=0.045),
             K.cyl('mg_neck', 0.13, 0.32, (1.04, 0, 0), rot=(0, 90, 0), mat=rim_m, bevel=0.04),
             K.cyl('mg_handle', 0.15, 1.1, (1.68, 0, 0), rot=(0, 90, 0), mat=handle_m, bevel=0.13)]
    K.group('mg', parts, (-0.4, -0.35, 1.25), (10, 16, -32))
    bubbles('bub', [((-1.85, -0.75, 0.12), 0.12), ((1.95, 0.6, 0.1), 0.1)])
    if holiday:
        path = K.helix_path((0, 0, 0), 1.85, 1.85, 0.12, 0.42, turns=1.0, phase=-2.4, n=44, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=32, seed=1)
        K.snow_cap('snow', -0.3, 0.3, 0.0, 0.56, depth=0.6, thick=0.08, seed=2, count=6)
        K.gingerbread('gb', 0.42, (1.6, -1.25, 0.34), rot=(80, 0, -24))
        K.bauble('bb1', 0.16, (-1.55, -1.35, 0.16), '#d7263d')
        K.fir_sprig('fir', 0.85, (-2.0, 0.9, 0.0), rot=(0, 0, -20))
    return dict(az=-12, el=30, target=(0, 0, 0.6))


def gear(name, R, teeth, depth, mat, loc, rot):
    pts = []
    for i in range(teeth * 4):
        a = 2 * math.pi * i / (teeth * 4)
        r = R if (i % 4) in (1, 2) else R * 0.8
        pts.append((r * math.cos(a), r * math.sin(a)))
    g = K.extrude(name, pts, depth, (0, 0, 0), bevel=depth * 0.3, mat=mat)
    hub = K.cyl(name + '_hub', R * 0.32, depth * 1.15, (0, 0, 0), mat=K.plastic(name + '_h', '#ffffff', rough=0.25,
                                                                                coat=1.0, sss=0.3), bevel=depth * 0.2)
    return K.group(name + '_g', [g, hub], loc, rot)


def tweaks(p, holiday):
    panel = K.plastic('panel', '#ffffff', '#dfe4ee', rough=0.22, coat=1.0, sss=0.3, axis='Y')
    frame_m = K.plastic('frame', '#a9b6d6', '#5f6f98', rough=0.28, coat=0.7, sss=0.15, axis='Y')
    track = K.plastic('track', '#d9deea', '#c4cbdb', rough=0.35, coat=0.6, sss=0.1)
    fill = K.plastic('fill', '#a9b8ff', '#6f7ff0', rough=0.25, coat=0.9, sss=0.2)
    knob = K.plastic('knob', '#ffffff', '#f0f2f8', rough=0.18, coat=1.0, sss=0.35)
    on_m = K.plastic('on', '#8fe3b9', '#3fbf82', rough=0.22, coat=1.0, sss=0.2)
    W, H = 2.6, 1.85
    parts = [K.rbox('frame', (W, H, 0.24), (0, 0, 0), r=0.12, mat=frame_m),
             K.rbox('panel', (W - 0.18, H - 0.18, 0.08), (0, 0, 0.11), r=0.07, mat=panel)]
    z = 0.16
    for i, v in enumerate((0.7, 0.35, 0.55)):
        y = 0.52 - i * 0.42
        x0, x1 = -1.05, 0.25
        parts.append(K.rbox(f'track{i}', (x1 - x0, 0.1, 0.05), ((x0 + x1) / 2, y, z), r=0.045, mat=track))
        xv = x0 + (x1 - x0) * v
        parts.append(K.rbox(f'fill{i}', (xv - x0, 0.1, 0.06), ((x0 + xv) / 2, y, z + 0.005), r=0.045, mat=fill))
        parts.append(K.cyl(f'knob{i}', 0.13, 0.14, (xv, y, z + 0.06), mat=knob, bevel=0.05))
    for i, on in enumerate((True, False, True)):
        y = 0.52 - i * 0.42
        parts.append(K.rbox(f'tog{i}', (0.5, 0.26, 0.07), (0.78, y, z), r=0.12, mat=on_m if on else track))
        parts.append(K.sphere(f'togk{i}', 0.105, (0.78 + (0.12 if on else -0.12), y, z + 0.06),
                              scale=(1, 1, 0.75), mat=knob))
    K.group('panel_g', parts, (0, 0.1, 1.25), (72, 0, 0))
    # small stand feet
    K.rbox('stand', (1.6, 0.55, 0.16), (0, 0.55, 0.08), r=0.07, mat=frame_m)
    gm = K.plastic('gear', '#c9d1ff', '#8592e8', rough=0.25, coat=0.9, sss=0.2)
    gear('gear', 0.42, 10, 0.16, gm, (-1.55, -0.55, 0.42), (80, 0, 18))
    gear('gear2', 0.27, 8, 0.12, K.plastic('gear2', '#ffd27a', '#f0a030', rough=0.25, coat=0.8, sss=0.15),
         (-1.0, -0.95, 0.28), (78, 0, 30))
    bubbles('bub', [((1.75, -0.6, 0.13), 0.13), ((1.95, -0.1, 0.08), 0.08)])
    if holiday:
        path = K.helix_path((0, 0.15, 0), 1.5, 0.55, 0.45, 2.15, turns=1.5, phase=-2.0, n=46, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=34, seed=3)
        top_z = 1.25 + math.sin(math.radians(72)) * H / 2
        top_y = 0.1 + math.cos(math.radians(72)) * H / 2
        K.snow_cap('snow', -W / 2 + 0.08, W / 2 - 0.08, top_y, top_z + 0.02, depth=0.22, thick=0.07, seed=4)
        K.gingerbread('gb', 0.4, (1.55, -0.8, 0.32), rot=(80, 0, -18))
        K.bauble('bb1', 0.15, (-1.9, -1.05, 0.15), '#d7263d')
        K.fir_sprig('fir', 0.8, (1.2, 0.75, 0.0), rot=(0, 0, 210))
    return dict(az=-14, el=14, target=(0, 0, 1.1))


MASK = [(0, 0.28), (0.4, 0.42), (0.85, 0.42), (1.15, 0.22), (1.18, -0.08), (0.95, -0.38), (0.55, -0.45),
        (0.18, -0.28), (0, -0.18), (-0.18, -0.28), (-0.55, -0.45), (-0.95, -0.38), (-1.18, -0.08), (-1.15, 0.22),
        (-0.85, 0.42), (-0.4, 0.42)]


def privacy(p, holiday):
    mask_m = K.plastic('mask', p['top'], p['bot'], rough=0.42, coat=0.4, sss=0.3, axis='Y', sheen=0.5)
    trim = K.plastic('trim', '#fff2f7', rough=0.3, coat=0.8, sss=0.35)
    S = 1.15
    zc = 1.55
    K.extrude('mask', [(x * S, y * S) for x, y in MASK], 0.3, (0, 0.2, zc), rot=(90, 0, 0), bevel=0.13, mat=mask_m,
              smooth_curve=True)
    # closed eyes with lashes, raised in white
    for side in (-1, 1):
        cx = side * 0.6 * S
        arc = [(cx + 0.3 * math.cos(math.radians(a)), 0.03, zc - 0.02 + 0.13 * math.sin(math.radians(a)))
               for a in range(200, 341, 20)]
        K.tube(f'eye{side}', arc, 0.035, trim)
        for j, a in enumerate((225, 270, 315)):
            x = cx + 0.3 * math.cos(math.radians(a))
            zz = zc - 0.02 + 0.13 * math.sin(math.radians(a))
            K.tube(f'lash{side}{j}', [(x, 0.03, zz), (x + 0.06 * math.cos(math.radians(a)), 0.03,
                                                       zz - 0.1)], 0.025, trim, smooth=False)
    # strap behind
    strap = [(-1.3, 0.25, zc + 0.05), (-1.25, 0.65, zc + 0.15), (0, 0.95, zc + 0.25), (1.25, 0.65, zc + 0.15),
             (1.3, 0.25, zc + 0.05)]
    K.tube('strap', strap, 0.06, K.plastic('strap', p['bot'], rough=0.4, coat=0.3, sss=0.2))
    padlock('lock', 0.95, (0.95, -0.55, 0.42), (0, 0, -12), acc=p['acc'])
    key_prop('key', 0.85, (-1.2, -0.7, 0.06), (0, 0, 24))
    stand = K.plastic('stand', '#fff1f6', '#f3c3d6', rough=0.25, coat=0.9, sss=0.25)
    K.rbox('stand', (0.5, 0.3, zc - 0.35), (0, 0.35, (zc - 0.35) / 2), r=0.12, mat=stand)
    K.cyl('stand_foot', 0.75, 0.14, (0, 0.35, 0.07), mat=stand, bevel=0.06)
    K.SUBJECT[-1].scale = (1, 0.6, 1)
    bubbles('bub', [((-1.8, -0.3, 0.13), 0.13), ((1.95, 0.1, 0.09), 0.09)])
    if holiday:
        path = K.helix_path((0, 0.2, 0), 1.45, 0.55, 0.3, zc + 0.5, turns=1.4, phase=-2.0, n=44, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=32, seed=7)
        K.snow_cap('snow_l', -1.2, -0.35, 0.2, zc + 0.45, depth=0.3, thick=0.06, seed=1)
        K.snow_cap('snow_r', 0.35, 1.2, 0.2, zc + 0.45, depth=0.3, thick=0.06, seed=2)
        K.gingerbread('gb', 0.4, (-1.7, -0.95, 0.32), rot=(80, 0, 18))
        K.bauble('bb1', 0.15, (1.85, -0.95, 0.15), '#e8b84a')
        K.fir_sprig('fir', 0.8, (-1.9, 0.55, 0.0), rot=(0, 0, -30))
    return dict(az=-14, el=13, target=(0, 0, 1.1))


SUBJECTS = {'smart': smart, 'cleanup': cleanup, 'protection': protection, 'performance': performance,
            'applications': applications, 'clutter': clutter, 'lens': lens, 'tweaks': tweaks, 'privacy': privacy}


def main():
    import bpy
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    a = {'--res': '1024', '--samples': '160'}
    flags = set()
    i = 0
    while i < len(argv):
        if argv[i] in ('--holiday', '--preview'):
            flags.add(argv[i])
            i += 1
        else:
            a[argv[i]] = argv[i + 1]
            i += 2
    key = a['--key']
    K.reset(int(a['--res']), int(a['--samples']))
    p = PAL[key]
    K.world()
    cam_kw = SUBJECTS[key](p, '--holiday' in flags)
    K.studio(rim=p['rim'], target=cam_kw.get('target', (0, 0, 1)))
    K.shadow_catcher()
    cam = K.camera(az=cam_kw.get('az', -16), el=cam_kw.get('el', 14), target=cam_kw.get('target', (0, 0, 1)))
    K.frame(cam, fill=cam_kw.get('fill', 0.8))
    K.no_glass_shadows()
    if '--blend' in a:
        bpy.ops.wm.save_as_mainfile(filepath=a['--blend'])
    K.render(a['--out'])
    if '--holiday' in flags:
        K.render_bulb_mask(a['--out'].rsplit('.', 1)[0] + '.bulbs.png')


if __name__ == '__main__':
    main()
