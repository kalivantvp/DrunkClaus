# -*- coding: utf-8 -*-
"""Сани Деда Мороза для Drunk Claus. Запуск: blender -b -P dc_sleigh.py -- <папка вывода>
Модель в системе Blender: вперёд +Y, вверх +Z, начало координат в центре саней на уровне полозьев."""
import os
import sys

argv = sys.argv
out_dir = argv[argv.index("--") + 1] if "--" in argv else os.getcwd()
os.makedirs(out_dir, exist_ok=True)
os.environ["DC_OUT"] = out_dir
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from dc_lib import *  # noqa

MATS = ["DC_Paint", "DC_Gold", "DC_Dark", "DC_Wood", "DC_Velvet", "DC_Burlap",
        "DC_Red", "DC_Green", "DC_Blue", "DC_Cream",
        "DC_GlowRed", "DC_GlowGold", "DC_GlowBlue", "DC_GlowGreen", "DC_Bark"]
M = {n: i for i, n in enumerate(MATS)}

Y0, Y1 = -1.05, 1.12


def rim_z(y):
    return 0.70 + 0.20 * smoothstep(-0.15, -1.0, y) + 0.30 * smoothstep(0.30, 1.12, y) ** 1.2


def bot_z(y):
    return 0.12 + 0.34 * smoothstep(0.50, 1.12, y) ** 1.7


def half_w(y):
    return 0.50 - 0.20 * smoothstep(0.45, 1.12, y)


def sidepoint(a, W, zb, zr, th=0.0, inner=False):
    c, s = math.cos(a), math.sin(a)
    sg = 1.0 if c >= 0 else -1.0
    if not inner:
        x = -W * sg * abs(c) ** 0.7
        z = zb + (zr - zb) * (1.0 - s ** 0.45)
    else:
        x = -(W - th) * sg * abs(c) ** 0.7
        z = (zb + th) + ((zr - 0.04) - (zb + th)) * (1.0 - s ** 0.45)
    return x, z


def build_hull(bm):
    steps = 26
    ys = [Y0 + (Y1 - Y0) * (i / (steps - 1.0)) ** 1.0 for i in range(steps)]
    na = 13
    th = 0.055
    rings = []
    for y in ys:
        W, zb, zr = half_w(y), bot_z(y), rim_z(y)
        ring = []
        for k in range(na):
            a = math.pi * k / (na - 1.0)
            x, z = sidepoint(a, W, zb, zr)
            ring.append(Vector((x, y, z)))
        for k in range(na - 1, -1, -1):
            a = math.pi * k / (na - 1.0)
            x, z = sidepoint(a, W, zb, zr, th, True)
            ring.append(Vector((x, y, z)))
        rings.append(ring)
    vr = [[bm.verts.new(p) for p in ring] for ring in rings]
    m = len(vr[0])
    for i in range(len(vr) - 1):
        a, b = vr[i], vr[i + 1]
        for k in range(m):
            try:
                f = bm.faces.new((a[k], a[(k + 1) % m], b[(k + 1) % m], b[k]))
                f.material_index = M["DC_Paint"]
            except ValueError:
                pass
    for ring in (vr[0][::-1], vr[-1]):
        try:
            f = bm.faces.new(ring)
            f.material_index = M["DC_Paint"]
        except ValueError:
            pass


def build_backrest(bm):
    ya, yb = -1.10, -0.95
    prof = []
    n = 13
    prof.append((-0.52, 0.16))
    prof.append((0.52, 0.16))
    for i in range(n):
        x = 0.52 - 1.04 * i / (n - 1.0)
        top = 0.98 + 0.20 * (1.0 - (x / 0.52) ** 2) ** 0.8
        prof.append((x, top))
    rings = [[Vector((x, y, z)) for (x, z) in prof] for y in (ya, yb)]
    ring_loft_closed(bm, rings, M["DC_Paint"])


def ring_loft_closed(bm, rings, mi):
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


def build_runners(bm):
    flat = [(math.cos(2 * math.pi * k / 10) * 1.5, math.sin(2 * math.pi * k / 10) * 0.42) for k in range(10)]
    for sx in (-1, 1):
        x = sx * 0.43
        base = [(-1.30, 0.07), (-1.00, 0.035), (-0.4, 0.03), (0.4, 0.03), (0.95, 0.04), (1.28, 0.12),
                (1.52, 0.30), (1.62, 0.52), (1.56, 0.70), (1.44, 0.74)]
        pts = catmull([(x, y, z) for (y, z) in base], per=5)
        tube(bm, pts, lerp_radii(len(pts), 0.040, 0.030), profile=flat, mat_index=M["DC_Dark"], up_hint=(1, 0, 0))
        # стойки к корпусу
        for y in (-0.80, -0.15, 0.55):
            zb = bot_z(y)
            tube(bm, [(x, y, 0.05), (x * 0.86, y, zb + 0.02)], [0.030, 0.026], sides=6, mat_index=M["DC_Wood"])
    for y in (-0.80, -0.15, 0.55):
        zb = bot_z(y)
        tube(bm, [(-0.40, y, zb - 0.02), (0.40, y, zb - 0.02)], [0.022, 0.022], sides=6, mat_index=M["DC_Wood"])


def build_trim(bm):
    for sx in (-1, 1):
        # золотой кант по верху борта
        pts = []
        n = 30
        for i in range(n):
            y = Y0 + 0.02 + (Y1 - Y0 - 0.02) * i / (n - 1.0)
            pts.append((sx * (half_w(y) - 0.01), y, rim_z(y) + 0.018))
        tube(bm, pts, [0.024] * n, sides=8, mat_index=M["DC_Gold"], cap=True)
        # завиток на носу
        c = Vector((sx * (half_w(Y1) - 0.01), Y1 + 0.02, rim_z(Y1) + 0.11))
        sp = spiral((0, 0, 0), 0.115, 0.025, 1.6, plane="yz", steps=22, start=-math.pi / 2 - 0.2)
        sp = [Vector((c.x, c.y + p.y * -1.0 + 0.0, c.z + p.z)) for p in sp]
        tube(bm, sp, lerp_radii(len(sp), 0.024, 0.014), sides=8, mat_index=M["DC_Gold"], up_hint=(1, 0, 0))
        # завитки-узоры на боку
        for (yc, zc, rr, st) in ((-0.30, 0.50, 0.16, 0.5), (0.35, 0.50, 0.14, 2.6)):
            for dirn in (1,):
                x = sx * (half_w(yc) + 0.012)
                sp = spiral((0, 0, 0), rr, 0.025, 1.8, plane="yz", steps=24, start=st)
                sp = [Vector((x, yc + p.y, zc + p.z)) for p in sp]
                tube(bm, sp, lerp_radii(len(sp), 0.015, 0.009), sides=6, mat_index=M["DC_Gold"], up_hint=(1, 0, 0))
        # полоса по нижнему краю борта
        pts = []
        for i in range(26):
            y = Y0 + 0.05 + (Y1 - Y0 - 0.1) * i / 25.0
            pts.append((sx * (half_w(y) * 0.92 + 0.012), y, bot_z(y) + 0.20))
        tube(bm, pts, [0.012] * 26, sides=6, mat_index=M["DC_Gold"])
    # передняя дуга-поручень
    pts = []
    for i in range(15):
        a = math.pi * i / 14.0
        x = -0.30 * math.cos(a)
        pts.append((x, Y1 - 0.05 + 0.03 * math.sin(a), rim_z(Y1) + 0.03 + 0.07 * math.sin(a)))
    tube(bm, pts, [0.020] * 15, sides=8, mat_index=M["DC_Gold"])
    # золотая накладка на спинке
    pts = []
    for i in range(21):
        x = 0.52 - 1.04 * i / 20.0
        top = 0.98 + 0.20 * (1.0 - (x / 0.52) ** 2) ** 0.8
        pts.append((x, -0.945, top + 0.0))
    tube(bm, pts, [0.022] * 21, sides=8, mat_index=M["DC_Gold"])
    # шишечки на углах спинки
    for sx in (-1, 1):
        add_sphere(bm, (sx * 0.52, -1.02, 1.00), 0.055, mat_index=M["DC_Gold"], segs=(10, 7))


def build_floor(bm):
    add_box(bm, (0.0, -0.03, 0.184), (0.74, 1.9, 0.018), mat_index=M["DC_Wood"])
    # ковровая дорожка
    add_box(bm, (0.0, 0.0, 0.196), (0.40, 1.5, 0.012), mat_index=M["DC_Velvet"])
    # подушка сиденья
    add_box(bm, (0.0, -0.62, 0.30), (0.80, 0.52, 0.20), mat_index=M["DC_Velvet"], bevel=0.05)
    # подушка на спинке
    add_box(bm, (0.0, -0.90, 0.72), (0.70, 0.12, 0.42), mat_index=M["DC_Velvet"], bevel=0.04)


def build_gift(bm, c, size, rot, box_m, rib_m):
    add_box(bm, c, size, mat_index=box_m, rot=rot, bevel=0.012)
    sx, sy, sz = size
    add_box(bm, c, (sx * 1.04, sy * 0.16, sz * 1.04), mat_index=rib_m, rot=rot)
    add_box(bm, c, (sx * 0.16, sy * 1.04, sz * 1.04), mat_index=rib_m, rot=rot)
    top = Vector(c) + (rot @ Vector((0, 0, sz * 0.5 + 0.015)) if rot is not None else Vector((0, 0, sz * 0.5 + 0.015)))
    add_sphere(bm, top + (rot @ Vector((0.04, 0, 0)) if rot is not None else Vector((0.04, 0, 0))), 0.035, mat_index=rib_m, scale=(1.3, 0.8, 0.6), segs=(8, 6))
    add_sphere(bm, top - (rot @ Vector((0.04, 0, 0)) if rot is not None else Vector((0.04, 0, 0))), 0.035, mat_index=rib_m, scale=(1.3, 0.8, 0.6), segs=(8, 6))


def build_sack(bm):
    random.seed(4)
    c = Vector((0.0, -0.70, 0.52))
    ret = bmesh.ops.create_uvsphere(bm, u_segments=16, v_segments=12, radius=0.36)
    for v in ret["verts"]:
        p = v.co.copy()
        n = fbm((p.x * 3 + 3, p.y * 3, p.z * 3), 3)
        k = 1.0 + 0.16 * (n - 0.5) * 2
        # сужаем верх мешка в горловину
        top = clamp01((p.z + 0.1) / 0.45)
        pinch = 1.0 - 0.55 * smoothstep(0.1, 0.9, top)
        v.co = Vector((p.x * k * pinch * 1.05, p.y * k * pinch * 1.0, p.z * 1.05 * k)) + c
    verts = ret["verts"]
    faces = set()
    for v in verts:
        for f in v.link_faces:
            faces.add(f)
    for f in faces:
        f.material_index = M["DC_Burlap"]
    # горловина и верёвка
    add_cone(bm, (c.x, c.y, c.z + 0.28), (0, 0, 1), 0.16, 0.10, 0.17, mat_index=M["DC_Burlap"], segments=10)
    tube(bm, [(0.115 * math.cos(2 * math.pi * i / 12), c.y + 0.115 * math.sin(2 * math.pi * i / 12), c.z + 0.30) for i in range(12)],
         [0.014] * 12, sides=6, closed=True, mat_index=M["DC_Gold"])
    # подарки торчат из мешка
    rot1 = Matrix.Rotation(0.4, 4, 'Z')
    rot2 = Matrix.Rotation(-0.5, 4, 'Z') @ Matrix.Rotation(0.2, 4, 'X')
    build_gift(bm, (c.x + 0.05, c.y - 0.02, c.z + 0.50), (0.22, 0.2, 0.2), rot1, M["DC_Red"], M["DC_Gold"])
    build_gift(bm, (c.x - 0.16, c.y + 0.02, c.z + 0.42), (0.18, 0.18, 0.17), rot2, M["DC_Green"], M["DC_Cream"])
    build_gift(bm, (c.x + 0.20, c.y + 0.06, c.z + 0.36), (0.16, 0.16, 0.16), Matrix.Rotation(0.9, 4, 'Z'), M["DC_Blue"], M["DC_Gold"])
    # леденец-трость
    tube(bm, catmull([(c.x - 0.02, c.y + 0.1, c.z + 0.32), (c.x - 0.02, c.y + 0.1, c.z + 0.60), (c.x + 0.06, c.y + 0.1, c.z + 0.70),
                      (c.x + 0.14, c.y + 0.1, c.z + 0.64)], per=4), [0.018] * 13, sides=6, mat_index=M["DC_Red"])


def build_garland(bm):
    cols = ["DC_GlowRed", "DC_GlowGold", "DC_GlowBlue", "DC_GlowGreen"]
    for sx in (-1, 1):
        posts = [-0.85, -0.45, -0.05, 0.35, 0.75]
        pts = []
        for i in range(len(posts) - 1):
            ya, yb = posts[i], posts[i + 1]
            for s in range(7):
                t = s / 7.0
                y = lerp(ya, yb, t)
                sag = 0.07 * 4 * t * (1 - t)
                pts.append((sx * (half_w(y) + 0.028), y, 0.60 - sag))
        pts.append((sx * (half_w(posts[-1]) + 0.028), posts[-1], 0.60))
        tube(bm, pts, [0.007] * len(pts), sides=5, mat_index=M["DC_Dark"])
        k = 0
        for i in range(len(posts) - 1):
            for t in (0.25, 0.5, 0.75):
                y = lerp(posts[i], posts[i + 1], t)
                sag = 0.07 * 4 * t * (1 - t)
                add_sphere(bm, (sx * (half_w(y) + 0.03), y, 0.60 - sag - 0.035), 0.034, mat_index=M[cols[(k + (0 if sx < 0 else 2)) % 4]], segs=(8, 6))
                k += 1


def build_lantern(bm):
    x, y, z = -0.40, 0.92, rim_z(0.92) + 0.03
    tube(bm, [(x, y, z), (x, y, z + 0.08)], [0.012, 0.012], sides=6, mat_index=M["DC_Gold"])
    add_box(bm, (x, y, z + 0.14), (0.085, 0.085, 0.10), mat_index=M["DC_GlowGold"], bevel=0.008)
    add_cone(bm, (x, y, z + 0.19), (0, 0, 1), 0.05, 0.07, 0.01, mat_index=M["DC_Gold"], segments=8)
    add_box(bm, (x, y, z + 0.085), (0.1, 0.1, 0.014), mat_index=M["DC_Gold"])


def build_sleigh(name="DC_Sleigh"):
    random.seed(7)
    bm = bmesh.new()
    build_hull(bm)
    build_backrest(bm)
    build_runners(bm)
    build_trim(bm)
    build_floor(bm)
    build_sack(bm)
    build_garland(bm)
    build_lantern(bm)
    root = new_empty(name)
    mesh_from_bm(name + "_Mesh", bm, MATS, parent=root)

    def color_fn(o, wp, wn, nm, col):
        if nm == "DC_Wood":
            return mix((0.50, 0.33, 0.18), (0.68, 0.48, 0.28), 0.5 + 0.5 * math.sin(wp.x * 70 + 2 * fbm((wp.x * 4, wp.y, 0), 2)))
        if nm == "DC_Velvet":
            return mix((0.40, 0.03, 0.07), (0.62, 0.08, 0.12), fbm((wp.x * 9, wp.y * 9, wp.z * 9), 2))
        if nm == "DC_Burlap":
            n = 0.5 + 0.5 * math.sin(wp.z * 90) * math.sin(wp.x * 90 + wp.y * 40)
            return mix((0.42, 0.30, 0.16), (0.66, 0.50, 0.30), 0.35 * n + 0.4 * fbm((wp.x * 6, wp.y * 6, wp.z * 6), 2))
        if nm == "DC_Paint":
            # светлее у кантов, темнее внизу: объём без текстур
            g = clamp01((wp.z - 0.1) / 0.9)
            return (0.78 + 0.22 * g, 0.78 + 0.22 * g, 0.78 + 0.22 * g)
        if nm == "DC_Dark":
            return (0.20, 0.21, 0.24)
        return None

    finalize([root], color_fn=color_fn, ao_dist=0.45, ao_strength=0.85, ao_rays=24, ao_floor=0.30)
    return root


if __name__ == "__main__":
    r = build_sleigh()
    stats(r)
    export_fbx(r, "DC_Sleigh.fbx")
    shoot("prev_sleigh_side.png", (3.6, -2.4, 1.9), (0.0, 0.1, 0.45), lens=40)
    shoot("prev_sleigh_front.png", (-2.2, 3.4, 1.7), (0.0, 0.0, 0.5), lens=40)
    shoot("prev_sleigh_fp.png", (0.0, -0.45, 1.35), (0.0, 0.8, 0.5), lens=32)
    print("DONE")
