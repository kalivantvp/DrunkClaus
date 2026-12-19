# -*- coding: utf-8 -*-
"""
Общая библиотека для моделей Drunk Claus (Blender, без интерфейса).
Что делает:
  - примитивы: трубы по кривой, сферы, лофты (поверхность по сечениям), шумовое смещение;
  - раскраска по вершинам: цвет материала + шум + запечённая окклюзия (AO) = глубина и объём без текстур;
  - материалы для Unity: DC_Vertex (цвет из вершин), DC_Shiny (глянец), DC_Glow (светится), DC_Paint (красится из меню), DC_Nose;
  - экспорт FBX и превью-картинки.
Модели смотрят вперёд по +Y, верх это +Z (как раньше).
"""
import bpy
import bmesh
import math
import os
import random
import sys
from mathutils import Vector, Matrix, noise
from mathutils.bvhtree import BVHTree

OUT = os.environ.get("DC_OUT", os.getcwd())

# чистая сцена: убираем стандартный куб, камеру и свет
for _o in list(bpy.data.objects):
    bpy.data.objects.remove(_o, do_unlink=True)
RENDER = os.environ.get("DC_RENDER", "1") == "1"


def rnd(a, b):
    return random.uniform(a, b)


def lerp(a, b, t):
    return a + (b - a) * t


def clamp01(x):
    return max(0.0, min(1.0, x))


def smoothstep(a, b, x):
    t = clamp01((x - a) / (b - a))
    return t * t * (3 - 2 * t)


def srgb_to_linear(c):
    c = clamp01(c)
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def mix(c1, c2, t):
    return (lerp(c1[0], c2[0], t), lerp(c1[1], c2[1], t), lerp(c1[2], c2[2], t))


def mul(c, k):
    return (c[0] * k, c[1] * k, c[2] * k)


def fbm(p, octaves=3, lac=2.0, gain=0.5):
    """Шум 0..1 из нескольких октав."""
    amp, f, s, norm = 1.0, 1.0, 0.0, 0.0
    for _ in range(octaves):
        s += amp * (noise.noise(Vector(p) * f) * 0.5 + 0.5)
        norm += amp
        amp *= gain
        f *= lac
    return s / norm


# ---------------------------------------------------------------- объекты


def new_obj(name, me, parent=None, loc=(0.0, 0.0, 0.0)):
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = loc
    if parent is not None:
        ob.parent = parent
    return ob


def new_empty(name, parent=None, loc=(0.0, 0.0, 0.0)):
    ob = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(ob)
    ob.empty_display_type = 'PLAIN_AXES'
    ob.empty_display_size = 0.05
    ob.location = loc
    if parent is not None:
        ob.parent = parent
    return ob


def smooth(me):
    for p in me.polygons:
        p.use_smooth = True


def bake_mods(ob):
    """Применяет модификаторы к сетке."""
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev)
    old = ob.data
    ob.modifiers.clear()
    ob.data = me
    if old.users == 0:
        bpy.data.meshes.remove(old)
    smooth(me)
    return ob


# ---------------------------------------------------------------- построение сеток (bmesh)


def circle(sides):
    return [(math.cos(2 * math.pi * k / sides), math.sin(2 * math.pi * k / sides)) for k in range(sides)]


def tube(bm, pts, radii, profile=None, sides=8, closed=False, cap=True, mat_index=0, up_hint=None):
    """Труба вдоль ломаной. radii: число на каждую точку. profile: сечение [(u, v)], по умолчанию круг.
    u идёт вдоль up_hint (вверх), v поперёк."""
    n = len(pts)
    if profile is None:
        profile = circle(sides)
    pts = [Vector(p) for p in pts]
    tans = []
    for i in range(n):
        if closed:
            a, b = pts[(i - 1) % n], pts[(i + 1) % n]
        else:
            a, b = pts[max(i - 1, 0)], pts[min(i + 1, n - 1)]
        t = (b - a)
        tans.append(t.normalized() if t.length > 1e-9 else Vector((0, 1, 0)))

    t0 = tans[0]
    if up_hint is not None:
        ref = Vector(up_hint)
    else:
        ref = Vector((0.0, 0.0, 1.0)) if abs(t0.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    nrm = ref - t0 * ref.dot(t0)
    if nrm.length < 1e-6:
        nrm = t0.orthogonal()
    nrm.normalize()

    rings = []
    for i in range(n):
        t = tans[i]
        nrm = nrm - t * nrm.dot(t)
        if nrm.length < 1e-6:
            nrm = t.orthogonal()
        nrm.normalize()
        bn = t.cross(nrm)
        r = radii[i] if not isinstance(radii, (int, float)) else radii
        rings.append([bm.verts.new(pts[i] + (nrm * u + bn * v) * r) for (u, v) in profile])

    m = len(profile)
    span = range(n) if closed else range(n - 1)
    for i in span:
        a, b = rings[i], rings[(i + 1) % n]
        for k in range(m):
            try:
                f = bm.faces.new((a[k], a[(k + 1) % m], b[(k + 1) % m], b[k]))
                f.material_index = mat_index
            except ValueError:
                pass
    if cap and not closed:
        try:
            f = bm.faces.new(rings[0][::-1])
            f.material_index = mat_index
            f = bm.faces.new(rings[-1])
            f.material_index = mat_index
        except ValueError:
            pass
    return rings


def loft(bm, rings, closed_ring=True, cap_start=True, cap_end=True, mat_index=0):
    """Поверхность по готовым кольцам точек (каждое кольцо: список Vector одной длины)."""
    vr = [[bm.verts.new(p) for p in ring] for ring in rings]
    m = len(vr[0])
    for i in range(len(vr) - 1):
        a, b = vr[i], vr[i + 1]
        rng = range(m) if closed_ring else range(m - 1)
        for k in rng:
            try:
                f = bm.faces.new((a[k], a[(k + 1) % m], b[(k + 1) % m], b[k]))
                f.material_index = mat_index
            except ValueError:
                pass
    if closed_ring and cap_start:
        try:
            f = bm.faces.new(vr[0][::-1])
            f.material_index = mat_index
        except ValueError:
            pass
    if closed_ring and cap_end:
        try:
            f = bm.faces.new(vr[-1])
            f.material_index = mat_index
        except ValueError:
            pass
    return vr


def _tag(ret, mat_index):
    faces = set()
    for v in ret["verts"]:
        for f in v.link_faces:
            faces.add(f)
    for f in faces:
        f.material_index = mat_index


def add_sphere(bm, center, r, mat_index=0, scale=(1.0, 1.0, 1.0), segs=(12, 8), rot=None):
    ret = bmesh.ops.create_uvsphere(bm, u_segments=segs[0], v_segments=segs[1], radius=r)
    verts = ret["verts"]
    for v in verts:
        p = Vector((v.co.x * scale[0], v.co.y * scale[1], v.co.z * scale[2]))
        if rot is not None:
            p = rot @ p
        v.co = p + Vector(center)
    _tag(ret, mat_index)
    return verts


def add_box(bm, center, size, mat_index=0, rot=None, bevel=0.0):
    ret = bmesh.ops.create_cube(bm, size=1.0)
    verts = ret["verts"]
    for v in verts:
        p = Vector((v.co.x * size[0], v.co.y * size[1], v.co.z * size[2]))
        if rot is not None:
            p = rot @ p
        v.co = p + Vector(center)
    _tag(ret, mat_index)
    if bevel > 0.0:
        geom = list({e for v in verts for e in v.link_edges})
        bmesh.ops.bevel(bm, geom=geom, offset=bevel, segments=2, affect='EDGES', material=mat_index)
    return verts


def add_cone(bm, base, direction, length, r_base, r_tip, mat_index=0, segments=8):
    d = Vector(direction).normalized()
    rot = Vector((0.0, 0.0, 1.0)).rotation_difference(d).to_matrix().to_4x4()
    center = Vector(base) + d * (length * 0.5)
    ret = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segments, radius1=r_base, radius2=r_tip,
                                depth=length, matrix=Matrix.Translation(center) @ rot)
    _tag(ret, mat_index)
    return ret["verts"]


def add_blob(bm, base, direction, length, width, mat_index=0, segs=(8, 6)):
    """Клок шерсти: вытянутый эллипсоид вдоль direction."""
    d = Vector(direction).normalized()
    rot = Vector((0.0, 0.0, 1.0)).rotation_difference(d).to_matrix().to_4x4()
    ret = bmesh.ops.create_uvsphere(bm, u_segments=segs[0], v_segments=segs[1], radius=1.0)
    M = Matrix.Translation(Vector(base) + d * (length * 0.35)) @ rot @ Matrix.Diagonal((width, width, length * 0.6, 1.0))
    bmesh.ops.transform(bm, matrix=M, verts=ret["verts"])
    _tag(ret, mat_index)


def mirror_x(pts):
    return [(-p[0], p[1], p[2]) for p in pts]


def catmull(pts, per=5):
    P = [Vector(p) for p in pts]
    P = [P[0] * 2 - P[1]] + P + [P[-1] * 2 - P[-2]]
    out = []
    for i in range(1, len(P) - 2):
        p0, p1, p2, p3 = P[i - 1], P[i], P[i + 1], P[i + 2]
        for s in range(per):
            t = s / per
            t2, t3 = t * t, t * t * t
            out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3))
    out.append(P[-2])
    return out


def lerp_radii(n, a, b):
    return [a + (b - a) * (i / (n - 1.0)) for i in range(n)]


def spiral(center, r0, r1, turns, plane="xz", steps=18, start=0.0, offset=(0, 0, 0)):
    """Завиток (волюта) для украшений саней. plane: в какой плоскости лежит."""
    pts = []
    for i in range(steps):
        t = i / (steps - 1.0)
        a = start + t * turns * 2 * math.pi
        r = lerp(r0, r1, t)
        u, v = math.cos(a) * r, math.sin(a) * r
        if plane == "xz":
            p = Vector((u, 0, v))
        elif plane == "yz":
            p = Vector((0, u, v))
        else:
            p = Vector((u, v, 0))
        pts.append(p + Vector(center) + Vector(offset))
    return pts


def skin_object(name, pts, radii, subdiv=2, parent=None, loc=(0.0, 0.0, 0.0), edges=None):
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    sk = bm.verts.layers.skin.verify()
    vs = []
    for p, r in zip(pts, radii):
        v = bm.verts.new(p)
        v[sk].radius = r if isinstance(r, tuple) else (r, r)
        vs.append(v)
    vs[0][sk].use_root = True
    if edges is None:
        edges = [(i, i + 1) for i in range(len(vs) - 1)]
    for a, b in edges:
        bm.edges.new((vs[a], vs[b]))
    bm.to_mesh(me)
    bm.free()
    ob = new_obj(name, me, parent, loc)
    sm = ob.modifiers.new("Skin", 'SKIN')
    sm.use_smooth_shade = True
    sm.branch_smoothing = 0.9
    sub = ob.modifiers.new("Sub", 'SUBSURF')
    sub.levels = subdiv
    sub.render_levels = subdiv
    return ob


def mesh_from_bm(name, bm, mats, parent=None, loc=(0.0, 0.0, 0.0), subdiv=0, flat=False):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in mats:
        me.materials.append(material(m))
    if not flat:
        smooth(me)
    ob = new_obj(name, me, parent, loc)
    if subdiv > 0:
        sub = ob.modifiers.new("Sub", 'SUBSURF')
        sub.levels = subdiv
        sub.render_levels = subdiv
        bake_mods(ob)
    return ob


def displace_verts(me, fn):
    """fn(co: Vector, normal: Vector) -> Vector смещение."""
    me.calc_normals() if hasattr(me, "calc_normals") else None
    for v in me.vertices:
        v.co = v.co + fn(v.co.copy(), v.normal.copy())
    me.update()


# ---------------------------------------------------------------- доп. помощники


def ring_loft(bm, rings, mats):
    """rings: список колец (список Vector). Кольцо из одной точки превращается в веер. mats[i] — материал между кольцом i и i+1."""
    vr = [[bm.verts.new(p) for p in ring] for ring in rings]
    for i in range(len(vr) - 1):
        a, b = vr[i], vr[i + 1]
        mi = mats[min(i, len(mats) - 1)]
        if len(b) == 1:
            for k in range(len(a)):
                try:
                    f = bm.faces.new((a[k], a[(k + 1) % len(a)], b[0]))
                    f.material_index = mi
                except ValueError:
                    pass
        elif len(a) == 1:
            for k in range(len(b)):
                try:
                    f = bm.faces.new((a[0], b[(k + 1) % len(b)], b[k]))
                    f.material_index = mi
                except ValueError:
                    pass
        else:
            m = len(a)
            for k in range(m):
                try:
                    f = bm.faces.new((a[k], a[(k + 1) % m], b[(k + 1) % m], b[k]))
                    f.material_index = mi
                except ValueError:
                    pass
    return vr


def add_star(bm, center, R, r, thick, mat_index):
    cx, cy, cz = center
    front, back = [], []
    for i in range(10):
        a = math.pi / 2 + i * math.pi / 5
        rad = R if i % 2 == 0 else r
        x, z = math.cos(a) * rad, math.sin(a) * rad
        front.append(bm.verts.new((cx + x, cy + thick, cz + z)))
        back.append(bm.verts.new((cx + x, cy - thick, cz + z)))
    cf = bm.verts.new((cx, cy + thick * 1.6, cz))
    cb = bm.verts.new((cx, cy - thick * 1.6, cz))
    for i in range(10):
        j = (i + 1) % 10
        for tri in ((front[i], front[j], cf), (back[j], back[i], cb), (front[i], back[i], back[j], front[j])):
            try:
                f = bm.faces.new(tri)
                f.material_index = mat_index
            except ValueError:
                pass


# ---------------------------------------------------------------- материалы


# Имя материала в Blender задаёт слот: цвет берётся из вершин, а палитра ниже только даёт "базовый цвет" до раскраски.
PALETTE = {
    "DC_Fur": (0.34, 0.21, 0.12), "DC_FurB": (0.40, 0.26, 0.15), "DC_FurDark": (0.21, 0.13, 0.08),
    "DC_FurSaddle": (0.28, 0.17, 0.10), "DC_FurLight": (0.88, 0.82, 0.72), "DC_Muzzle": (0.20, 0.14, 0.11),
    "DC_Antler": (0.62, 0.50, 0.38), "DC_Hoof": (0.06, 0.05, 0.045), "DC_Harness": (0.92, 0.42, 0.06),
    "DC_Gold": (0.95, 0.72, 0.15), "DC_Eye": (0.02, 0.02, 0.02), "DC_NoseDark": (0.07, 0.05, 0.05),
    "DC_Red": (0.72, 0.06, 0.07), "DC_FurWhite": (0.95, 0.95, 0.97), "DC_Glove": (0.05, 0.05, 0.06),
    "DC_Leather": (0.30, 0.17, 0.08), "DC_Bark": (0.25, 0.15, 0.09), "DC_Needle": (0.07, 0.27, 0.14),
    "DC_Snow": (0.95, 0.97, 1.0), "DC_Wood": (0.55, 0.38, 0.22), "DC_Paint": (1.0, 1.0, 1.0),
    "DC_Dark": (0.08, 0.08, 0.10), "DC_Velvet": (0.45, 0.04, 0.08), "DC_Skin": (0.95, 0.68, 0.56),
    "DC_Wall": (0.8, 0.75, 0.65), "DC_Roof": (0.35, 0.15, 0.14), "DC_Brick": (0.48, 0.20, 0.16),
    "DC_Glass": (1.0, 0.8, 0.4), "DC_Ceramic": (0.85, 0.8, 0.7), "DC_Green": (0.1, 0.4, 0.2),
    "DC_Stone": (0.45, 0.46, 0.5), "DC_Cloth": (0.9, 0.9, 0.9),
    "DC_Blue": (0.15, 0.30, 0.75), "DC_Cream": (0.93, 0.88, 0.75), "DC_Burlap": (0.58, 0.42, 0.24),
    "DC_GlowRed": (1.0, 0.12, 0.10), "DC_GlowGold": (1.0, 0.78, 0.2), "DC_GlowBlue": (0.2, 0.5, 1.0),
    "DC_GlowGreen": (0.2, 1.0, 0.4), "DC_GlowWarm": (1.0, 0.85, 0.5),
}

# В какой слот Unity попадает каждый материал.
SLOT = {
    "DC_Gold": "DC_Shiny", "DC_Dark": "DC_Shiny", "DC_Glass": "DC_Glow", "DC_Paint": "DC_Paint", "DC_NoseDark": "DC_Nose",
    "DC_Eye": "DC_Shiny", "DC_Ceramic": "DC_Shiny", "DC_Glove": "DC_Vertex",
}
GLOW_NAMES = ("DC_Glow",)

_mats = {}


def material(name):
    if name in _mats:
        return _mats[name]
    m = bpy.data.materials.new(name)
    _mats[name] = m
    return m


def pal(name):
    return PALETTE.get(name, (0.5, 0.5, 0.5))


def slot_material(slot):
    """Материал с узлами: цвет из атрибута Col (так превью совпадает с игрой)."""
    key = "SLOT_" + slot
    if key in _mats:
        return _mats[key]
    m = bpy.data.materials.new(slot)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    attr = nt.nodes.new("ShaderNodeVertexColor")
    attr.layer_name = "Col"
    out = bsdf.inputs["Base Color"]
    if slot == "DC_Paint":
        rgb = nt.nodes.new("ShaderNodeMix")
        rgb.data_type = 'RGBA'
        rgb.blend_type = 'MULTIPLY'
        rgb.inputs[0].default_value = 1.0
        rgb.inputs[7].default_value = (0.78, 0.07, 0.08, 1.0) if len(rgb.inputs) > 7 else (0.78, 0.07, 0.08, 1.0)
        nt.links.new(attr.outputs["Color"], rgb.inputs[6])
        nt.links.new(rgb.outputs[2], out)
    else:
        nt.links.new(attr.outputs["Color"], out)
    bsdf.inputs["Roughness"].default_value = {"DC_Shiny": 0.3, "DC_Nose": 0.4}.get(slot, 0.75)
    if slot == "DC_Shiny":
        bsdf.inputs["Metallic"].default_value = 0.5
    if slot == "DC_Glow":
        nt.links.new(attr.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 1.6
    _mats[key] = m
    return m


# ---------------------------------------------------------------- раскраска и окклюзия


def gather_meshes(roots):
    obs = []
    for r in roots:
        for o in [r] + list(r.children_recursive):
            if o.type == 'MESH':
                obs.append(o)
    return obs


def cosine_dir(n, u, v):
    """Направление в полусфере вокруг нормали n по косинусному закону."""
    r = math.sqrt(u)
    th = 2 * math.pi * v
    x, y, z = r * math.cos(th), r * math.sin(th), math.sqrt(max(0.0, 1 - u))
    t = n.orthogonal().normalized()
    b = n.cross(t)
    return (t * x + b * y + n * z).normalized()


def finalize(roots, color_fn=None, ao_dist=0.5, ao_strength=0.75, ao_rays=20, ao_floor=0.3, slot_map=None):
    """
    Раскрашивает все меши под roots:
      цвет = палитра материала * color_fn(...) * AO;
    и переводит материалы в слоты Unity (DC_Vertex, DC_Shiny, DC_Glow, DC_Paint, DC_Nose).
    color_fn(ob, world_pos, world_normal, mat_name, base_color) -> (r,g,b) или None.
    """
    bpy.context.view_layer.update()
    obs = gather_meshes(roots)

    # Общая сетка для окклюзии в мировых координатах.
    verts, polys = [], []
    for o in obs:
        mw = o.matrix_world
        base = len(verts)
        verts.extend([mw @ v.co for v in o.data.vertices])
        for p in o.data.polygons:
            polys.append(tuple(base + i for i in p.vertices))
    bvh = BVHTree.FromPolygons(verts, polys) if polys else None

    slot_map = slot_map or SLOT
    for o in obs:
        me = o.data
        mw = o.matrix_world
        nmat = mw.to_3x3()
        names = [(m.name if m is not None else "DC_Fur") for m in me.materials] or ["DC_Fur"]
        names = [n.replace("SLOT_", "").split(".")[0] for n in names]

        acc = [[0.0, 0.0, 0.0, 0] for _ in me.vertices]
        vmat = [None] * len(me.vertices)
        for p in me.polygons:
            nm = names[min(p.material_index, len(names) - 1)]
            c = pal(nm)
            for vi in p.vertices:
                a = acc[vi]
                a[0] += c[0]
                a[1] += c[1]
                a[2] += c[2]
                a[3] += 1
                if vmat[vi] is None:
                    vmat[vi] = nm

        me.calc_loop_triangles() if hasattr(me, "calc_loop_triangles") else None
        # Нормали вершин (из полигонов).
        vnorm = [Vector((0, 0, 0)) for _ in me.vertices]
        for p in me.polygons:
            for vi in p.vertices:
                vnorm[vi] += p.normal * p.area

        if "Col" in me.color_attributes:
            me.color_attributes.remove(me.color_attributes["Col"])
        ca = me.color_attributes.new(name="Col", type='BYTE_COLOR', domain='POINT')
        me.color_attributes.active_color = ca
        me.color_attributes.render_color_index = list(me.color_attributes).index(ca)

        glow_slot = None
        for vi, v in enumerate(me.vertices):
            a = acc[vi]
            if a[3] == 0:
                col = (0.5, 0.5, 0.5)
            else:
                col = (a[0] / a[3], a[1] / a[3], a[2] / a[3])
            wp = mw @ v.co
            wn = (nmat @ vnorm[vi]).normalized() if vnorm[vi].length > 1e-9 else Vector((0, 0, 1))
            nm = vmat[vi] or "DC_Fur"
            if color_fn is not None:
                res = color_fn(o, wp, wn, nm, col)
                if res is not None:
                    col = res
            ao = 1.0
            if bvh is not None and ao_rays > 0 and not nm.startswith("DC_Glow") and nm != "DC_Glass":
                occ = 0.0
                org = wp + wn * 0.004
                for k in range(ao_rays):
                    d = cosine_dir(wn, (k + random.random()) / ao_rays, random.random())
                    hit = bvh.ray_cast(org, d, ao_dist)
                    if hit[0] is not None:
                        occ += 1.0 - (hit[3] / ao_dist) * 0.5
                ao = 1.0 - ao_strength * (occ / ao_rays)
                ao = max(ao_floor, ao)
            if nm.startswith("DC_Glow") or nm == "DC_Glass":
                ao = 1.0
            r, g, b = clamp01(col[0] * ao), clamp01(col[1] * ao), clamp01(col[2] * ao)
            ca.data[vi].color = (srgb_to_linear(r), srgb_to_linear(g), srgb_to_linear(b), 1.0)

        # Слоты материалов.
        new_slots = []
        remap = {}
        for i, nm in enumerate(names):
            slot = slot_map.get(nm) or ("DC_Glow" if nm.startswith("DC_Glow") else "DC_Vertex")
            if slot not in new_slots:
                new_slots.append(slot)
            remap[i] = new_slots.index(slot)
        orig_idx = [p.material_index for p in me.polygons]
        me.materials.clear()
        for s in new_slots:
            me.materials.append(slot_material(s))
        for p, oi in zip(me.polygons, orig_idx):
            p.material_index = remap.get(oi, 0)
        smooth(me)


# ---------------------------------------------------------------- экспорт и превью


def select_tree(root):
    for o in bpy.context.scene.objects:
        o.select_set(False)
    objs = [root] + list(root.children_recursive)
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    return objs


def export_fbx(root, name):
    select_tree(root)
    path = os.path.join(OUT, name)
    kwargs = dict(filepath=path, use_selection=True, object_types={'EMPTY', 'MESH'},
                  apply_scale_options='FBX_SCALE_ALL', bake_space_transform=False,
                  axis_forward='-Z', axis_up='Y', use_mesh_modifiers=False, mesh_smooth_type='FACE',
                  add_leaf_bones=False, path_mode='AUTO')
    try:
        bpy.ops.export_scene.fbx(colors_type='SRGB', **kwargs)
    except TypeError:
        bpy.ops.export_scene.fbx(**kwargs)
    print("EXPORTED", path)


_render_ready = {}


def setup_render():
    if _render_ready:
        return _render_ready["cam"]
    sc = bpy.context.scene
    try:
        sc.render.engine = 'BLENDER_EEVEE'
    except Exception:
        pass
    sc.render.resolution_x = 1000
    sc.render.resolution_y = 700
    sc.render.image_settings.file_format = 'PNG'
    w = bpy.data.worlds.new("W")
    sc.world = w
    try:
        w.use_nodes = True
        bg = w.node_tree.nodes.get("Background")
        bg.inputs[0].default_value = (0.20, 0.24, 0.34, 1.0)
        bg.inputs[1].default_value = 1.0
    except Exception:
        pass
    sun = bpy.data.lights.new("Sun", 'SUN')
    sun.energy = 3.2
    so = bpy.data.objects.new("Sun", sun)
    sc.collection.objects.link(so)
    so.rotation_euler = (math.radians(50), math.radians(10), math.radians(35))
    fill = bpy.data.lights.new("Fill", 'SUN')
    fill.energy = 1.0
    fo = bpy.data.objects.new("Fill", fill)
    sc.collection.objects.link(fo)
    fo.rotation_euler = (math.radians(60), 0.0, math.radians(-140))
    bm_ = bmesh.new()
    bmesh.ops.create_circle(bm_, cap_ends=True, radius=40.0, segments=48)
    gme = bpy.data.meshes.new("PreviewGround")
    bm_.to_mesh(gme)
    bm_.free()
    gm = bpy.data.materials.new("PreviewGroundMat")
    gm.diffuse_color = (0.88, 0.92, 1.0, 1.0)
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.88, 0.92, 1.0, 1.0)
    gme.materials.append(gm)
    go = bpy.data.objects.new("PreviewGround", gme)
    sc.collection.objects.link(go)
    go.location = (0, 0, -0.02)
    cam = bpy.data.cameras.new("Cam")
    co = bpy.data.objects.new("Cam", cam)
    sc.collection.objects.link(co)
    sc.camera = co
    _render_ready["cam"] = co
    return co


def shoot(name, location, target, lens=50):
    if not RENDER:
        return
    cam = setup_render()
    cam.location = location
    cam.data.lens = lens
    d = Vector(target) - Vector(location)
    cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    path = os.path.join(OUT, name)
    bpy.context.scene.render.filepath = path
    try:
        bpy.ops.render.render(write_still=True)
        print("RENDERED", path)
    except Exception as e:
        print("RENDER_ERR", e)
        try:
            sc = bpy.context.scene
            sc.render.engine = 'BLENDER_WORKBENCH'
            sc.display.shading.light = 'STUDIO'
            sc.display.shading.color_type = 'VERTEX'
            bpy.ops.render.render(write_still=True)
            print("RENDERED(workbench)", path)
        except Exception as e2:
            print("RENDER_ERR2", e2)


def remove_tree(root):
    for o in [root] + list(root.children_recursive):
        bpy.data.objects.remove(o, do_unlink=True)


def stats(root):
    tris = 0
    for o in gather_meshes([root]):
        for p in o.data.polygons:
            tris += len(p.vertices) - 2
    print("TRIS", root.name, tris)
