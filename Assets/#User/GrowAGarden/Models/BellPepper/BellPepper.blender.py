"""Builds the bell pepper: seed, plant and pepper, and exports them for Unity.

Seed: a flat, pale cream disc shaped like a comma (1 unit, centred).
Plant: a small upright branching bush, glossy pointed oval leaves, small white flowers, and ProduceSocket_0..3 where
peppers hang from the branches, about 0.55 m tall (a MultiHarvestPlant, like the tomato).
Produce: a blocky glossy red pepper with four lobes and a thick green stem, pivot at the top of the stem.
Run: blender --background --factory-startup --python BellPepper.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(83)

red = k.material("BellPepper_Skin", (0.78, 0.04, 0.03), 0.12)
stem_mat = k.material("BellPepper_Stem", (0.22, 0.42, 0.14), 0.5)
leaf_mat = k.material("BellPepper_Leaf", (0.12, 0.36, 0.10), 0.25)
wood = k.material("BellPepper_Branch", (0.30, 0.46, 0.18), 0.6)
petal = k.material("BellPepper_Flower", (0.97, 0.97, 0.94), 0.6)
seed_mat = k.material("BellPepper_Seed", (0.93, 0.86, 0.66), 0.6)

# ── Seed: a flat cream comma ───────────────────────────────────────────────────
seed = k.revolve("BellPepper_Seed", k.ellipsoid(0.0018, 0.0018), 24, 12, seed_mat,
                 lambda u, v, p: 1.0 - 0.35 * math.exp(-((math.cos(u * math.tau) - 1) ** 2) / 0.08))
k.place(seed, rot=(90, 0, 0), scale=(1.0, 0.28, 1.0))
seed = k.normalise_seed(seed)

# ── Produce: a blocky four-lobed pepper ────────────────────────────────────────
H = 0.085
R = 0.04


def profile(v):
    if v < 0.2:
        return R * (0.35 + 0.6 * math.sin(math.pi / 2 * v / 0.2)), -H + H * v
    if v < 0.85:
        return R * (0.95 + 0.06 * math.sin(math.pi * (v - 0.2) / 0.65)), -H + H * v
    s = (v - 0.85) / 0.15
    return R * (1.0 - 0.75 * s ** 1.5), -H * 0.15 + H * 0.15 * s - 0.004 * s


def lobes(u, v, p):
    lobe = 1.0 + 0.055 * math.cos(u * math.tau * 4) - 0.03 * math.cos(u * math.tau * 8)
    bottom_dimple = 1.0 - 0.2 * max(0, 0.15 - v) / 0.15 * (1 - math.cos(u * math.tau * 4)) * 0.5
    return lobe * bottom_dimple + 0.02 * k.noise.noise(p * 40)


body = k.revolve("Pepper", profile, 48, 30, red, lobes)
stalk = k.tube("Stalk", k.bezier_points((0, 0, -0.006), (0, 0, 0.012), (0.006, 0.002, 0.024), 6), 0.0045, stem_mat, 8,
               [1.6, 1.3, 1.1, 1.0, 0.95, 0.9, 0.85])
shoulder = k.revolve("Shoulder", lambda v: (0.011 * (1 - v) + 0.004, -0.008 + 0.006 * v), 12, 3, stem_mat)
produce = k.join("BellPepper", [body, stalk, shoulder])
k.pivot_to(produce, (0.006, 0.002, 0.024))

# ── Plant: a small branching bush ──────────────────────────────────────────────
parts = []
trunk = [(0, 0, 0), (0.005, 0, 0.12), (0, 0.004, 0.22)]
parts.append(k.tube("Trunk", trunk, 0.008, wood, 6, [1.3, 1.0, 0.85]))
sockets = []
tips = []
for i in range(5):
    a = i / 5 * math.tau + random.uniform(-0.3, 0.3)
    d = Vector((math.cos(a), math.sin(a), 0))
    start = Vector((0, 0.004, 0.2))
    mid = start + d * 0.08 + Vector((0, 0, 0.12))
    end = start + d * random.uniform(0.15, 0.2) + Vector((0, 0, random.uniform(0.22, 0.3)))
    pts = k.bezier_points(start, mid, end, 8)
    parts.append(k.tube(f"Branch{i}", pts, 0.005, wood, 6, [1.1 - 0.5 * t / 8 for t in range(9)]))
    tips.append((pts, d))
    if i < 4:
        p = Vector(pts[5])
        hang = p + d * 0.035 + Vector((0, 0, -0.01))
        parts.append(k.tube(f"FruitStalk{i}", k.bezier_points(p, p + d * 0.015 + Vector((0, 0, 0.004)), hang, 4), 0.003, stem_mat, 5))
        sockets.append(k.socket(i, hang + Vector((0, 0, -0.002))))
for b, (pts, d) in enumerate(tips):
    for j in (3, 5, 6, 7, 8):
        p = Vector(pts[j])
        for s in (-1, 1):
            lf = k.leaf(f"Leaf{b}_{j}_{s}", random.uniform(0.07, 0.1), 0.04, leaf_mat, droop=0.25, cup=0.2, nu=6, nv=8, vein=0.4,
                        shape=lambda t: math.sin(math.pi * min(1, t)) ** 0.8 * (1 - 0.35 * t))
            heading = math.degrees(math.atan2(d.y, d.x)) - 90 + s * random.uniform(40, 80)
            parts.append(k.place(lf, p, rot=(random.uniform(-5, 25), 0, heading)))
    tip = Vector(pts[-1])
    for q in range(5):
        parts.append(k.place(k.leaf(f"Petal{b}_{q}", 0.01, 0.009, petal, droop=0.3, cup=0.1, nu=3, nv=3, thickness=0.0008), tip + Vector((0, 0, 0.004)), rot=(-15, 0, q * 72)))
plant = k.join("BellPepper_Plant", parts)

k.report("BellPepper", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/BellPepper_Seed.fbx")
k.export([plant, *sockets], f"{out_dir}/BellPepper_Plant.fbx")
k.export([produce], f"{out_dir}/BellPepper.fbx")
k.preview("BellPepper", preview_dir, seed, [plant], produce, sockets=sockets)
