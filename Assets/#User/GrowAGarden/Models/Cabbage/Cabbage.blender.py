"""Builds the cabbage: seed, plant and head, and exports them for Unity.

Seed: a tiny round seed, very dark brown and glossy (1 unit, centred).
Plant: wide waxy blue-green outer leaves with pale veins curling round a forming head, about 0.3 m tall, 0.5 m wide.
Produce: a tight, heavy round head of smooth pale green wrapped leaves, two loose outer leaves and a cut stump, pivot at its base.
Run: blender --background --factory-startup --python Cabbage.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(41)

core = k.material("Cabbage_Heart", (0.80, 0.88, 0.58), 0.45)
wrap = k.material("Cabbage_Wrap", (0.62, 0.80, 0.46), 0.4)
outer = k.material("Cabbage_Outer", (0.30, 0.50, 0.42), 0.35)
stump = k.material("Cabbage_Stump", (0.85, 0.88, 0.70), 0.6)
seed_mat = k.material("Cabbage_Seed", (0.16, 0.09, 0.06), 0.2)


def head(prefix, radius, layers):
    parts = [k.revolve(f"{prefix}Core", k.ellipsoid(radius, radius * 0.92), 24, 16, core)]
    k.place(parts[0], (0, 0, radius * 0.92))
    for layer in range(layers):
        r = radius * (1.02 + 0.035 * layer)
        for i in range(3):
            az = i * 120 + layer * 47 + random.uniform(-15, 15)
            sh = k.shell(f"{prefix}Wrap{layer}_{i}", r, az - 75, az + 75, -70, 62 - 14 * layer + random.uniform(-8, 8),
                         wrap, flare=0.05 + 0.06 * layer, nu=12, nv=10, thickness=0.003, wave=0.015, seed=i)
            k.place(sh, (0, 0, radius * 0.92))
            parts.append(sh)
    return parts


def outer_leaf(name, length, mat, tilt, yaw, base_z):
    lf = k.leaf(name, length, length * 1.0, mat, droop=0.25, cup=0.35, ruffle=0.04, nu=10, nv=10, vein=0.5,
                shape=lambda t: math.sin(math.pi * min(1, 0.12 + t * 0.9)) ** 0.5)
    return k.place(lf, (0, 0, base_z), rot=(tilt, 0, yaw))


# ── Seed: tiny, round, glossy dark brown ───────────────────────────────────────
seed = k.normalise_seed(k.revolve("Cabbage_Seed", k.ellipsoid(0.001, 0.001), 18, 12, seed_mat))

# ── Plant: outer leaves curling round a forming head ───────────────────────────
parts = head("Plant", 0.075, 2)
for i in range(9):
    a = i / 9 * 360 + random.uniform(-12, 12)
    rad = math.radians(a)
    lf = outer_leaf(f"Outer{i}", random.uniform(0.2, 0.26), outer, random.uniform(18, 35), a - 90, 0.01)
    parts.append(k.place(lf, (math.cos(rad) * 0.05, math.sin(rad) * 0.05, 0)))
plant = k.join("Cabbage_Plant", parts)

# ── Produce: the tight head, a couple of loose leaves, a stump ─────────────────
parts = head("Head", 0.075, 3)
parts.append(k.place(k.revolve("Stump", lambda v: (0.018 * (1 - 0.15 * v), -0.015 + 0.02 * v), 12, 3, stump), (0, 0, 0)))
for i in range(2):
    parts.append(outer_leaf(f"Loose{i}", 0.13, outer, 72, i * 160 - 90, 0.01))
produce = k.join("Cabbage", parts)
k.pivot_to(produce, (0, 0, -0.015))

k.report("Cabbage", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Cabbage_Seed.fbx")
k.export([plant], f"{out_dir}/Cabbage_Plant.fbx")
k.export([produce], f"{out_dir}/Cabbage.fbx")
k.preview("Cabbage", preview_dir, seed, [plant], produce)
