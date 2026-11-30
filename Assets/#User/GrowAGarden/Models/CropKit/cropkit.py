"""Shared building blocks for the crop model scripts: materials, revolved and swept surfaces, leaves, export, previews.

Each crop script puts this folder on sys.path and imports it. Conventions every crop follows:
  Seed: 1 unit at its longest, pivot at its centre (the prefab scales it, like Moonflower_Seed).
  Plant: real size in metres, pivot on the soil, Y up in Unity. ProduceSocket_N empties mark where fruit hangs.
  Produce: real size in metres. Rooted produce has its pivot on the soil line; hanging fruit has it at the stem.
"""
import math
import os
import random

import bpy
import bmesh
from mathutils import Matrix, Vector, noise

scene = None


def reset(seed=1):
    global scene
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    random.seed(seed)
    return scene


def material(name, colour, rough=0.6, emit=None):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*colour, 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    if emit:
        bsdf.inputs["Emission Color"].default_value = (*emit, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 1.0
    m.diffuse_color = (*colour, 1.0)
    return m


def mesh_object(name, bm, mat=None, smooth=True):
    me = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name, me)
    scene.collection.objects.link(obj)
    if mat:
        me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = smooth
    return obj


def surface(name, fn, nu, nv, mat=None, smooth=True):
    """A closed-around surface from fn(u, v) -> Vector, u in [0,1) around, v in [0,1] bottom to top.
    Rows whose points collapse (poles) are welded, so a tuber or berry comes out watertight."""
    bm = bmesh.new()
    rows = []
    for j in range(nv + 1):
        v = j / nv
        rows.append([bm.verts.new(fn(i / nu, v)) for i in range(nu)])
    for j in range(nv):
        for i in range(nu):
            a, b = rows[j][i], rows[j][(i + 1) % nu]
            c, d = rows[j + 1][(i + 1) % nu], rows[j + 1][i]
            bm.faces.new((a, b, c, d))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=1e-6)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return mesh_object(name, bm, mat, smooth)


def revolve(name, profile, nu=24, nv=24, mat=None, wobble=None, smooth=True):
    """Lathe: profile(v) -> (radius, z). wobble(u, v, p) -> radial scale, for lobes, lumps and ribs."""
    def fn(u, v):
        r, z = profile(v)
        a = u * math.tau
        p = Vector((math.cos(a), math.sin(a), 0))
        k = wobble(u, v, p * max(r, 1e-4) + Vector((0, 0, z))) if wobble else 1.0
        return Vector((p.x * r * k, p.y * r * k, z))
    return surface(name, fn, nu, nv, mat, smooth)


def shell(name, radius, az0, az1, el0, el1, mat, flare=0.0, nu=10, nv=8, thickness=0.003, wave=0.0, seed=0,
          round_top=25.0, wave_freq=9.0):
    """A leaf wrapped round a head: a patch of sphere between azimuths az0..az1 and elevations el0..el1 (degrees).
    The top edge is rounded (highest mid-leaf, round_top degrees lower at the sides), flare pushes it outward,
    wave ripples it at wave_freq."""
    bm = bmesh.new()
    grid = []
    for j in range(nv + 1):
        t = j / nv
        row = []
        for i in range(nu + 1):
            s = i / nu
            edge = math.sin(math.pi * s)
            top = el1 - round_top * (1 - edge ** 0.6)
            el = math.radians(el0 + (top - el0) * t)
            az = math.radians(az0 + (az1 - az0) * s)
            r = radius * (1 + flare * t ** 2 * (0.4 + 0.6 * edge) + wave * t ** 2 * math.sin(s * wave_freq + seed))
            row.append(bm.verts.new((r * math.cos(el) * math.cos(az), r * math.cos(el) * math.sin(az), r * math.sin(el))))
        grid.append(row)
    for j in range(nv):
        for i in range(nu):
            bm.faces.new((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]))
    obj = mesh_object(name, bm, mat)
    if thickness:
        solidify(obj, thickness)
    return obj


def ellipsoid(rx, rz, squash_top=0.0, squash_bottom=0.0):
    """Profile for revolve: a true ellipsoid, optionally flattened at the top or bottom."""
    def profile(v):
        a = math.pi * v
        z = -rz * math.cos(a)
        f = 1.0 - (squash_top if z > 0 else squash_bottom) * abs(z / rz) ** 3
        return rx * math.sin(a), z * f
    return profile


def lumpy(scale, amount, offset=(0, 0, 0)):
    off = Vector(offset)
    return lambda u, v, p: 1.0 + amount * noise.noise((p + off) / scale)


def tube(name, points, radius, mat=None, segs=8, radii=None, cap=True):
    """A tube along a polyline. radius may be a number; radii a per-point list of multipliers."""
    cu = bpy.data.curves.new(name, "CURVE")
    cu.dimensions = "3D"
    cu.bevel_depth = radius
    cu.bevel_resolution = max(1, segs // 4)
    cu.use_fill_caps = cap
    sp = cu.splines.new("POLY")
    sp.points.add(len(points) - 1)
    for i, pt in enumerate(points):
        sp.points[i].co = (*pt, 1.0)
        sp.points[i].radius = radii[i] if radii else 1.0
    obj = bpy.data.objects.new(name, cu)
    scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.object.convert(target="MESH")
    obj = bpy.context.active_object
    if mat:
        obj.data.materials.clear()
        obj.data.materials.append(mat)
    for p in obj.data.polygons:
        p.use_smooth = True
    return obj


def bezier_points(p0, p1, p2, n=10):
    p0, p1, p2 = Vector(p0), Vector(p1), Vector(p2)
    return [tuple((1 - t) ** 2 * p0 + 2 * (1 - t) * t * p1 + t * t * p2) for t in (i / n for i in range(n + 1))]


def leaf(name, length, width, mat, shape=None, edge=None, droop=0.3, cup=0.2, twist=0.0, ruffle=0.0,
         nu=8, nv=14, thickness=0.002, vein=0.0):
    """A leaf blade along +Y from the origin. shape(t) -> half-width fraction; edge(t, side) -> extra width
    (serration, lobes). droop bends the tip down, cup curls the sides up, ruffle waves the rim."""
    shape = shape or (lambda t: math.sin(math.pi * min(1.0, t * 1.05)) ** 0.8)
    bm = bmesh.new()
    grid = []
    for j in range(nv + 1):
        t = j / nv
        row = []
        for i in range(nu + 1):
            s = i / nu * 2 - 1
            half = width * 0.5 * shape(t)
            if edge:
                half *= 1.0 + edge(t, s)
            x = s * half
            y = t * length
            z = -droop * length * t * t + cup * abs(s) ** 2 * half - vein * (1 - abs(s)) * half * 0.3
            z += ruffle * half * math.sin(t * 23 + s * 3) * abs(s) ** 1.5
            ca, sa = math.cos(twist * t), math.sin(twist * t)
            row.append(bm.verts.new((x * ca - z * sa, y, x * sa + z * ca)))
        grid.append(row)
    for j in range(nv):
        for i in range(nu):
            bm.faces.new((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    obj = mesh_object(name, bm, mat)
    if thickness:
        solidify(obj, thickness)
    return obj


def serrated(teeth, depth):
    return lambda t, s: depth * abs(math.sin(t * teeth * math.pi))


def solidify(obj, thickness):
    mod = obj.modifiers.new("Solid", "SOLIDIFY")
    mod.thickness = thickness
    mod.offset = 0
    apply_modifiers(obj)


def apply_modifiers(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    for m in list(obj.modifiers):
        bpy.ops.object.modifier_apply(modifier=m.name)


def displace(obj, scale, strength, kind="CLOUDS"):
    tex = bpy.data.textures.new(f"{obj.name}_tex", kind)
    tex.noise_scale = scale
    mod = obj.modifiers.new("Disp", "DISPLACE")
    mod.texture = tex
    mod.strength = strength
    mod.mid_level = 0.5
    apply_modifiers(obj)


def place(obj, loc=(0, 0, 0), rot=(0, 0, 0), scale=None):
    """Rotate (degrees, XYZ) then move, baked into the mesh."""
    obj.rotation_euler = tuple(math.radians(r) for r in rot)
    obj.location = loc
    if scale is not None:
        obj.scale = (scale,) * 3 if isinstance(scale, (int, float)) else scale
    bake(obj)
    return obj


def bake(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def join(name, objs):
    objs = [o for o in objs if o is not None]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = name
    obj.data.name = name
    return obj


def pivot_to(obj, point):
    """Move the mesh so `point` (world) becomes the origin."""
    obj.data.transform(Matrix.Translation(-Vector(point)))
    obj.location = (0, 0, 0)


def normalise_seed(obj):
    """Seed convention: centred on its bounds, 1 unit at its longest."""
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.origin_set(type="ORIGIN_GEOMETRY", center="BOUNDS")
    obj.location = (0, 0, 0)
    obj.scale = (1 / max(obj.dimensions),) * 3
    bake(obj)
    return obj


def socket(i, loc, parent=None):
    e = bpy.data.objects.new(f"ProduceSocket_{i}", None)
    e.empty_display_size = 0.02
    e.location = loc
    scene.collection.objects.link(e)
    if parent:
        e.parent = parent
    return e


def tris(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons) if obj.type == "MESH" else 0


def export(objs, path):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", apply_unit_scale=True, bake_space_transform=True,
                             mesh_smooth_type="FACE", use_mesh_modifiers=True, add_leaf_bones=False, bake_anim=False,
                             object_types={"MESH", "EMPTY"})


def report(crop, parts):
    dims = {n: tuple(round(d, 3) for d in o.dimensions) for n, o in parts.items()}
    counts = {n: tris(o) for n, o in parts.items()}
    print(f"CROP {crop} tris={counts} dims={dims}")


def preview(crop, preview_dir, seed, plant_objs, produce, seed_size=0.12, sockets=()):
    """One image per crop: seed (shown at seed_size m), the grown plant (fruit hung on its sockets), the produce."""
    for o in list(scene.objects):
        o.hide_render = True
    shown = []

    def show(o, offset, scale=1.0):
        dup = o.copy()
        if o.data:
            dup.data = o.data.copy()
        dup.parent = None
        dup.matrix_world = Matrix.Translation(offset) @ Matrix.Scale(scale, 4) @ o.matrix_world
        dup.hide_render = False
        scene.collection.objects.link(dup)
        shown.append(dup)
        return dup

    meshes = [o for o in plant_objs if o.type == "MESH"]
    width = max(max(o.dimensions.x, o.dimensions.y) for o in meshes)
    height = max(o.dimensions.z for o in meshes)
    seed_size = max(seed_size, 0.15 * width)
    show(seed, Vector((-width * 0.5 - seed_size, 0, seed_size * 0.6)), seed_size)
    for o in meshes:
        show(o, Vector((0, 0, 0)))
    for s in sockets:
        show(produce, s.matrix_world.translation.copy())
    grow = max(1.0, 0.3 * width / max(produce.dimensions))
    prod_w = max(produce.dimensions) * grow
    show(produce, Vector((width * 0.5 + 0.15 + prod_w * 0.5, 0, max(0.0, -min_z(produce)) * grow)), grow)
    bpy.ops.mesh.primitive_plane_add(size=60, location=(0, 0, -0.001))
    ground = bpy.context.active_object
    ground.data.materials.append(material("Preview_Soil", (0.30, 0.22, 0.15), 0.9))
    span = width + prod_w + 0.7
    size = max(span, height * 1.25)
    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
    scene.collection.objects.link(cam)
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = size * 1.1
    cx = (prod_w + 0.4 - 0.25) * 0.5 - 0.1
    cam.location = (cx, -size * 3, height * 0.45 + size * 0.9)
    cam.rotation_euler = (math.radians(73), 0, 0)
    scene.camera = cam
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_cavity = True
    scene.display.shading.show_shadows = True
    scene.render.resolution_x = 900
    scene.render.resolution_y = 700
    scene.render.filepath = os.path.join(preview_dir, f"{crop.lower()}_preview.png")
    bpy.ops.render.render(write_still=True)


def min_z(obj):
    return min((obj.matrix_world @ Vector(c)).z for c in obj.bound_box)
