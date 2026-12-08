"""Builds the hammer item and exports it for Unity (docs/items.md → The warehouse).

A claw hammer, about 0.32 m long: a turned wooden handle with a rounded end, a steel head with a round striking face on
one side and a curved split claw on the other. Pivot at its centre.
Run: blender --background --factory-startup --python Hammer.blender.py -- <out_dir> <preview_dir>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "CropKit"))
import cropkit as k

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]
k.reset(11)

wood = k.material("Hammer_Handle", (0.55, 0.36, 0.18), 0.6)
steel = k.material("Hammer_Steel", (0.42, 0.44, 0.47), 0.3)
grip = k.material("Hammer_Grip", (0.20, 0.12, 0.06), 0.7)

handle = k.revolve("Handle", lambda v: (0.013 + 0.003 * math.sin(v * math.pi) + (0.004 if v < 0.06 else 0), 0.30 * v), 16, 20, wood)
band = k.revolve("Band", lambda v: (0.0175, 0.08 * v), 16, 4, grip)
k.place(band, (0, 0, 0.02))
face = k.revolve("Face", lambda v: (0.016 - 0.002 * v, 0.07 * v), 18, 6, steel)
k.place(face, (0, 0, 0.31), rot=(0, 90, 0))
neck = k.revolve("Neck", lambda v: (0.019, 0.05 * v), 18, 4, steel)
k.place(neck, (-0.025, 0, 0.31), rot=(0, 90, 0))
parts = [handle, band, face, neck]
for side in (-1, 1):
    claw = k.tube(f"Claw{side}", k.bezier_points((-0.03, side * 0.006, 0.31), (-0.075, side * 0.008, 0.315), (-0.105, side * 0.012, 0.285), 10), 0.009, steel, 8,
                  [1.0, 1.0, 0.95, 0.9, 0.85, 0.8, 0.72, 0.62, 0.5, 0.38, 0.25])
    parts.append(claw)

hammer = k.join("Hammer", parts)
k.pivot_to(hammer, (0, 0, 0.16))
k.report("Hammer", {"produce": hammer})
k.export([hammer], f"{out_dir}/Hammer.fbx")
k.icon(hammer, os.path.join(preview_dir, "Hammer.png"), 512)
