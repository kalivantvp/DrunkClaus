# -*- coding: utf-8 -*-
"""Новый олень (плотное тело, широкая грудь, шея, голова с ушами, рога, упряжь) + руки и рукав.
Имена суставов те же, что у старого оленя: Hip0..3 (дочерний Knee), Head (Nose, Antlers, Bridle), Harness, TraceRear, TraceFront.
Запуск: blender -b -P dc_deer2.py -- <папка вывода>"""
import os
import sys

argv = sys.argv
out_dir = argv[argv.index("--") + 1] if "--" in argv else os.getcwd()
os.makedirs(out_dir, exist_ok=True)
os.environ["DC_OUT"] = out_dir
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import dc_deer as dd  # noqa: E402  (подтягивает dc_models и dc_lib; сам ничего не строит)
from dc_lib import *  # noqa: E402,F401

dm = dd.dm
random.seed(21)


# ------------------------------------------------------------------ форма тела: лофт по сечениям


def sgn(x):
    return 1.0 if x >= 0 else -1.0


def super_ring(c, t, hw, hu, hd, n=18, p=2.5):
    up = Vector((0.0, -t.z, t.y)).normalized()
    right = Vector((1.0, 0.0, 0.0))
    pts = []
    for k in range(n):
        a = 2 * math.pi * k / n
        ca, sa = math.cos(a), math.sin(a)
        x = hw * sgn(ca) * abs(ca) ** (2.0 / p)
        v = sgn(sa) * abs(sa) ** (2.0 / p) * (hu if sa > 0 else hd)
        pts.append(Vector(c) + right * x + up * v)
    return pts


def station_rings(stations, n=18):
    cs = [Vector((0.0, s[0], s[1])) for s in stations]
    rings = []
    for i, s in enumerate(stations):
        a = cs[max(i - 1, 0)]
        b = cs[min(i + 1, len(cs) - 1)]
        t = (b - a).normalized()
        p = s[5] if len(s) > 5 else 2.5
        rings.append(super_ring(cs[i], t, s[2], s[3], s[4], n=n, p=p))
    return rings


def loft_caps(bm, rings, mi=0):
    vr = [[bm.verts.new(p) for p in ring] for ring in rings]
    m = len(vr[0])
    for i in range(len(vr) - 1):
        a, b = vr[i], vr[i + 1]
        for k in range(m):
            try:
                f = bm.faces.new((a[k], a[(k + 1) % m], b[(k + 1) % m], b[k]))
                f.material_index = mi
            except ValueError:
                pass
    for ring in (vr[0][::-1], vr[-1]):
        try:
            f = bm.faces.new(ring)
            f.material_index = mi
        except ValueError:
            pass
    return vr


BODY_ST = [
    (-0.86, 0.90, 0.060, 0.060, 0.060),
    (-0.74, 0.88, 0.170, 0.190, 0.190),
    (-0.54, 0.875, 0.235, 0.225, 0.255),
    (-0.30, 0.88, 0.215, 0.185, 0.225),
    (-0.02, 0.87, 0.185, 0.165, 0.215),
    (0.26, 0.87, 0.215, 0.185, 0.290),
    (0.46, 0.89, 0.245, 0.210, 0.335),
    (0.62, 0.935, 0.225, 0.235, 0.300),
    (0.73, 1.03, 0.190, 0.190, 0.220),
    (0.80, 1.14, 0.155, 0.150, 0.165),
    (0.86, 1.27, 0.125, 0.125, 0.125),
    (0.88, 1.35, 0.108, 0.108, 0.108),
]


def build_body(root):
    rings = station_rings(BODY_ST, 20)
    bm = bmesh.new()
    loft_caps(bm, rings, 0)
    body = mesh_from_bm("Body", bm, ["DC_Fur", "DC_FurLight"], parent=root, subdiv=2)

    # мышцы: лопатки и окорока (отдельной сеткой, без сглаживания)
    mb = bmesh.new()
    for sx in (-1, 1):
        add_sphere(mb, (0.19 * sx, 0.52, 0.86), 0.17, 0, scale=(0.55, 1.15, 1.05), segs=(10, 8))
        add_sphere(mb, (0.20 * sx, -0.52, 0.82), 0.21, 0, scale=(0.62, 1.05, 1.0), segs=(10, 8))
    mesh_from_bm("BodyMuscle", mb, ["DC_Fur"], parent=root)

    # Пушистая «манишка»: плотные ряды округлых клочков шерсти на груди и шее снизу.
    random.seed(33)
    fb = bmesh.new()
    center_of = [Vector((0.0, st[0], st[1])) for st in BODY_ST]
    for si in range(6, 11):
        ring = rings[si]
        for k, p in enumerate(ring):
            a = 2 * math.pi * k / len(ring)
            if math.sin(a) > -0.05:
                continue
            if si == 6 and abs(math.cos(a)) > 0.45:
                continue
            if si == 7 and abs(math.cos(a)) > 0.80:
                continue
            nrm = (p - center_of[si]).normalized()
            for rep in range(2):
                jit = Vector((random.uniform(-0.015, 0.015), random.uniform(-0.02, 0.02), random.uniform(-0.02, 0.02)))
                d = (nrm * 0.35 + Vector((0.0, -0.15, -0.85)) + jit).normalized()
                add_blob(fb, p - nrm * 0.02 + jit * 0.5, d, random.uniform(0.12, 0.18), random.uniform(0.040, 0.055), mat_index=0, segs=(7, 5))
    # хвост: белый пушистый пучок
    for dxy, ln in (((0.0, -0.55, 0.60), 0.16), ((0.03, -0.60, 0.45), 0.13), ((-0.03, -0.60, 0.45), 0.13)):
        add_blob(fb, (0.0, -0.83, 0.90), dxy, ln, 0.06, mat_index=0)
    mesh_from_bm("BodyFur", fb, ["DC_FurLight"], parent=root)
    return body


# ------------------------------------------------------------------ голова


HEAD_ST = [
    (-0.02, 0.07, 0.075, 0.080, 0.075),
    (0.08, 0.06, 0.098, 0.100, 0.100),
    (0.20, -0.02, 0.086, 0.086, 0.092),
    (0.32, -0.12, 0.060, 0.062, 0.066),
    (0.40, -0.18, 0.054, 0.054, 0.054),
    (0.445, -0.205, 0.045, 0.045, 0.045),
]


def build_head(root, pivot):
    rings = station_rings(HEAD_ST, 16)
    bm = bmesh.new()
    loft_caps(bm, rings, 0)
    for f in bm.faces:
        if f.calc_center_median().y > 0.30:
            f.material_index = 1
    head = mesh_from_bm("Head", bm, ["DC_Fur", "DC_Muzzle"], parent=root, loc=pivot, subdiv=2)

    # уши, глаза, пух
    random.seed(8)
    db = bmesh.new()
    for s in (-1, 1):
        tube(db, [(0.07 * s, -0.02, 0.09), (0.17 * s, -0.06, 0.15), (0.29 * s, -0.11, 0.21)],
             [0.062, 0.050, 0.010], profile=[(u * 1.0, v * 0.30) for (u, v) in circle(10)], mat_index=0)
        add_sphere(db, (0.090 * s, 0.135, 0.050), 0.028, 1, scale=(0.75, 1.0, 1.0), segs=(10, 8))
        add_sphere(db, (0.108 * s, 0.150, 0.062), 0.007, 2, segs=(6, 4))
        # пух на щеках и между рогами
        for _ in range(7):
            y = random.uniform(0.02, 0.18)
            z = random.uniform(-0.05, 0.02)
            add_blob(db, (0.07 * s, y, z), (0.6 * s, -0.2, -0.8), random.uniform(0.06, 0.09), 0.026, mat_index=3, segs=(8, 6))
    for _ in range(14):
        a = random.uniform(0, 2 * math.pi)
        add_blob(db, (math.cos(a) * 0.05, 0.02 + random.uniform(-0.02, 0.04), 0.11), (math.cos(a) * 0.6, -0.1, 0.8),
                 random.uniform(0.05, 0.08), 0.024, mat_index=3, segs=(8, 6))
    mesh_from_bm("HeadDetail", db, ["DC_Fur", "DC_Eye", "DC_FurWhite", "DC_FurLight"], parent=head)

    nbm = bmesh.new()
    add_sphere(nbm, (0.0, 0.0, 0.0), 0.048, 0, segs=(14, 10))
    nose = mesh_from_bm("Nose", nbm, ["DC_NoseDark"], parent=head, loc=(0.0, 0.448, -0.206))

    # рога
    SC = 0.85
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
        tube(abm, path, lerp_radii(len(path), 0.050, 0.014), sides=8, mat_index=0)
        for t in tines:
            tp = catmull([(p[0] * s * SC, p[1] * SC, p[2] * SC) for p in t], 4)
            tube(abm, tp, lerp_radii(len(tp), 0.028, 0.008), sides=6, mat_index=0)
        add_sphere(abm, (0.05 * s * SC, -0.02 * SC, 0.10 * SC), 0.065, 0, scale=(1.0, 1.0, 0.8))
    mesh_from_bm("Antlers", abm, ["DC_Antler"], parent=head, subdiv=0)

    new_empty("Bridle", head, (0.0, 0.34, -0.10))
    return head, nose


# ------------------------------------------------------------------ ноги


def build_leg(root, index, hip, front):
    fwd = 0.07 if not front else 0.0
    upper_len, lower_len = 0.42, 0.42
    upper_pts = [(0.0, 0.0, 0.02), (0.0, fwd * 0.6, -upper_len * 0.5), (0.0, fwd, -upper_len), (0.0, fwd, -upper_len - 0.05)]
    radii = [0.165, 0.112, 0.062, 0.056] if not front else [0.118, 0.088, 0.058, 0.054]
    ubm = bmesh.new()
    tube(ubm, upper_pts, radii, sides=12, mat_index=0)
    hip_ob = mesh_from_bm("Hip%d" % index, ubm, ["DC_Fur"], parent=root, loc=hip, subdiv=1)

    back = -0.08 if not front else -0.02
    lower_pts = [(0.0, 0.0, 0.0), (0.0, back * 0.5, -lower_len * 0.45), (0.0, back, -lower_len * 0.9), (0.0, back, -lower_len)]
    lbm = bmesh.new()
    tube(lbm, [(0.0, 0.0, 0.06)] + lower_pts, [0.056, 0.057, 0.036, 0.040, 0.046], sides=10, mat_index=0)
    add_blob(lbm, (0.0, back, -lower_len * 0.70), (0.0, 0.0, -1.0), 0.12, 0.062, mat_index=2, segs=(10, 6))
    hoof_top = Vector(lower_pts[-1]) + Vector((0.0, 0.0, 0.03))
    tube(lbm, [hoof_top, hoof_top + Vector((0.0, 0.014, -0.045)), hoof_top + Vector((0.0, 0.030, -0.075))],
         [0.046, 0.060, 0.062], profile=[(u * 0.9, v * 1.15) for (u, v) in circle(10)], mat_index=1)
    knee = mesh_from_bm("Knee", lbm, ["DC_FurDark", "DC_Hoof", "DC_FurLight"], parent=hip_ob, loc=upper_pts[2], subdiv=1)
    return hip_ob, knee


# ------------------------------------------------------------------ упряжь


def build_harness(root, body):
    me = body.data
    bvh = BVHTree.FromPolygons([v.co.copy() for v in me.vertices], [tuple(p.vertices) for p in me.polygons])
    bm = bmesh.new()

    def rect(w, t):
        return [(1.0, t / w), (-1.0, t / w), (-1.0, -t / w), (1.0, -t / w)]

    bands = [
        ((0.0, 0.79, 1.12), (0.0, 0.44, 0.9), 0.020, 0.054, 0.026),
        ((0.0, 0.52, 0.86), (0.0, 1.0, 0.0), 0.020, 0.070, 0.022),
        ((0.0, 0.08, 0.87), (0.0, 1.0, 0.0), 0.018, 0.034, 0.016),
    ]
    chest_ring = None
    for (center, axis, off, half_w, thick) in bands:
        pts = dm.ray_ring(bvh, center, axis, off)
        if len(pts) < 8:
            continue
        tube(bm, pts, [half_w] * len(pts), profile=rect(half_w, thick), closed=True, mat_index=0, up_hint=axis)
        if center[1] == 0.52:
            chest_ring = pts
    top = []
    for k in range(14):
        y = 0.72 - k * 0.09
        hit = bvh.ray_cast(Vector((0.0, y, 2.5)), Vector((0.0, 0.0, -1.0)), 4.0)
        if hit[0] is not None:
            top.append(hit[0] + Vector((0.0, 0.0, 0.022)))
    if len(top) > 3:
        tube(bm, top, [0.026] * len(top), profile=rect(0.026, 0.012), mat_index=0, up_hint=(1.0, 0.0, 0.0))
        add_sphere(bm, top[-1] + Vector((0.0, -0.01, 0.012)), 0.034, 1, segs=(10, 8))
    if chest_ring:
        order = sorted(range(len(chest_ring)), key=lambda i: chest_ring[i].z)
        for rank, i in enumerate(order[:3]):
            r = 0.045 if rank == 0 else 0.032
            add_sphere(bm, chest_ring[i] + Vector((0.0, 0.0, -r * 0.8)), r, 1, segs=(12, 8))
    return mesh_from_bm("Harness", bm, ["DC_Harness", "DC_Gold"], parent=root, flat=True)


# ------------------------------------------------------------------ окраска


def body_color(o, wp, wn, nm, col):
    nm = dd.base_name(nm)
    if nm in ("DC_Fur", "DC_FurDark"):
        n1 = fbm((wp.x * 20, wp.y * 20, wp.z * 20), 3)
        n2 = fbm((wp.x * 3.5 + 9, wp.y * 3.5, wp.z * 3.5), 2)
        c = mix((0.31, 0.19, 0.10), (0.44, 0.28, 0.15), n2)
        # спина темнее, брюхо светлее
        c = mul(c, 0.80 + 0.30 * (1.0 - smoothstep(0.35, 0.95, wn.z)))
        c = mix(c, (0.62, 0.50, 0.37), smoothstep(0.1, -0.7, wn.z) * 0.45)
        # белая «манишка»: грудь, низ шеи
        bib = smoothstep(0.25, -0.20, wn.z) * smoothstep(0.30, 0.60, wp.y) * smoothstep(0.98, 0.75, wp.z + 0.0 * wp.y)
        bib = max(bib, smoothstep(0.45, 0.75, wp.y) * smoothstep(0.15, -0.35, wn.z))
        c = mix(c, (0.93, 0.89, 0.81), clamp01(bib) * 0.92)
        # нижние части ног темнее
        if wp.z < 0.45:
            c = mul(c, 0.72 + 0.28 * smoothstep(0.0, 0.45, wp.z))
        c = mul(c, 0.78 + 0.44 * n1)
        sn = smoothstep(0.84, 0.97, wn.z) * smoothstep(0.55, 0.75, fbm((wp.x * 11, wp.y * 11, wp.z * 11), 2))
        return mix(c, (0.90, 0.94, 1.0), sn * 0.8)
    if nm == "DC_FurLight":
        n = fbm((wp.x * 24, wp.y * 24, wp.z * 24), 3)
        return mix((0.76, 0.68, 0.56), (0.98, 0.95, 0.89), n)
    return dd.deer_color(o, wp, wn, nm, col)


def build_deer():
    root = new_empty("Reindeer")
    body = build_body(root)
    head, nose = build_head(root, (0.0, 0.88, 1.35))
    positions = [(-0.17, 0.52, 0.80, True), (0.17, 0.52, 0.80, True),
                 (-0.18, -0.50, 0.82, False), (0.18, -0.50, 0.82, False)]
    for i, (x, y, z, front) in enumerate(positions):
        build_leg(root, i, (x, y, z), front)
    build_harness(root, body)
    new_empty("TraceRear", root, (0.0, -0.45, 0.93))
    new_empty("TraceFront", root, (0.0, 0.55, 0.86))
    return root


if __name__ == "__main__":
    deer = build_deer()
    bpy.context.view_layer.update()
    finalize([deer], color_fn=body_color, ao_dist=0.28, ao_strength=0.78, ao_rays=16, ao_floor=0.28, slot_map=dd.DEER_SLOTS)
    stats(deer)
    export_fbx(deer, "DC_Reindeer.fbx")
    shoot("prev_deer_rear.png", (1.6, -3.4, 1.9), (0.0, 0.1, 0.85), lens=45)
    shoot("prev_deer_side.png", (4.2, 0.0, 1.0), (0.0, 0.1, 0.85), lens=50)
    shoot("prev_deer_front.png", (-1.8, 3.2, 1.6), (0.0, 0.1, 0.9), lens=45)
    remove_tree(deer)
    dd.export_hands()
    print("DONE")
