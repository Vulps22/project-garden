"""Builds the radish: seed, plant and root, and exports them for Unity.

Seed: a small, smooth, round reddish-brown seed (1 unit, centred).
Plant: a low, tight rosette of small rough green leaves, the red shoulder just poking out, about 0.15 m.
Produce: a small round bulb, scarlet on top fading to white at the tip, a thin white tail and a short leaf tuft, pivot on the soil.
Run: blender --background --factory-startup --python Radish.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(21)

red = k.material("Radish_Red", (0.80, 0.06, 0.12), 0.35)
white = k.material("Radish_White", (0.95, 0.93, 0.90), 0.45)
seed_mat = k.material("Radish_Seed", (0.45, 0.20, 0.12), 0.5)
blade = k.material("Radish_Leaf", (0.22, 0.48, 0.18), 0.75)
stalk = k.material("Radish_Stem", (0.55, 0.70, 0.40), 0.6)


def radish_root(name, radius):
    """Two-tone: the top is red, the bottom white, split as two meshes with a soft overlap."""
    def profile(v):
        return radius * math.sin(math.pi * (0.04 + 0.96 * v)) ** 0.65 * (0.55 + 0.45 * v ** 0.4), radius * 2.0 * v

    top = k.revolve(name + "_Top", lambda v: profile(0.35 + 0.65 * v), 24, 16, red)
    bottom = k.revolve(name + "_Bottom", lambda v: (profile(0.4 * v)[0] * 0.995, profile(0.4 * v)[1]), 24, 10, white)
    tail = k.tube(name + "_Tail", k.bezier_points((0, 0, 0.002), (0.002, 0, -radius * 1.3), (0.006, 0.002, -radius * 2.6), 6), radius * 0.06, white, 5,
                  [1.2, 1.0, 0.85, 0.7, 0.5, 0.35, 0.15])
    return [top, bottom, tail]


def leaf_ring(count, length, height, prefix):
    out = []
    for i in range(count):
        a = i / count * 360 + random.uniform(-12, 12)
        rad = math.radians(a)
        d = Vector((math.cos(rad), math.sin(rad), 0))
        top = d * length * 0.25 + Vector((0, 0, height))
        out.append(k.tube(f"{prefix}Stalk{i}", k.bezier_points((0, 0, 0), Vector((0, 0, height * 0.6)) + d * 0.005, top, 5), 0.0022, stalk, 5))
        lf = k.leaf(f"{prefix}Leaf{i}", length, length * 0.5, blade, droop=0.35, cup=0.2, ruffle=0.15, nu=6, nv=8,
                    edge=k.serrated(5, 0.12), shape=lambda t: (t ** 0.5) * math.sin(math.pi * min(1, t * 1.02)) ** 0.5)
        k.place(lf, top, rot=(random.uniform(15, 35), 0, a - 90))
        out.append(lf)
    return out


# ── Seed: small, round, smooth ─────────────────────────────────────────────────
seed = k.revolve("Radish_Seed", k.ellipsoid(0.0016, 0.0015), 20, 12, seed_mat, k.lumpy(0.001, 0.06))
k.place(seed, scale=(1.0, 0.92, 1.0))
seed = k.normalise_seed(seed)

# ── Plant: a low rosette, red shoulder poking out ──────────────────────────────
shoulder = radish_root("Shoulder", 0.018)
for s in shoulder:
    k.place(s, (0, 0, -0.026))
plant = k.join("Radish_Plant", [*shoulder, *leaf_ring(7, 0.08, 0.05, "")])

# ── Produce: the radish, top showing, a short tuft of leaf stalks ──────────────
body = radish_root("Radish", 0.019)
tuft = []
for i in range(5):
    a = i / 5 * math.tau
    d = Vector((math.cos(a), math.sin(a), 0))
    tuft.append(k.tube(f"Tuft{i}", k.bezier_points((0, 0, 0.036), d * 0.003 + Vector((0, 0, 0.05)), d * 0.008 + Vector((0, 0, 0.065)), 4), 0.0018, stalk, 5))
produce = k.join("Radish", [*body, *tuft])
k.pivot_to(produce, (0, 0, 0.022))

k.report("Radish", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Radish_Seed.fbx")
k.export([plant], f"{out_dir}/Radish_Plant.fbx")
k.export([produce], f"{out_dir}/Radish.fbx")
k.preview("Radish", preview_dir, seed, [plant], produce)
