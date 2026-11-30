"""Builds the beetroot: seed cluster, plant and root, and exports them for Unity.

Seed: a corky, wrinkled, knobbly light brown cluster (1 unit, centred).
Plant: a rosette of glossy dark green leaves with red veins on magenta stems, the top of the root showing, about 0.35 m.
Produce: a deep purple-red globe with a long thin tap root and short cut red stems on top, pivot on the soil.
Run: blender --background --factory-startup --python Beetroot.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(13)

flesh = k.material("Beetroot_Skin", (0.36, 0.04, 0.12), 0.65)
cork = k.material("Beetroot_Seed", (0.58, 0.44, 0.28), 0.95)
stalk = k.material("Beetroot_Stem", (0.62, 0.08, 0.30), 0.5)
blade = k.material("Beetroot_Leaf", (0.12, 0.30, 0.12), 0.35)
vein = k.material("Beetroot_Vein", (0.55, 0.06, 0.18), 0.5)


def globe(name, radius, tail, seed):
    def profile(v):
        if v < 0.45:
            s = v / 0.45
            return radius * 0.08 + radius * 0.6 * s ** 1.6, -tail * (1 - s)
        s = (v - 0.45) / 0.55
        return radius * (0.68 + 0.32 * math.sin(math.pi * (0.15 + 0.85 * s)) ** 0.6) * (1 - s ** 6 * 0.75), radius * 1.6 * s
    return k.revolve(name, profile, 28, 30, flesh, k.lumpy(radius * 0.8, 0.05, (seed, 0, 0)))


def stems(count, length, spread):
    out = []
    for i in range(count):
        a = i / count * math.tau + random.uniform(-0.3, 0.3)
        d = Vector((math.cos(a), math.sin(a), 0))
        out.append(k.tube(f"Stub{i}", k.bezier_points((0, 0, 0), d * spread * 0.3 + Vector((0, 0, length * 0.6)), d * spread + Vector((0, 0, length)), 4), 0.004, stalk, 6))
    return out


# ── Seed: a corky wrinkled cluster ─────────────────────────────────────────────
knobs = []
for i in range(7):
    d = Vector((random.uniform(-1, 1), random.uniform(-1, 1), random.uniform(-1, 1))).normalized() * (0 if i == 0 else 0.006)
    kb = k.revolve(f"Knob{i}", lambda v: (0.0055 * math.sin(math.pi * v), 0.011 * (v - 0.5)), 12, 8, cork, k.lumpy(0.003, 0.25, (i, 0, 0)))
    k.place(kb, d, rot=(random.uniform(0, 180), random.uniform(0, 180), 0))
    knobs.append(kb)
seed = k.normalise_seed(k.join("Beetroot_Seed", knobs))
k.displace(seed, 0.05, 0.03, "VORONOI")

# ── Plant: a rosette of red-veined leaves on magenta stems ─────────────────────
parts = []
crown = globe("Crown", 0.04, 0.0, 1)
k.place(crown, (0, 0, -0.05))
parts.append(crown)
for i in range(9):
    a = i / 9 * 360 + random.uniform(-15, 15)
    tilt = random.uniform(10, 30)
    length = random.uniform(0.13, 0.19)
    stem_len = random.uniform(0.12, 0.18)
    rad = math.radians(a)
    d = Vector((math.cos(rad), math.sin(rad), 0))
    top = d * stem_len * math.sin(math.radians(tilt)) + Vector((0, 0, 0.01 + stem_len * math.cos(math.radians(tilt))))
    parts.append(k.tube(f"Stalk{i}", k.bezier_points(d * 0.01, d * 0.01 + Vector((0, 0, stem_len * 0.6)), top, 6), 0.0045, stalk, 6, [1.3, 1.2, 1.1, 1.0, 0.95, 0.9, 0.85]))
    lf = k.leaf(f"Leaf{i}", length, length * 0.6, blade, droop=0.12, cup=0.15, ruffle=0.12, nu=8, nv=10, vein=0.4,
                shape=lambda t: math.sin(math.pi * min(1, t * 1.02)) ** 0.7)
    mid = k.tube(f"Midrib{i}", [(0, 0.0, 0.002), (0, length * 0.5, -0.12 * length * 0.25 + 0.002), (0, length * 0.95, -0.12 * length * 0.9 + 0.002)], 0.0016, vein, 4)
    leaf_obj = k.join(f"LeafV{i}", [lf, mid])
    k.place(leaf_obj, top, rot=(tilt + 40, 0, a - 90))
    parts.append(leaf_obj)
plant = k.join("Beetroot_Plant", parts)

# ── Produce: the globe with its tap root, the top showing ──────────────────────
root = globe("Beetroot", 0.042, 0.04, 3)
tail = k.tube("Tail", k.bezier_points((0, 0, -0.038), (0.004, 0, -0.07), (0.01, 0.004, -0.10), 6), 0.0022, flesh, 5,
              [1.0, 0.9, 0.8, 0.65, 0.5, 0.35, 0.15])
produce = k.join("Beetroot", [root, tail, *[k.place(s, (0, 0, 0.064)) for s in stems(6, 0.035, 0.02)]])
k.pivot_to(produce, (0, 0, 0.035))

k.report("Beetroot", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Beetroot_Seed.fbx")
k.export([plant], f"{out_dir}/Beetroot_Plant.fbx")
k.export([produce], f"{out_dir}/Beetroot.fbx")
k.preview("Beetroot", preview_dir, seed, [plant], produce)
