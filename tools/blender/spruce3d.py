"""
Spruce 3D art: shared scene kit for the Blender renders (tools/blender/*.py, run by tools/render-art.sh).

Everything is built procedurally with bpy so the set can be re-rendered on any machine with Blender 4.2+ (tested 5.3):
scene + Cycles setup, a soft studio light rig, materials (glossy coated plastic with a little subsurface, real and
frosted glass, soap-film, metal, emissive), rounded primitives, extruded outlines, tubes, metaball blobs (snow, foam),
holiday props (fairy lights, baubles, gingerbread, fir sprig, snow caps), a shadow catcher and auto-framing.

Style target (DESIGN.md §4): big, soft, glossy 3D, key light from the top left, cool rim from behind, pastel bodies
with one module colour, soft contact shadow kept in the alpha. Our own subjects only; no third-party marks.
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Matrix, Vector

# --------------------------------------------------------------------------------------------------------------------
# colour helpers


def srgb(h):
    """'#rrggbb' -> linear RGBA tuple (Blender colour inputs are linear)."""
    h = h.lstrip('#')
    out = []
    for i in (0, 2, 4):
        c = int(h[i:i + 2], 16) / 255.0
        out.append(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4)
    return (out[0], out[1], out[2], 1.0)


def mixc(a, b, t):
    return tuple(a[i] + (b[i] - a[i]) * t for i in range(4))


# --------------------------------------------------------------------------------------------------------------------
# scene


def reset(res=1024, samples=160, transparent=True):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    s.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    gpu = False
    for kind in ('METAL', 'OPTIX', 'CUDA', 'HIP', 'ONEAPI'):
        try:
            prefs.compute_device_type = kind
        except TypeError:
            continue
        prefs.get_devices()
        devs = [d for d in prefs.devices if d.type == kind]
        if devs:
            for d in prefs.devices:
                d.use = d.type == kind
            gpu = True
            break
    s.cycles.device = 'GPU' if gpu else 'CPU'
    s.cycles.samples = samples
    s.cycles.use_adaptive_sampling = True
    s.cycles.adaptive_threshold = 0.01
    s.cycles.use_denoising = True
    try:
        s.cycles.denoiser = 'OPENIMAGEDENOISE'
    except TypeError:
        pass
    try:
        s.cycles.denoising_use_gpu = gpu
    except AttributeError:
        pass
    s.cycles.max_bounces = 16
    s.cycles.transmission_bounces = 16
    s.cycles.transparent_max_bounces = 16
    s.cycles.glossy_bounces = 8
    s.cycles.caustics_reflective = False
    s.cycles.caustics_refractive = False
    s.cycles.blur_glossy = 1.0
    s.render.film_transparent = transparent
    s.cycles.film_transparent_glass = True
    s.cycles.film_transparent_roughness = 0.12
    s.render.resolution_x = res
    s.render.resolution_y = res
    s.render.resolution_percentage = 100
    s.render.image_settings.file_format = 'PNG'
    s.render.image_settings.color_mode = 'RGBA'
    s.render.image_settings.color_depth = '8'
    s.render.image_settings.compression = 90
    # Khronos PBR Neutral: a filmic tone map built for product renders; it keeps base colours true (AgX washes
    # bright pastels toward white). SPRUCE_VIEW=AgX switches back for comparison.
    view = os.environ.get('SPRUCE_VIEW', 'Khronos PBR Neutral')
    s.view_settings.view_transform = view
    if view == 'AgX':
        s.view_settings.look = 'AgX - Punchy'
    s.view_settings.exposure = float(os.environ.get('SPRUCE_EXPOSURE', '-0.35'))
    s.render.filter_size = 1.2
    return s


def world(color='#cbb8ef', strength=0.3, horizon='#8f6fd6'):
    """A soft lavender studio: brighter above, the violet background colour below (reflections + ambient)."""
    w = bpy.data.worlds.new('studio')
    bpy.context.scene.world = w
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    out = nt.nodes.new('ShaderNodeOutputWorld')
    bg = nt.nodes.new('ShaderNodeBackground')
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    # in a world shader Generated is the ray direction; Z from -1..1 mapped 0..1 by the ramp
    mapr = nt.nodes.new('ShaderNodeMapRange')
    mapr.inputs['From Min'].default_value = -1
    mapr.inputs['From Max'].default_value = 1
    nt.links.new(sep.outputs['Z'], mapr.inputs['Value'])
    nt.links.new(mapr.outputs['Result'], ramp.inputs['Fac'])
    ramp.color_ramp.elements[0].position = 0.35
    ramp.color_ramp.elements[0].color = srgb(horizon)
    ramp.color_ramp.elements[1].position = 0.9
    ramp.color_ramp.elements[1].color = srgb(color)
    nt.links.new(ramp.outputs['Color'], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = strength
    nt.links.new(bg.outputs['Background'], out.inputs['Surface'])
    return w


def area(name, loc, target=(0, 0, 0.8), size=3.0, power=500.0, color='#ffffff', shape='DISK', size_y=None,
         shadow=True):
    d = bpy.data.lights.new(name, 'AREA')
    d.energy = power
    d.color = srgb(color)[:3]
    d.shape = shape
    d.size = size
    if size_y is not None:
        d.shape = 'RECTANGLE' if shape in ('RECTANGLE', 'SQUARE') else 'ELLIPSE'
        d.size_y = size_y
    d.use_shadow = shadow
    o = bpy.data.objects.new(name, d)
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    aim(o, target)
    return o


def aim(o, target):
    v = Vector(target) - Vector(o.location)
    o.rotation_euler = v.to_track_quat('-Z', 'Y').to_euler()


def studio(key=1.0, rim='#9fb6ff', rim_power=900.0, fill='#ffd9f2', target=(0, 0, 0.8), scale=1.0, fill_power=140.0,
           top_power=260.0):
    """Key top-left (large and soft), fill front-right, cool rim from behind, soft top box."""
    s = scale
    area('key', (-3.6 * s, -3.2 * s, 4.6 * s), target, size=4.2 * s, power=900 * key * s * s, color='#fff6ee')
    area('fill', (4.4 * s, -3.6 * s, 1.6 * s), target, size=5.0 * s, power=fill_power * s * s, color=fill, shadow=False)
    area('rim', (2.6 * s, 4.2 * s, 2.8 * s), target, size=3.0 * s, power=rim_power * s * s, color=rim, shadow=False)
    area('rim2', (-3.4 * s, 3.4 * s, 2.0 * s), target, size=2.5 * s, power=rim_power * 0.55 * s * s, color='#d7b8ff',
         shadow=False)
    area('top', (0.4 * s, -0.6 * s, 6.0 * s), target, size=6.0 * s, power=top_power * s * s, color='#ffffff')
    # a narrow strip high behind the subject: the bright edge light along top edges that makes forms read on violet
    area('edge', (-0.6 * s, 4.6 * s, 4.4 * s), target, size=5.0 * s, size_y=0.8 * s, shape='RECTANGLE',
         power=rim_power * 0.22 * s * s, color='#fff0fb', shadow=False)


def shadow_catcher(z=0.0, size=40):
    bpy.ops.mesh.primitive_plane_add(size=size, location=(0, 0, z))
    o = bpy.context.active_object
    o.name = 'shadow_catcher'
    o.is_shadow_catcher = True
    o.data.materials.append(plastic('catcher', '#ffffff', rough=0.8, coat=0, sss=0))
    return o


# --------------------------------------------------------------------------------------------------------------------
# materials

_MATS = {}


def _new_mat(name):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes.get('Principled BSDF')
    return m, nt, bsdf


def _gradient(nt, bsdf, c_top, c_bot, axis='Z', lo=0.0, hi=1.0, socket='Base Color'):
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    nt.links.new(sep.outputs[axis], ramp.inputs['Fac'])
    ramp.color_ramp.interpolation = 'EASE'
    ramp.color_ramp.elements[0].position = lo
    ramp.color_ramp.elements[0].color = c_bot
    ramp.color_ramp.elements[1].position = hi
    ramp.color_ramp.elements[1].color = c_top
    nt.links.new(ramp.outputs['Color'], bsdf.inputs[socket])
    return ramp


def plastic(name, color, color2=None, rough=0.32, coat=0.5, coat_rough=0.08, sss=0.25, axis='Z', lo=0.0, hi=1.0,
            sheen=0.0, spec=0.5):
    """Soft glossy plastic: base + clear coat + a little subsurface, optional top/bottom tint gradient."""
    m, nt, b = _new_mat(name)
    c = srgb(color) if isinstance(color, str) else color
    b.inputs['Base Color'].default_value = c
    if color2 is not None:
        c2 = srgb(color2) if isinstance(color2, str) else color2
        _gradient(nt, b, c, c2, axis, lo, hi)
    b.inputs['Roughness'].default_value = rough
    b.inputs['Coat Weight'].default_value = coat
    b.inputs['Coat Roughness'].default_value = coat_rough
    b.inputs['Coat IOR'].default_value = 1.5
    b.inputs['Specular IOR Level'].default_value = spec
    if sss > 0:
        b.inputs['Subsurface Weight'].default_value = sss
        b.inputs['Subsurface Radius'].default_value = (1.0, 0.55, 0.45)
        b.inputs['Subsurface Scale'].default_value = 0.06
    if sheen > 0:
        b.inputs['Sheen Weight'].default_value = sheen
        b.inputs['Sheen Tint'].default_value = (1, 1, 1, 1)
    return m


def glass(name, tint='#ffffff', rough=0.04, ior=1.45, thin=False, film=0.0):
    m, nt, b = _new_mat(name)
    b.inputs['Base Color'].default_value = srgb(tint)
    b.inputs['Transmission Weight'].default_value = 1.0
    b.inputs['Roughness'].default_value = rough
    b.inputs['IOR'].default_value = ior
    if thin:
        b.inputs['Thin Wall'].default_value = True
    if film > 0:
        b.inputs['Thin Film Thickness'].default_value = film
        b.inputs['Thin Film IOR'].default_value = 1.33
    return m


def frosted(name, tint='#f3ecff', rough=0.35, ior=1.45):
    """Frosted acrylic: transmissive, rough, with a coat so the edges still catch a crisp highlight."""
    m = glass(name, tint, rough, ior)
    b = m.node_tree.nodes.get('Principled BSDF')
    b.inputs['Coat Weight'].default_value = 0.8
    b.inputs['Coat Roughness'].default_value = 0.05
    return m


def metal(name, color='#e8e4f2', rough=0.22, coat=0.0):
    m, nt, b = _new_mat(name)
    b.inputs['Base Color'].default_value = srgb(color)
    b.inputs['Metallic'].default_value = 1.0
    b.inputs['Roughness'].default_value = rough
    if coat:
        b.inputs['Coat Weight'].default_value = coat
    return m


def emissive(name, color='#ffc978', strength=18.0):
    m, nt, b = _new_mat(name)
    b.inputs['Base Color'].default_value = srgb(color)
    b.inputs['Emission Color'].default_value = srgb(color)
    b.inputs['Emission Strength'].default_value = strength
    b.inputs['Roughness'].default_value = 0.2
    return m


def snow_mat():
    m, nt, b = _new_mat('snow')
    b.inputs['Base Color'].default_value = srgb('#ffffff')
    b.inputs['Roughness'].default_value = 0.55
    b.inputs['Subsurface Weight'].default_value = 0.6
    b.inputs['Subsurface Radius'].default_value = (0.6, 0.7, 1.0)
    b.inputs['Subsurface Scale'].default_value = 0.05
    b.inputs['Sheen Weight'].default_value = 0.6
    b.inputs['Coat Weight'].default_value = 0.15
    # fine sparkle grain
    noise = nt.nodes.new('ShaderNodeTexNoise')
    noise.inputs['Scale'].default_value = 180
    bump = nt.nodes.new('ShaderNodeBump')
    bump.inputs['Strength'].default_value = 0.12
    nt.links.new(noise.outputs['Fac'], bump.inputs['Height'])
    nt.links.new(bump.outputs['Normal'], b.inputs['Normal'])
    return m


def add_bump(mat, scale=60.0, strength=0.15, kind='noise', detail=2.0):
    nt = mat.node_tree
    b = nt.nodes.get('Principled BSDF')
    if kind == 'voronoi':
        tex = nt.nodes.new('ShaderNodeTexVoronoi')
        tex.inputs['Scale'].default_value = scale
        out = tex.outputs['Distance']
    else:
        tex = nt.nodes.new('ShaderNodeTexNoise')
        tex.inputs['Scale'].default_value = scale
        tex.inputs['Detail'].default_value = detail
        out = tex.outputs['Fac']
    bump = nt.nodes.new('ShaderNodeBump')
    bump.inputs['Strength'].default_value = strength
    nt.links.new(out, bump.inputs['Height'])
    nt.links.new(bump.outputs['Normal'], b.inputs['Normal'])
    return mat


# --------------------------------------------------------------------------------------------------------------------
# geometry

SUBJECT = []  # every object that counts for framing


def _finish(o, mat, smooth=True, subject=True):
    if mat is not None:
        if o.data and hasattr(o.data, 'materials'):
            o.data.materials.clear()
            o.data.materials.append(mat)
    if smooth and o.type == 'MESH':
        for p in o.data.polygons:
            p.use_smooth = True
    if subject:
        SUBJECT.append(o)
    return o


def _place(o, loc, rot):
    o.location = loc
    o.rotation_euler = tuple(math.radians(a) for a in rot)


def rbox(name, size, loc=(0, 0, 0), rot=(0, 0, 0), r=0.08, mat=None, seg=8, subj=True):
    """Rounded box. size = full extents (x, y, z); r = bevel radius."""
    bpy.ops.mesh.primitive_cube_add(size=1)
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(scale=True)
    r = min(r, min(size) * 0.499)
    bev = o.modifiers.new('bevel', 'BEVEL')
    bev.width = r
    bev.segments = seg
    bev.limit_method = 'NONE'
    bev.harden_normals = False
    _place(o, loc, rot)
    return _finish(o, mat, subject=subj)


def squircle(name, w, h, depth, loc=(0, 0, 0), rot=(0, 0, 0), r=None, edge=None, mat=None, subj=True):
    """App-tile shape: rounded rectangle plate (corner radius r) with a soft rounded edge (edge)."""
    r = r if r is not None else min(w, h) * 0.26
    edge = edge if edge is not None else depth * 0.45
    pts = rounded_rect_pts(w, h, r, 10)
    return extrude(name, pts, depth, loc, rot, bevel=edge, mat=mat, subj=subj)


def rounded_rect_pts(w, h, r, n=8):
    pts = []
    cx = [w / 2 - r, -w / 2 + r, -w / 2 + r, w / 2 - r]
    cy = [h / 2 - r, h / 2 - r, -h / 2 + r, -h / 2 + r]
    starts = [0, 90, 180, 270]
    for k in range(4):
        for i in range(n + 1):
            a = math.radians(starts[k] + 90 * i / n)
            pts.append((cx[k] + r * math.cos(a), cy[k] + r * math.sin(a)))
    return pts


def cyl(name, radius, depth, loc=(0, 0, 0), rot=(0, 0, 0), mat=None, bevel=0.03, verts=64, seg=6, subj=True):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=radius, depth=depth)
    o = bpy.context.active_object
    o.name = name
    if bevel > 0:
        b = o.modifiers.new('bevel', 'BEVEL')
        b.width = min(bevel, radius * 0.95, depth * 0.49)
        b.segments = seg
        b.limit_method = 'ANGLE'
        b.angle_limit = math.radians(50)
    _place(o, loc, rot)
    return _finish(o, mat, subject=subj)


def sphere(name, radius, loc=(0, 0, 0), scale=(1, 1, 1), rot=(0, 0, 0), mat=None, subj=True, seg=64):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=seg, ring_count=seg // 2, radius=radius)
    o = bpy.context.active_object
    o.name = name
    o.scale = scale
    _place(o, loc, rot)
    return _finish(o, mat, subject=subj)


def torus(name, R, r, loc=(0, 0, 0), rot=(0, 0, 0), mat=None, subj=True, major=96, minor=32, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_torus_add(major_radius=R, minor_radius=r, major_segments=major, minor_segments=minor)
    o = bpy.context.active_object
    o.name = name
    o.scale = scale
    _place(o, loc, rot)
    return _finish(o, mat, subject=subj)


def extrude(name, pts2d, depth, loc=(0, 0, 0), rot=(0, 0, 0), bevel=0.03, mat=None, subj=True, smooth_curve=False,
            bevel_res=6):
    """Closed 2D outline (in the XY plane) extruded along Z by depth (centred), with a round bevel."""
    cu = bpy.data.curves.new(name, 'CURVE')
    cu.dimensions = '2D'
    cu.fill_mode = 'BOTH'
    cu.resolution_u = 12
    sp = cu.splines.new('BEZIER' if smooth_curve else 'POLY')
    if smooth_curve:
        sp.bezier_points.add(len(pts2d) - 1)
        for bp, (x, y) in zip(sp.bezier_points, pts2d):
            bp.co = (x, y, 0)
            bp.handle_left_type = 'AUTO'
            bp.handle_right_type = 'AUTO'
    else:
        sp.points.add(len(pts2d) - 1)
        for p, (x, y) in zip(sp.points, pts2d):
            p.co = (x, y, 0, 1)
    sp.use_cyclic_u = True
    bevel = min(bevel, depth * 0.49)
    cu.extrude = max(depth / 2 - bevel, 0.0001)
    cu.bevel_depth = bevel
    cu.bevel_resolution = bevel_res
    cu.offset = 0.0
    o = bpy.data.objects.new(name, cu)
    bpy.context.scene.collection.objects.link(o)
    _place(o, loc, rot)
    if mat:
        cu.materials.append(mat)
    o = to_mesh(o)
    if subj:
        SUBJECT.append(o)
    return o


def to_mesh(o):
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.convert(target='MESH')
    o = bpy.context.active_object
    for p in o.data.polygons:
        p.use_smooth = True
    return o


def tube(name, pts, radius, mat=None, closed=False, subj=True, smooth=True, res=12, taper=None, bevel_res=8):
    """A round tube along 3D points (bezier with auto handles when smooth)."""
    cu = bpy.data.curves.new(name, 'CURVE')
    cu.dimensions = '3D'
    cu.resolution_u = res
    cu.bevel_depth = radius
    cu.bevel_resolution = bevel_res
    cu.use_fill_caps = True
    if smooth:
        sp = cu.splines.new('BEZIER')
        sp.bezier_points.add(len(pts) - 1)
        for bp, p in zip(sp.bezier_points, pts):
            bp.co = p
            bp.handle_left_type = 'AUTO'
            bp.handle_right_type = 'AUTO'
    else:
        sp = cu.splines.new('POLY')
        sp.points.add(len(pts) - 1)
        for q, p in zip(sp.points, pts):
            q.co = (p[0], p[1], p[2], 1)
    sp.use_cyclic_u = closed
    o = bpy.data.objects.new(name, cu)
    bpy.context.scene.collection.objects.link(o)
    if mat:
        cu.materials.append(mat)
    if subj:
        SUBJECT.append(o)
    return o


def blobs(name, balls, mat, resolution=0.02, threshold=0.6, subj=True):
    """Metaball cluster. balls = [(x, y, z, radius, (sx, sy, sz)?)]."""
    mb = bpy.data.metaballs.new(name)
    mb.resolution = resolution
    mb.render_resolution = resolution
    mb.threshold = threshold
    for b in balls:
        e = mb.elements.new()
        e.co = b[:3]
        e.radius = b[3]
        if len(b) > 4:
            e.type = 'ELLIPSOID'
            e.size_x, e.size_y, e.size_z = b[4]
    o = bpy.data.objects.new(name, mb)
    bpy.context.scene.collection.objects.link(o)
    mb.materials.append(mat)
    o = to_mesh(o)
    if subj:
        SUBJECT.append(o)
    return o


def join(objs, name):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = name
    for x in objs[1:]:
        if x in SUBJECT:
            SUBJECT.remove(x)
    return o


def parent(children, par):
    bpy.context.view_layer.update()  # matrix_world of objects placed since the last operator call is stale
    for c in children:
        mw = c.matrix_world.copy()
        c.parent = par
        c.matrix_world = mw


def group(name, objs, loc=(0, 0, 0), rot=(0, 0, 0), scale=1.0):
    """Parent objects to an empty, then move/rotate/scale the whole group."""
    e = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(e)
    parent(objs, e)
    e.location = loc
    e.rotation_euler = tuple(math.radians(a) for a in rot)
    e.scale = (scale, scale, scale)
    return e


def _catmull(pts, sub=4):
    """Smooth an open 2D polyline with Catmull-Rom (keeps the end points)."""
    if len(pts) < 3 or sub <= 1:
        return list(pts)
    out = []
    P = [pts[0]] + list(pts) + [pts[-1]]
    for i in range(1, len(P) - 2):
        p0, p1, p2, p3 = P[i - 1], P[i], P[i + 1], P[i + 2]
        for k in range(sub):
            t = k / sub
            t2, t3 = t * t, t * t * t
            out.append(tuple(0.5 * ((2 * p1[j]) + (-p0[j] + p2[j]) * t + (2 * p0[j] - 5 * p1[j] + 4 * p2[j] - p3[j]) * t2
                                    + (-p0[j] + 3 * p1[j] - 3 * p2[j] + p3[j]) * t3) for j in range(2)))
    out.append(tuple(pts[-1]))
    return out


def lathe(name, profile, loc=(0, 0, 0), rot=(0, 0, 0), mat=None, steps=96, smooth=4, subj=True, scale=(1, 1, 1)):
    """Surface of revolution around local Z. profile = [(radius, z), ...] from bottom to top; radius 0 at the ends
    closes the shape. Catmull-Rom smoothing (smooth > 1) rounds every corner of the profile."""
    prof = _catmull(profile, smooth)
    bm = bmesh.new()
    rings = []
    for k in range(steps):
        a = 2 * math.pi * k / steps
        ca, sa = math.cos(a), math.sin(a)
        rings.append([bm.verts.new((r * ca, r * sa, z)) for r, z in prof])
    n = len(prof)
    for k in range(steps):
        A, B = rings[k], rings[(k + 1) % steps]
        for i in range(n - 1):
            bm.faces.new((A[i], B[i], B[i + 1], A[i + 1]))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    o.scale = scale
    _place(o, loc, rot)
    return _finish(o, mat, subject=subj)


def star4(name, r, loc, rot=(90, 0, 0), mat=None, depth=None, pinch=0.28, subj=True):
    """A soft four-point twinkle (small accent only)."""
    pts = []
    for i in range(32):
        a = 2 * math.pi * i / 32
        k = abs(math.cos(2 * a)) ** 3
        rr = r * (pinch + (1 - pinch) * k)
        pts.append((rr * math.cos(a), rr * math.sin(a)))
    return extrude(name, pts, depth or r * 0.3, loc, rot, bevel=(depth or r * 0.3) * 0.45, mat=mat, subj=subj,
                   smooth_curve=True)


def screw(name, r, loc, rot=(0, 0, 0), mat=None, slot_mat=None, subj=True):
    """A domed screw head with a cross slot (local +Z = face)."""
    head = lathe(name, [(0, 0), (r, 0), (r, r * 0.25), (r * 0.8, r * 0.5), (0, r * 0.58)], (0, 0, 0), mat=mat,
                 steps=32, smooth=3, subj=subj)
    parts = [head]
    sm = slot_mat or mat
    for i, a in enumerate((45, 135)):
        parts.append(rbox(f'{name}_sl{i}', (r * 1.3, r * 0.22, r * 0.2), (0, 0, r * 0.52), rot=(0, 0, a), r=r * 0.08,
                          mat=sm, seg=3, subj=subj))
    return group(name + '_g', parts, loc, rot)


def outline_offset(pts, d):
    """Offset a closed polygon (counter-clockwise or clockwise) by d along the averaged vertex normals."""
    n = len(pts)
    area = sum(pts[i][0] * pts[(i + 1) % n][1] - pts[(i + 1) % n][0] * pts[i][1] for i in range(n))
    sgn = 1 if area > 0 else -1
    out = []
    for i in range(n):
        p0, p1, p2 = pts[i - 1], pts[i], pts[(i + 1) % n]
        e1 = Vector((p1[0] - p0[0], p1[1] - p0[1]))
        e2 = Vector((p2[0] - p1[0], p2[1] - p1[1]))
        n1 = Vector((e1.y, -e1.x)) * sgn
        n2 = Vector((e2.y, -e2.x)) * sgn
        if n1.length:
            n1.normalize()
        if n2.length:
            n2.normalize()
        nv = (n1 + n2)
        if nv.length < 1e-6:
            nv = n1
        nv.normalize()
        out.append((p1[0] + nv.x * d, p1[1] + nv.y * d))
    return out


def seam(name, pts2d, z, r, mat, dash=0.07, gap=0.05, subj=True):
    """Stitches: short rounded dashes along a closed 2D outline at height z (in the outline's own plane)."""
    L = [0.0]
    P = list(pts2d) + [pts2d[0]]
    for i in range(1, len(P)):
        L.append(L[-1] + math.dist(P[i], P[i - 1]))
    total = L[-1]
    bm = bmesh.new()
    d = 0.0
    j = 0

    def at(dd):
        nonlocal j
        j = 0
        while j < len(L) - 2 and L[j + 1] < dd:
            j += 1
        t = (dd - L[j]) / max(L[j + 1] - L[j], 1e-6)
        return (P[j][0] + (P[j + 1][0] - P[j][0]) * t, P[j][1] + (P[j + 1][1] - P[j][1]) * t)

    while d + dash < total:
        a, b = Vector(at(d)), Vector(at(d + dash))
        mid = (a + b) / 2
        v = b - a
        res = bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=1.0)
        m = (Matrix.Translation((mid.x, mid.y, z)) @ Matrix.Rotation(math.atan2(v.y, v.x), 4, 'Z')
             @ Matrix.Diagonal((max(v.length / 2, r), r, r * 0.6, 1)))
        bmesh.ops.transform(bm, matrix=m, verts=res['verts'])
        d += dash + gap
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return _finish(o, mat, subject=subj)


def subsurf(o, levels=2):
    m = o.modifiers.new('subd', 'SUBSURF')
    m.levels = levels
    m.render_levels = levels
    return o


# --------------------------------------------------------------------------------------------------------------------
# camera + framing


def camera(az=-18.0, el=16.0, target=(0, 0, 0.9), dist=12.0, lens=70.0):
    cam = bpy.data.cameras.new('cam')
    cam.lens = lens
    cam.sensor_fit = 'HORIZONTAL'
    cam.sensor_width = 36
    o = bpy.data.objects.new('cam', cam)
    bpy.context.scene.collection.objects.link(o)
    a, e = math.radians(az), math.radians(el)
    t = Vector(target)
    o.location = t + Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e))) * dist
    aim(o, t)
    bpy.context.scene.camera = o
    return o


def frame(cam, fill=0.8, objs=None, bias_y=0.0):
    """Zoom (focal length) and shift the camera so the subject's projected bounds fill `fill` of the square frame."""
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    inv = cam.matrix_world.inverted()
    us, vs = [], []
    for o in (objs or SUBJECT):
        if o.name not in bpy.data.objects:
            continue
        ev = o.evaluated_get(dg)
        try:
            me = ev.to_mesh()
        except RuntimeError:
            me = None
        mw = ev.matrix_world
        pts = [mw @ v.co for v in me.vertices] if me else [mw @ Vector(c) for c in ev.bound_box]
        if me:
            ev.to_mesh_clear()
        for p in pts:
            q = inv @ p
            if q.z >= -1e-4:
                continue
            us.append(q.x / -q.z)
            vs.append(q.y / -q.z)
    if not us:
        return
    u0, u1, v0, v1 = min(us), max(us), min(vs), max(vs)
    span = max(u1 - u0, v1 - v0)
    width = span / fill  # frame width in tan units
    cam.data.lens = cam.data.sensor_width / width
    cam.data.shift_x = ((u0 + u1) / 2) / width
    cam.data.shift_y = ((v0 + v1) / 2) / width + bias_y


# --------------------------------------------------------------------------------------------------------------------
# holiday props


def fairy_lights(name, path, bulbs=28, seed=3, wire_r=0.008, bulb_r=0.052, warm=True, strength=48.0):
    """A thin pale wire along `path` (3D points) with small warm emissive bulbs spaced along it (glow is added in
    post, see post.py)."""
    rng = random.Random(seed)
    wire_mat = plastic(name + '_wire', '#f1ead8', rough=0.25, coat=0.6, sss=0.3)
    w = tube(name + '_wire', path, wire_r, wire_mat, res=24)
    # sample the evaluated curve to place bulbs evenly
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    tmp = bpy.data.curves.new(name + '_tmp', 'CURVE')
    tmp.dimensions = '3D'
    tmp.resolution_u = 48
    sp = tmp.splines.new('BEZIER')
    sp.bezier_points.add(len(path) - 1)
    for bp, p in zip(sp.bezier_points, path):
        bp.co = p
        bp.handle_left_type = 'AUTO'
        bp.handle_right_type = 'AUTO'
    to = bpy.data.objects.new(name + '_tmp', tmp)
    bpy.context.scene.collection.objects.link(to)
    bpy.context.view_layer.update()
    me = to.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
    verts = [v.co.copy() for v in me.vertices]
    to.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh_clear()
    bpy.data.objects.remove(to)
    # cumulative length
    L = [0.0]
    for i in range(1, len(verts)):
        L.append(L[-1] + (verts[i] - verts[i - 1]).length)
    total = L[-1]
    palette = (['#ffd39a', '#ffe7c2', '#ffb870', '#fff1dc'] if warm else ['#e9f1ff', '#ffffff', '#dfe6ff'])
    mats = [emissive(f'{name}_bulb{i}', c, strength * rng.uniform(0.8, 1.15)) for i, c in enumerate(palette)]
    shell = glass(name + '_shell', '#fff4e6', rough=0.25, thin=True)
    out = [w]
    j = 0
    for k in range(bulbs):
        d = total * (k + 0.5) / bulbs
        while j < len(L) - 2 and L[j + 1] < d:
            j += 1
        t = (d - L[j]) / max(L[j + 1] - L[j], 1e-6)
        p = verts[j].lerp(verts[j + 1], t)
        mat = mats[rng.randrange(len(mats))]
        core = sphere(f'{name}_b{k}', bulb_r * 0.55, tuple(p), scale=(1, 1, 1.2), mat=mat, seg=24)
        sh = sphere(f'{name}_s{k}', bulb_r, tuple(p), scale=(1, 1, 1.25), mat=shell, seg=24)
        core['bulb'] = True
        sh['bulb_shell'] = True
        out += [core, sh]
    return out


def helix_path(center, rx, ry, z0, z1, turns=1.6, phase=0.0, n=40, wobble=0.0, seed=1):
    rng = random.Random(seed)
    pts = []
    for i in range(n):
        t = i / (n - 1)
        a = phase + t * turns * 2 * math.pi
        z = z0 + (z1 - z0) * t + math.sin(a * 3) * wobble
        pts.append((center[0] + rx * math.cos(a), center[1] + ry * math.sin(a), z + rng.uniform(-wobble, wobble)))
    return pts


def bauble(name, r, loc, color='#d7263d', metallic=True):
    if metallic:
        m = metal(name + '_m', color, rough=0.12, coat=1.0)
    else:
        m = plastic(name + '_m', color, rough=0.2, coat=1.0, sss=0.1)
    cap_m = metal(name + '_cap', '#e8c77a', rough=0.25)
    b = sphere(name, r, loc, mat=m)
    cap = cyl(name + '_capc', r * 0.28, r * 0.28, (loc[0], loc[1], loc[2] + r * 0.98), mat=cap_m, bevel=r * 0.05)
    loop = torus(name + '_loop', r * 0.13, r * 0.035, (loc[0], loc[1], loc[2] + r * 1.2), rot=(90, 0, 0), mat=cap_m)
    return [b, cap, loop]


def gingerbread(name, s, loc, rot=(0, 0, 0)):
    """A flat gingerbread figure: soft dough body, white icing lines and buttons."""
    dough = plastic(name + '_dough', '#c9824a', '#a8622f', rough=0.6, coat=0.15, sss=0.15)
    add_bump(dough, 40, 0.25)
    icing = plastic(name + '_icing', '#fffaf3', rough=0.35, coat=0.5, sss=0.4)
    red = plastic(name + '_btn', '#d7263d', rough=0.25, coat=0.9, sss=0.1)
    # outline: head + body with arms and legs, as a smooth closed shape
    pts = [(0, 1.0), (0.26, 0.93), (0.36, 0.72), (0.26, 0.52), (0.62, 0.46), (0.72, 0.32), (0.6, 0.2),
           (0.3, 0.2), (0.34, -0.1), (0.5, -0.5), (0.4, -0.66), (0.2, -0.6), (0, -0.3), (-0.2, -0.6),
           (-0.4, -0.66), (-0.5, -0.5), (-0.34, -0.1), (-0.3, 0.2), (-0.6, 0.2), (-0.72, 0.32), (-0.62, 0.46),
           (-0.26, 0.52), (-0.36, 0.72), (-0.26, 0.93)]
    pts = [(x * s, y * s) for x, y in pts]
    body = extrude(name, pts, 0.16 * s, (0, 0, 0), bevel=0.06 * s, mat=dough, smooth_curve=True)
    parts = [body]
    z = 0.085 * s
    for i, y in enumerate((0.25, 0.08, -0.09)):
        parts.append(sphere(f'{name}_btn{i}', 0.045 * s, (0, y * s, z), scale=(1, 1, 0.55), mat=red, seg=24))
    for i, x in enumerate((-0.1, 0.1)):
        parts.append(sphere(f'{name}_eye{i}', 0.035 * s, (x * s, 0.78 * s, z), scale=(1, 1, 0.5), mat=icing, seg=24))
    smile = [(math.cos(a) * 0.12 * s, 0.66 * s + math.sin(a) * 0.07 * s, z) for a in
             [math.radians(d) for d in range(200, 341, 35)]]
    parts.append(tube(name + '_smile', smile, 0.016 * s, icing))
    for side in (-1, 1):
        zig = [(side * (0.42 + 0.05 * (i % 2)) * s, (0.42 - 0.07 * i) * s, z) for i in range(4)]
        parts.append(tube(f'{name}_arm{side}', zig, 0.014 * s, icing))
        zig = [(side * (0.27 + 0.05 * (i % 2)) * s, (-0.42 - 0.07 * i) * s, z) for i in range(3)]
        parts.append(tube(f'{name}_leg{side}', zig, 0.014 * s, icing))
    return group(name + '_g', parts, loc, rot)


def fir_sprig(name, length, loc, rot=(0, 0, 0), seed=7, berries=True):
    rng = random.Random(seed)
    needle = plastic(name + '_needle', '#2f7a4f', '#1d5a3a', rough=0.45, coat=0.25, sss=0.2)
    stem_m = plastic(name + '_stem', '#7a5236', rough=0.6, coat=0.1, sss=0)
    stem = tube(name + '_stem', [(0, 0, 0), (length * 0.5, 0.02, 0.02), (length, 0.0, 0.05)], 0.012, stem_m)
    parts = [stem]
    n = int(length * 60)
    verts, faces = [], []
    bm = bmesh.new()
    for i in range(n):
        t = i / n
        x = length * t
        for side in (-1, 1):
            a = math.radians(rng.uniform(35, 60)) * side
            nl = 0.13 * (1.0 - 0.45 * t) * rng.uniform(0.85, 1.1)
            tilt = math.radians(rng.uniform(-25, 25))
            res = bmesh.ops.create_cone(bm, cap_ends=True, segments=6, radius1=0.008, radius2=0.002, depth=nl)
            m = (Matrix.Translation((x, 0, 0.02 * t)) @ Matrix.Rotation(a, 4, 'Z') @ Matrix.Rotation(tilt, 4, 'X')
                 @ Matrix.Rotation(math.radians(-90), 4, 'X') @ Matrix.Translation((0, 0, nl / 2)))
            bmesh.ops.transform(bm, matrix=m, verts=res['verts'])
    me = bpy.data.meshes.new(name + '_needles')
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name + '_needles', me)
    bpy.context.scene.collection.objects.link(o)
    _finish(o, needle)
    parts.append(o)
    if berries:
        bm_ = plastic(name + '_berry', '#d01c34', rough=0.15, coat=1.0, sss=0.3)
        for i in range(3):
            parts.append(sphere(f'{name}_berry{i}', 0.03, (length * 0.15 + 0.035 * i, (i - 1) * 0.035, 0.04),
                                mat=bm_, seg=32))
    return group(name + '_g', parts, loc, (rot[0], rot[1] - 28, rot[2]), scale=1.35)


def snow_cap(name, x0, x1, y, z, depth=0.12, thick=0.06, seed=5, count=None, y_span=None):
    """Soft snow resting on a top edge from x0 to x1 at height z (depth along Y)."""
    rng = random.Random(seed)
    balls = []
    thick *= 1.4
    n = count or max(4, int(abs(x1 - x0) / 0.07))
    for i in range(n):
        t = i / max(n - 1, 1)
        x = x0 + (x1 - x0) * t
        r = thick * rng.uniform(0.9, 1.5) * (0.55 + 0.45 * math.sin(math.pi * t))
        balls.append((x, y + rng.uniform(-0.25, 0.25) * depth, z + r * 0.25, r,
                      (1.6, (y_span or depth) / max(r, 1e-3) * 0.5, 0.55)))
    return blobs(name, balls, snow_mat(), resolution=0.012, threshold=0.5)


def snow_arc(name, center, R, a0, a1, thick=0.08, depth=0.35, seed=5):
    """Snow resting on a round top edge: circle of radius R in the XZ plane around center, from angle a0 to a1."""
    rng = random.Random(seed)
    thick *= 1.4
    n = max(6, int(abs(a1 - a0) / 6))
    balls = []
    for i in range(n):
        t = i / (n - 1)
        a = math.radians(a0 + (a1 - a0) * t)
        r = thick * rng.uniform(0.9, 1.4) * (0.5 + 0.5 * math.sin(math.pi * t))
        x = center[0] + (R + r * 0.2) * math.cos(a)
        z = center[2] + (R + r * 0.2) * math.sin(a)
        balls.append((x, center[1] + rng.uniform(-0.2, 0.2) * depth, z, r, (1.5, depth / max(r, 1e-3) * 0.5, 0.6)))
    return blobs(name, balls, snow_mat(), resolution=0.012, threshold=0.5)


def candy_cane(name, s, loc, rot=(0, 0, 0)):
    m, nt, b = _new_mat(name + '_m')
    tc = nt.nodes.new('ShaderNodeTexCoord')
    wave = nt.nodes.new('ShaderNodeTexWave')
    wave.wave_type = 'BANDS'
    wave.bands_direction = 'DIAGONAL'
    wave.inputs['Scale'].default_value = 3.0
    wave.inputs['Distortion'].default_value = 0
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.interpolation = 'CONSTANT'
    ramp.color_ramp.elements[0].color = srgb('#fff6f0')
    ramp.color_ramp.elements[1].position = 0.55
    ramp.color_ramp.elements[1].color = srgb('#d7263d')
    nt.links.new(tc.outputs['UV'], wave.inputs['Vector'])
    nt.links.new(wave.outputs['Fac'], ramp.inputs['Fac'])
    nt.links.new(ramp.outputs['Color'], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = 0.2
    b.inputs['Coat Weight'].default_value = 1.0
    b.inputs['Subsurface Weight'].default_value = 0.2
    pts = [(0, 0, 0), (0, 0, 0.6 * s), (0, 0, 0.85 * s), (0.08 * s, 0, 1.0 * s), (0.22 * s, 0, 0.98 * s),
           (0.27 * s, 0, 0.84 * s)]
    t = tube(name, pts, 0.045 * s, m)
    o = to_mesh(t)
    if t in SUBJECT:
        SUBJECT.remove(t)
    SUBJECT.append(o)
    # UV-less mesh: use object coords diagonal bands instead
    nt.links.new(tc.outputs['Object'], wave.inputs['Vector'])
    wave.inputs['Scale'].default_value = 6.0 / s
    return group(name + '_g', [o], loc, rot)


# --------------------------------------------------------------------------------------------------------------------
# render


def no_glass_shadows():
    """Glass, film and acrylic cast no shadow: with caustics off a shadow ray cannot pass through glass, so a cover
    or lens would black out whatever sits behind it."""
    for o in bpy.data.objects:
        if o.type != 'MESH' or not o.data.materials:
            continue
        mat = o.data.materials[0]
        b = mat.node_tree.nodes.get('Principled BSDF') if mat and mat.node_tree else None
        if b is not None and b.inputs['Transmission Weight'].default_value > 0.5:
            o.visible_shadow = False


def render_bulb_mask(path):
    """Second, fast pass for the bulb glow: only the emissive bulb cores render; every other object is a holdout so
    bulbs hidden behind the subject stay hidden. post.py reads the alpha of this file as the glow mask."""
    s = bpy.context.scene
    for o in bpy.data.objects:
        if o.type not in ('MESH', 'CURVE'):
            continue
        if o.get('bulb'):
            continue
        if o.get('bulb_shell') or o.name == 'shadow_catcher':
            o.hide_render = True
            continue
        o.is_holdout = True
    s.cycles.samples = 16
    s.cycles.use_denoising = False
    render(path)


def render(path):
    s = bpy.context.scene
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)
