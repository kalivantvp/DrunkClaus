# -*- coding: utf-8 -*-
"""Ёлки и пеньки для Drunk Claus. Запуск: blender -b -P dc_props.py -- <папка вывода>"""
import os
import sys

argv = sys.argv
out_dir = argv[argv.index("--") + 1] if "--" in argv else os.getcwd()
os.makedirs(out_dir, exist_ok=True)
os.environ["DC_OUT"] = out_dir
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from dc_lib import *  # noqa


# ------------------------------------------------------------------ общие помощники


# ------------------------------------------------------------------ ёлка

FIR_MATS = ["DC_Bark", "DC_Needle", "DC_Snow", "DC_GlowRed", "DC_GlowGold", "DC_GlowBlue", "DC_GlowGreen"]


def build_fir(name, seed, tiers=6, height=4.4, rad=1.55, segs=72, ornaments=True, lean=0.0, branches=10):
    random.seed(seed)
    ox, oy = rnd(0, 50), rnd(0, 50)
    bm = bmesh.new()

    # ствол с расширением у корней
    tz = [-0.08, 0.12, 0.55, 1.5, 2.7, height * 0.9]
    tr = [0.36, 0.25, 0.19, 0.14, 0.09, 0.035]
    tp = [(lean * (z / height) ** 2, 0.0, z) for z in tz]
    tube(bm, tp, tr, sides=10, mat_index=0)

    # снежный бугорок у основания
    add_sphere(bm, (0, 0, 0.0), 0.62, mat_index=2, scale=(1.0, 1.0, 0.22), segs=(14, 6))

    top_pts = []
    star_z = height
    for i in range(tiers):
        u = i / (tiers - 1.0) if tiers > 1 else 0.0
        zb = lerp(0.52, height * 0.70, u ** 0.92)
        R = lerp(rad, 0.36, u ** 0.9) * rnd(0.96, 1.05)
        h = lerp(1.05, 0.66, u)
        droop = lerp(0.50, 0.18, u)
        m = branches + (i % 3)
        phase = rnd(0.0, 3.14)
        ex = lean * (zb / height) ** 2

        def prof(th, t, zb=zb, R=R, h=h, droop=droop, m=m, phase=phase):
            s = 1.0 - abs(math.sin(m * th * 0.5 + phase))
            br = s ** 1.5
            tip = (0.60 + 0.40 * (s ** 1.25)) * (0.90 + 0.10 * abs(math.sin(m * th * 1.5 + phase * 3.0)))
            tip *= 0.90 + 0.18 * fbm((math.cos(th) * 1.7 + ox + zb, math.sin(th) * 1.7 + oy, zb * 2.0), 2)
            Rj = R * tip
            top = zb + h * (1.0 - t) ** 1.5 + 0.10 * h * br * t * (1.0 - t) * 4.0 - droop * (t ** 2.2) * (0.35 + 0.65 * br)
            thick = 0.05 + 0.30 * h * (1.0 - t)
            return 0.06 + (Rj - 0.06) * t, top, top - thick, Rj

        TT = [0.0, 0.40, 0.78, 1.0]
        cols = []
        for j in range(segs):
            th = 2 * math.pi * j / segs
            col = []
            for t in TT:
                r, zt, zu, Rj = prof(th, t)
                col.append(Vector((math.cos(th) * r + ex, math.sin(th) * r, zt)))
            for t in reversed(TT):
                r, zt, zu, Rj = prof(th, t)
                rr = r * (0.96 if t > 0.99 else 1.0)
                col.append(Vector((math.cos(th) * rr + ex, math.sin(th) * rr, zu)))
            cols.append(col)
        vr = [[bm.verts.new(p) for p in col] for col in cols]
        mk = len(vr[0])
        for j in range(segs):
            a, b = vr[j], vr[(j + 1) % segs]
            for k in range(mk):
                try:
                    f = bm.faces.new((a[k], a[(k + 1) % mk], b[(k + 1) % mk], b[k]))
                    f.material_index = 1
                except ValueError:
                    pass
        top_pts.append((zb, h))

        # игрушки на кончиках веток
        if ornaments and i < tiers - 1 and random.random() < 0.9:
            for _ in range(2):
                kk = random.randint(0, m * 2 - 1)
                th = ((kk * math.pi - phase) * 2.0 / m) % (2 * math.pi)
                r, zt, zu, Rj = prof(th, 0.9)
                c = random.choice([3, 4, 5, 6])
                add_sphere(bm, (math.cos(th) * r + ex, math.sin(th) * r, zt - 0.02), 0.075, mat_index=c, segs=(8, 6))

    zt, h = top_pts[-1]
    add_cone(bm, (lean, 0, zt + h * 0.35), (0, 0, 1), height - (zt + h * 0.35) + 0.04, 0.10, 0.012, mat_index=1, segments=8)
    if ornaments:
        add_star(bm, (lean, 0, height + 0.12), 0.20, 0.085, 0.045, 4)

    root = new_empty(name)
    ob = mesh_from_bm(name + "_Mesh", bm, FIR_MATS, parent=root)

    def color_fn(o, wp, wn, nm, col):
        if nm == "DC_Needle":
            z01 = clamp01(wp.z / height)
            n1 = fbm((wp.x * 5 + ox, wp.y * 5 + oy, wp.z * 5), 3)
            n2 = fbm((wp.x * 1.4 + oy, wp.y * 1.4, wp.z * 1.4 + ox), 2)
            base = mix((0.04, 0.20, 0.10), (0.10, 0.36, 0.17), n1)
            base = mix(base, (0.16, 0.38, 0.14), clamp01(math.hypot(wp.x, wp.y) / (rad * 0.9 + 0.1)) * 0.35 * n2)
            th = math.atan2(wp.y, wp.x)
            stripe = 0.5 + 0.5 * math.sin(th * 23.0 + wp.z * 5.0 + 6.0 * n2)
            base = mix(base, (0.20, 0.45, 0.16), 0.35 * stripe * n1)
            base = mul(base, 0.85 + 0.30 * z01)
            # снег лежит сверху
            a = smoothstep(0.30, 0.78, wn.z) * (0.50 + 0.65 * fbm((wp.x * 3.2 + ox, wp.y * 3.2 + oy, wp.z * 3.2), 3))
            s = smoothstep(0.50, 0.64, a)
            snow = mix((0.80, 0.88, 0.98), (0.97, 0.98, 1.0), n1)
            return mix(base, snow, s)
        if nm == "DC_Bark":
            n = fbm((wp.x * 9, wp.y * 9, wp.z * 2.2), 3)
            return mix((0.15, 0.09, 0.06), (0.30, 0.19, 0.11), n)
        if nm == "DC_Snow":
            return mix((0.80, 0.87, 0.97), (0.97, 0.98, 1.0), fbm((wp.x * 6, wp.y * 6, 0), 2))
        return None

    finalize([root], color_fn=color_fn, ao_dist=0.7, ao_strength=0.8, ao_rays=24, ao_floor=0.22)
    print("MATS", name, [m.name for m in ob.data.materials], sorted(set(p.material_index for p in ob.data.polygons)))
    return root


# ------------------------------------------------------------------ пенёк

STUMP_MATS = ["DC_Bark", "DC_Wood", "DC_Snow"]


def build_stump(name, seed, H=0.58, R0=0.42, lobes=4):
    random.seed(seed)
    ox, oy = rnd(0, 50), rnd(0, 50)
    bm = bmesh.new()
    segs = 56
    root_angles = [rnd(0, 6.28) for _ in range(lobes)]
    tilt = rnd(0.02, 0.05)
    tilt_a = rnd(0, 6.28)

    def radius(th, z):
        g = 1.0 + 0.10 * (fbm((math.cos(th) * 1.5 + ox, math.sin(th) * 1.5 + oy, z * 2), 2) - 0.5) * 2
        rt = 0.0
        for a in root_angles:
            d = math.atan2(math.sin(th - a), math.cos(th - a))
            rt += 0.22 * math.exp(-(d * d) / 0.05) * math.exp(-z * 7.0)
        flare = 0.10 * math.exp(-z * 9.0)
        ridge = 0.05 * math.sin(17 * th + 5.0 * fbm((th, z * 2, ox), 2)) + 0.02 * math.sin(41 * th + z * 9)
        return R0 * (g + flare + rt + ridge)

    zs = [-0.06, 0.03, 0.10, 0.19, 0.29, 0.39, 0.48]
    rings = []
    for z in zs:
        rings.append([Vector((math.cos(2 * math.pi * j / segs) * radius(2 * math.pi * j / segs, z),
                              math.sin(2 * math.pi * j / segs) * radius(2 * math.pi * j / segs, z), z)) for j in range(segs)])
    # закруглённый край и спил
    top_z = lambda th: H + tilt * math.cos(th - tilt_a)
    fr = [0.0]
    edge = []
    for (zo, k) in ((H - 0.045, 0.99), (H - 0.012, 0.94)):
        ring = []
        for j in range(segs):
            th = 2 * math.pi * j / segs
            r = radius(th, zo) * k
            ring.append(Vector((math.cos(th) * r, math.sin(th) * r, top_z(th) - (H - zo))))
        edge.append(ring)
    rings += edge
    mats = [0] * (len(rings) - 1)
    # верхний спил: кольца к центру
    fracs = [0.88, 0.80, 0.72, 0.64, 0.56, 0.48, 0.40, 0.32, 0.24, 0.16, 0.08]
    for f in fracs:
        ring = []
        for j in range(segs):
            th = 2 * math.pi * j / segs
            r = radius(th, H) * 0.94 * f / 0.88 * 0.88
            ring.append(Vector((math.cos(th) * r, math.sin(th) * r, top_z(th) + 0.012 * (1 - f))))
        rings.append(ring)
        mats.append(1)
    rings.append([Vector((0.0, 0.0, top_z(0) + 0.02))])
    mats.append(1)
    ring_loft(bm, rings, mats)

    # снежная шапка на половине спила
    a = rnd(0, 6.28)
    add_sphere(bm, (math.cos(a) * 0.12, math.sin(a) * 0.12, H + 0.03), R0 * 0.82, mat_index=2, scale=(1.0, 0.8, 0.30), segs=(14, 7))
    add_sphere(bm, (-math.cos(a) * 0.20, -math.sin(a) * 0.2, H + 0.02), R0 * 0.35, mat_index=2, scale=(1.0, 1.0, 0.35), segs=(10, 6))
    # снег у корней
    add_sphere(bm, (0, 0, -0.02), R0 * 1.55, mat_index=2, scale=(1.0, 1.0, 0.10), segs=(16, 5))

    root = new_empty(name)
    mesh_from_bm(name + "_Mesh", bm, STUMP_MATS, parent=root)

    def color_fn(o, wp, wn, nm, col):
        if nm == "DC_Bark":
            n = fbm((wp.x * 10, wp.y * 10, wp.z * 3), 3)
            c = mix((0.17, 0.10, 0.065), (0.34, 0.22, 0.13), n)
            return mix(c, (0.50, 0.46, 0.38), 0.18 * smoothstep(0.5, 0.9, fbm((wp.x * 5, wp.y * 5, wp.z * 5), 2)))
        if nm == "DC_Wood":
            r = math.hypot(wp.x, wp.y)
            rings_v = 0.5 + 0.5 * math.sin(r * 34 + 3 * fbm((wp.x * 4, wp.y * 4, 0), 2))
            return mix((0.55, 0.36, 0.19), (0.82, 0.62, 0.38), rings_v)
        if nm == "DC_Snow":
            return mix((0.80, 0.87, 0.97), (0.98, 0.99, 1.0), clamp01(wn.z))
        return None

    finalize([root], color_fn=color_fn, ao_dist=0.35, ao_strength=0.8, ao_rays=24, ao_floor=0.3)
    return root


# ------------------------------------------------------------------ запуск

if __name__ == "__main__":
    jobs = []
    firs = [("DC_Fir0", 11, dict(tiers=6, rad=1.55)), ("DC_Fir1", 23, dict(tiers=6, rad=1.45, lean=0.06, branches=11)),
            ("DC_Fir2", 37, dict(tiers=7, rad=1.65, height=4.5, branches=9))]
    for n, sd, kw in firs:
        r = build_fir(n, sd, **kw)
        stats(r)
        export_fbx(r, n + ".fbx")
        r.location = (0, 0, 0)
        if n == "DC_Fir0":
            shoot("prev_fir_front.png", (5.2, -6.5, 2.6), (0, 0, 2.1), lens=42)
            shoot("prev_fir_top.png", (3.0, -3.5, 5.5), (0, 0, 3.0), lens=45)
        remove_tree(r)
    far = build_fir("DC_FarFir", 5, tiers=4, segs=24, ornaments=False, rad=1.4, branches=7)
    stats(far)
    export_fbx(far, "DC_FarFir.fbx")
    remove_tree(far)
    for n, sd in (("DC_Stump0", 3), ("DC_Stump1", 8)):
        r = build_stump(n, sd)
        stats(r)
        export_fbx(r, n + ".fbx")
        if n == "DC_Stump0":
            shoot("prev_stump.png", (1.5, -1.7, 1.5), (0, 0, 0.3), lens=45)
        remove_tree(r)
    print("DONE")
