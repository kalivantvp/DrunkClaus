# -*- coding: utf-8 -*-
"""Олени и руки Деда в новом конвейере (раскраска по вершинам + окклюзия).
Геометрию строит старый скрипт dc_models.py (скелет оленя с тем же набором имён суставов), здесь только окраска и экспорт.
Запуск: blender -b -P dc_deer.py -- <папка вывода>"""
import os
import sys

argv = sys.argv
out_dir = argv[argv.index("--") + 1] if "--" in argv else os.getcwd()
os.makedirs(out_dir, exist_ok=True)
os.environ["DC_OUT"] = out_dir
os.environ["DC_PART"] = "none"
os.environ["DC_RENDER"] = "0"
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import dc_models as dm  # noqa: E402  (старые построители геометрии; сам по себе ничего не строит)

os.environ["DC_RENDER"] = "1"
from dc_lib import *  # noqa: E402,F401

random.seed(5)

DEER_SLOTS = {"DC_Gold": "DC_Shiny", "DC_Eye": "DC_Shiny", "DC_NoseDark": "DC_Shiny", "DC_Hoof": "DC_Shiny",
              "DC_Antler": "DC_Vertex"}


def base_name(nm):
    return nm.split(".")[0]


def fur_color(wp, wn, nm, col, seed=0.0):
    n1 = fbm((wp.x * 18 + seed, wp.y * 18, wp.z * 18), 3)
    n2 = fbm((wp.x * 4 + 9, wp.y * 4 + seed, wp.z * 4), 2)
    c = col
    # шерсть: тёмная спина, светлое брюхо
    belly = smoothstep(0.1, -0.7, wn.z)
    back = smoothstep(0.35, 0.95, wn.z)
    c = mix(c, (0.62, 0.50, 0.38), belly * 0.45)
    c = mul(c, 0.92 + 0.16 * (1.0 - back))
    # пряди и пятна
    c = mul(c, 0.80 + 0.40 * n1)
    c = mix(c, (c[0] * 1.25, c[1] * 1.15, c[2] * 1.05), 0.5 * n2)
    # лёгкий снежок на спине
    sn = smoothstep(0.80, 0.97, wn.z) * smoothstep(0.55, 0.75, fbm((wp.x * 11, wp.y * 11, wp.z * 11), 2))
    return mix(c, (0.90, 0.94, 1.0), sn * 0.8)


def deer_color(o, wp, wn, nm, col):
    nm = base_name(nm)
    # координаты считаем в мировых, но у оленя нет вращения: пространство модели
    if nm in ("DC_Fur", "DC_FurB", "DC_FurSaddle", "DC_FurDark"):
        return fur_color(wp, wn, nm, col)
    if nm == "DC_FurLight":
        n = fbm((wp.x * 20, wp.y * 20, wp.z * 20), 3)
        return mix((0.74, 0.66, 0.54), (0.97, 0.93, 0.86), n)
    if nm == "DC_Antler":
        h = clamp01((wp.z - 1.3) / 0.9)
        n = fbm((wp.x * 14, wp.y * 14, wp.z * 14), 2)
        return mix(mix((0.38, 0.28, 0.20), (0.70, 0.58, 0.44), h), (0.82, 0.72, 0.58), 0.35 * n)
    if nm == "DC_Muzzle":
        return mix((0.14, 0.10, 0.08), (0.30, 0.22, 0.18), fbm((wp.x * 25, wp.y * 25, wp.z * 25), 2))
    if nm == "DC_Harness":
        return mix((0.80, 0.33, 0.04), (1.0, 0.55, 0.10), fbm((wp.x * 15, wp.y * 15, wp.z * 15), 2))
    if nm == "DC_Gold":
        return (1.0, 0.80, 0.25)
    return None


def build_sleeve2():
    """Рукав единичной длины вдоль +Y с складками и расширением к локтю."""
    bm = bmesh.new()
    n = 22
    pts = [(0.0, i / (n - 1.0), 0.0) for i in range(n)]
    radii = []
    for i in range(n):
        t = i / (n - 1.0)
        r = 0.092 + 0.020 * math.sin(t * math.pi * 0.9) - 0.012 * t
        r *= 1.0 + 0.035 * math.sin(i * 2.3) + 0.02 * math.sin(i * 5.1)
        radii.append(r)
    tube(bm, pts, radii, sides=16, mat_index=0)
    root = new_empty("DC_Sleeve")
    mesh_from_bm("Sleeve", bm, ["DC_Red"], parent=root, subdiv=1)
    return root


def sleeve_color(o, wp, wn, nm, col):
    t = clamp01(wp.y)
    n = fbm((wp.x * 22, wp.y * 8, wp.z * 22), 3)
    c = mix((0.60, 0.04, 0.06), (0.86, 0.10, 0.10), n)
    return mul(c, 0.9 + 0.2 * math.sin(wp.y * 60 + 3.0 * n))


def hand_color(o, wp, wn, nm, col):
    nm = base_name(nm)
    if nm == "DC_Glove":
        return mix((0.05, 0.05, 0.06), (0.16, 0.16, 0.19), fbm((wp.x * 40, wp.y * 40, wp.z * 40), 2))
    if nm == "DC_FurWhite":
        return mix((0.78, 0.80, 0.86), (0.99, 0.99, 1.0), fbm((wp.x * 70, wp.y * 70, wp.z * 70), 3))
    if nm == "DC_Leather":
        return mix((0.20, 0.10, 0.05), (0.40, 0.24, 0.12), fbm((wp.x * 30, wp.y * 30, wp.z * 30), 2))
    return None


def export_hands():
    hand = dm.build_hand()
    bpy.context.view_layer.update()
    finalize([hand], color_fn=hand_color, ao_dist=0.05, ao_strength=0.8, ao_rays=16, ao_floor=0.35, slot_map=DEER_SLOTS)
    export_fbx(hand, "DC_Hand.fbx")
    shoot("prev_hand.png", (0.25, -0.35, 0.25), (0.0, 0.08, 0.0), lens=60)
    remove_tree(hand)

    sleeve = build_sleeve2()
    bpy.context.view_layer.update()
    finalize([sleeve], color_fn=sleeve_color, ao_dist=0.08, ao_strength=0.7, ao_rays=12, ao_floor=0.4)
    export_fbx(sleeve, "DC_Sleeve.fbx")
    remove_tree(sleeve)


if __name__ == "__main__":
    deer = dm.build_deer()
    bpy.context.view_layer.update()
    finalize([deer], color_fn=deer_color, ao_dist=0.30, ao_strength=0.75, ao_rays=16, ao_floor=0.30, slot_map=DEER_SLOTS)
    stats(deer)
    export_fbx(deer, "DC_Reindeer.fbx")
    remove_tree(deer)
    export_hands()
    print("DONE")
