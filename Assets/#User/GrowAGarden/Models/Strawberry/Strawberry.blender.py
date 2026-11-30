"""Builds the strawberry: seed, plant and berry, and exports them for Unity.

Seed: a small yellow seed shaped like a teardrop, slightly speckled (1 unit, centred).
Plant: a low clump of serrated leaves in threes, small white five-petalled flowers, and thin red fruit stems arching
out to ProduceSocket_0..4, about 0.2 m tall (a MultiHarvestPlant, like the tomato).
Produce: a heart-shaped glossy red berry dotted with yellow seeds, a green leafy cap and a short stem, pivot at the stem.
Run: blender --background --factory-startup --python Strawberry.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(61)

berry_mat = k.material("Strawberry_Berry", (0.82, 0.06, 0.08), 0.2)
achene = k.material("Strawberry_Seeds", (0.95, 0.80, 0.25), 0.5)
green = k.material("Strawberry_Leaf", (0.18, 0.44, 0.14), 0.55)
runner = k.material("Strawberry_Stem", (0.55, 0.20, 0.16), 0.6)
petal = k.material("Strawberry_Flower", (0.97, 0.97, 0.94), 0.6)
centre = k.material("Strawberry_FlowerCentre", (0.95, 0.80, 0.15), 0.5)
seed_mat = k.material("Strawberry_Seed", (0.90, 0.74, 0.26), 0.55)
speck = k.material("Strawberry_Speck", (0.55, 0.38, 0.12), 0.6)


def calyx(prefix, radius, at):
    out = []
    for i in range(6):
        sepal = k.leaf(f"{prefix}Sepal{i}", radius, radius * 0.45, green, droop=0.35, cup=0.1, nu=4, nv=5, thickness=0.0012,
                       shape=lambda t: math.sin(math.pi * min(1, 0.15 + t)) ** 0.9 * (1 - 0.6 * t))
        out.append(k.place(sepal, at, rot=(-25, 0, i * 60)))
    return out


# ── Seed: a small yellow teardrop, speckled ────────────────────────────────────
drop = k.revolve("SeedBody", lambda v: (0.0005 * math.sin(math.pi * v) ** 0.8 * (1 - 0.4 * v), 0.0013 * v), 16, 10, seed_mat)
specks = []
for i in range(6):
    d = Vector((random.uniform(-1, 1), random.uniform(-1, 1), 0)).normalized()
    z = random.uniform(0.0003, 0.0008)
    sp = k.revolve(f"Speck{i}", k.ellipsoid(0.00006, 0.00006), 6, 4, speck)
    r = 0.0005 * math.sin(math.pi * z / 0.0013) ** 0.8 * (1 - 0.4 * z / 0.0013)
    specks.append(k.place(sp, (d.x * r * 0.97, d.y * r * 0.97, z)))
seed = k.normalise_seed(k.join("Strawberry_Seed", [drop, *specks]))

# ── Produce: the berry, hanging from its stem ──────────────────────────────────
L = 0.04
def heart(v):
    if v < 0.25:
        return 0.018 * (0.45 + 0.55 * math.sin(v / 0.25 * math.pi / 2)), -L * v
    s = (v - 0.25) / 0.75
    return 0.018 * (1 - s) ** 0.75 * (1 - 0.15 * s) + 0.0015 * math.sin(math.pi * s), -L * v
body = k.revolve("Berry", heart, 24, 18, berry_mat, lambda u, v, p: 1.0 + 0.04 * math.cos(u * math.tau * 5))
dots = []
for j in range(1, 7):
    v = j / 7.5
    r, z = heart(v)
    n = int(6 + 6 * r / 0.017)
    for i in range(n):
        a = (i + 0.5 * (j % 2)) / n * math.tau
        dot = k.revolve(f"Achene{j}_{i}", k.ellipsoid(0.0012, 0.0018), 6, 4, achene)
        dots.append(k.place(dot, (math.cos(a) * r * 0.985, math.sin(a) * r * 0.985, z), rot=(0, 90 - 20, math.degrees(a))))
stem = k.tube("Stem", [(0, 0, 0.0), (0, 0, 0.012)], 0.0015, green, 5)
produce = k.join("Strawberry", [body, *dots, *calyx("Cap", 0.014, (0, 0, -0.001)), stem])
k.pivot_to(produce, (0, 0, 0.012))

# ── Plant: a clump of leaves in threes, flowers, fruit stems to the sockets ────
parts = []
crown = k.revolve("Crown", k.ellipsoid(0.02, 0.012), 12, 8, runner)
parts.append(crown)
for i in range(8):
    a = i / 8 * math.tau + random.uniform(-0.2, 0.2)
    d = Vector((math.cos(a), math.sin(a), 0))
    h = random.uniform(0.13, 0.2)
    tip = d * random.uniform(0.05, 0.09) + Vector((0, 0, h))
    parts.append(k.tube(f"Petiole{i}", k.bezier_points((0, 0, 0.005), d * 0.01 + Vector((0, 0, h * 0.7)), tip, 6), 0.0022, green, 5))
    for j, off in enumerate((-50, 0, 50)):
        lf = k.leaf(f"Leaflet{i}_{j}", 0.055, 0.038, green, edge=k.serrated(7, 0.08), droop=0.15, cup=0.3, nu=6, nv=8, vein=0.4)
        parts.append(k.place(lf, tip, rot=(15, 0, math.degrees(a) - 90 + off)))
sockets = []
for i in range(5):
    a = (i + 0.5) / 5 * math.tau
    d = Vector((math.cos(a), math.sin(a), 0))
    end = d * 0.14 + Vector((0, 0, 0.07))
    parts.append(k.tube(f"FruitStem{i}", k.bezier_points((0, 0, 0.01), d * 0.06 + Vector((0, 0, 0.14)), end, 8), 0.0016, runner, 5))
    sockets.append(k.socket(i, end))
for i in range(3):
    a = random.uniform(0, math.tau)
    c = Vector((math.cos(a) * 0.04, math.sin(a) * 0.04, 0.17))
    parts.append(k.tube(f"FlowerStalk{i}", k.bezier_points((0, 0, 0.01), (0, 0, 0.12), c, 5), 0.0015, green, 5))
    for p in range(5):
        parts.append(k.place(k.leaf(f"Petal{i}_{p}", 0.011, 0.011, petal, droop=-0.05, cup=0.15, nu=4, nv=4, thickness=0.0008), c, rot=(5, 0, p * 72)))
    parts.append(k.place(k.revolve(f"Centre{i}", k.ellipsoid(0.004, 0.003), 8, 6, centre), c))
plant = k.join("Strawberry_Plant", parts)

k.report("Strawberry", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Strawberry_Seed.fbx")
k.export([plant, *sockets], f"{out_dir}/Strawberry_Plant.fbx")
k.export([produce], f"{out_dir}/Strawberry.fbx")
k.preview("Strawberry", preview_dir, seed, [plant], produce, sockets=sockets)
