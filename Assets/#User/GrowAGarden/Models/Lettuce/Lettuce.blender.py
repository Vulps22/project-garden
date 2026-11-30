"""Builds the lettuce: seed, plant and head, and exports them for Unity.

Seed: a slim pointed cream-grey seed with fine ridges along its length (1 unit, centred).
Plant: a loose rosette of frilly, ruffle-edged leaves, pale in the middle and darker at the edges, opening wide, about 0.2 m.
Produce: a full head, a soft cluster of crinkly frilled leaves round a pale heart on a short white stalk, pivot at its base.
Run: blender --background --factory-startup --python Lettuce.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(31)

heart = k.material("Lettuce_Heart", (0.74, 0.86, 0.42), 0.6)
mid = k.material("Lettuce_Leaf", (0.42, 0.68, 0.24), 0.6)
outer = k.material("Lettuce_Outer", (0.24, 0.50, 0.16), 0.6)
stalk = k.material("Lettuce_Stalk", (0.92, 0.94, 0.82), 0.6)
seed_mat = k.material("Lettuce_Seed", (0.78, 0.74, 0.62), 0.8)

frilly = lambda t: (t ** 0.35) * (1.0 - 0.25 * t) * math.sin(math.pi * (0.1 + 0.9 * min(1, t))) ** 0.3


def rosette(prefix, rings, open_from, open_to, scale, ruffle):
    out = []
    for r, (count, mat) in enumerate(rings):
        f = r / max(1, len(rings) - 1)
        for i in range(count):
            a = i / count * 360 + r * 23 + random.uniform(-10, 10)
            length = scale * (0.55 + 0.45 * f) * random.uniform(0.9, 1.1)
            lf = k.leaf(f"{prefix}{r}_{i}", length, length * 0.95, mat, shape=frilly, droop=0.05 + 0.2 * f,
                        cup=0.5 - 0.3 * f, ruffle=ruffle, nu=10, nv=10, thickness=0.0025)
            rad = math.radians(a)
            k.place(lf, (math.cos(rad) * 0.006 * r, math.sin(rad) * 0.006 * r, 0.004 * (len(rings) - r)),
                    rot=(open_from + (open_to - open_from) * f, 0, a - 90))
            out.append(lf)
    return out


# ── Seed: slim, pointed, ridged ────────────────────────────────────────────────
seed = k.revolve("Lettuce_Seed", lambda v: (0.0007 * math.sin(math.pi * v) ** 0.8 * (1 - 0.5 * v), 0.004 * v), 16, 14, seed_mat,
                 lambda u, v, p: 1.0 + 0.12 * math.cos(u * math.tau * 8))
k.place(seed, scale=(1.0, 0.75, 1.0))
seed = k.normalise_seed(seed)

# ── Plant: a loose open rosette ────────────────────────────────────────────────
plant = k.join("Lettuce_Plant", rosette("Leaf", [(3, heart), (5, mid), (7, outer)], 80, 40, 0.14, 0.35))

# ── Produce: a full frilly head on a short white stalk ─────────────────────────
base = k.revolve("Stalk", lambda v: (0.014 * (1 - 0.3 * v), -0.012 + 0.016 * v), 12, 4, stalk)
heart_ball = k.place(k.revolve("HeartBall", k.ellipsoid(0.045, 0.05), 16, 10, heart), (0, 0, 0.05))
shells = []
for layer, (mat, count) in enumerate([(heart, 3), (heart, 4), (mid, 5), (outer, 6)]):
    for i in range(count):
        az = i / count * 360 + layer * 31 + random.uniform(-10, 10)
        sh = k.shell(f"Frill{layer}_{i}", 0.05 + 0.007 * layer, az - 70, az + 70, -60, 50 + 12 * (3 - layer) - 8 * layer + random.uniform(-6, 6),
                     mat, flare=0.25 + 0.12 * layer, nu=20, nv=8, thickness=0.0025, wave=0.09, seed=layer * 7 + i,
                     round_top=40, wave_freq=34)
        shells.append(k.place(sh, (0, 0, 0.05)))
produce = k.join("Lettuce", [base, heart_ball, *shells])
k.pivot_to(produce, (0, 0, -0.012))

k.report("Lettuce", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Lettuce_Seed.fbx")
k.export([plant], f"{out_dir}/Lettuce_Plant.fbx")
k.export([produce], f"{out_dir}/Lettuce.fbx")
k.preview("Lettuce", preview_dir, seed, [plant], produce)
