"""Builds the watermelon: seed, vine and melon, and exports them for Unity.

Seed: a flat, glossy black teardrop with a pale rim (1 unit, centred).
Plant: a vine spreading over the ground with deeply lobed leaves, curly tendrils and a small yellow flower, about 1 m
across. One ProduceSocket_0 on the ground where the melon grows (a SingleHarvestPlant, like the pumpkin).
Produce: a big oval melon, dark green with jagged light stripes, a pale ground spot and a curly stem stub, pivot at its base.
Run: blender --background --factory-startup --python Watermelon.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(53)

dark = k.material("Watermelon_Rind", (0.08, 0.26, 0.10), 0.35)
light = k.material("Watermelon_Stripe", (0.40, 0.62, 0.30), 0.35)
spot = k.material("Watermelon_Spot", (0.86, 0.80, 0.42), 0.6)
vine = k.material("Watermelon_Vine", (0.28, 0.46, 0.18), 0.6)
foliage = k.material("Watermelon_Leaf", (0.20, 0.40, 0.16), 0.65)
petal = k.material("Watermelon_Flower", (0.98, 0.84, 0.18), 0.5)
black = k.material("Watermelon_Seed", (0.03, 0.03, 0.03), 0.15)
rim = k.material("Watermelon_SeedRim", (0.62, 0.52, 0.36), 0.5)

lobed = lambda t, s: -0.45 * abs(math.sin(t * 2.5 * math.pi)) ** 0.6 * abs(s)


def stripe_mask(u, v, p, seed):
    """True where the light stripe sits: 12 jagged bands running pole to pole."""
    j = 0.045 * k.noise.noise(p * 14 + Vector((seed, 0, 0)))
    return math.cos((u + j) * math.tau * 12) > 0.15


def melon(name, rx, rz, seed):
    """The rind is split into dark and light faces by a stripe mask, so the bands are geometry, not a texture."""
    obj = k.revolve(name, k.ellipsoid(rx, rz), 72, 28, dark, k.lumpy(rx, 0.03, (seed, 0, 0)))
    obj.data.materials.append(light)
    obj.data.materials.append(spot)
    me = obj.data
    for poly in me.polygons:
        c = poly.center
        u = (math.atan2(c.y, c.x) / math.tau) % 1.0
        if c.x < -rx * 0.55 and abs(c.z) < rz * 0.5:
            poly.material_index = 2
        elif stripe_mask(u, 0, c, seed):
            poly.material_index = 1
    return obj


def tendril(name, at, turns=3, radius=0.012, length=0.06):
    pts = [tuple(at + Vector((math.cos(t * turns * math.tau) * radius * (1 - t * 0.5), math.sin(t * turns * math.tau) * radius * (1 - t * 0.5), t * length)))
           for t in (i / 30 for i in range(31))]
    return k.tube(name, pts, 0.0012, vine, 4)


# ── Seed: a flat glossy black teardrop on a pale rim ───────────────────────────
drop = lambda v: (0.0035 * math.sin(math.pi * v) ** 0.9 * (1 - 0.45 * v), 0.010 * v)
body = k.revolve("SeedBody", drop, 24, 14, black)
k.place(body, scale=(1.0, 0.35, 1.0))
edge = k.revolve("SeedRim", lambda v: (drop(v)[0] * 1.08, drop(v)[1] * 1.03 - 0.0002), 24, 14, rim)
k.place(edge, scale=(1.0, 0.22, 1.0))
seed = k.normalise_seed(k.join("Watermelon_Seed", [body, edge]))

# ── Plant: a vine over the ground ──────────────────────────────────────────────
parts = []
melon_at = Vector((0.34, 0.05, 0.0))
runs = [((0, 0, 0.01), (0.15, -0.1, 0.03), (0.42, 0.02, 0.015)),
        ((0, 0, 0.01), (-0.2, 0.12, 0.03), (-0.45, 0.25, 0.015)),
        ((0, 0, 0.01), (-0.05, -0.25, 0.03), (-0.15, -0.48, 0.015)),
        ((0, 0, 0.01), (0.1, 0.25, 0.03), (0.25, 0.45, 0.015))]
for r, (a, b, c) in enumerate(runs):
    pts = k.bezier_points(a, b, c, 14)
    parts.append(k.tube(f"Vine{r}", pts, 0.006, vine, 6, [1.2 - 0.6 * i / 14 for i in range(15)]))
    for j in range(2, 15, 3):
        p = Vector(pts[j])
        nxt = Vector(pts[min(j + 1, 14)]) - p
        heading = math.degrees(math.atan2(nxt.y, nxt.x))
        side = 1 if j % 2 else -1
        stalk_end = p + Vector((0, 0, random.uniform(0.04, 0.07)))
        parts.append(k.tube(f"Petiole{r}_{j}", k.bezier_points(p, p + Vector((0, 0, 0.03)), stalk_end, 4), 0.0025, vine, 5))
        lf = k.leaf(f"Leaf{r}_{j}", random.uniform(0.11, 0.15), 0.11, foliage, edge=lobed, droop=0.15, cup=0.15, nu=8, nv=12, ruffle=0.05)
        parts.append(k.place(lf, stalk_end, rot=(random.uniform(10, 25), random.uniform(-15, 15), heading + side * 70 - 90)))
        if j % 4 == 1:
            parts.append(tendril(f"Tendril{r}_{j}", p + Vector((0, 0.01 * side, 0))))
flower_at = Vector((-0.2, 0.12, 0.05))
for i in range(5):
    parts.append(k.place(k.leaf(f"Petal{i}", 0.022, 0.02, petal, droop=-0.2, cup=0.2, nu=4, nv=4, thickness=0.001), flower_at, rot=(20, 0, i * 72)))
plant = k.join("Watermelon_Plant", parts)
sock = k.socket(0, melon_at)

# ── Produce: the melon, ground spot down, pivot at its base ────────────────────
m = melon("Melon", 0.12, 0.17, 2)
k.place(m, rot=(0, -90, 0))
stem = k.tube("Stub", k.bezier_points((0.165, 0, 0.0), (0.19, 0.0, 0.01), (0.2, 0.01, 0.025), 6), 0.005, vine, 6)
curl = tendril("StubCurl", Vector((0.2, 0.01, 0.022)), 2, 0.008, 0.03)
produce = k.join("Watermelon", [m, stem, curl])
k.pivot_to(produce, (0, 0, -0.12))

k.report("Watermelon", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/Watermelon_Seed.fbx")
k.export([plant, sock], f"{out_dir}/Watermelon_Plant.fbx")
k.export([produce], f"{out_dir}/Watermelon.fbx")
k.preview("Watermelon", preview_dir, seed, [plant], produce)
