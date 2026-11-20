"""Builds the warehouse in Blender and exports it for Unity: the shed everyone sees, and the interior tiles only its owner sees.

docs/warehouse-interior.md. Interior tiles sit on a 1 m grid, 3 m a storey; a cell is centred on the origin with its floor
top at z 0, and an edge tile's open side (railing, wall) is its +Y edge. The shed's origin is the middle of its doorway
on the ground, its front facing -Y; it stands where BuyZone/Fence (7) was in the GardenIsland prefab, with a skirt
running 1 m below ground because the rock falls away behind it. The doorway is the
deed hut's (Log house.fbx door, at the hut's size in the Garden): 1.65 m wide, 2.92 m tall. The shed is hollow below the
eaves: every face there looking inward is dropped (the roof stays whole, so its eaves look right from below), so through the doorway its owner sees the interior behind it, not the shed's own walls. Sockets are empties named
Socket_<n>, appended in order, never renumbered. UVs are in metres, so one tiling wood texture fits every piece.
Run: blender --background --python Warehouse.blender.py -- <out_dir> <preview_dir>
"""
import math
import sys

import bpy
import bmesh
from mathutils import Matrix, Vector

out_dir, preview_dir = sys.argv[sys.argv.index("--") + 1:][:2]

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene

STOREY = 3.0
DOOR_W, DOOR_H = 1.65, 2.92
BOX = 0.5
BOARD = 0.03
FLOOR = 0.08


def material(name, colour, rough):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*colour, 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    m.diffuse_color = (*colour, 1.0)
    return m


WOOD = material("Warehouse_Wood", (0.45, 0.30, 0.17), 0.85)
FRAME = material("Warehouse_Frame", (0.24, 0.15, 0.08), 0.9)
MATS = [WOOD, FRAME]


class Part:
    """Cuboids gathered into one mesh: wood (0) or frame timber (1)."""

    def __init__(self):
        self.bm = bmesh.new()

    def box(self, lo, hi, mat=0):
        lo, hi = Vector(lo), Vector(hi)
        c = (lo + hi) / 2
        h = (hi - lo) / 2
        self.cuboid(c, Vector((h.x, 0, 0)), Vector((0, h.y, 0)), Vector((0, 0, h.z)), mat)

    def beam(self, a, b, w, d, mat=1, up=Vector((0, 0, 1))):
        """A timber from a to b, w wide and d deep."""
        a, b = Vector(a), Vector(b)
        axis = (b - a) / 2
        side = axis.cross(up)
        if side.length < 1e-6:
            side = axis.cross(Vector((1, 0, 0)))
        side = side.normalized() * (w / 2)
        depth = side.cross(axis).normalized() * (d / 2)
        self.cuboid((a + b) / 2, axis, side, depth, mat)

    def cuboid(self, c, ax, ay, az, mat):
        vs = [self.bm.verts.new(c + sx * ax + sy * ay + sz * az)
              for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
        for idx in ((0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)):
            f = self.bm.faces.new([vs[i] for i in idx])
            f.material_index = mat

    def build(self, name, origin=(0, 0, 0), hollow=None):
        """hollow: (centre, lo, hi). Faces inside that box facing the centre are dropped, so from inside, nothing is there."""
        bm = self.bm
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        if hollow:
            centre, lo, hi = hollow
            dead = []
            for f in bm.faces:
                c = f.calc_center_median()
                if all(lo[i] <= c[i] <= hi[i] for i in range(3)) and f.normal.dot(c - centre) < 0:
                    dead.append(f)
            bmesh.ops.delete(bm, geom=dead, context="FACES")
        uv = bm.loops.layers.uv.new("UVMap")
        for f in bm.faces:
            n = f.normal
            k = max(range(3), key=lambda i: abs(n[i]))
            a, b = [(1, 2), (0, 2), (0, 1)][k]
            for loop in f.loops:
                p = loop.vert.co
                loop[uv].uv = (p[a], p[b])
        me = bpy.data.meshes.new(name)
        bm.to_mesh(me)
        bm.free()
        for m in MATS:
            me.materials.append(m)
        ob = bpy.data.objects.new(name, me)
        scene.collection.objects.link(ob)
        ob.location = origin
        return ob


def socket(parent, n, at):
    e = bpy.data.objects.new(f"Socket_{n}", None)
    e.empty_display_type = "CUBE"
    e.empty_display_size = BOX / 2
    scene.collection.objects.link(e)
    e.parent = parent
    e.location = at
    return e


def floor(p):
    p.box((-0.5, -0.5, -FLOOR), (0.5, 0.5, -FLOOR / 2), 1)
    for i in range(4):
        x0 = -0.5 + i * 0.25
        p.box((x0 + 0.004, -0.5, -FLOOR / 2), (x0 + 0.246, 0.5, 0), 0)


def railing(p, a, b, posts):
    """A top rail and a mid rail from a to b at the cell's edge, with posts at the given points."""
    for z in (1.0, 0.5):
        p.beam((*a, z), (*b, z), 0.06, 0.08)
    for x, y in posts:
        p.box((x - 0.035, y - 0.035, 0), (x + 0.035, y + 0.035, 1.05), 1)


EDGE = 0.5 - 0.035

tiles = {}

p = Part()
floor(p)
xs = (-0.5, -BOARD / 2, 0.5 - BOARD)
for x in xs:
    p.box((x, -BOX / 2, 0), (x + BOARD, BOX / 2, 0.05 + 4 * (BOX + BOARD) + BOARD), 1)
for i in range(5):
    z = 0.05 + i * (BOX + BOARD)
    p.box((-0.5, -BOX / 2, z), (0.5, BOX / 2, z + BOARD), 0)
shelf = p.build("Warehouse_Shelf")
n = 0
for column, cx in enumerate((-0.25, 0.25)):
    for level in range(4):
        socket(shelf, n, (cx, 0, 0.05 + level * (BOX + BOARD) + BOARD + BOX / 2))
        n += 1
tiles["Warehouse_Shelf"] = shelf

p = Part()
floor(p)
tiles["Warehouse_Aisle"] = p.build("Warehouse_Aisle")

p = Part()
floor(p)
railing(p, (-0.5, EDGE), (0.5, EDGE), [(-EDGE, EDGE), (0, EDGE)])
tiles["Warehouse_FloorEdge"] = p.build("Warehouse_FloorEdge")

p = Part()
floor(p)
GAP = 0.3
railing(p, (-0.5, EDGE), (-GAP, EDGE), [(-EDGE, EDGE), (-GAP - 0.035, EDGE)])
railing(p, (GAP, EDGE), (0.5, EDGE), [(GAP + 0.035, EDGE)])
tiles["Warehouse_FloorEdgeGap"] = p.build("Warehouse_FloorEdgeGap")

p = Part()
floor(p)
railing(p, (-0.5, EDGE), (0.5, EDGE), [(-EDGE, EDGE), (0, EDGE), (EDGE, EDGE)])
railing(p, (EDGE, -0.5), (EDGE, 0.5), [(EDGE, -EDGE), (EDGE, 0)])
tiles["Warehouse_FloorCorner"] = p.build("Warehouse_FloorCorner")

p = Part()
LADDER_Y = -0.5 + 0.06
for x in (-0.25, 0.25):
    p.box((x - 0.03, LADDER_Y - 0.03, 0), (x + 0.03, LADDER_Y + 0.03, STOREY + 1.0), 1)
z = 0.3
while z < STOREY + 0.95:
    p.beam((-0.25, LADDER_Y, z), (0.25, LADDER_Y, z), 0.035, 0.035, 0)
    z += 0.3
tiles["Warehouse_Ladder"] = p.build("Warehouse_Ladder")


def wall(p, x0, x1, z0, z1, y=0.5):
    """Vertical boards on the outside line y, sheathed behind so no light shows between them, battens on the inside."""
    p.box((x0, y + 0.05, z0), (x1, y + 0.06, z1), 1)
    x = x0
    while x < x1 - 1e-6:
        w = min(0.2, x1 - x)
        p.box((x + 0.003, y, z0), (x + w - 0.003, y + 0.05, z1), 0)
        x += w
    for zb in (0.1, (z1 - z0) / 2, (z1 - z0) - 0.2):
        if z0 <= z0 + zb <= z1 - 0.05:
            p.box((x0, y - 0.04, z0 + zb), (x1, y, z0 + zb + 0.12), 1)


p = Part()
wall(p, -0.5, 0.5, 0, STOREY)
tiles["Warehouse_Wall"] = p.build("Warehouse_Wall")

p = Part()
half = DOOR_W / 2
wall(p, -1.0, -half - 0.1, 0, STOREY)
wall(p, half + 0.1, 1.0, 0, STOREY)
for sx in (-1, 1):
    x = sx * (half + 0.05)
    p.box((x - 0.05, 0.46, 0), (x + 0.05, 0.56, DOOR_H), 1)
tiles["Warehouse_DoorWall"] = p.build("Warehouse_DoorWall")

p = Part()
TOP = STOREY
p.box((-0.5, -0.5, TOP - 0.05), (0.5, 0.5, TOP), 0)
p.beam((-0.5, 0, TOP - 0.35), (0.5, 0, TOP - 0.35), 0.14, 0.2)
p.beam((0, -0.5, TOP - 0.15), (0, 0.5, TOP - 0.15), 0.1, 0.14)
for sy in (-1, 1):
    p.beam((0, sy * 0.06, TOP - 0.45), (0, sy * 0.42, TOP - 0.17), 0.08, 0.08)
tiles["Warehouse_Roof"] = p.build("Warehouse_Roof")

W, D, EAVE, RIDGE = 2.2, 2.4, 3.3, 4.1
shell = Part()
post = 0.15
for x in (-W / 2, W / 2 - post):
    for y in (0, D - post):
        shell.box((x, y, 0), (x + post, y + post, EAVE), 1)
y0 = -0.03
for x0, x1 in ((-W / 2 + post, -half - 0.1), (half + 0.1, W / 2 - post)):
    x = x0
    while x < x1 - 1e-6:
        w = min(0.2, x1 - x)
        shell.box((x + 0.004, y0, 0), (x + w - 0.004, y0 + 0.05, EAVE), 0)
        x += w
for sx in (-1, 1):
    x = sx * (half + 0.05)
    shell.box((x - 0.05, -0.06, 0), (x + 0.05, 0.06, DOOR_H + 0.12), 1)
shell.box((-half - 0.1, -0.06, DOOR_H), (half + 0.1, 0.06, DOOR_H + 0.15), 1)
x = -half - 0.1
while x < half + 0.1 - 1e-6:
    w = min(0.2, half + 0.1 - x)
    shell.box((x + 0.004, y0, DOOR_H + 0.15), (x + w - 0.004, y0 + 0.05, EAVE), 0)
    x += w
for xa in (-W / 2, W / 2 - 0.05):
    y = post
    while y < D - post - 1e-6:
        w = min(0.2, D - post - y)
        shell.box((xa, y + 0.004, 0), (xa + 0.05, y + w - 0.004, EAVE), 0)
        y += w
x = -W / 2 + post
while x < W / 2 - post - 1e-6:
    w = min(0.2, W / 2 - post - x)
    shell.box((x + 0.004, D - 0.05, 0), (x + w - 0.004, D, EAVE), 0)
    x += w
for y in (y0, D - 0.05):
    x = -W / 2
    while x < W / 2 - 1e-6:
        w = min(0.2, W / 2 - x)
        h = (RIDGE - EAVE) * (1 - abs(x + w / 2) / (W / 2))
        shell.box((x + 0.004, y, EAVE), (x + w - 0.004, y + 0.05, EAVE + max(h, 0.05)), 0)
        x += w
over = 0.25
slope = math.atan2(RIDGE - EAVE, W / 2)
run = (W / 2 + over) / math.cos(slope)
for sx in (-1, 1):
    a = Vector((sx * (W / 2 + over), -over, EAVE - over * math.tan(slope)))
    top = Vector((0, -over, RIDGE + 0.04))
    for i in range(8):
        y = -over + i * (D + 2 * over) / 8
        w = (D + 2 * over) / 8
        a2 = Vector((a.x, y + w / 2, a.z))
        t2 = Vector((0, y + w / 2, top.z))
        shell.beam(a2, t2, 0.06, w - 0.01, 0, up=Vector((0, 1, 0)))
    shell.beam(Vector((sx * (W / 2 + over), -over, EAVE - over * math.tan(slope) - 0.06)),
               Vector((sx * (W / 2 + over), D + over, EAVE - over * math.tan(slope) - 0.06)), 0.12, 0.12)
shell.beam((0, -over, RIDGE + 0.08), (0, D + over, RIDGE + 0.08), 0.14, 0.14)
SKIRT = 1.0
for (ax, ay), (bx, by) in (((-W / 2, 0), (W / 2, post)), ((-W / 2, D - post), (W / 2, D)),
                           ((-W / 2, 0), (-W / 2 + post, D)), ((W / 2 - post, 0), (W / 2, D))):
    shell.box((ax, ay, -SKIRT), (bx, by, 0), 1)
shed = shell.build("Warehouse_Shed", hollow=(Vector((0, D / 2, EAVE / 2)),
                                              Vector((-W / 2 - over - 0.1, -0.2, -SKIRT - 0.1)),
                                              Vector((W / 2 + over + 0.1, D + over + 0.1, EAVE - 0.05))))

door = Part()
for i in range(6):
    w = DOOR_W / 6
    door.box((i * w + 0.004, -0.025, 0.01), ((i + 1) * w - 0.004, 0.025, DOOR_H - 0.01), 0)
for z in (0.35, DOOR_H - 0.45):
    door.box((0.08, -0.07, z), (DOOR_W - 0.08, -0.025, z + 0.14), 1)
door.beam((0.15, -0.048, 0.49), (DOOR_W - 0.15, -0.048, DOOR_H - 0.45), 0.12, 0.045, 1, up=Vector((0, 1, 0)))
shed_door = door.build("Warehouse_ShedDoor", origin=(-half, 0, 0))
shed_door.data.transform(Matrix.Translation((-DOOR_W, 0, 0)))   # hinged on the interior's side, so it opens flat along the buy zone's fence
shed_door.location.x += DOOR_W
shed_door.parent = shed

boards = Part()
for (ax, az), (bx, bz) in (((-half - 0.15, 0.6), (half + 0.15, 2.3)), ((-half - 0.15, 2.4), (half + 0.15, 0.9))):
    boards.beam((ax, -0.11, az), (bx, -0.11, bz), 0.18, 0.04, 0, up=Vector((0, 1, 0)))
shed_boards = boards.build("Warehouse_ShedBoards")
shed_boards.parent = shed


def tris(ob):
    return sum(len(f.vertices) - 2 for f in ob.data.polygons)


for name, ob in tiles.items():
    print(f"WAREHOUSE {name} tris={tris(ob)} dims={tuple(round(d, 3) for d in ob.dimensions)}")
print(f"WAREHOUSE shed tris={tris(shed) + tris(shed_door) + tris(shed_boards)} dims={tuple(round(d, 3) for d in shed.dimensions)}")


def export(objs, path):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
        for c in o.children_recursive:
            c.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", apply_unit_scale=True, bake_space_transform=True,
                             object_types={"MESH", "EMPTY"}, mesh_smooth_type="FACE", use_mesh_modifiers=True,
                             add_leaf_bones=False, bake_anim=False)


for name, ob in tiles.items():
    export([ob], f"{out_dir}/{name}.fbx")
export([shed], f"{out_dir}/Warehouse_Shed.fbx")

# ── Preview: a sample interior (two storeys, a gallery, a ladder) beside the shed ───────────────────────────────────────
def place(name, x, y, z, rot=0):
    src = tiles[name]
    ob = bpy.data.objects.new(f"{name}_{x}_{y}_{z}", src.data)
    scene.collection.objects.link(ob)
    ob.location = (x, y, z)
    ob.rotation_euler = (0, 0, math.radians(rot))
    return ob


for o in list(tiles.values()):
    o.location = (100, 100, 0)
BX, BY = 6, 0
cols, rows = 4, 5
for i in range(cols):
    for j in range(rows):
        place("Warehouse_Shelf" if j % 2 == 0 else "Warehouse_Aisle", BX + i, BY + j, 0, 90 if False else 0)
for i in range(cols):
    for j in range(2):
        z = STOREY
        if j == 1:
            place("Warehouse_FloorEdgeGap" if i == 1 else "Warehouse_FloorEdge", BX + i, BY + j, z)
        else:
            place("Warehouse_Shelf", BX + i, BY + j, z)
place("Warehouse_Ladder", BX + 1, BY + 2, 0)
for layer in range(3):
    for i in range(cols):
        place("Warehouse_Wall", BX + i, BY + rows - 1, layer * STOREY)
    for j in range(rows):
        place("Warehouse_Wall", BX + cols - 1, BY + j, layer * STOREY, -90)
for i in range(cols):
    for j in range(rows):
        place("Warehouse_Roof", BX + i, BY + j, 2 * STOREY)

cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
scene.collection.objects.link(cam)
scene.camera = cam
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_cavity = True
scene.render.resolution_x = 1100
scene.render.resolution_y = 700


def shot(loc, look, path, lens=28):
    cam.location = loc
    d = Vector(look) - Vector(loc)
    cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = lens
    scene.render.filepath = f"{preview_dir}/{path}"
    bpy.ops.render.render(write_still=True)


roofs = [o for o in scene.objects if o.name.startswith("Warehouse_Roof_")]
shot((-3.2, -5.5, 2.4), (0, 1.0, 1.8), "warehouse_shed.png", 30)
for o in roofs:
    o.hide_render = True
shot((BX - 4.5, BY - 5.0, 10.5), (BX + 1.5, BY + 2.0, 3.0), "warehouse_interior.png", 24)
for o in roofs:
    o.hide_render = False
shot((BX - 0.45, BY + 1.0, 1.6), (BX + 3.0, BY + 1.6, 3.4), "warehouse_aisle.png", 16)
shot((BX - 0.45, BY + 3.0, 1.6), (BX + 2.5, BY + 1.0, 7.5), "warehouse_roof.png", 14)
for o in scene.objects:
    if o.name.startswith("Warehouse_") and o not in tiles.values() and o.parent is None and o is not shed:
        o.hide_render = True
shed.hide_render = True
for c in shed.children:
    c.hide_render = True
lay = 0
for name, ob in tiles.items():
    ob.location = (40 + lay * 2.4, 0, 0)
    lay += 1
shot((40 + (lay - 1) * 1.2, -26.0, 6.0), (40 + (lay - 1) * 1.2, 0, 1.4), "warehouse_tiles.png", 35)
bpy.ops.wm.save_as_mainfile(filepath=f"{preview_dir}/warehouse.blend")
