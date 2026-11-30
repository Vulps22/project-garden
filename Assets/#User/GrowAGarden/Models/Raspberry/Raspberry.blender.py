"""Builds the raspberry: seed, bush and berry, and exports them for Unity.

Seed: a small, pitted, rough tan oval (1 unit, centred).
Plant: a bush of upright brown-green canes with small thorns, serrated leaflets in threes, pale underneath, and
ProduceSocket_0..9 along the canes where berries hang, about 0.8 m tall (bears forever).
Produce: a dome of small round red drupelets, hollow underneath where it slipped off the core, pivot at the top.
Run: blender --background --factory-startup --python Raspberry.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(97)

drupe = k.material("Raspberry_Berry", (0.78, 0.08, 0.20), 0.3)
inner = k.material("Raspberry_Inside", (0.62, 0.10, 0.18), 0.6)
cane = k.material("Raspberry_Cane", (0.42, 0.40, 0.22), 0.7)
thorn = k.material("Raspberry_Thorn", (0.55, 0.30, 0.25), 0.6)
leaf_top = k.material("Raspberry_Leaf", (0.20, 0.42, 0.16), 0.6)
seed_mat = k.material("Raspberry_Seed", (0.68, 0.56, 0.38), 0.9)
stem_mat = k.material("Raspberry_Stem", (0.30, 0.48, 0.20), 0.6)

# ── Seed: a small pitted tan oval ──────────────────────────────────────────────
seed = k.revolve("Raspberry_Seed", k.ellipsoid(0.0011, 0.0016), 20, 14, seed_mat)
k.displace(seed, 0.0003, 0.0003, "VORONOI")
seed = k.normalise_seed(seed)

# ── Produce: a hollow dome of drupelets ────────────────────────────────────────
R = 0.011
H = 0.019
parts = []
shell = k.revolve("Core", lambda v: (R * 0.86 * math.sin(math.pi / 2 * (0.25 + 0.75 * v)) if v < 1 else 0, -H * 0.9 * (1 - v)), 16, 8, inner)
parts.append(shell)
rows = 6
for j in range(rows):
    t = (j + 0.5) / rows
    el = math.pi / 2 * (0.15 + 0.85 * t)
    r = R * math.sin(el)
    z = -H * (1 - math.cos(el) * 0 - t)
    n = max(5, int(round(2 * math.pi * r / (R * 0.42))))
    for i in range(n):
        a = (i + 0.5 * (j % 2)) / n * math.tau
        size = R * random.uniform(0.25, 0.3)
        d = k.revolve(f"Drupe{j}_{i}", k.ellipsoid(size, size * 1.05), 8, 6, drupe)
        parts.append(k.place(d, (math.cos(a) * r, math.sin(a) * r, -H * (1 - t) + 0.001)))
top = k.revolve("Top", k.ellipsoid(R * 0.5, R * 0.25), 10, 6, drupe)
parts.append(k.place(top, (0, 0, 0.0)))
parts.append(k.tube("Stem", [(0, 0, 0.0), (0, 0, 0.008)], 0.0008, stem_mat, 4))
produce = k.join("Raspberry", parts)
k.pivot_to(produce, (0, 0, 0.008))

# ── Plant: upright thorny canes ────────────────────────────────────────────────
parts = []
sockets = []
for c in range(5):
    a = c / 5 * math.tau + random.uniform(-0.3, 0.3)
    d = Vector((math.cos(a), math.sin(a), 0))
    h = random.uniform(0.65, 0.85)
    base = d * 0.03
    pts = k.bezier_points(base, base + d * 0.06 + Vector((0, 0, h * 0.7)), base + d * random.uniform(0.18, 0.26) + Vector((0, 0, h)), 12)
    parts.append(k.tube(f"Cane{c}", pts, 0.006, cane, 6, [1.2 - 0.5 * i / 12 for i in range(13)]))
    for i in range(1, 12):
        if i % 2 == 0:
            p = Vector(pts[i])
            ta = random.uniform(0, math.tau)
            out = Vector((math.cos(ta), math.sin(ta), 0))
            parts.append(k.tube(f"Thorn{c}_{i}", [tuple(p), tuple(p + out * 0.008 + Vector((0, 0, -0.004)))], 0.0012, thorn, 4, [1.0, 0.1]))
    for i in (3, 5, 7, 9, 11):
        p = Vector(pts[i])
        side = 1 if i % 4 == 1 else -1
        out = Vector((d.y * side, -d.x * side, 0))
        tip = p + out * 0.04 + Vector((0, 0, 0.02))
        parts.append(k.tube(f"Petiole{c}_{i}", [tuple(p), tuple(tip)], 0.0015, stem_mat, 4))
        heading = math.degrees(math.atan2(out.y, out.x)) - 90
        for j, off in enumerate((-45, 0, 45)):
            lf = k.leaf(f"Leaf{c}_{i}_{j}", 0.06, 0.04, leaf_top, edge=k.serrated(8, 0.1), droop=0.3, cup=0.2, nu=6, nv=8, vein=0.5)
            parts.append(k.place(lf, tip, rot=(5, 0, heading + off)))
    for i in (6, 10):
        if len(sockets) >= 10:
            break
        p = Vector(pts[i])
        out = Vector((-d.y, d.x, 0)) * (1 if i == 6 else -1)
        hang = p + out * 0.03 + Vector((0, 0, -0.025))
        parts.append(k.tube(f"BerryStalk{c}_{i}", k.bezier_points(p, p + out * 0.025 + Vector((0, 0, 0.005)), hang, 4), 0.0011, stem_mat, 4))
        sockets.append(k.socket(len(sockets), hang))
plant = k.join("Raspberry_Plant", parts)

k.report("Raspberry", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Raspberry_Seed.fbx")
k.export([plant, *sockets], f"{out_dir}/Raspberry_Plant.fbx")
k.export([produce], f"{out_dir}/Raspberry.fbx")
k.preview("Raspberry", preview_dir, seed, [plant], produce, sockets=sockets)
