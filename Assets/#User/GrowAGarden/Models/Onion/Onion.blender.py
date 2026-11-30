"""Builds the onion: onion set, plant and bulb, and exports them for Unity.

Seed: an onion set, a thumbnail-sized golden bulb with papery skin, a pointed dry tip and a root nub (1 unit, centred).
Plant: five or six upright hollow blue-green spears, floppy at the tips, the bulb's shoulder showing, about 0.4 m.
Produce: a round golden-brown papery bulb, a dried neck on top and a scraggly tuft of pale roots, pivot on the soil.
Run: blender --background --factory-startup --python Onion.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(5)

skin = k.material("Onion_Skin", (0.78, 0.50, 0.20), 0.55)
dry = k.material("Onion_Dry", (0.62, 0.48, 0.30), 0.9)
root_mat = k.material("Onion_Root", (0.88, 0.84, 0.70), 0.8)
spear_mat = k.material("Onion_Spear", (0.30, 0.50, 0.36), 0.5)


def bulb(name, radius, neck, mat, ribs=14, seed=0):
    def profile(v):
        if v < 0.78:
            a = math.pi * (v / 0.78) * 0.82
            r = radius * math.sin(a)
            return max(r, neck if a > math.pi / 2 else 0.0), radius * 0.92 * (1 - math.cos(a))
        s = (v - 0.78) / 0.22
        r0 = max(radius * math.sin(math.pi * 0.82), neck)
        return r0 + (neck * 0.5 - r0) * s ** 0.6, radius * 0.92 * (1 - math.cos(math.pi * 0.82)) + radius * 0.45 * s

    ribbed = lambda u, v, p: 1.0 + 0.025 * math.cos(u * math.tau * ribs) + 0.04 * k.noise.noise(p * 30 + Vector((seed, 0, 0)))
    return k.revolve(name, profile, 32, 28, mat, ribbed)


def roots(name, radius, count, length, mat):
    out = []
    for i in range(count):
        a = random.uniform(0, math.tau)
        d = Vector((math.cos(a), math.sin(a), 0))
        start = d * radius * random.uniform(0, 0.6)
        end = start + d * length * random.uniform(0.2, 0.7) + Vector((0, 0, -length * random.uniform(0.5, 1.0)))
        mid = (start + end) * 0.5 + Vector((random.uniform(-1, 1), random.uniform(-1, 1), 0)) * length * 0.25
        out.append(k.tube(f"{name}{i}", k.bezier_points(start, mid, end, 6), length * 0.035, mat, 4))
    return out


# ── Seed: an onion set ─────────────────────────────────────────────────────────
s_bulb = bulb("Onion_Set", 0.012, 0.0025, skin, 10, 2)
s_tip = k.tube("SetTip", k.bezier_points((0, 0, 0.026), (0.001, 0, 0.032), (0.003, 0.001, 0.036), 4), 0.0012, dry, 4)
s_nub = k.revolve("SetNub", lambda v: (0.004 * math.sin(math.pi * v), -0.002 * v), 10, 4, root_mat)
seed = k.normalise_seed(k.join("Onion_Seed", [s_bulb, s_tip, s_nub, *roots("SetRoot", 0.004, 5, 0.006, root_mat)]))

# ── Plant: upright hollow spears over the bulb's shoulder ─────────────────────
parts = []
shoulder = bulb("Shoulder", 0.035, 0.012, skin, 14, 4)
k.place(shoulder, (0, 0, -0.05))
parts.append(shoulder)
for i in range(6):
    a = i / 6 * math.tau + random.uniform(-0.3, 0.3)
    d = Vector((math.cos(a), math.sin(a), 0))
    h = random.uniform(0.30, 0.42)
    flop = random.uniform(0.03, 0.12)
    pts = k.bezier_points(d * 0.004 + Vector((0, 0, 0.02)), d * 0.02 + Vector((0, 0, h * 0.7)), d * (0.04 + flop) + Vector((0, 0, h - flop * 0.6)), 10)
    parts.append(k.tube(f"Spear{i}", pts, 0.0055, spear_mat, 8, [1.2, 1.15, 1.1, 1.05, 1.0, 0.95, 0.9, 0.8, 0.65, 0.45, 0.15]))
plant = k.join("Onion_Plant", parts)

# ── Produce: a bulb sitting on the soil, half buried ───────────────────────────
b = bulb("Onion", 0.042, 0.010, skin, 16, 9)
neck = k.tube("Neck", k.bezier_points((0, 0, 0.095), (0.004, 0, 0.115), (0.016, 0.004, 0.13), 6), 0.0045, dry, 6,
              [1.0, 0.95, 0.9, 0.8, 0.7, 0.55, 0.35])
produce = k.join("Onion", [b, neck, *roots("Root", 0.025, 14, 0.035, root_mat)])
k.pivot_to(produce, (0, 0, 0.04))

k.report("Onion", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Onion_Seed.fbx")
k.export([plant], f"{out_dir}/Onion_Plant.fbx")
k.export([produce], f"{out_dir}/Onion.fbx")
k.preview("Onion", preview_dir, seed, [plant], produce)
