"""Builds the crowbar item and exports it for Unity (docs/items.md → The warehouse).

A steel crowbar about 0.6 m long, painted red with a bare steel end: a hexagonal bar with a hook bent round at one
end ending in a split claw, and a flattened chisel at the other. Pivot at its centre.
Run: blender --background --factory-startup --python Crowbar.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import sys

from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(17)

paint = k.material("Crowbar_Paint", (0.62, 0.08, 0.06), 0.45)
steel = k.material("Crowbar_Steel", (0.45, 0.46, 0.48), 0.3)

bar = k.tube("Bar", [Vector((0, 0, -0.27 + 0.5 * i / 10)) for i in range(11)], 0.011, paint, 6)
hook_pts = [Vector((0.045 - 0.045 * math.cos(a), 0, 0.23 + 0.045 * math.sin(a))) for a in [math.pi * i / 12 for i in range(13)]]
hook = k.tube("Hook", hook_pts, 0.011, paint, 6)
claws = []
for side in (-1, 1):
    claws.append(k.tube(f"Claw{side}", k.bezier_points((0.09, side * 0.004, 0.23), (0.095, side * 0.008, 0.205), (0.088, side * 0.011, 0.185), 6), 0.007, steel, 6,
                        [1.0, 0.95, 0.85, 0.7, 0.5, 0.3, 0.15]))
chisel = k.tube("Chisel", k.bezier_points((0, 0, -0.27), (0, 0, -0.29), (0.012, 0, -0.31), 6), 0.011, steel, 6,
                [1.0, 0.95, 0.85, 0.7, 0.55, 0.4, 0.25])
k.place(chisel, scale=(1.0, 0.45, 1.0))

crowbar = k.join("Crowbar", [bar, hook, *claws, chisel])
k.report("Crowbar", {"produce": crowbar})
k.export([crowbar], f"{out_dir}/Crowbar.fbx")
k.icon(crowbar, os.path.join(preview_dir, "Crowbar.png"), 512)
