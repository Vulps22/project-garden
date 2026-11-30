"""Builds the blueberry: seed, bush and berry, and exports them for Unity.

Seed: a tiny, slightly flattened, dark reddish-brown seed (1 unit, centred).
Plant: a round, dense bush of woody red-brown twigs and small oval leaves, with ProduceSocket_0..9 in little clusters
where berries hang, about 0.6 m tall (bears forever).
Produce: a small round dusty powder-blue berry with a five-pointed crown at the bottom, pivot at the stem.
Run: blender --background --factory-startup --python Blueberry.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(101)

berry_mat = k.material("Blueberry_Berry", (0.32, 0.42, 0.66), 0.75)
crown_mat = k.material("Blueberry_Crown", (0.18, 0.18, 0.32), 0.7)
twig = k.material("Blueberry_Twig", (0.42, 0.20, 0.14), 0.75)
leaf_mat = k.material("Blueberry_Leaf", (0.20, 0.42, 0.22), 0.45)
seed_mat = k.material("Blueberry_Seed", (0.36, 0.16, 0.10), 0.6)
stem_mat = k.material("Blueberry_Stem", (0.40, 0.48, 0.22), 0.6)

# ── Seed: tiny, flattened, dark reddish-brown ──────────────────────────────────
seed = k.revolve("Blueberry_Seed", k.ellipsoid(0.0007, 0.0009), 16, 10, seed_mat, k.lumpy(0.0004, 0.08))
k.place(seed, scale=(1.0, 0.55, 1.0))
seed = k.normalise_seed(seed)

# ── Produce: a round dusty berry with a crown underneath ───────────────────────
R = 0.007
body = k.revolve("Berry", k.ellipsoid(R, R * 0.88), 20, 14, berry_mat)
k.place(body, (0, 0, -R * 0.88))
crown = []
for i in range(5):
    tip = k.leaf(f"Crown{i}", 0.003, 0.0022, crown_mat, droop=-0.6, cup=0.1, nu=3, nv=3, thickness=0.0005)
    crown.append(k.place(tip, (0, 0, -R * 1.72), rot=(-150, 0, i * 72)))
ring = k.revolve("CrownRing", lambda v: (0.0018 + 0.0004 * v, -0.0003 * v), 10, 2, crown_mat)
crown.append(k.place(ring, (0, 0, -R * 1.74)))
stem = k.tube("Stem", [(0, 0, -0.001), (0, 0, 0.0025)], 0.0006, stem_mat, 4)
produce = k.join("Blueberry", [body, *crown, stem])
k.pivot_to(produce, (0, 0, 0.0025))

# ── Plant: a round twiggy bush ─────────────────────────────────────────────────
parts = []
sockets = []
branch_tips = []


def branch(name, start, direction, length, depth):
    end = start + direction * length
    mid = (start + end) * 0.5 + Vector((random.uniform(-1, 1), random.uniform(-1, 1), 0.3)) * length * 0.15
    pts = k.bezier_points(start, mid, end, 5)
    parts.append(k.tube(name, pts, 0.004 * (0.6 ** (2 - depth)) + 0.0012, twig, 5))
    if depth == 0:
        branch_tips.append((pts, direction))
        return
    for i in range(2):
        a = random.uniform(0, math.tau)
        nd = (direction + Vector((math.cos(a), math.sin(a), 0)) * 0.7 + Vector((0, 0, 0.3))).normalized()
        branch(f"{name}_{i}", Vector(pts[random.randint(3, 5)]), nd, length * 0.6, depth - 1)


for i in range(5):
    a = i / 5 * math.tau + random.uniform(-0.3, 0.3)
    d = (Vector((math.cos(a), math.sin(a), 0)) * 0.45 + Vector((0, 0, 1))).normalized()
    branch(f"Twig{i}", Vector((math.cos(a) * 0.02, math.sin(a) * 0.02, 0)), d, 0.34, 2)
for extra in range(3):
    a = random.uniform(0, math.tau)
    d = (Vector((math.cos(a), math.sin(a), 0)) * 0.8 + Vector((0, 0, 0.8))).normalized()
    branch(f"Low{extra}", Vector((0, 0, 0.05)), d, 0.25, 1)
for b, (pts, d) in enumerate(branch_tips):
    for j in range(1, 6):
        p = Vector(pts[j])
        for s in (-1, 1):
            lf = k.leaf(f"Leaf{b}_{j}_{s}", random.uniform(0.028, 0.038), 0.018, leaf_mat, droop=0.15, cup=0.25, nu=4, nv=5, thickness=0.0012,
                        shape=lambda t: math.sin(math.pi * min(1, t)) ** 0.7)
            heading = math.degrees(math.atan2(d.y, d.x)) - 90 + s * random.uniform(50, 90)
            parts.append(k.place(lf, p, rot=(random.uniform(0, 30), 0, heading)))
clusters = [branch_tips[i] for i in range(0, len(branch_tips), max(1, len(branch_tips) // 4))][:4]
for c, (pts, d) in enumerate(clusters):
    p = Vector(pts[3])
    for q in range(3 if c < 2 else 2):
        if len(sockets) >= 10:
            break
        a = q / 3 * math.tau + c
        off = Vector((math.cos(a), math.sin(a), 0)) * 0.012
        hang = p + off + Vector((0, 0, -0.02))
        parts.append(k.tube(f"Pedicel{c}_{q}", k.bezier_points(p, p + off * 0.7 + Vector((0, 0, 0.002)), hang, 4), 0.0007, stem_mat, 4))
        sockets.append(k.socket(len(sockets), hang))
plant = k.join("Blueberry_Plant", parts)

k.report("Blueberry", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Blueberry_Seed.fbx")
k.export([plant, *sockets], f"{out_dir}/Blueberry_Plant.fbx")
k.export([produce], f"{out_dir}/Blueberry.fbx")
k.preview("Blueberry", preview_dir, seed, [plant], produce, sockets=sockets)
