"""Builds the rain cloud tree: seed, tree and cloud, as Unity mesh assets (see CropKit).

Seed: a raindrop, pale sky blue and glossy, with a white wisp swirled round it (1 unit, centred).
Plant: about 1.6 m. A smooth silver-grey trunk twisting up into 5 thin branches, each curling up into a little cup
where a cloud sits (ProduceSocket_0..4), and a few small round blue-grey leaves (a MultiHarvestPlant: 5 clouds, twice).
Produce: a round puffy white cloud of clumped blobs with a flat grey underside (its second material, which RainCloud
darkens while it rains), about 0.25 m across, pivot at the bottom centre so it sits in its cup.
Run: blender --background --factory-startup --python RainCloud.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import bpy
import bmesh
import cropkit as k
from mathutils import Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(131)

puff = k.material("RainCloud_Puff", (0.97, 0.97, 0.99), 0.9)
under = k.material("RainCloud_Underside", (0.72, 0.74, 0.8), 0.9)
bark = k.material("RainCloud_Bark", (0.68, 0.7, 0.74), 0.35)
leaf_mat = k.material("RainCloud_Leaf", (0.42, 0.52, 0.62), 0.5)
drop = k.material("RainCloud_Drop", (0.62, 0.8, 0.95), 0.08)
wisp = k.material("RainCloud_Wisp", (0.98, 0.98, 1.0), 0.6)


def cloud(name, width):
    """Metaball puffs on a flattened base, remeshed; faces on the flat bottom take the underside material."""
    mb = bpy.data.metaballs.new(name + "Balls")
    mb.resolution = width * 0.06
    mb.threshold = 0.6
    r = width * 0.5
    blobs = [(0, 0, 0.45, 0.75)]
    for i in range(6):
        a = i / 6 * math.tau + random.uniform(-0.25, 0.25)
        d = random.uniform(0.4, 0.5)
        blobs.append((math.cos(a) * d, math.sin(a) * d, random.uniform(0.35, 0.5), random.uniform(0.45, 0.55)))
    for i in range(3):
        a = i / 3 * math.tau + random.uniform(-0.4, 0.4)
        blobs.append((math.cos(a) * 0.2, math.sin(a) * 0.2, random.uniform(0.75, 0.9), random.uniform(0.42, 0.5)))
    for x, y, z, s in blobs:
        e = mb.elements.new()
        e.co = (x * r, y * r, z * r)
        e.radius = s * r
    obj = bpy.data.objects.new(name, mb)
    k.scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.update()
    bpy.ops.object.convert(target="MESH")
    obj = bpy.context.active_object
    obj.name = name
    rm = obj.modifiers.new("Remesh", "REMESH")
    rm.mode = "VOXEL"
    rm.voxel_size = width * 0.03
    k.apply_modifiers(obj)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    floor = min(v.co.z for v in bm.verts) + width * 0.06
    for v in bm.verts:
        if v.co.z < floor:
            v.co.z = floor
    bm.to_mesh(obj.data)
    bm.free()
    k.pivot_to(obj, (0, 0, floor))
    obj.data.materials.clear()
    obj.data.materials.append(puff)
    obj.data.materials.append(under)
    for p in obj.data.polygons:
        p.material_index = 1 if p.normal.z < -0.6 and p.center.z < width * 0.02 else 0
        p.use_smooth = True
    return obj


# ── Produce: one cloud ─────────────────────────────────────────────────────────
produce = cloud("RainCloud", 0.25)

# ── Seed: a raindrop with a white wisp round it ────────────────────────────────
def drop_radius(z):
    if z < 0.5:
        return 0.5 * math.sqrt(max(0.0, 1 - ((z - 0.5) / 0.5) ** 2))
    s = (z - 0.5) / 0.9
    return 0.5 * (1 - s) ** 1.6


body = k.revolve("Drop", lambda v: (drop_radius(1.4 * v), 1.4 * v), 28, 24, drop)
swirl = []
for i in range(61):
    t = i / 60
    z = 0.12 + 0.75 * t
    rr = drop_radius(z) + 0.012
    a = t * 2.3 * math.tau
    swirl.append((math.cos(a) * rr, math.sin(a) * rr, z))
seed = k.normalise_seed(k.join("RainCloud_Seed", [body, k.tube("Wisp", swirl, 0.025, wisp, 6, [0.3 + 0.7 * math.sin(math.pi * i / 60) for i in range(61)])]))

# ── Plant: a twisting silver trunk into five cupped branches ───────────────────
parts = []
trunk = []
for i in range(21):
    t = i / 20
    trunk.append((0.03 * math.sin(t * 5), 0.03 * math.cos(t * 4), t * 0.95))
parts.append(k.tube("Trunk", trunk, 0.03, bark, 10, [1.5 - 0.7 * i / 20 for i in range(21)]))
for i in range(6):
    a = i / 6 * math.tau
    parts.append(k.tube(f"Root{i}", k.bezier_points((0, 0, 0.08), (math.cos(a) * 0.08, math.sin(a) * 0.08, 0.02), (math.cos(a) * 0.16, math.sin(a) * 0.16, -0.01), 5), 0.018, bark, 6, [1.2, 1.0, 0.8, 0.6, 0.4, 0.2]))
sockets = []
top = Vector(trunk[-1])
for i in range(5):
    a = i / 5 * math.tau + 0.4
    out = Vector((math.cos(a), math.sin(a), 0))
    start = Vector(trunk[14 + i])
    end = start + out * random.uniform(0.32, 0.42) + Vector((0, 0, random.uniform(0.38, 0.55)))
    mid = start + out * 0.3 + Vector((0, 0, 0.05))
    pts = k.bezier_points(start, mid, end, 12)
    parts.append(k.tube(f"Branch{i}", pts, 0.018, bark, 8, [1.0 - 0.45 * j / 12 for j in range(13)]))
    cup = k.revolve(f"Cup{i}", lambda v: (0.012 + 0.055 * v ** 0.7, 0.03 * v), 14, 4, bark)
    k.solidify(cup, 0.006)
    parts.append(k.place(cup, end))
    sockets.append(k.socket(i, end + Vector((0, 0, 0.012))))
    for j in (4, 7, 10):
        p = Vector(pts[j])
        for s in (-1, 1):
            lf = k.leaf(f"Leaf{i}_{j}_{s}", 0.07, 0.06, leaf_mat, droop=0.1, cup=0.25, nu=5, nv=6,
                        shape=lambda t: math.sin(math.pi * min(1, t)) ** 0.5)
            parts.append(k.place(lf, p, rot=(random.uniform(10, 40), 0, math.degrees(a) - 90 + s * 75)))
plant = k.join("RainCloud_Plant", parts)

k.report("RainCloud", {"seed": seed, "plant": plant, "produce": produce})
k.export([seed], f"{out_dir}/RainCloud_Seed.fbx")
k.export([plant, *sockets], f"{out_dir}/RainCloud_Plant.fbx")
k.export([produce], f"{out_dir}/RainCloud.fbx")
k.preview("RainCloud", preview_dir, seed, [plant], produce, sockets=sockets)
