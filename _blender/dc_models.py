# -*- coding: utf-8 -*-
"""
Drunk Claus: Last Delivery. Модели для Unity, собираются в Blender без графического интерфейса:
    blender -b --factory-startup -P dc_models.py
Переменные окружения: DC_OUT (куда класть FBX и картинки), DC_PART (deer / hands / all), DC_RENDER (1 или 0).

Что получается:
  DC_Reindeer.fbx  олень: Body, Head (с Nose и рогами), Hip0..3 с дочерним Knee, Harness и точки TraceRear, TraceFront, Bridle
  DC_Hand.fbx      рука Деда в чёрной перчатке с меховой манжетой, сжимает поводья (начало координат в запястье)
  DC_Sleeve.fbx    красный рукав единичной длины вдоль +Y (в Unity растягивается от плеча до руки)
Модели смотрят вперёд по +Y, верх это +Z. Материалы называются DC_*, Unity подменяет их своими по имени.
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
PART = os.environ.get("DC_PART", "all")
RENDER = os.environ.get("DC_RENDER", "1") == "1"
random.seed(11)

PALETTE = {
    # имя: (цвет, шероховатость, металличность)
    "DC_Fur": ((0.31, 0.19, 0.10), 0.9, 0.0),
    "DC_FurB": ((0.35, 0.22, 0.12), 0.9, 0.0),
    "DC_FurDark": ((0.20, 0.12, 0.075), 0.9, 0.0),
    "DC_FurSaddle": ((0.27, 0.16, 0.09), 0.9, 0.0),
    "DC_FurLight": ((0.86, 0.80, 0.70), 0.95, 0.0),
    "DC_Muzzle": ((0.22, 0.15, 0.12), 0.7, 0.0),
    "DC_Antler": ((0.56, 0.43, 0.31), 0.7, 0.0),
    "DC_Hoof": ((0.05, 0.04, 0.035), 0.5, 0.0),
    "DC_Harness": ((0.95, 0.42, 0.05), 0.55, 0.0),
    "DC_Gold": ((0.95, 0.72, 0.15), 0.3, 0.8),
    "DC_Eye": ((0.01, 0.01, 0.01), 0.1, 0.0),
    "DC_NoseDark": ((0.06, 0.04, 0.04), 0.4, 0.0),
    "DC_Red": ((0.72, 0.06, 0.07), 0.85, 0.0),
    "DC_FurWhite": ((0.95, 0.95, 0.97), 0.95, 0.0),
    "DC_Glove": ((0.05, 0.05, 0.06), 0.55, 0.0),
    "DC_Leather": ((0.28, 0.15, 0.07), 0.6, 0.0),
}

_mats = {}


def mat(name):
    if name in _mats:
        return _mats[name]
    color, rough, metal = PALETTE[name]
    m = bpy.data.materials.new(name)
    try:
        m.use_nodes = True
    except Exception:
        pass
    m.diffuse_color = (color[0], color[1], color[2], 1.0)
    if m.node_tree is not None:
        bsdf = m.node_tree.nodes.get("Principled BSDF")
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
            bsdf.inputs["Roughness"].default_value = rough
            bsdf.inputs["Metallic"].default_value = metal
    _mats[name] = m
    return m


# ---------------------------------------------------------------- вспомогательное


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


def bake(ob, post_scale=None):
    """Применяет все модификаторы к сетке объекта (и масштаб вдоль осей, если задан)."""
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev)
    old = ob.data
    ob.modifiers.clear()
    ob.data = me
    if old.users == 0:
        bpy.data.meshes.remove(old)
    if post_scale is not None:
        me.transform(Matrix.Diagonal((post_scale[0], post_scale[1], post_scale[2], 1.0)))
    smooth(me)
    return ob


def circle(sides):
    return [(math.cos(2 * math.pi * k / sides), math.sin(2 * math.pi * k / sides)) for k in range(sides)]


def tube(bm, pts, radii, profile=None, sides=8, closed=False, cap=True, mat_index=0, up_hint=None):
    """Труба вдоль ломаной. radii: число на каждую точку. profile: сечение [(u, v)], по умолчанию круг."""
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
        tans.append((b - a).normalized())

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
            f = bm.faces.new((a[k], a[(k + 1) % m], b[(k + 1) % m], b[k]))
            f.material_index = mat_index
    if cap and not closed:
        f = bm.faces.new(rings[0][::-1])
        f.material_index = mat_index
        f = bm.faces.new(rings[-1])
        f.material_index = mat_index


def add_sphere(bm, center, r, mat_index=0, scale=(1.0, 1.0, 1.0), segs=(12, 8)):
    ret = bmesh.ops.create_uvsphere(bm, u_segments=segs[0], v_segments=segs[1], radius=r)
    verts = ret["verts"]
    for v in verts:
        v.co = Vector((v.co.x * scale[0], v.co.y * scale[1], v.co.z * scale[2])) + Vector(center)
    faces = set()
    for v in verts:
        for f in v.link_faces:
            faces.add(f)
    for f in faces:
        f.material_index = mat_index


def add_cone(bm, base, direction, length, r_base, r_tip, mat_index=0, segments=5):
    d = Vector(direction).normalized()
    rot = Vector((0.0, 0.0, 1.0)).rotation_difference(d).to_matrix().to_4x4()
    center = Vector(base) + d * (length * 0.5)
    ret = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segments, radius1=r_base, radius2=r_tip,
                                depth=length, matrix=Matrix.Translation(center) @ rot)
    faces = set()
    for v in ret["verts"]:
        for f in v.link_faces:
            faces.add(f)
    for f in faces:
        f.material_index = mat_index


def add_blob(bm, base, direction, length, width, mat_index=0):
    """Пушистый клок шерсти: вытянутый эллипсоид, лежащий вдоль direction."""
    d = Vector(direction).normalized()
    rot = Vector((0.0, 0.0, 1.0)).rotation_difference(d).to_matrix().to_4x4()
    ret = bmesh.ops.create_uvsphere(bm, u_segments=6, v_segments=4, radius=1.0)
    M = Matrix.Translation(Vector(base) + d * (length * 0.35)) @ rot @ Matrix.Diagonal((width, width, length * 0.6, 1.0))
    bmesh.ops.transform(bm, matrix=M, verts=ret["verts"])
    faces = set()
    for v in ret["verts"]:
        for f in v.link_faces:
            faces.add(f)
    for f in faces:
        f.material_index = mat_index


def mirror_x(pts):
    return [(-p[0], p[1], p[2]) for p in pts]


def catmull(pts, per=5):
    """Сглаженная ломаная через контрольные точки (Catmull-Rom)."""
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


def skin_object(name, pts, radii, subdiv=2, displace=0.0, parent=None, loc=(0.0, 0.0, 0.0), edges=None):
    """Органичная форма из скелета: модификатор Skin плюс Subdivision."""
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
    if displace > 0:
        tex = bpy.data.textures.new(name + "_fur", 'CLOUDS')
        tex.noise_scale = 0.03 if name == "Body" else 0.05
        d = ob.modifiers.new("Fur", 'DISPLACE')
        d.texture = tex
        d.strength = displace
        d.mid_level = 0.5
    return ob


def object_from_bm(name, bm, mats, parent=None, loc=(0.0, 0.0, 0.0), subdiv=0, flat_mats=()):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in mats:
        me.materials.append(mat(m))
    smooth(me)
    for p in me.polygons:
        if p.material_index in flat_mats:
            p.use_smooth = False
    ob = new_obj(name, me, parent, loc)
    if subdiv > 0:
        sub = ob.modifiers.new("Sub", 'SUBSURF')
        sub.levels = subdiv
        sub.render_levels = subdiv
        bake(ob)
    return ob


# ---------------------------------------------------------------- олень

SPINE = [
    (0.0, -0.80, 0.86), (0.0, -0.55, 0.88), (0.0, -0.20, 0.86), (0.0, 0.18, 0.84),
    (0.0, 0.50, 0.82), (0.0, 0.70, 0.96), (0.0, 0.80, 1.16), (0.0, 0.88, 1.33),
    (-0.20, -0.50, 0.76), (0.20, -0.50, 0.76),   # окорока
    (-0.19, 0.48, 0.72), (0.19, 0.48, 0.72),     # лопатки
]
SPINE_R = [0.05, 0.22, 0.20, 0.27, 0.285, 0.19, 0.14, 0.115, 0.15, 0.15, 0.15, 0.15]
SPINE_E = [(0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 6), (6, 7), (1, 8), (1, 9), (4, 10), (4, 11)]


def build_body(root):
    ob = skin_object("Body", SPINE, SPINE_R, subdiv=2, displace=0.016, parent=root, edges=SPINE_E)
    bake(ob, post_scale=(0.82, 1.0, 1.0))
    me = ob.data
    for m in ("DC_Fur", "DC_FurB", "DC_FurLight", "DC_FurSaddle"):
        me.materials.append(mat(m))

    # Расцветка: светлый "нагрудник" на груди, шее и животе, тёмное седло на спине, лёгкие пятна тона.
    for p in me.polygons:
        c, n = p.center, p.normal
        s = -n.z * 0.9 + max(0.0, n.y) * max(0.0, c.y - 0.4) * 2.2
        if c.y < -0.72:
            s += 0.4
        if s > 0.5 + noise.noise(c * 6.0) * 0.12:
            p.material_index = 2
        elif n.z > 0.5 and c.y < 0.55:
            p.material_index = 3
        else:
            p.material_index = 1 if noise.noise(c * 1.4 + Vector((5.0, 5.0, 5.0))) > 0.3 else 0

    bm = bmesh.new()
    bm.from_mesh(me)

    # Пушистый светлый воротник на груди и шее.
    light = [p for p in me.polygons if p.material_index == 2 and p.center.y > 0.3 and p.center.z > 0.5]
    random.shuffle(light)
    for p in light[:340]:
        n = p.normal
        d = n * 0.5 + Vector((0.0, 0.15, -0.75))
        add_blob(bm, p.center - n * 0.015, d, random.uniform(0.09, 0.14), 0.04, 2)

    # Хвост.
    tube(bm, [(0.0, -0.74, 0.92), (0.0, -0.86, 0.9), (0.0, -0.93, 0.84)], [0.05, 0.048, 0.014], sides=7, mat_index=2)
    bm.to_mesh(me)
    bm.free()
    smooth(me)
    return ob


def build_head(root, pivot):
    pts = [(0.0, 0.04, 0.06), (0.0, 0.20, -0.02), (0.0, 0.34, -0.12), (0.0, 0.43, -0.20)]
    ob = skin_object("Head", pts, [0.115, 0.105, 0.075, 0.058], subdiv=2, displace=0.004, parent=root, loc=pivot)
    bake(ob, post_scale=(0.86, 1.0, 1.0))
    me = ob.data
    for m in ("DC_Fur", "DC_Muzzle", "DC_Eye", "DC_FurLight"):
        me.materials.append(mat(m))
    for p in me.polygons:
        p.material_index = 1 if p.center.y > 0.31 + noise.noise(p.center * 12.0) * 0.02 else 0

    bm = bmesh.new()
    bm.from_mesh(me)
    for s in (-1, 1):
        add_sphere(bm, (0.088 * s, 0.14, 0.05), 0.024, 2, scale=(0.7, 1.0, 1.0))
        # Уши: плоские листики в стороны и вверх.
        tube(bm, [(0.07 * s, -0.03, 0.09), (0.15 * s, -0.06, 0.15), (0.25 * s, -0.10, 0.20)],
             [0.048, 0.040, 0.010], profile=[(u * 1.0, v * 0.32) for (u, v) in circle(8)], mat_index=0)
    # Светлый пух между рогами и на щеках.
    for i in range(26):
        a = random.uniform(0, 2 * math.pi)
        base = (math.cos(a) * 0.08, 0.02 + random.uniform(-0.03, 0.05), 0.07 + math.sin(a) * 0.04 + 0.03)
        add_blob(bm, base, (math.cos(a), -0.2, 0.7), random.uniform(0.05, 0.08), 0.022, 3)
    bm.to_mesh(me)
    bm.free()
    smooth(me)

    # Нос отдельным объектом: у Рудольфа в Unity его материал заменяется на светящийся.
    nbm = bmesh.new()
    add_sphere(nbm, (0.0, 0.0, 0.0), 0.047, 0, segs=(14, 10))
    nose = object_from_bm("Nose", nbm, ["DC_NoseDark"], parent=ob, loc=(0.0, 0.445, -0.205))

    # Рога: толстые, с отростками.
    SC = 0.8
    abm = bmesh.new()
    beam = [(0.05, -0.02, 0.10), (0.10, -0.07, 0.28), (0.17, -0.14, 0.48), (0.20, -0.16, 0.68),
            (0.18, -0.10, 0.86), (0.12, 0.02, 0.98), (0.07, 0.14, 1.00)]
    tines = [
        [(0.10, -0.07, 0.28), (0.14, 0.05, 0.36), (0.13, 0.17, 0.46), (0.10, 0.25, 0.58)],
        [(0.08, -0.05, 0.20), (0.11, 0.08, 0.25), (0.09, 0.19, 0.29)],
        [(0.17, -0.14, 0.48), (0.24, -0.06, 0.58), (0.27, 0.04, 0.72), (0.25, 0.11, 0.86)],
        [(0.20, -0.16, 0.68), (0.30, -0.14, 0.80), (0.36, -0.08, 0.96), (0.36, -0.02, 1.08)],
        [(0.20, -0.16, 0.68), (0.21, -0.28, 0.80), (0.17, -0.38, 0.96)],
        [(0.18, -0.10, 0.86), (0.26, -0.04, 0.98), (0.32, 0.02, 1.12)],
    ]
    for s in (-1, 1):
        path = catmull([(p[0] * s * SC, p[1] * SC, p[2] * SC) for p in beam], 4)
        tube(abm, path, lerp_radii(len(path), 0.046, 0.014), sides=8, mat_index=0)
        for t in tines:
            tp = catmull([(p[0] * s * SC, p[1] * SC, p[2] * SC) for p in t], 4)
            tube(abm, tp, lerp_radii(len(tp), 0.026, 0.008), sides=6, mat_index=0)
        add_sphere(abm, (0.05 * s * SC, -0.02 * SC, 0.10 * SC), 0.06, 0, scale=(1.0, 1.0, 0.8))
    antlers = object_from_bm("Antlers", abm, ["DC_Antler"], parent=ob, loc=(0.0, 0.0, 0.0), subdiv=1)

    new_empty("Bridle", ob, (0.0, 0.34, -0.10))
    return ob, nose, antlers


def build_leg(root, index, hip, front, side):
    """Нога из двух частей: Hip (бедро, начало координат в суставе) и дочерний Knee (голень с копытом)."""
    fwd = 0.07 if not front else 0.0
    upper_len, lower_len = 0.42, 0.42
    upper_pts = [(0.0, 0.0, 0.0), (0.0, fwd * 0.6, -upper_len * 0.5), (0.0, fwd, -upper_len)]
    ubm = bmesh.new()
    radii = [0.125, 0.092, 0.056, 0.052] if not front else [0.098, 0.076, 0.052, 0.050]
    tube(ubm, upper_pts + [(0.0, fwd, -upper_len - 0.05)], radii, sides=10, mat_index=0)
    hip_ob = object_from_bm("Hip%d" % index, ubm, ["DC_Fur"], parent=root, loc=hip, subdiv=1)

    back = -0.08 if not front else -0.02
    lower_pts = [(0.0, 0.0, 0.0), (0.0, back * 0.5, -lower_len * 0.45), (0.0, back, -lower_len * 0.9), (0.0, back, -lower_len)]
    lbm = bmesh.new()
    tube(lbm, [(0.0, 0.0, 0.06)] + lower_pts, [0.050, 0.052, 0.034, 0.037, 0.043], sides=9, mat_index=0)
    # Светлая "манжета" над копытом.
    add_blob(lbm, (0.0, back, -lower_len * 0.78), (0.0, 0.0, -1.0), 0.07, 0.05, 0)
    hoof_top = Vector(lower_pts[-1]) + Vector((0.0, 0.0, 0.03))
    tube(lbm, [hoof_top, hoof_top + Vector((0.0, 0.012, -0.045)), hoof_top + Vector((0.0, 0.025, -0.07))],
         [0.042, 0.056, 0.058], profile=[(u * 0.9, v * 1.15) for (u, v) in circle(9)], mat_index=1)
    knee = object_from_bm("Knee", lbm, ["DC_FurDark", "DC_Hoof"], parent=hip_ob, loc=upper_pts[-1], subdiv=1)
    return hip_ob, knee


def ray_ring(bvh, center, axis, off, steps=44):
    """Кольцо, прилегающее к телу: лучи из центра в плоскости, перпендикулярной оси."""
    center = Vector(center)
    a = Vector(axis).normalized()
    u = Vector((1.0, 0.0, 0.0))
    v = a.cross(u).normalized()
    pts = []
    for k in range(steps):
        ang = 2 * math.pi * k / steps
        d = u * math.cos(ang) + v * math.sin(ang)
        hit = bvh.ray_cast(center, d, 3.0)
        if hit[0] is None:
            continue
        pts.append(hit[0] + d * off)
    return pts


def build_harness(root, body):
    me = body.data
    bvh = BVHTree.FromPolygons([v.co.copy() for v in me.vertices], [tuple(p.vertices) for p in me.polygons])
    bm = bmesh.new()

    def rect(w, t):
        return [(1.0, t / w), (-1.0, t / w), (-1.0, -t / w), (1.0, -t / w)]

    neck_axis = (0.0, 0.44, 0.9)
    bands = [
        ((0.0, 0.77, 1.10), neck_axis, 0.022, 0.052, 0.024),   # мягкий воротник на шее
        ((0.0, 0.55, 0.83), (0.0, 1.0, 0.0), 0.022, 0.065, 0.020),  # широкая шлея на груди
        ((0.0, 0.10, 0.85), (0.0, 1.0, 0.0), 0.020, 0.032, 0.015),  # подпруга под брюхом
    ]
    chest_ring = None
    for (center, axis, off, half_w, thick) in bands:
        pts = ray_ring(bvh, center, axis, off)
        if len(pts) < 8:
            continue
        tube(bm, pts, [half_w] * len(pts), profile=rect(half_w, thick), closed=True, mat_index=0, up_hint=axis)
        if center[1] == 0.55:
            chest_ring = pts

    # Спинной ремень от воротника к крупу.
    top = []
    for k in range(14):
        y = 0.72 - k * 0.09
        hit = bvh.ray_cast(Vector((0.0, y, 2.5)), Vector((0.0, 0.0, -1.0)), 4.0)
        if hit[0] is not None:
            top.append(hit[0] + Vector((0.0, 0.0, 0.022)))
    if len(top) > 3:
        tube(bm, top, [0.024] * len(top), profile=rect(0.024, 0.012), mat_index=0, up_hint=(1.0, 0.0, 0.0))
        add_sphere(bm, top[-1] + Vector((0.0, -0.01, 0.012)), 0.032, 1, segs=(10, 8))

    # Бубенцы свисают с груди.
    if chest_ring:
        order = sorted(range(len(chest_ring)), key=lambda i: chest_ring[i].z)
        for rank, i in enumerate(order[:3]):
            r = 0.042 if rank == 0 else 0.03
            add_sphere(bm, chest_ring[i] + Vector((0.0, 0.0, -r * 0.8)), r, 1, segs=(12, 8))
    harness = object_from_bm("Harness", bm, ["DC_Harness", "DC_Gold"], parent=root, subdiv=0, flat_mats=(0,))
    return harness


def build_deer():
    root = new_empty("Reindeer")
    body = build_body(root)
    head, nose, antlers = build_head(root, (0.0, 0.88, 1.34))

    legs = []
    positions = [
        (-0.17, 0.52, 0.80, True),    # 0 передняя левая
        (0.17, 0.52, 0.80, True),     # 1 передняя правая
        (-0.18, -0.50, 0.82, False),  # 2 задняя левая
        (0.18, -0.50, 0.82, False),   # 3 задняя правая
    ]
    for i, (x, y, z, front) in enumerate(positions):
        legs.append(build_leg(root, i, (x, y, z), front, 1 if x > 0 else -1))

    build_harness(root, body)
    new_empty("TraceRear", root, (0.0, -0.45, 0.93))
    new_empty("TraceFront", root, (0.0, 0.55, 0.86))
    return root


# ---------------------------------------------------------------- рука и рукав


def build_hand():
    bm = bmesh.new()
    flat = [(u, v * 0.62) for (u, v) in circle(12)]
    # Ладонь: приплюснутая трубка от запястья к костяшкам, плюс запястье перчатки.
    tube(bm, [(0.0, -0.02, 0.0), (0.0, 0.05, 0.0), (0.0, 0.105, 0.0)], [0.052, 0.064, 0.068], profile=flat, mat_index=0)
    tube(bm, [(0.0, -0.04, 0.0), (0.0, 0.0, 0.0)], [0.050, 0.052], sides=12, mat_index=0)
    # Пальцы, согнутые вокруг поводьев (вплотную друг к другу, начинаются внутри ладони).
    for i in range(4):
        x = 0.046 - i * 0.031
        k = 0.9 if i == 3 else 1.0
        curl = [(x, 0.095, 0.0), (x, 0.095 + 0.045 * k, 0.008), (x, 0.095 + 0.077 * k, -0.010),
                (x, 0.095 + 0.073 * k, -0.040), (x, 0.095 + 0.037 * k, -0.052)]
        path = catmull(curl, 3)
        tube(bm, path, lerp_radii(len(path), 0.0165, 0.0135), sides=10, mat_index=0)
    # Большой палец сверху, начинается внутри ладони.
    thumb = catmull([(-0.048, 0.03, 0.0), (-0.068, 0.07, 0.014), (-0.060, 0.108, 0.026), (-0.048, 0.134, 0.018)], 3)
    tube(bm, thumb, lerp_radii(len(thumb), 0.0195, 0.0145), sides=10, mat_index=0)
    # Поводья: кожаный ремень в кулаке поперёк.
    tube(bm, [(-0.09, 0.158, -0.030), (0.09, 0.158, -0.030)], [0.013, 0.013], sides=8, mat_index=1)
    # Меховая манжета на стыке рукава и перчатки.
    tube(bm, [(0.0, -0.05, 0.0), (0.0, -0.01, 0.0), (0.0, 0.03, 0.0)], [0.070, 0.082, 0.068],
         profile=[(u * 1.0, v * 0.92) for (u, v) in circle(14)], mat_index=2)
    me = bpy.data.meshes.new("Hand")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    for m in ("DC_Glove", "DC_Leather", "DC_FurWhite"):
        me.materials.append(mat(m))
    ob = new_obj("Hand", me)
    sub = ob.modifiers.new("Sub", 'SUBSURF')
    sub.levels = 1
    sub.render_levels = 1
    bake(ob)
    return ob


def build_sleeve():
    bm = bmesh.new()
    n = 8
    pts = [(0.0, i / (n - 1.0), 0.0) for i in range(n)]
    radii = [0.095, 0.104, 0.108, 0.105, 0.098, 0.090, 0.084, 0.080]
    tube(bm, pts, radii, sides=14, mat_index=0)
    ob = object_from_bm("Sleeve", bm, ["DC_Red"], subdiv=1)
    return ob


# ---------------------------------------------------------------- экспорт и картинки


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
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={'EMPTY', 'MESH'},
        apply_scale_options='FBX_SCALE_ALL', bake_space_transform=False,
        axis_forward='-Z', axis_up='Y', use_mesh_modifiers=False, mesh_smooth_type='FACE',
        add_leaf_bones=False, path_mode='AUTO')
    print("EXPORTED", path)


def setup_render():
    sc = bpy.context.scene
    try:
        sc.render.engine = 'BLENDER_EEVEE'
    except Exception:
        pass
    sc.render.resolution_x = 960
    sc.render.resolution_y = 640
    sc.render.image_settings.file_format = 'PNG'
    w = bpy.data.worlds.new("W")
    sc.world = w
    try:
        w.use_nodes = True
        bg = w.node_tree.nodes.get("Background")
        bg.inputs[0].default_value = (0.22, 0.26, 0.36, 1.0)
        bg.inputs[1].default_value = 1.0
    except Exception:
        pass
    sun = bpy.data.lights.new("Sun", 'SUN')
    sun.energy = 3.5
    so = bpy.data.objects.new("Sun", sun)
    sc.collection.objects.link(so)
    so.rotation_euler = (math.radians(50), math.radians(10), math.radians(35))
    fill = bpy.data.lights.new("Fill", 'SUN')
    fill.energy = 1.2
    fo = bpy.data.objects.new("Fill", fill)
    sc.collection.objects.link(fo)
    fo.rotation_euler = (math.radians(60), 0.0, math.radians(-140))
    cam = bpy.data.cameras.new("Cam")
    co = bpy.data.objects.new("Cam", cam)
    sc.collection.objects.link(co)
    sc.camera = co
    return co


def shoot(cam, name, location, target, lens=50):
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
            bpy.context.scene.render.engine = 'BLENDER_WORKBENCH'
            bpy.context.scene.display.shading.color_type = 'MATERIAL'
            bpy.ops.render.render(write_still=True)
            print("RENDERED_WB", path)
        except Exception as e2:
            print("RENDER_ERR2", e2)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    os.makedirs(OUT, exist_ok=True)
    cam = setup_render() if RENDER else None

    if PART in ("deer", "all"):
        deer = build_deer()
        bpy.context.view_layer.update()
        export_fbx(deer, "DC_Reindeer.fbx")
        if RENDER:
            shoot(cam, "deer_rear.png", (1.6, -3.4, 1.9), (0.0, 0.1, 0.85), 45)
            shoot(cam, "deer_side.png", (4.2, 0.0, 1.0), (0.0, 0.1, 0.85), 50)
            shoot(cam, "deer_front.png", (-1.8, 3.2, 1.6), (0.0, 0.1, 0.9), 45)
        for o in [deer] + list(deer.children_recursive):
            bpy.data.objects.remove(o, do_unlink=True)

    if PART in ("hands", "all"):
        hand = build_hand()
        bpy.context.view_layer.update()
        export_fbx(hand, "DC_Hand.fbx")
        sleeve = build_sleeve()
        sleeve.location = (0.0, -0.9, 0.0)
        sleeve.scale = (1.0, 0.9, 1.0)
        bpy.context.view_layer.update()
        if RENDER:
            shoot(cam, "hand_view.png", (0.25, -0.35, 0.25), (0.0, 0.08, 0.0), 60)
            shoot(cam, "hand_top.png", (0.0, 0.1, 0.55), (0.0, 0.08, 0.0), 60)
        sleeve.location = (0.0, 0.0, 0.0)
        sleeve.scale = (1.0, 1.0, 1.0)
        bpy.context.view_layer.update()
        export_fbx(sleeve, "DC_Sleeve.fbx")


try:
    main()
    print("DONE_OK")
except Exception:
    import traceback
    traceback.print_exc()
    print("DONE_FAIL")
    sys.exit(1)
