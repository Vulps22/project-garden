"""Builds the sugar cane: cutting, segment, top and harvested cane, and exports them for Unity.

Seed: a short cane cutting, one yellow-green section with a bulging joint ring and a bud on the side (1 unit, centred).
Plant: built from parts Unity stacks at runtime:
  SugarCane_Segment: one 0.5 m jointed section, pivot at its base, top at +0.5 m, so segments tile end to end.
  SugarCane_Top: the long arching blade leaves that sit on the highest segment, pivot at its base.
Produce: one harvested 0.5 m piece, cut ends showing pale fibrous insides, a joint ring mid-way, pivot at its centre.
Run: blender --background --factory-startup --python SugarCane.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(113)

rind = k.material("SugarCane_Rind", (0.70, 0.72, 0.30), 0.4)
streak = k.material("SugarCane_Streak", (0.52, 0.58, 0.22), 0.45)
ring_mat = k.material("SugarCane_Node", (0.58, 0.48, 0.22), 0.5)
sheath = k.material("SugarCane_Sheath", (0.66, 0.58, 0.36), 0.8)
blade = k.material("SugarCane_Leaf", (0.30, 0.54, 0.20), 0.5)
pith = k.material("SugarCane_Pith", (0.94, 0.92, 0.80), 0.85)
bud = k.material("SugarCane_Bud", (0.50, 0.42, 0.20), 0.6)

SEG = 0.5
R = 0.024


def internode(name, z0, z1, seed):
    """A section of rind between two joints, slightly waisted, with faint vertical streaks as alternating faces."""
    length = z1 - z0
    obj = k.revolve(name, lambda v: (R * (1 - 0.06 * math.sin(math.pi * v)), z0 + length * v), 20, 8, rind,
                    lambda u, v, p: 1.0 + 0.012 * k.noise.noise(Vector((u * 6, seed, 0))))
    obj.data.materials.append(streak)
    for poly in obj.data.polygons:
        u = (math.atan2(poly.center.y, poly.center.x) / math.tau) % 1.0
        if math.sin(u * math.tau * 5 + seed) > 0.75:
            poly.material_index = 1
    return obj


def node(name, z):
    ring = k.revolve(name, lambda v: (R * (1.0 + 0.12 * math.sin(math.pi * v)), z - 0.008 + 0.016 * v), 20, 4, ring_mat)
    return ring


def cap(name, z, flip):
    disc = k.revolve(name, lambda v: (R * 0.97 * (1 - v), z + (0.0005 if not flip else -0.0005)), 20, 3, pith)
    k.displace(disc, 0.002, 0.0008, "VORONOI")
    return disc


def bud_on(name, z, angle):
    b = k.revolve(name, k.ellipsoid(0.005, 0.007), 10, 6, bud)
    a = math.radians(angle)
    return k.place(b, (math.cos(a) * R * 1.05, math.sin(a) * R * 1.05, z + 0.01), rot=(0, 15, angle))


def leaf_sheath(name, z, angle):
    """A dry papery collar wrapped part-way round the cane above a joint, tallest on the side away from the bud."""
    bm = k.bmesh.new()
    rows = []
    for j in range(3):
        row = []
        for i in range(9):
            s = i / 8
            az = math.radians(angle - 70 + 140 * s)
            h = 0.07 * math.sin(math.pi * s) ** 0.7 * j / 2
            row.append(bm.verts.new((math.cos(az) * R * 1.1, math.sin(az) * R * 1.1, z + 0.006 + h)))
        rows.append(row)
    for j in range(2):
        for i in range(8):
            bm.faces.new((rows[j][i], rows[j][i + 1], rows[j + 1][i + 1], rows[j + 1][i]))
    sh = k.mesh_object(name, bm, sheath)
    k.solidify(sh, 0.0012)
    return sh


# ── Plant: one segment that tiles, and the leafy top ───────────────────────────
seg_parts = [internode("Internode", 0.008, SEG - 0.008, 1), node("NodeBottom", 0.0), node("NodeTop", SEG)]
seg_parts.append(bud_on("Bud", 0.0, 30))
seg_parts.append(leaf_sheath("Sheath", 0.0, 210))
segment = k.join("SugarCane_Segment", seg_parts)

top_parts = [k.revolve("Spindle", lambda v: (R * 0.9 * (1 - v) ** 0.7, 0.24 * v), 12, 8, blade)]
for i in range(9):
    a = i / 9 * 360 + random.uniform(-15, 15)
    length = random.uniform(0.7, 1.0)
    lf = k.leaf(f"Blade{i}", length, 0.04, blade, droop=random.uniform(0.35, 0.6), cup=0.15, nu=4, nv=16, thickness=0.0015,
                shape=lambda t: (1 - t) ** 0.7 * min(1, t * 6 + 0.25), twist=random.uniform(-0.5, 0.5))
    top_parts.append(k.place(lf, (0, 0, random.uniform(0.0, 0.18)), rot=(random.uniform(55, 75), 0, a)))
top = k.join("SugarCane_Top", top_parts)

# ── Produce: one harvested piece, cut ends showing pith ────────────────────────
piece = [internode("CutA", -SEG / 2, -0.008, 2), internode("CutB", 0.008, SEG / 2, 3), node("CutNode", 0.0),
         cap("EndBottom", -SEG / 2, True), cap("EndTop", SEG / 2, False), bud_on("CutBud", 0.0, 120)]
produce = k.join("SugarCane", piece)

# ── Seed: a short cutting, one joint with a bud ────────────────────────────────
cutting = [internode("SeedA", -0.05, -0.008, 4), internode("SeedB", 0.008, 0.05, 5), node("SeedNode", 0.0),
           cap("SeedEndA", -0.05, True), cap("SeedEndB", 0.05, False), bud_on("SeedBud", -0.006, 0)]
seed = k.normalise_seed(k.join("SugarCane_Seed", cutting))

k.report("SugarCane", {"seed": seed, "segment": segment, "top": top, "produce": produce})
k.export([seed], f"{out_dir}/SugarCane_Seed.fbx")
k.export([segment], f"{out_dir}/SugarCane_Segment.fbx")
k.export([top], f"{out_dir}/SugarCane_Top.fbx")
k.export([produce], f"{out_dir}/SugarCane.fbx")

def copy_of(obj, z, yaw):
    c = obj.copy()
    c.data = obj.data.copy()
    k.scene.collection.objects.link(c)
    return k.place(c, (0, 0, z), rot=(0, 0, yaw))


stack = k.join("Preview_Stack", [*(copy_of(segment, SEG * i, i * 137) for i in range(5)), copy_of(top, SEG * 5, 0)])
k.preview("SugarCane", preview_dir, seed, [stack], produce)
