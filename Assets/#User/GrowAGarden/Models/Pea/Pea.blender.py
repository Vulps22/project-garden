"""Builds the pea: seed, plant and pod, and exports them for Unity.

Seed: a dry, wrinkled, sage-green pea, round and dimpled (1 unit, centred).
Plant: a vine climbing a bamboo cane, pairs of round leaves, curly tendrils gripping the cane, white flowers, and
ProduceSocket_0..5 along the stem where pods hang, about 0.9 m tall (a MultiHarvestPlant, like the tomato).
Produce: a plump bright green pod, slightly curved, bumps where the peas are, a pointed tip and a stem cap, pivot at the stem.
Run: blender --background --factory-startup --python Pea.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(71)

pod_mat = k.material("Pea_Pod", (0.36, 0.70, 0.20), 0.4)
vine = k.material("Pea_Vine", (0.38, 0.60, 0.26), 0.55)
leaf_mat = k.material("Pea_Leaf", (0.30, 0.56, 0.30), 0.5)
bamboo = k.material("Pea_Cane", (0.78, 0.66, 0.40), 0.6)
petal = k.material("Pea_Flower", (0.97, 0.97, 0.95), 0.6)
seed_mat = k.material("Pea_Seed", (0.55, 0.62, 0.42), 0.8)

CANE_H = 0.95


def tendril(name, at, toward, turns=2.5, radius=0.006, length=0.035):
    side = Vector(toward).normalized()
    up = Vector((0, 0, 1))
    other = side.cross(up)
    pts = []
    for i in range(25):
        t = i / 24
        reach = side * length * min(1, t * 2)
        coil = (up * math.cos(t * turns * math.tau) + other * math.sin(t * turns * math.tau)) * radius * max(0, t * 2 - 1)
        pts.append(tuple(at + reach + coil + up * 0.01 * t))
    return k.tube(name, pts, 0.0008, vine, 4)


# ── Seed: a dry wrinkled pea ───────────────────────────────────────────────────
seed = k.revolve("Pea_Seed", k.ellipsoid(0.004, 0.0037), 24, 16, seed_mat, k.lumpy(0.0015, 0.08))
k.displace(seed, 0.0008, 0.0002, "VORONOI")
seed = k.normalise_seed(seed)

# ── Produce: a curved pod with pea bumps ───────────────────────────────────────
L = 0.085
PEAS = 6


def pod_point(t):
    return Vector((0.012 * math.sin(math.pi * t) - 0.004 * t, 0, -L * t))


def pod_fn(u, v):
    c = pod_point(v)
    a = u * math.tau
    bump = 0.12 * max(0, math.cos(v * PEAS * math.pi * 2 - math.pi)) if 0.08 < v < 0.9 else 0
    taper = math.sin(math.pi * min(1, v * 1.06)) ** 0.5
    rx = 0.0075 * taper * (1 + bump)
    ry = 0.0095 * taper * (1 + bump * 0.5)
    seam = 1 - 0.15 * math.exp(-((math.cos(a) - 1) ** 2) / 0.05)
    return c + Vector((math.cos(a) * rx * seam, math.sin(a) * ry, 0))


body = k.surface("Pod", pod_fn, 18, 40, pod_mat)
cap = []
for i in range(5):
    sep = k.leaf(f"Cap{i}", 0.009, 0.004, leaf_mat, droop=-0.4, cup=0.1, nu=3, nv=4, thickness=0.001)
    cap.append(k.place(sep, (0, 0, -0.002), rot=(-55, 0, i * 72)))
stem = k.tube("Stem", [(0, 0, -0.002), (0, 0, 0.01)], 0.0012, vine, 5)
produce = k.join("Pea", [body, *cap, stem])
k.pivot_to(produce, (0, 0, 0.01))

# ── Plant: a vine up a bamboo cane ─────────────────────────────────────────────
parts = [k.tube("Cane", [(0, 0, -0.02), (0, 0, CANE_H)], 0.007, bamboo, 8)]
for j in range(1, 5):
    parts.append(k.tube(f"Node{j}", [(0, 0, CANE_H * j / 5 - 0.004), (0, 0, CANE_H * j / 5 + 0.004)], 0.0082, bamboo, 8))
spiral = []
for i in range(81):
    t = i / 80
    a = t * 3.2 * math.tau
    spiral.append((math.cos(a) * 0.018, math.sin(a) * 0.018, 0.005 + t * (CANE_H - 0.08)))
parts.append(k.tube("Vine", spiral, 0.0028, vine, 6, [1.3 - 0.6 * i / 80 for i in range(81)]))
sockets = []
for n in range(4, 78, 5):
    p = Vector(spiral[n])
    out = Vector((p.x, p.y, 0)).normalized()
    side = out.cross(Vector((0, 0, 1)))
    for s in (-1, 1):
        lf = k.leaf(f"Leaf{n}_{s}", 0.04, 0.03, leaf_mat, droop=0.15, cup=0.2, nu=5, nv=6,
                    shape=lambda t: math.sin(math.pi * min(1, t * 1.02)) ** 0.6)
        heading = math.degrees(math.atan2((out + side * s).y, (out + side * s).x)) - 90
        parts.append(k.place(lf, p + out * 0.004, rot=(20, 0, heading)))
    if n % 15 == 4:
        parts.append(tendril(f"Tendril{n}", p, -out))
    if n % 10 == 9 and len(sockets) < 6 and n > 15:
        hang = p + out * 0.03 + Vector((0, 0, -0.01))
        parts.append(k.tube(f"PodStalk{n}", k.bezier_points(p, p + out * 0.025 + Vector((0, 0, 0.005)), hang, 4), 0.0012, vine, 4))
        sockets.append(k.socket(len(sockets), hang))
    elif n % 10 == 4 and n > 30:
        f = p + out * 0.025 + Vector((0, 0, 0.01))
        for q in range(3):
            parts.append(k.place(k.leaf(f"Petal{n}_{q}", 0.012, 0.014, petal, droop=-0.2, cup=0.4, nu=4, nv=4, thickness=0.0008), f, rot=(70, 0, q * 120 + math.degrees(math.atan2(out.y, out.x)))))
plant = k.join("Pea_Plant", parts)

k.report("Pea", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Pea_Seed.fbx")
k.export([plant, *sockets], f"{out_dir}/Pea_Plant.fbx")
k.export([produce], f"{out_dir}/Pea.fbx")
k.preview("Pea", preview_dir, seed, [plant], produce, sockets=sockets)
