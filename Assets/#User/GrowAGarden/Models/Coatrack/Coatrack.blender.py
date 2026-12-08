"""Builds the hut's coat rack and exports it for Unity (docs/items.md → Item points).

A wall rack: a long horizontal wooden plank, 0.9 m, with four wooden pegs evenly spaced along it, tilted slightly up,
each ending in a rounded knob. The backpack hangs on a peg once installed. Pivot at the middle of the plank's back,
where it meets the wall; the pegs point along -Y (out of the wall).
Run: blender --background --factory-startup --python Coatrack.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(5)

wood = k.material("Coatrack_Wood", (0.42, 0.26, 0.13), 0.6)
peg_wood = k.material("Coatrack_Peg", (0.33, 0.20, 0.10), 0.55)

bpy.ops.mesh.primitive_cube_add(size=1)
plank = bpy.context.active_object
plank.name = "Plank"
plank.scale = (0.9, 0.025, 0.12)
k.bake(plank)
mod = plank.modifiers.new("Round", "BEVEL")
mod.width = 0.006
mod.segments = 3
k.apply_modifiers(plank)
plank.data.materials.append(wood)
k.place(plank, (0, -0.0125, 0))
parts = [plank]

tilt = math.radians(12)
out = Vector((0, -math.cos(tilt), math.sin(tilt)))
for i in range(4):
    x = -0.3375 + i * 0.225
    root = Vector((x, -0.025, 0))
    parts.append(k.tube(f"Peg{i}", [root + out * (0.11 * t / 7) for t in range(8)], 0.011, peg_wood, 12,
                        [1.0, 0.95, 0.92, 0.9, 0.9, 0.9, 0.92, 0.95]))
    knob = k.revolve(f"Knob{i}", k.ellipsoid(0.017, 0.014), 16, 10, peg_wood)
    k.place(knob, root + out * 0.11, rot=(90 - math.degrees(tilt), 0, 0))
    parts.append(knob)

coatrack = k.join("Coatrack", parts)
k.report("Coatrack", {"plant": coatrack})
k.export([coatrack], f"{out_dir}/Coatrack.fbx")
k.icon(coatrack, os.path.join(preview_dir, "Coatrack.png"), 512)
