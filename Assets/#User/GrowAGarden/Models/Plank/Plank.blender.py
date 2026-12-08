"""Builds the wooden plank item and exports it for Unity (docs/items.md → The warehouse).

A sawn plank, 0.9 × 0.12 × 0.025 m, lightly bevelled, its end grain a shade darker, and two nail holes near each end.
The same plank is nailed across the warehouse door and stacked for its bays. Pivot at its centre, long along X.
Run: blender --background --factory-startup --python Plank.blender.py -- <out_dir> <preview_dir>
"""
import os
import sys

import bpy

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(13)

face = k.material("Plank_Wood", (0.62, 0.43, 0.24), 0.7)
end = k.material("Plank_End", (0.48, 0.32, 0.17), 0.75)
hole = k.material("Plank_Hole", (0.16, 0.10, 0.05), 0.8)

bpy.ops.mesh.primitive_cube_add(size=1)
plank = bpy.context.active_object
plank.name = "Plank"
plank.scale = (0.9, 0.12, 0.025)
k.bake(plank)
mod = plank.modifiers.new("Round", "BEVEL")
mod.width = 0.004
mod.segments = 2
k.apply_modifiers(plank)
plank.data.materials.append(face)
plank.data.materials.append(end)
for p in plank.data.polygons:
    if abs(p.normal.x) > 0.9:
        p.material_index = 1
parts = [plank]
for x in (-0.4, 0.4):
    for y in (-0.03, 0.03):
        bpy.ops.mesh.primitive_cylinder_add(radius=0.004, depth=0.002, vertices=10)
        h = bpy.context.active_object
        h.name = "Hole"
        h.data.materials.append(hole)
        k.place(h, (x, y, 0.0125))
        parts.append(h)

plank = k.join("Plank", parts)
k.report("Plank", {"produce": plank})
k.export([plank], f"{out_dir}/Plank.fbx")
k.icon(plank, os.path.join(preview_dir, "Plank.png"), 512)
