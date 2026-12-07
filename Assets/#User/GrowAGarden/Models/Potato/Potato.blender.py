"""Builds the potato: seed potato, plant and tuber, and exports them for Unity.

Seed: a small yellow-brown seed potato with three pale purple sprouts from its eyes (1 unit, centred).
Plant: a knee-high mound of compound dark green leaves with a few white flowers on top, about 0.5 m, and
ProduceSocket_0 on the soil beside the stems, where each potato is dug (a MultiHarvestPlant that bears ripe, at once).
Produce: a fist-sized lumpy tan tuber with shallow eyes and soil clinging, pivot on the soil line.
Run: blender --background --factory-startup --python Potato.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(7)

skin = k.material("Potato_Skin", (0.62, 0.46, 0.28), 0.85)
seed_skin = k.material("Potato_SeedSkin", (0.70, 0.56, 0.32), 0.8)
sprout = k.material("Potato_Sprout", (0.72, 0.55, 0.78), 0.6)
soil = k.material("Potato_Soil", (0.26, 0.18, 0.11), 0.95)
foliage = k.material("Potato_Leaf", (0.16, 0.36, 0.12), 0.7)
stem_mat = k.material("Potato_Stem", (0.22, 0.42, 0.16), 0.7)
petal = k.material("Potato_Flower", (0.96, 0.95, 0.92), 0.6)
pollen = k.material("Potato_FlowerCentre", (0.95, 0.80, 0.15), 0.5)


def tuber(name, length, girth, mat, eyes, seed):
    dents = [Vector((random.uniform(-1, 1), random.uniform(-1, 1), random.uniform(-0.9, 0.9))).normalized()
             for _ in range(eyes)]

    def wobble(u, v, p):
        d = p.normalized() if p.length > 1e-6 else Vector((0, 0, 1))
        dent = sum(math.exp(-((d - e).length / 0.16) ** 2) for e in dents)
        return 1.0 + 0.10 * k.noise.noise(p * 9 + Vector((seed, 0, 0))) - 0.07 * dent

    obj = k.revolve(name, lambda v: (girth * math.sin(math.pi * v) ** 0.75, length * (v - 0.5)), 28, 22, mat, wobble)
    k.place(obj, rot=(0, 90, 0), scale=(1, 0.88, 1))
    return obj, dents


# ── Seed: a chitted seed potato ─────────────────────────────────────────────────
s_body, s_eyes = tuber("Potato_Seed", 0.05, 0.022, seed_skin, 5, 3)
sprouts = []
for i, e in enumerate(s_eyes[:3]):
    d = Vector((e.z, e.y * 0.88, -e.x)).normalized()
    base = Vector((d.x * 0.025, d.y * 0.02, d.z * 0.02))
    tip = base + d * 0.018 + Vector((0, 0, 0.012))
    pts = k.bezier_points(base, base + d * 0.012, tip, 6)
    sprouts.append(k.tube(f"Sprout{i}", pts, 0.0035, sprout, 8, [1.2, 1.1, 1.0, 0.95, 0.9, 1.0, 1.15]))
seed = k.normalise_seed(k.join("Potato_Seed", [s_body, *sprouts]))

# ── Plant: a mound of compound leaves ──────────────────────────────────────────
parts = []
stems = 13
for i in range(stems):
    a = i / stems * math.tau + random.uniform(-0.25, 0.25)
    inner = i % 3 == 0
    reach = random.uniform(0.10, 0.16) if inner else random.uniform(0.24, 0.34)
    rise = random.uniform(0.40, 0.50) if inner else random.uniform(0.20, 0.34)
    out = Vector((math.cos(a), math.sin(a), 0))
    tip = out * reach + Vector((0, 0, rise))
    mid = out * reach * 0.45 + Vector((0, 0, rise * 1.15))
    pts = k.bezier_points(out * 0.03, mid, tip, 10)
    parts.append(k.tube(f"Stem{i}", pts, 0.006, stem_mat, 5, [1.3 - 0.6 * t / 10 for t in range(11)]))
    for j, t in enumerate((0.3, 0.45, 0.6, 0.75, 0.88, 1.0)):
        p = Vector(pts[round(t * 10)])
        heading = math.degrees(a) - 90
        for side in ((-1, 1) if t < 1.0 else (0,)):
            size = 0.06 + 0.04 * t
            lf = k.leaf(f"Leaflet{i}_{j}_{side}", size, size * 0.62, foliage, droop=0.25, cup=0.25, nu=4, nv=6)
            yaw = heading + side * random.uniform(55, 75)
            k.place(lf, p, rot=(random.uniform(-25, 5), random.uniform(-10, 10), yaw))
            parts.append(lf)
flower_heads = []
for i in range(4):
    a = random.uniform(0, math.tau)
    c = Vector((math.cos(a) * 0.08, math.sin(a) * 0.08, 0.47 + random.uniform(0, 0.05)))
    parts.append(k.tube(f"FlowerStalk{i}", k.bezier_points((0, 0, 0.3), (0, 0, 0.42), c, 6), 0.003, stem_mat, 6))
    for pi in range(5):
        pa = pi / 5 * 360
        pt = k.leaf(f"Petal{i}_{pi}", 0.018, 0.016, petal, droop=-0.1, cup=0.1, nu=4, nv=4, thickness=0.001)
        k.place(pt, c, rot=(10, 0, pa))
        parts.append(pt)
    centre = k.revolve(f"Pollen{i}", lambda v: (0.005 * math.sin(math.pi * v), 0.012 * v), 8, 4, pollen)
    k.place(centre, c)
    parts.append(centre)
plant = k.join("Potato_Plant", parts)
sock = k.socket(0, (0.09, 0.0, 0.0))

# ── Produce: a tuber in the ground, top showing ─────────────────────────────────
t_body, _ = tuber("Potato", 0.105, 0.040, skin, 9, 11)
k.displace(t_body, 0.02, 0.003)
clumps = []
for i in range(6):
    d = Vector((random.uniform(-1, 1), random.uniform(-1, 1), random.uniform(-1, -0.1))).normalized()
    c = k.revolve(f"Soil{i}", lambda v: (0.008 * math.sin(math.pi * v), 0.01 * (v - 0.5)), 8, 6, soil, k.lumpy(0.01, 0.4))
    k.place(c, (d.x * 0.048, d.y * 0.034, d.z * 0.034), scale=random.uniform(0.7, 1.4))
    clumps.append(c)
produce = k.join("Potato", [t_body, *clumps])
k.pivot_to(produce, (0, 0, 0.018))

k.report("Potato", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Potato_Seed.fbx")
k.export([plant, sock], f"{out_dir}/Potato_Plant.fbx")
k.export([produce], f"{out_dir}/Potato.fbx")
k.preview("Potato", preview_dir, seed, [plant], produce, sockets=[sock])
