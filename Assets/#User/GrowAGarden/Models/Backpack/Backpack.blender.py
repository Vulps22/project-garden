"""Builds the backpack item and exports it for Unity (docs/items.md → Item points).

A school rucksack about 0.42 m tall: a soft rounded body with a domed top, a rounded front pocket, a zip running up
the sides and over the top of the main compartment and across the pocket, pull tabs, a carry loop and two padded
shoulder straps behind. The front faces -Y. Pivot at its centre.
Run: blender --background --factory-startup --python Backpack.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(7)

fabric = k.material("Backpack_Fabric", (0.12, 0.24, 0.52), 0.85)
pocket_fabric = k.material("Backpack_Pocket", (0.16, 0.36, 0.66), 0.85)
strap = k.material("Backpack_Strap", (0.06, 0.07, 0.10), 0.7)
zip_mat = k.material("Backpack_Zip", (0.04, 0.04, 0.05), 0.5)
pull = k.material("Backpack_Pull", (0.75, 0.76, 0.78), 0.3)

H = 0.42


def bulk(v):
    """How full the bag is at height v (0 bottom, 1 top): a flattish bottom, a rounded dome on top."""
    if v < 0.38:
        t = (0.38 - v) / 0.38
        return max(0.0, 1 - t ** 7) ** (1 / 7)
    t = (v - 0.38) / 0.62
    return max(0.0, 1 - t ** 2.4) ** (1 / 2.4)


def fill(v):
    """How much fuller than its frame the bag is at height v: packed, it bulges most just below the middle."""
    return math.sin(math.pi * min(1.0, v * 1.15)) ** 1.5


def section(a, hw, hd, back=0.8):
    """A rounded-rectangle cross-section at angle a: hw wide, hd deep each side, the back side flatter."""
    c, s = math.cos(a), math.sin(a)
    x = hw * math.copysign(abs(c) ** (2 / 3.2), c)
    y = hd * math.copysign(abs(s) ** (2 / 3.2), s)
    return x, y * (back if y > 0 else 1.0)


def blob(name, hw, hd, height, mat, centre):
    def at(u, v):
        x, y = section(u * math.tau, hw, hd)
        b = bulk(v)
        f = fill(v)
        return Vector((centre[0] + x * b * (1 + 0.07 * f), centre[1] + y * b * (1 + (0.35 if y < 0 else 0.15) * f), centre[2] + height * v - height / 2))
    return k.surface(name, at, 40, 32, mat)


def on_seam(hw, hd, height, centre, angle, v, side, push=1.03):
    """A point on a blob's zip line: where the front panel meets the side, at height v."""
    x, y = section(-angle, hw, hd)
    b = bulk(v) * push
    f = fill(v)
    return Vector((centre[0] + side * x * b * (1 + 0.07 * f), centre[1] + y * b * (1 + 0.35 * f), centre[2] + height * v - height / 2))


def seam(name, hw, hd, height, centre, angle, v0, radius, mat):
    """A zip running round the edge of a blob's front panel: up one side, over the top, down the other."""
    vs = [v0 + (1 - v0) * i / 30 for i in range(31)]
    pts = [on_seam(hw, hd, height, centre, angle, v, 1) for v in vs]
    pts += [on_seam(hw, hd, height, centre, angle, v, -1) for v in reversed(vs[:-1])]
    return k.tube(name, pts, radius, mat, 6)


def puller(name, at, tilt):
    bpy.ops.mesh.primitive_cube_add(size=1)
    tab = bpy.context.active_object
    tab.name = name
    tab.data.materials.append(pull)
    k.place(tab, at + Vector((0, -0.006, -0.012)), rot=(tilt, 0, 0), scale=(0.011, 0.004, 0.026))
    return tab


body = blob("Body", 0.15, 0.11, H, fabric, (0, 0, 0))
pocket = blob("Pocket", 0.11, 0.06, 0.18, pocket_fabric, (0, -0.105, -0.1))
parts = [body, pocket,
         seam("Zip", 0.15, 0.11, H, (0, 0, 0), math.radians(22), 0.22, 0.0045, zip_mat),
         seam("PocketZip", 0.11, 0.06, 0.18, (0, -0.105, -0.1), math.radians(22), 0.5, 0.0035, zip_mat)]
for side in (-1, 1):
    parts.append(puller(f"Pull{side}", on_seam(0.15, 0.11, H, (0, 0, 0), math.radians(22), 0.82, side), 25))
    parts.append(puller(f"PocketPull{side}", on_seam(0.11, 0.06, 0.18, (0, -0.105, -0.1), math.radians(22), 0.8, side), 10))

for i, x in enumerate((-0.075, 0.075)):
    path = k.bezier_points((0, -0.01, 0.12), (0, 0.07, -0.02), (0, 0.0, -0.17), 12)
    s = k.tube(f"Shoulder{i}", path, 0.02, strap, 10)
    k.place(s, (x, 0.085, 0), scale=(1.6, 0.45, 1.0))
    parts.append(s)
parts.append(k.tube("Loop", k.bezier_points((-0.035, 0.02, H / 2 - 0.01), (0, 0.022, H / 2 + 0.05), (0.035, 0.02, H / 2 - 0.01), 12), 0.006, strap, 8))

backpack = k.join("Backpack", parts)
k.report("Backpack", {"produce": backpack})
k.export([backpack], f"{out_dir}/Backpack.fbx")
k.icon(backpack, os.path.join(preview_dir, "Backpack.png"), 512)
k.place(backpack, rot=(0, 0, 180))
k.icon(backpack, os.path.join(preview_dir, "Backpack_Back.png"), 512)
