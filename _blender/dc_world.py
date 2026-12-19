# -*- coding: utf-8 -*-
"""Предметы мира: подарки, кружка глинтвейна, столбики, ворота и домики деревни.
Запуск: blender -b -P dc_world.py -- <папка вывода>
Система координат: вперёд +Y, вверх +Z. Дома смотрят дверью в +X."""
import os
import sys

argv = sys.argv
out_dir = argv[argv.index("--") + 1] if "--" in argv else os.getcwd()
os.makedirs(out_dir, exist_ok=True)
os.environ["DC_OUT"] = out_dir
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from dc_lib import *  # noqa

PALETTE.update({
    "DC_Candy": (1.0, 1.0, 1.0),
    "DC_GlowOrange": (1.0, 0.45, 0.08),
    "DC_GlowWhite": (1.0, 0.97, 0.85),
})


def loop_ring(center, normal_axis, rx, ry, n=14):
    """Замкнутое кольцо-петля для банта: эллипс в плоскости XZ."""
    return [(center[0] + math.cos(2 * math.pi * k / n) * rx, center[1], center[2] + math.sin(2 * math.pi * k / n) * ry) for k in range(n)]


def add_bow(bm, c, s, mat_loops, mat_knot=None, spread=0.11, plane="xz"):
    mat_knot = mat_loops if mat_knot is None else mat_knot

    def P(du, dz):
        if plane == "xz":
            return (c[0] + du, c[1], c[2] + dz)
        return (c[0], c[1] + du, c[2] + dz)

    for sx in (-1, 1):
        ring = [P(sx * spread * s + math.cos(2 * math.pi * k / 14) * 0.10 * s,
                  0.06 * s + math.sin(2 * math.pi * k / 14) * 0.06 * s) for k in range(14)]
        tube(bm, ring, [0.028 * s] * 14, sides=7, closed=True, mat_index=mat_loops)
    add_sphere(bm, P(0, 0.04 * s), 0.05 * s, mat_index=mat_knot, segs=(8, 6))
    for sx in (-1, 1):
        tube(bm, [P(sx * 0.03 * s, 0), P(sx * 0.12 * s, -0.12 * s)], [0.025 * s, 0.018 * s], sides=6, mat_index=mat_loops)


# ------------------------------------------------------------------ подарки


def build_gift():
    bm = bmesh.new()
    add_box(bm, (0, 0, 0), (0.8, 0.8, 0.8), mat_index=0, bevel=0.025)
    add_box(bm, (0, 0, 0), (0.84, 0.84, 0.16), mat_index=1)
    add_box(bm, (0, 0, 0), (0.16, 0.84, 0.84), mat_index=1)
    add_bow(bm, (0, 0, 0.41), 1.5, 1, 1)
    # бирка
    add_box(bm, (0.43, 0.10, 0.05), (0.02, 0.18, 0.12), mat_index=2, rot=Matrix.Rotation(0.2, 4, 'X'))
    root = new_empty("DC_Gift")
    mesh_from_bm("Gift", bm, ["DC_Paint", "DC_Cream", "DC_Gold"], parent=root)

    def cf(o, wp, wn, nm, col):
        if nm == "DC_Paint":
            n = 0.5 + 0.5 * math.sin(wp.x * 40) * math.sin(wp.y * 40) * math.sin(wp.z * 40)
            return (0.92 + 0.08 * n,) * 3
        if nm == "DC_Cream":
            return (0.96, 0.94, 0.88)
        return None

    finalize([root], color_fn=cf, ao_dist=0.2, ao_strength=0.7, ao_rays=16, ao_floor=0.45)
    return root


def build_gold_gift():
    bm = bmesh.new()
    add_box(bm, (0, 0, 0), (1.1, 1.1, 1.1), mat_index=0, bevel=0.04)
    add_box(bm, (0, 0, 0), (1.16, 1.16, 0.2), mat_index=1)
    add_box(bm, (0, 0, 0), (0.2, 1.16, 1.16), mat_index=1)
    add_bow(bm, (0, 0, 0.57), 2.2, 1, 2, spread=0.12)
    # звезда сверху
    add_star(bm, (0, 0, 0.98), 0.16, 0.07, 0.03, 2)
    root = new_empty("DC_GoldGift")
    mesh_from_bm("GoldGift", bm, ["DC_Gold", "DC_GlowRed", "DC_GlowGold"], parent=root)
    finalize([root], color_fn=lambda o, wp, wn, nm, col: (1.0, 0.82, 0.30) if nm == "DC_Gold" else None,
             ao_dist=0.25, ao_strength=0.5, ao_rays=16, ao_floor=0.5)
    return root


# ------------------------------------------------------------------ кружка глинтвейна


def build_mug():
    bm = bmesh.new()
    n = 28
    H = 0.4
    # профиль кружки (r, z): наружу вверх, потом внутрь
    outer = [(0.26, -H), (0.33, -H + 0.04), (0.355, -0.2), (0.36, 0.1), (0.375, H - 0.03), (0.38, H)]
    inner = [(0.34, H), (0.335, 0.25), (0.28, -0.2), (0.0, -H + 0.08)]
    prof = outer + inner
    rings = []
    for (r, z) in prof:
        if r < 1e-4:
            rings.append([Vector((0, 0, z))])
        else:
            rings.append([Vector((math.cos(2 * math.pi * k / n) * r, math.sin(2 * math.pi * k / n) * r, z)) for k in range(n)])
    mats = [0] * (len(rings) - 1)
    ring_loft(bm, [[Vector((0, 0, -H))]] + rings, [0] + mats)
    # поверхность вина
    wine = [[Vector((0, 0, 0.27))]]
    wine_r = [Vector((math.cos(2 * math.pi * k / n) * 0.335, math.sin(2 * math.pi * k / n) * 0.335, 0.27)) for k in range(n)]
    ring_loft(bm, [[Vector((0, 0, 0.285))], wine_r], [1])
    # ручка
    hp = []
    for i in range(13):
        a = -math.pi / 2 + math.pi * i / 12.0
        hp.append((0.36 + math.cos(a) * 0.22, 0.0, 0.03 + math.sin(a) * 0.20))
    tube(bm, hp, [0.045] * 13, sides=8, mat_index=0)
    # корица, апельсиновая долька, звёздочка
    for (dx, dy, tx, ty, tz) in ((0.06, 0.0, 0.20, 0.10, 0.80), (-0.05, 0.04, -0.12, 0.16, 0.76)):
        tube(bm, [(dx, dy, 0.22), (tx, ty, tz)], [0.032, 0.030], sides=8, mat_index=2)
    add_sphere(bm, (0.30, -0.02, 0.30), 0.13, mat_index=5, scale=(1.0, 0.25, 1.0), segs=(12, 8), rot=Matrix.Rotation(0.4, 4, 'Z'))
    root = new_empty("DC_Mug")
    mesh_from_bm("Mug", bm, ["DC_Ceramic", "DC_GlowOrange", "DC_Wood", "DC_Gold", "DC_Gold", "DC_Burlap"], parent=root)

    def cf(o, wp, wn, nm, col):
        if nm == "DC_Ceramic":
            r = math.hypot(wp.x, wp.y)
            band = smoothstep(-0.12, -0.08, wp.z) * smoothstep(0.14, 0.10, wp.z) * smoothstep(0.43, 0.40, r)
            ang = math.atan2(wp.y, wp.x)
            dots = smoothstep(0.55, 0.6, math.sin(ang * 8) * math.sin(wp.z * 40))
            c = (0.95, 0.92, 0.85)
            c = mix(c, (0.78, 0.08, 0.10), band)
            return mix(c, (0.97, 0.97, 0.95), dots * band * 0.8)
        if nm == "DC_Burlap":
            return mix((0.95, 0.55, 0.12), (1.0, 0.75, 0.25), fbm((wp.x * 20, wp.y * 20, wp.z * 20), 2))
        if nm == "DC_Wood":
            return (0.45, 0.22, 0.10)
        return None

    finalize([root], color_fn=cf, ao_dist=0.18, ao_strength=0.6, ao_rays=16, ao_floor=0.4)
    return root


# ------------------------------------------------------------------ столбики и ворота


def build_pole(name, height, radius, plinth, lamp_r, lamp_z, stripe=0.4, sides=20, step=0.1):
    bm = bmesh.new()
    n = int(height / step)
    pts = [(0, 0, i * step) for i in range(n + 1)]
    tube(bm, pts, [radius] * len(pts), sides=sides, mat_index=0)
    # плинтус и кольца
    add_box(bm, (0, 0, plinth * 0.5), (radius * 3.4, radius * 3.4, plinth), mat_index=1, bevel=radius * 0.15)
    add_sphere(bm, (0, 0, plinth + 0.02), radius * 1.55, mat_index=2, scale=(1.0, 1.0, 0.35), segs=(14, 6))
    tube(bm, [(radius * 1.25 * math.cos(2 * math.pi * k / 16), radius * 1.25 * math.sin(2 * math.pi * k / 16), plinth + radius * 0.4) for k in range(16)],
         [radius * 0.25] * 16, sides=8, closed=True, mat_index=3)
    # золотая чаша под лампой
    cz = lamp_z - lamp_r * 0.9
    add_cone(bm, (0, 0, height - 0.02), (0, 0, 1), cz - height + 0.02 + lamp_r * 0.4, radius * 1.15, radius * 1.5, mat_index=3, segments=sides)
    tube(bm, [(radius * 1.5 * math.cos(2 * math.pi * k / sides), radius * 1.5 * math.sin(2 * math.pi * k / sides), cz + lamp_r * 0.45) for k in range(sides)],
         [radius * 0.18] * sides, sides=6, closed=True, mat_index=3)
    # остролист у основания
    random.seed(3)
    for i in range(6):
        a = 2 * math.pi * i / 6 + random.uniform(-0.2, 0.2)
        d = (math.cos(a), math.sin(a), 0.55)
        add_blob(bm, (math.cos(a) * radius * 1.4, math.sin(a) * radius * 1.4, plinth + 0.02), d, radius * 1.8, radius * 0.55, mat_index=4, segs=(8, 5))
    for i in range(4):
        a = random.uniform(0, 6.28)
        add_sphere(bm, (math.cos(a) * radius * 1.6, math.sin(a) * radius * 1.6, plinth + radius * 0.8), radius * 0.2, mat_index=5, segs=(7, 5))
    root = new_empty(name)
    mesh_from_bm(name + "_Mesh", bm, ["DC_Candy", "DC_Stone", "DC_Snow", "DC_Gold", "DC_Green", "DC_Red"], parent=root)
    # лампа отдельным объектом: в Unity ей подставляется цветной светящийся материал
    lb = bmesh.new()
    add_sphere(lb, (0, 0, 0), lamp_r, mat_index=0, segs=(14, 10))
    mesh_from_bm("Lamp", lb, ["DC_GlowWhite"], parent=root, loc=(0, 0, lamp_z))

    def cf(o, wp, wn, nm, col):
        if nm == "DC_Candy":
            ang = math.atan2(wp.y, wp.x) / (2 * math.pi)
            t = (wp.z / (stripe * 2.0) - ang * 1.0) % 1.0
            v = 0.5 + 0.5 * math.sin(2 * math.pi * t)
            return mix((0.82, 0.06, 0.08), (0.97, 0.97, 0.98), smoothstep(0.35, 0.65, v))
        if nm == "DC_Snow":
            return (0.93, 0.96, 1.0)
        if nm == "DC_Stone":
            return mix((0.40, 0.41, 0.46), (0.58, 0.60, 0.64), fbm((wp.x * 6, wp.y * 6, wp.z * 6), 3))
        if nm == "DC_Green":
            return mix((0.06, 0.28, 0.12), (0.12, 0.42, 0.18), fbm((wp.x * 20, wp.y * 20, wp.z * 20), 2))
        return None

    finalize([root], color_fn=cf, ao_dist=radius * 3, ao_strength=0.7, ao_rays=14, ao_floor=0.4)
    return root


def build_gate_beam(reach=8.5):
    bm = bmesh.new()
    add_box(bm, (0, 0, 0), (reach * 2 + 0.6, 0.6, 0.6), mat_index=0, bevel=0.05)
    add_box(bm, (0, 0, 0.32), (reach * 2 + 0.4, 0.5, 0.06), mat_index=1)
    add_box(bm, (0, 0, -0.32), (reach * 2 + 0.4, 0.5, 0.06), mat_index=1)
    # еловая гирлянда с провисанием
    random.seed(12)
    N = 60
    path = []
    for i in range(N):
        t = i / (N - 1.0)
        path.append((-reach + t * reach * 2, 0.0, -0.55 - math.sin(t * math.pi) * 0.8))
    tube(bm, path, [0.20] * N, sides=10, mat_index=2)
    for i in range(130):
        t = random.random()
        x = -reach + t * reach * 2
        z = -0.55 - math.sin(t * math.pi) * 0.8
        a = random.uniform(0, 6.28)
        d = (math.cos(a) * 0.4, math.sin(a), math.sin(a) * 0.2 - 0.4)
        add_blob(bm, (x, 0.0, z), d, random.uniform(0.35, 0.6), random.uniform(0.10, 0.16), mat_index=2, segs=(6, 4))
    for bx in (-reach + 0.3, 0.0, reach - 0.3):
        add_bow(bm, (bx, 0.33, 0.0), 3.5, 3, 3, spread=0.12)
    root = new_empty("DC_GateBeam")
    mesh_from_bm("GateBeam", bm, ["DC_Red", "DC_Gold", "DC_Needle", "DC_Cream"], parent=root)

    def cf(o, wp, wn, nm, col):
        if nm == "DC_Needle":
            return mix((0.04, 0.22, 0.10), (0.14, 0.40, 0.16), fbm((wp.x * 6, wp.y * 6, wp.z * 6), 3))
        if nm == "DC_Red":
            return mix((0.6, 0.05, 0.07), (0.8, 0.10, 0.10), fbm((wp.x * 3, wp.y * 8, wp.z * 8), 2))
        if nm == "DC_Cream":
            return (0.9, 0.12, 0.12)
        return None

    finalize([root], color_fn=cf, ao_dist=0.5, ao_strength=0.7, ao_rays=12, ao_floor=0.35)
    return root


def build_gate_star():
    bm = bmesh.new()
    add_star(bm, (0, 0, 0), 1.0, 0.42, 0.20, 0)
    tube(bm, [(0, 0, -0.9), (0, 0, -1.65)], [0.14, 0.14], sides=8, mat_index=1)
    add_sphere(bm, (0, 0, 0), 0.22, mat_index=0, segs=(10, 8))
    root = new_empty("DC_GateStar")
    mesh_from_bm("GateStar", bm, ["DC_GlowGold", "DC_Gold"], parent=root)
    finalize([root], color_fn=lambda o, wp, wn, nm, col: (1.0, 0.85, 0.35) if nm == "DC_GlowGold" else None, ao_rays=0)
    return root


# ------------------------------------------------------------------ дома


def slab(bm, c, size, rot, mat):
    add_box(bm, c, size, mat_index=mat, rot=rot)


def build_house(name, seed, w=5.0, d=5.5, h=3.2):
    random.seed(seed)
    HM = ["DC_Paint", "DC_Stone", "DC_Wood", "DC_Roof", "DC_Snow", "DC_Brick", "DC_GlowWarm", "DC_Green",
          "DC_Red", "DC_Gold", "DC_Needle", "DC_Cream", "DC_GlowRed", "DC_GlowGold", "DC_GlowBlue", "DC_GlowGreen"]
    I = {n: i for i, n in enumerate(HM)}
    shutter = random.choice(["DC_Green", "DC_Red", "DC_Wood"])
    bm = bmesh.new()

    # стены: сетка из граней, чтобы краска по вершинам давала фактуру
    ret = bmesh.ops.create_cube(bm, size=1.0)
    for v in ret["verts"]:
        v.co = Vector((v.co.x * w, v.co.y * d, v.co.z * (h + 1.5) + (h - 1.5) * 0.5))
    bmesh.ops.subdivide_edges(bm, edges=list({e for v in ret["verts"] for e in v.link_edges}), cuts=4, use_grid_fill=True)
    for f in bm.faces:
        f.material_index = I["DC_Paint"]
    # каменный цоколь
    add_box(bm, (0, 0, -0.35), (w + 0.16, d + 0.16, 1.9), mat_index=I["DC_Stone"], bevel=0.04)
    # балки каркаса
    for sx in (-1, 1):
        for sy in (-1, 1):
            add_box(bm, (sx * w * 0.5, sy * d * 0.5, h * 0.5 + 0.3), (0.2, 0.2, h - 0.4), mat_index=I["DC_Wood"])
    for sx in (-1, 1):
        add_box(bm, (sx * (w * 0.5 + 0.01), 0, h - 0.15), (0.14, d + 0.2, 0.2), mat_index=I["DC_Wood"])
        add_box(bm, (sx * (w * 0.5 + 0.01), 0, 0.45), (0.12, d + 0.2, 0.14), mat_index=I["DC_Wood"])
    # крыша двускатная вдоль Y
    hs, rr = w * 0.5 + 0.45, 2.0
    L = math.hypot(hs, rr)
    th = math.atan2(rr, hs)
    eave_z = h - 0.1
    for sx in (-1, 1):
        rot = Matrix.Rotation(sx * th, 4, 'Y')
        c = (sx * hs * 0.5, 0, eave_z + rr * 0.5)
        slab(bm, c, (L + 0.1, d + 0.9, 0.2), rot, I["DC_Roof"])
        # снег на крыше
        up = rot @ Vector((0, 0, 0.17))
        slab(bm, (c[0] + up.x, c[1], c[2] + up.z), (L * 0.93, d + 0.75, 0.2), rot, I["DC_Snow"])
        # снежный наплыв на краю и сосульки
        ex = sx * (hs + 0.02)
        for i in range(10):
            y = -d * 0.5 - 0.25 + (d + 0.5) * i / 9.0
            add_sphere(bm, (ex, y, eave_z - 0.04), 0.17, mat_index=I["DC_Snow"], scale=(1.0, 1.7, 0.8), segs=(8, 6))
            if random.random() < 0.7:
                add_cone(bm, (ex, y + random.uniform(-0.1, 0.1), eave_z - 0.12), (0, 0, -1), random.uniform(0.15, 0.4), 0.035, 0.004,
                         mat_index=I["DC_Cream"], segments=5)
    tube(bm, [(0, -d * 0.5 - 0.35, eave_z + rr + 0.16), (0, d * 0.5 + 0.35, eave_z + rr + 0.16)], [0.18, 0.18], sides=8, mat_index=I["DC_Snow"])
    # печная труба
    cy = random.choice([-1, 1]) * d * 0.22
    cx = -w * 0.15
    add_box(bm, (cx, cy, eave_z + rr + 0.35), (0.75, 0.75, 1.5), mat_index=I["DC_Brick"], bevel=0.02)
    add_box(bm, (cx, cy, eave_z + rr + 1.15), (0.95, 0.95, 0.16), mat_index=I["DC_Snow"], bevel=0.04)
    add_sphere(bm, (cx, cy, eave_z + rr + 1.28), 0.35, mat_index=I["DC_Snow"], scale=(1.0, 1.0, 0.45), segs=(10, 6))
    # дверь, венок, крыльцо
    dy = random.choice([-0.5, 0.0, 0.5])
    dx = w * 0.5
    add_box(bm, (dx + 0.03, dy, 1.05), (0.16, 1.25, 2.1), mat_index=I["DC_Wood"])
    add_box(bm, (dx + 0.07, dy, 1.0), (0.1, 0.95, 1.9), mat_index=I["DC_Wood"], bevel=0.015)
    add_sphere(bm, (dx + 0.15, dy + 0.32, 1.0), 0.045, mat_index=I["DC_Gold"], segs=(8, 6))
    ring = [(dx + 0.17, dy + math.cos(2 * math.pi * k / 16) * 0.27, 1.45 + math.sin(2 * math.pi * k / 16) * 0.27) for k in range(16)]
    tube(bm, ring, [0.065] * 16, sides=8, closed=True, mat_index=I["DC_Needle"])
    for k in range(5):
        a = random.uniform(0, 6.28)
        add_sphere(bm, (dx + 0.2, dy + math.cos(a) * 0.27, 1.45 + math.sin(a) * 0.27), 0.035, mat_index=I["DC_Red"], segs=(6, 4))
    add_bow(bm, (dx + 0.22, dy, 1.17), 2.0, I["DC_Red"], I["DC_Red"], plane="yz")
    # козырёк над дверью с фонарём
    slab(bm, (dx + 0.45, dy, 2.35), (1.0, 1.9, 0.1), Matrix.Rotation(0.25, 4, 'Y'), I["DC_Roof"])
    slab(bm, (dx + 0.45, dy, 2.46), (0.95, 1.8, 0.1), Matrix.Rotation(0.25, 4, 'Y'), I["DC_Snow"])
    for sy in (-1, 1):
        add_box(bm, (dx + 0.85, dy + sy * 0.85, 1.2), (0.09, 0.09, 2.3), mat_index=I["DC_Wood"])
    tube(bm, [(dx + 0.30, dy + 0.62, 2.25), (dx + 0.30, dy + 0.62, 2.1)], [0.01, 0.01], sides=5, mat_index=I["DC_Gold"])
    add_box(bm, (dx + 0.30, dy + 0.62, 2.0), (0.12, 0.12, 0.16), mat_index=I["DC_GlowGold"], bevel=0.01)
    # окна
    for wy in (dy - 1.7, dy + 1.7):
        if abs(wy) > d * 0.5 - 0.7:
            wy = math.copysign(d * 0.5 - 0.75, wy)
        add_box(bm, (dx + 0.04, wy, 1.65), (0.14, 1.2, 1.3), mat_index=I["DC_Wood"])
        add_box(bm, (dx + 0.08, wy, 1.65), (0.08, 0.96, 1.06), mat_index=I["DC_GlowWarm"])
        add_box(bm, (dx + 0.13, wy, 1.65), (0.06, 0.07, 1.1), mat_index=I["DC_Wood"])
        add_box(bm, (dx + 0.13, wy, 1.65), (0.06, 1.0, 0.07), mat_index=I["DC_Wood"])
        add_box(bm, (dx + 0.16, wy, 1.0), (0.3, 1.4, 0.09), mat_index=I["DC_Wood"])
        add_sphere(bm, (dx + 0.17, wy, 1.07), 0.2, mat_index=I["DC_Snow"], scale=(0.9, 3.0, 0.45), segs=(10, 6))
        for sy in (-1, 1):
            add_box(bm, (dx + 0.09, wy + sy * 0.72, 1.65), (0.06, 0.46, 1.28), mat_index=I[shutter], bevel=0.01)
    # окна на торцах и мансардное
    for sy in (-1, 1):
        add_sphere(bm, (0, sy * (d * 0.5 + 0.02), eave_z + 0.9), 0.32, mat_index=I["DC_GlowWarm"], scale=(1.0, 0.18, 1.0), segs=(12, 8))
        ring = [(math.cos(2 * math.pi * k / 16) * 0.36, sy * (d * 0.5 + 0.04), eave_z + 0.9 + math.sin(2 * math.pi * k / 16) * 0.36) for k in range(16)]
        tube(bm, ring, [0.04] * 16, sides=6, closed=True, mat_index=I["DC_Wood"])
        add_box(bm, (0, sy * (d * 0.5 + 0.06), 1.55), (0.9, 0.1, 0.9), mat_index=I["DC_GlowWarm"])
        add_box(bm, (0, sy * (d * 0.5 + 0.1), 1.55), (1.05, 0.06, 0.07), mat_index=I["DC_Wood"])
        add_box(bm, (0, sy * (d * 0.5 + 0.1), 1.55), (0.07, 0.06, 1.0), mat_index=I["DC_Wood"])
    # гирлянда под карнизом
    cols = ["DC_GlowRed", "DC_GlowGold", "DC_GlowBlue", "DC_GlowGreen"]
    for sx in (1,):
        pts = [(hs * sx - 0.03, -d * 0.5 - 0.3 + (d + 0.6) * i / 28.0, eave_z - 0.5) for i in range(29)]
        tube(bm, pts, [0.008] * 29, sides=5, mat_index=I["DC_Wood"])
        for i in range(10):
            y = -d * 0.5 - 0.3 + (d + 0.6) * (i + 0.5) / 10.0
            add_sphere(bm, (hs * sx - 0.03, y, eave_z - 0.55), 0.05, mat_index=I[cols[i % 4]], segs=(7, 5))
    root = new_empty(name)
    mesh_from_bm(name + "_Mesh", bm, HM, parent=root)

    def cf(o, wp, wn, nm, col):
        if nm == "DC_Paint":
            n = fbm((wp.x * 3, wp.y * 3, wp.z * 3), 3)
            stain = smoothstep(0.9, -0.5, wp.z) * 0.2
            return mul((0.93 + 0.07 * n,) * 3, 1.0 - stain)
        if nm == "DC_Stone":
            return mix((0.36, 0.37, 0.42), (0.58, 0.58, 0.62), fbm((wp.x * 7, wp.y * 7, wp.z * 7), 3))
        if nm == "DC_Roof":
            return mix((0.26, 0.12, 0.12), (0.40, 0.18, 0.16), fbm((wp.x * 5, wp.y * 5, wp.z * 5), 2))
        if nm == "DC_Snow":
            return mix((0.82, 0.88, 0.98), (0.99, 0.99, 1.0), clamp01(wn.z))
        if nm == "DC_Brick":
            return mix((0.40, 0.15, 0.11), (0.58, 0.26, 0.19), fbm((wp.x * 18, wp.y * 18, wp.z * 18), 2))
        if nm == "DC_Wood":
            return mix((0.26, 0.15, 0.08), (0.40, 0.25, 0.13), fbm((wp.x * 10, wp.y * 10, wp.z * 10), 2))
        if nm == "DC_Needle":
            return (0.08, 0.30, 0.14)
        if nm == "DC_Cream":
            return (0.85, 0.93, 1.0)
        return None

    finalize([root], color_fn=cf, ao_dist=0.7, ao_strength=0.8, ao_rays=14, ao_floor=0.35)
    return root


# ------------------------------------------------------------------ запуск


def done(root, fbx):
    stats(root)
    export_fbx(root, fbx)


if __name__ == "__main__":
    r = build_gift()
    done(r, "DC_Gift.fbx")
    shoot("prev_gift.png", (1.9, -2.3, 1.5), (0, 0, 0.1), lens=45)
    remove_tree(r)

    r = build_gold_gift()
    done(r, "DC_GoldGift.fbx")
    remove_tree(r)

    r = build_mug()
    done(r, "DC_Mug.fbx")
    shoot("prev_mug.png", (1.6, -1.9, 1.3), (0, 0, 0.15), lens=45)
    remove_tree(r)

    r = build_pole("DC_Post", 1.62, 0.075, 0.08, 0.17, 1.80)
    done(r, "DC_Post.fbx")
    shoot("prev_post.png", (2.4, -2.8, 1.6), (0, 0, 0.9), lens=45)
    remove_tree(r)

    r = build_pole("DC_GatePole", 6.4, 0.30, 0.45, 0.45, 6.95, stripe=0.8, sides=24, step=0.1)
    done(r, "DC_GatePole.fbx")
    remove_tree(r)

    r = build_gate_beam()
    done(r, "DC_GateBeam.fbx")
    remove_tree(r)

    r = build_gate_star()
    done(r, "DC_GateStar.fbx")
    remove_tree(r)

    for i in range(3):
        r = build_house("DC_House%d" % i, 40 + i * 17)
        done(r, "DC_House%d.fbx" % i)
        if i == 0:
            shoot("prev_house.png", (9.5, -9.0, 5.0), (0, 0, 2.2), lens=40)
        remove_tree(r)
    print("DONE")
