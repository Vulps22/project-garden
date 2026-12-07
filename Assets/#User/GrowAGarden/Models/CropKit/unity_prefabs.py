"""Writes the seed expansion's crops straight into the project as Unity files: no Unity, no editor script.

From each crop's Blender export (Models/<Crop>/<name>.asset, a Unity mesh, and manifest~/<name>.json) it writes:
  Materials/<material>.mat and Materials/Trip/<material>_Trip.mat, copied from the tulip's with the colour set;
  prefabs_crops/Seed_<Crop>, Plant_<Crop>, Produce_<Crop>.prefab, copied from a crop of the same shape (carrot for
    root crops, tomato for regrowing ones, pumpkin for the watermelon, Moonflower's seed for every seed), the
    template's model children replaced by this crop's meshes;
  .meta files for the new scripts and market pictures;
Then the scene, inside the running Editor through the `unity` CLI (docs/tooling.md), never by writing the scene file:
Unity saves its open copy over it. register_scene.cs~ (Unity ignores a name ending in ~) is run with
`unity command eval_file`: a Buyable_<Crop> definition under SceneManager listed in WorldManager._buyables, the prefabs
on SceneNetworking (with a GUID each, appended together), the seed and produce on the Developer Market, and the
materials with their trip twins on TripManager; then the scene is saved.

Rerunnable: every GUID is read back from its .meta, and nothing already in a list is added again. Rebuilding a crop
gives its prefabs' children new file ids, so name only the crops that changed.
Run from the project root: python3 "Assets/#User/GrowAGarden/Models/CropKit/unity_prefabs.py" [Crop ...]
"""
import glob
import json
import os
import random
import re
import subprocess

ART = "Assets/#User/GrowAGarden/"
SCRIPTS = "Assets/#User/Community Modules/Scripts/GrowAGarden/"
MODELS = ART + "Models/"
PREFABS = ART + "prefabs_crops/"
MATERIALS = ART + "Materials/"
MARKET = ART + "Textures/Market/"
MANIFEST = MODELS + "CropKit/manifest~/"
SCENE = ART + "GrowAGardenScene.unity"

ROOTED, SINGLE, MULTI, CANE, RAIN = "rooted", "single", "multi", "cane", "rain"

# name, seed id, display name, shape, harvest count, fruit per plant, regrow delay, bears ripe, forever
CROPS = [
    ("Potato", "potato", "Potato", MULTI, 20, 20, 0, True, False),
    ("Onion", "onion", "Onion", ROOTED, 1, 1, 0, False, False),
    ("Beetroot", "beetroot", "Beetroot", ROOTED, 1, 1, 0, False, False),
    ("Radish", "radish", "Radish", ROOTED, 1, 1, 0, False, False),
    ("Lettuce", "lettuce", "Lettuce", ROOTED, 1, 1, 0, False, False),
    ("Cabbage", "cabbage", "Cabbage", ROOTED, 1, 1, 0, False, False),
    ("Watermelon", "watermelon", "Watermelon", SINGLE, 1, 1, 0, False, False),
    ("Strawberry", "strawberry", "Strawberry", MULTI, 3, 15, 30, False, False),
    ("Pea", "pea", "Pea", MULTI, 3, 18, 30, False, False),
    ("BellPepper", "bell_pepper", "Bell Pepper", MULTI, 3, 12, 30, False, False),
    ("Raspberry", "raspberry", "Raspberry", MULTI, 1, 100, 60, False, True),
    ("Blueberry", "blueberry", "Blueberry", MULTI, 1, 100, 60, False, True),
    ("SugarCane", "sugar_cane", "Sugar Cane", CANE, 1, 10, 0, False, False),
    ("RainCloud", "rain_cloud", "Rain Cloud", RAIN, 2, 10, 30, False, False),
]

PLANT_TEMPLATE = {ROOTED: "Plant_Carrot", SINGLE: "Plant_Pumpkin", MULTI: "Plant_Tomato", CANE: "Plant_Carrot", RAIN: "Plant_Tomato"}
PRODUCE_TEMPLATE = {ROOTED: "Produce_Carrot", SINGLE: "Produce_Tomato", MULTI: "Produce_Tomato", CANE: "Produce_Tomato", RAIN: "Produce_Tomato"}
SMOKE = ART + "Models/Weed/Weed_Smoke.mat"
SOUNDS = ART + "sounds/RainCloud/"
SEED_TEMPLATE = "Seed_Moonflower"
PRODUCE_SCALE = {"Strawberry": 2, "Raspberry": 2, "Blueberry": 2, "Pea": 2}   # real size read far too small in-world (Vulps)
SEED_SCALE, SEED_LIFT = 0.13, 0.06
GRAB_LAYERS = 8   # the interaction layer every grabbable here uses

rng = random.SystemRandom()


def new_guid():
    return "%032x" % rng.getrandbits(128)


def new_id():
    return rng.randrange(10 ** 17, 9 * 10 ** 18)


def guid_of(path, make=True):
    meta = path + ".meta"
    if os.path.exists(meta):
        m = re.search(r"^guid: (\w+)", open(meta).read(), re.M)
        if m:
            return m.group(1)
    return new_guid() if make else None


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def write(path, text):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def script_guid(cs):
    """A script's GUID, writing the .meta Unity would if it has not imported the script yet."""
    guid = guid_of(cs)
    if not os.path.exists(cs + ".meta"):
        write(cs + ".meta", f"fileFormatVersion: 2\nguid: {guid}\n")
    return guid


def vec(v):
    return "{x: %.6g, y: %.6g, z: %.6g}" % tuple(v)


def colour(c):
    return "{r: %.4g, g: %.4g, b: %.4g, a: 1}" % tuple(c)


# ── Materials ─────────────────────────────────────────────────────────────────

def material(record):
    """The plain material and its trip twin, from the tulip's petal pair with this colour."""
    name = record["name"]
    smooth = max(0.0, min(0.9, 1.0 - record["roughness"]))
    out = []
    for template, path in ((MATERIALS + "Tulip_Petal.mat", MATERIALS + name + ".mat"),
                           (MATERIALS + "Trip/Tulip_Petal_Trip.mat", MATERIALS + "Trip/" + name + "_Trip.mat")):
        text = read(template)
        text = re.sub(r"m_Name: .*", "m_Name: " + os.path.splitext(os.path.basename(path))[0], text, count=1)
        text = re.sub(r"(- _BaseColor: )\{[^}]*\}", lambda m: m.group(1) + colour(record["colour"]), text)
        text = re.sub(r"(- _Color: )\{[^}]*\}", lambda m: m.group(1) + colour(record["colour"]), text)
        text = re.sub(r"(- _Smoothness: )[\d.]+", lambda m: m.group(1) + "%.3g" % smooth, text)
        guid = guid_of(path)
        write(path, text)
        if not os.path.exists(path + ".meta"):
            write(path + ".meta", read(template + ".meta").replace(guid_of(template), guid))
        out.append(guid)
    return out


# ── Unity YAML ────────────────────────────────────────────────────────────────

class Doc:
    def __init__(self, header, body):
        self.header, self.body = header, body
        m = re.match(r"--- !u!(\d+) &(-?\d+)", header)
        self.type, self.id = int(m.group(1)), int(m.group(2))
        self.stripped = "stripped" in header

    @property
    def go(self):
        m = re.search(r"\n  m_GameObject: \{fileID: (-?\d+)\}", self.body)
        return int(m.group(1)) if m else None

    @property
    def script(self):
        m = re.search(r"m_Script: \{fileID: -?\d+, guid: (\w+)", self.body)
        return m.group(1) if m else None

    def set(self, field, value):
        pattern = r"(\n  %s:)(?: \{[^}]*\}| [^\n]*)" % re.escape(field)
        if not re.search(pattern, self.body):
            raise KeyError(f"{field} not in {self.header}")
        self.body = re.sub(pattern, lambda m: m.group(1) + " " + value, self.body, count=1)

    def put(self, field, value):
        """Sets a field, or adds it when the template's copy never had it serialized."""
        try:
            self.set(field, value)
        except KeyError:
            self.body += f"\n  {field}: {value}"

    def set_list(self, field, items):
        pattern = r"(\n  %s:)(?: \[\])?((?:\n  - [^\n]*(?:\n    [^\n-][^\n]*)*)*)" % re.escape(field)
        if not re.search(pattern, self.body):
            raise KeyError(f"{field} not in {self.header}")
        block = "".join("\n  - " + i for i in items) if items else " []"
        self.body = re.sub(pattern, lambda m: m.group(1) + block, self.body, count=1)

    def text(self):
        return self.header + "\n" + self.body


def parse(path):
    text = read(path)
    head, _, rest = text.partition("\n--- ")
    docs = []
    for chunk in ("--- " + rest).split("\n--- "):
        chunk = chunk if chunk.startswith("--- ") else "--- " + chunk
        header, _, body = chunk.partition("\n")
        docs.append(Doc(header, body.rstrip("\n")))
    return head + "\n", docs


def render(head, docs):
    return head + "\n".join(d.text() for d in docs) + "\n"


def ref(file_id, guid=None, asset_type=None):
    return "{fileID: %d}" % file_id if guid is None else "{fileID: %d, guid: %s, type: %d}" % (file_id, guid, asset_type)


BASE = """  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}"""


def game_object(go, components, name, layer, active=True):
    comps = "".join("\n  - component: {fileID: %d}" % c for c in components)
    return Doc("--- !u!1 &%d" % go, f"GameObject:\n{BASE}\n  serializedVersion: 6\n  m_Component:{comps}\n  m_Layer: {layer}\n"
               f"  m_Name: {name}\n  m_TagString: Untagged\n  m_Icon: {{fileID: 0}}\n  m_NavMeshLayer: 0\n"
               f"  m_StaticEditorFlags: 0\n  m_IsActive: {1 if active else 0}")


def transform(t, go, parent, children=(), position=(0, 0, 0), scale=(1, 1, 1)):
    kids = "".join("\n  - {fileID: %d}" % c for c in children) if children else " []"
    return Doc("--- !u!4 &%d" % t, f"Transform:\n{BASE}\n  m_GameObject: {{fileID: {go}}}\n  serializedVersion: 2\n"
               f"  m_LocalRotation: {{x: 0, y: 0, z: 0, w: 1}}\n  m_LocalPosition: {vec(position)}\n  m_LocalScale: {vec(scale)}\n"
               f"  m_ConstrainProportionsScale: 0\n  m_Children:{kids}\n  m_Father: {{fileID: {parent}}}\n"
               f"  m_LocalEulerAnglesHint: {{x: 0, y: 0, z: 0}}")


def find_doc(glob_pattern, kind, contains=""):
    for path in sorted(glob.glob(glob_pattern, recursive=True)):
        _, docs = parse(path)
        for d in docs:
            if d.type == kind and not d.stripped and contains in d.body:
                return d.body
    raise LookupError(f"no !u!{kind} with {contains!r} in {glob_pattern}")


RENDERER = find_doc(PREFABS + "Plant_Carrot.prefab", 23)
MESH_COLLIDER = find_doc(ART + "Prefabs_world/Plant_Slot.prefab", 64)
CAPSULE = find_doc(ART + "Prefabs_world/ItemDispenser.prefab", 136)
SIMPLE = find_doc(ART + "Prefabs_world/SettingsPanel.prefab", 114, "XRSimpleInteractable")


def with_go(body, go):
    return re.sub(r"\n  m_GameObject: \{fileID: -?\d+\}", "\n  m_GameObject: {fileID: %d}" % go, body, count=1)


def model(docs_out, name, parent, layer, mesh, material_guids, position=(0, 0, 0), scale=(1, 1, 1), collider=False,
          active=True, extra=()):
    """A child that draws one of our meshes: GameObject, Transform, MeshFilter, MeshRenderer, and optionally a convex
    MeshCollider or whatever `extra` builds. Returns (go, transform, {kind: component id})."""
    go, t, mf, mr = new_id(), new_id(), new_id(), new_id()
    comps = {"filter": mf, "renderer": mr}
    docs = [Doc("--- !u!33 &%d" % mf, f"MeshFilter:\n{BASE}\n  m_GameObject: {{fileID: {go}}}\n"
                f"  m_Mesh: {{fileID: 4300000, guid: {mesh['guid']}, type: 2}}")]
    mats = "".join("\n  - {fileID: 2100000, guid: %s, type: 2}" % g for g in material_guids)
    body = with_go(RENDERER, go)
    body = re.sub(r"\n  m_Materials:(?:\n  - [^\n]*)*", "\n  m_Materials:" + mats, body)
    docs.append(Doc("--- !u!23 &%d" % mr, body))
    if collider:
        mc = new_id()
        comps["collider"] = mc
        body = with_go(MESH_COLLIDER, go)
        body = body.replace("m_Convex: 0", "m_Convex: 1")
        body = re.sub(r"m_Mesh: \{[^}]*\}", f"m_Mesh: {{fileID: 4300000, guid: {mesh['guid']}, type: 2}}", body)
        docs.append(Doc("--- !u!64 &%d" % mc, body))
    for build in extra:
        kind, doc = build(go)
        comps[kind] = doc.id
        docs.append(doc)
    docs_out.append(game_object(go, [t] + [d.id for d in docs], name, layer, active))
    tr = transform(t, go, parent, (), position, scale)
    docs_out.append(tr)
    docs_out.extend(docs)
    return go, tr, comps


# ── Prefabs ───────────────────────────────────────────────────────────────────

def manifest(name):
    return json.load(open(MANIFEST + name + ".json"))


DEFINITION_GUIDS = {}
for cs in glob.glob(SCRIPTS + "Seeds/*Seed.cs"):
    DEFINITION_GUIDS[script_guid(cs)] = os.path.basename(cs)[:-3]


def strip_to_root(path, name):
    """The template's root and its components; its model children and nested prefabs go."""
    head, docs = parse(path)
    root_t = next(d for d in docs if d.type == 4 and not d.stripped and "m_Father: {fileID: 0}" in d.body)
    root_go = root_t.go
    keep = [d for d in docs if not d.stripped and d.type != 1001 and (d.id == root_go or d.go == root_go)]
    go_doc = next(d for d in keep if d.id == root_go)
    go_doc.set("m_Name", name)
    root_t.set("m_LocalPosition", "{x: 0, y: 0, z: 0}")
    layer = int(re.search(r"m_Layer: (\d+)", go_doc.body).group(1))
    return head, keep, root_go, root_t, layer


ITEM_ENTITY_GUID = "2a288d0ff3b5a0e91b027ef737aa7e7a"


def component(docs, contains):
    return next(d for d in docs if d.type == 114 and contains in d.body)


def swap_definition(docs, crop, picture_guid):
    name, seed_id, display, _, harvest, fruit, *_ = crop
    doc = next(d for d in docs if d.type == 114 and d.script in DEFINITION_GUIDS)
    guid = script_guid(SCRIPTS + f"Seeds/{name}Seed.cs")
    doc.body = re.sub(r"m_Script: \{[^}]*\}", "m_Script: {fileID: 11500000, guid: %s, type: 3}" % guid, doc.body)
    doc.set("m_EditorClassIdentifier", f"Vulps.GrowAGarden::Vulps.GrowAGarden.Seeds.{name}Seed")
    doc.put("seedId", seed_id)
    doc.put("displayName", display)
    for field in ("tagline", "description"):
        doc.body = re.sub(r"(\n  %s:)(?: '[^']*(?:''[^']*)*'| \"[^\"]*\"| [^\n]*)(?:\n    [^\n]*)*" % field,
                          lambda m: m.group(1) + " ", doc.body, count=1)
    doc.put("picture", ref(2800000, picture_guid, 3))
    doc.put("harvestCount", str(harvest))
    doc.put("fruitPerPlant", str(fruit))
    return doc.id


def network_object(docs):
    doc = component(docs, "Fusion.NetworkObject")
    doc.set("SortKey", str(rng.randrange(1, 2 ** 31 - 1)))
    return doc.id


def save_prefab(path, template, head, docs):
    guid = guid_of(path)
    write(path, render(head, docs))
    if not os.path.exists(path + ".meta"):
        write(path + ".meta", read(template + ".meta").replace(guid_of(template), guid))
    check_refs(path, docs)
    return guid


def check_refs(path, docs):
    ids = {d.id for d in docs}
    for d in docs:
        for m in re.finditer(r"\{fileID: (-?\d+)\}", d.body):
            n = int(m.group(1))
            if n and n not in ids:
                raise ValueError(f"{path}: {d.header} points at missing {n}")


def build_produce(crop, materials, pictures):
    name, seed_id, *_ = crop
    shape = crop[3]
    template = PREFABS + PRODUCE_TEMPLATE[shape] + ".prefab"
    path = PREFABS + f"Produce_{name}.prefab"
    head, docs, root_go, root_t, layer = strip_to_root(template, f"Produce_{name}")
    definition = swap_definition(docs, crop, pictures[name + "Seed"])
    net = network_object(docs)
    mesh = manifest(name)
    _, body_t, comps = model(docs, "Body", root_t.id, layer, mesh, [materials[m["name"]] for m in mesh["materials"]], collider=True)
    root_t.set_list("m_Children", ["{fileID: %d}" % body_t.id])
    produce = next(d for d in docs if d.type == 114 and "_bodyToScale" in d.body)
    if shape == RAIN:
        rain_cloud(docs, produce, root_go, comps["renderer"])
    produce.set("_bodyToScale", ref(body_t.id))
    scale = PRODUCE_SCALE.get(name, 1)
    produce.set("_maxScale", "%g" % scale)
    produce.set("seedDefinition", ref(definition))
    component(docs, ITEM_ENTITY_GUID).set("_id", f"crop.{seed_id}")
    trigger = next(d for d in docs if d.type == 65 and "m_IsTrigger: 1" in d.body)
    trigger.set("m_Center", vec([c * scale for c in mesh["centre"]]))
    trigger.set("m_Size", vec([max(0.06, e * 2.4 * scale) for e in mesh["extent"]]))
    return save_prefab(path, template, head, docs), net


def build_plant(crop, materials, pictures, produce):
    name, seed_id, display, shape, harvest, fruit, regrow, ripe, forever = crop
    template = PREFABS + PLANT_TEMPLATE[shape] + ".prefab"
    path = PREFABS + f"Plant_{name}.prefab"
    head, docs, root_go, root_t, layer = strip_to_root(template, f"Plant_{name}")
    definition = swap_definition(docs, crop, pictures[name + "Seed"])
    net = network_object(docs)
    messenger = component(docs, "NetworkMessenger").id
    plant = next(d for d in docs if d.type == 114 and "_producePrefab" in d.body)

    if shape == CANE:
        build_cane(docs, plant, root_t, layer, materials, definition, messenger, produce)
    else:
        mesh = manifest(name + "_Plant")
        _, body_t, _ = model(docs, "Body", root_t.id, layer, mesh, [materials[m["name"]] for m in mesh["materials"]])
        sockets = []
        for i, position in enumerate(mesh["sockets"]):
            go, t = new_id(), new_id()
            docs.append(game_object(go, [t], f"ProduceSocket_{i}", layer))
            docs.append(transform(t, go, body_t.id, (), position))
            sockets.append(t)
        body_t.set_list("m_Children", ["{fileID: %d}" % t for t in sockets])
        root_t.set_list("m_Children", ["{fileID: %d}" % body_t.id])
        plant.set("seedDefinition", ref(definition))
        plant.set("_bodyToScale", ref(body_t.id))
        plant.set("_maxScale", "1")
        plant.set("_producePrefab", ref(produce[1], produce[0], 3))
        if shape != ROOTED:
            plant.set_list("_produceSockets", ["{fileID: %d}" % t for t in sockets])
        if shape in (MULTI, RAIN):
            plant.set("_regrowDelay", "%g" % regrow)
            plant.body = re.sub(r"\n  _bearsRipe: \d|\n  _forever: \d", "", plant.body)
            plant.body += f"\n  _bearsRipe: {int(ripe)}\n  _forever: {int(forever)}"
    return save_prefab(path, template, head, docs), net


def effect_material(name, colour):
    """A transparent particle material, the weed smoke's with this colour."""
    path = MATERIALS + name + ".mat"
    text = read(SMOKE)
    text = re.sub(r"m_Name: Weed_Smoke", "m_Name: " + name, text, count=1)
    text = re.sub(r"(- _BaseColor: )\{[^}]*\}", lambda m: m.group(1) + "{r: %.3g, g: %.3g, b: %.3g, a: %.3g}" % colour, text)
    guid = guid_of(path)
    write(path, text)
    if not os.path.exists(path + ".meta"):
        write(path + ".meta", read(SMOKE + ".meta").replace(guid_of(SMOKE), guid))
    return guid


def audio(path):
    guid = guid_of(path)
    if not os.path.exists(path + ".meta"):
        template = ART + "sounds/Yggdrasil/earth_rise.wav"
        write(path + ".meta", read(template + ".meta").replace(guid_of(template), guid))
    return guid


def rain_cloud(docs, produce, root_go, renderer):
    """The produce becomes a RainCloud, and is not for sale: its SellableEntity goes."""
    guid = script_guid(SCRIPTS + "Crops/RainCloud.cs")
    produce.body = re.sub(r"m_Script: \{[^}]*\}", "m_Script: {fileID: 11500000, guid: %s, type: 3}" % guid, produce.body)
    produce.set("m_EditorClassIdentifier", "Vulps.GrowAGarden::Vulps.GrowAGarden.Crops.RainCloud")
    sellable = next((d for d in docs if d.type == 114 and "SellableEntity" in d.body), None)
    if sellable is not None:
        docs.remove(sellable)
        for d in docs:
            d.body = d.body.replace("{fileID: %d}" % sellable.id, "{fileID: 0}")
        root = next(d for d in docs if d.id == root_go)
        root.body = re.sub(r"\n  - component: \{fileID: 0\}", "", root.body)
    produce.body = re.sub(r"\n  _(renderer|rainMaterial|rainSound|height|reach|boltMaterial|smokeMaterial|scorchMaterial|thunderSound):[^\n]*", "", produce.body)
    produce.body += (f"\n  _rainMaterial: {ref(2100000, effect_material('RainCloud_Rain', (0.75, 0.85, 1.0, 0.7)), 2)}"
                     f"\n  _blobs: 40\n  _reach: 20"
                     f"\n  _boltMaterial: {ref(2100000, effect_material('RainCloud_Bolt', (0.9, 0.95, 1.0, 1.0)), 2)}"
                     f"\n  _smokeMaterial: {ref(2100000, guid_of(SMOKE), 2)}"
                     f"\n  _scorchMaterial: {ref(2100000, effect_material('RainCloud_Scorch', (0.06, 0.05, 0.04, 0.85)), 2)}"
                     f"\n  _thunderSound: {ref(8300000, audio(SOUNDS + 'thunder.wav'), 3)}")


def build_cane(docs, plant, root_t, layer, materials, definition, messenger, produce):
    """The carrot's plant with SugarCanePlant for RootedPlant: an inactive segment template and the leafy top."""
    segment = manifest("SugarCane_Segment")
    top = manifest("SugarCane_Top")
    cane_guid = script_guid(SCRIPTS + "Crops/SugarCanePlant.cs")
    piece_guid = script_guid(SCRIPTS + "Crops/CaneSegment.cs")
    ids = {}

    def capsule(go):
        ids["capsule"] = new_id()
        body = with_go(CAPSULE, go)
        body = re.sub(r"m_Radius: [\d.]+", "m_Radius: 0.035", body)
        body = re.sub(r"m_Height: [\d.]+", "m_Height: 0.5", body)
        body = re.sub(r"m_Center: \{[^}]*\}", "m_Center: {x: 0, y: 0.25, z: 0}", body)
        return "capsule", Doc("--- !u!136 &%d" % ids["capsule"], body)

    def simple(go):
        ids["simple"] = new_id()
        body = with_go(SIMPLE, go)
        body = re.sub(r"(m_InteractionLayers:\n    m_Bits: )\d+", lambda m: m.group(1) + str(GRAB_LAYERS), body)
        return "simple", Doc("--- !u!114 &%d" % ids["simple"], body)

    def piece(go):
        ids["piece"] = new_id()
        return "piece", Doc("--- !u!114 &%d" % ids["piece"],
                            f"MonoBehaviour:\n{BASE}\n  m_GameObject: {{fileID: {go}}}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n"
                            f"  m_Script: {{fileID: 11500000, guid: {piece_guid}, type: 3}}\n  m_Name: \n"
                            f"  m_EditorClassIdentifier: Vulps.GrowAGarden::Vulps.GrowAGarden.Crops.CaneSegment\n"
                            f"  _interactable: {{fileID: {ids['simple']}}}\n  _collider: {{fileID: {ids['capsule']}}}")

    _, seg_t, _ = model(docs, "Segment", root_t.id, layer, segment, [materials[m["name"]] for m in segment["materials"]],
                        active=False, extra=(capsule, simple, piece))
    _, top_t, _ = model(docs, "Top", root_t.id, layer, top, [materials[m["name"]] for m in top["materials"]])
    root_t.set_list("m_Children", ["{fileID: %d}" % seg_t.id, "{fileID: %d}" % top_t.id])
    plant.body = (f"MonoBehaviour:\n{BASE}\n  m_GameObject: {{fileID: {plant.go}}}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n"
                  f"  m_Script: {{fileID: 11500000, guid: {cane_guid}, type: 3}}\n  m_Name: \n"
                  f"  m_EditorClassIdentifier: Vulps.GrowAGarden::Vulps.GrowAGarden.Crops.SugarCanePlant\n"
                  f"  seedDefinition: {{fileID: {definition}}}\n  networkBridge: {{fileID: {messenger}}}\n"
                  f"  _bodyToScale: {{fileID: {root_t.id}}}\n  _maxScale: 1\n"
                  f"  _canePrefab: {ref(produce[1], produce[0], 3)}\n  _segmentTemplate: {{fileID: {ids['piece']}}}\n"
                  f"  _top: {{fileID: {top_t.id}}}\n  _segmentHeight: 0.5\n  _slowdown: 1.33\n  _doubleChance: 0.33")


def build_seed(crop, materials, pictures, plant):
    name, seed_id, *_ = crop
    template = PREFABS + SEED_TEMPLATE + ".prefab"
    path = PREFABS + f"Seed_{name}.prefab"
    head, docs, root_go, root_t, layer = strip_to_root(template, f"Seed_{name}")
    definition = swap_definition(docs, crop, pictures[name + "Seed"])
    net = network_object(docs)
    mesh = manifest(name + "_Seed")
    _, body_t, _ = model(docs, "Seed", root_t.id, layer, mesh, [materials[m["name"]] for m in mesh["materials"]],
                         position=(0, SEED_LIFT, 0), scale=(SEED_SCALE,) * 3)
    root_t.set_list("m_Children", ["{fileID: %d}" % body_t.id])
    seed = component(docs, "GrowAGarden.Seed\n")
    seed.set("seedDefinition", ref(definition))
    seed.set("_plantPrefab", ref(plant[1], plant[0], 3))
    component(docs, ITEM_ENTITY_GUID).set("_id", f"seed.{seed_id}")
    return save_prefab(path, template, head, docs), net


# ── Pictures ──────────────────────────────────────────────────────────────────

def picture(name):
    """A market picture's GUID, writing its .meta from the carrot seed's (a single sprite, alpha, no mipmaps)."""
    path = MARKET + name + ".png"
    guid = guid_of(path)
    if not os.path.exists(path + ".meta"):
        template = MARKET + "CarrotSeed.png"
        write(path + ".meta", read(template + ".meta").replace(guid_of(template), guid).replace("CarrotSeed_0", name + "_0"))
    return guid


# ── The scene ─────────────────────────────────────────────────────────────────

def register(names):
    """Writes register_scene.cs~ for these crops and runs it in the open Editor, which saves the scene."""
    template = read(MODELS + "CropKit/register_scene.cs~")
    names_cs = ", ".join('"%s"' % c[0] for c in CROPS if c[0] in names)
    displays_cs = ", ".join('"%s"' % c[2] for c in CROPS if c[0] in names)
    script = os.path.abspath(MODELS + "CropKit/manifest~/register_now.cs")
    write(script, template.replace("/*NAMES*/", names_cs).replace("/*DISPLAYS*/", displays_cs))
    try:
        out = subprocess.run(["unity", "command", "eval_file", script, "120000"], capture_output=True, text=True, timeout=180)
        print(out.stdout.strip().splitlines()[-1] if out.stdout.strip() else out.stderr)
    except FileNotFoundError:
        print(f"no unity CLI: open the Editor and run  unity command eval_file '{script}'")


def main(names):
    materials, trips = {}, []
    for path in sorted(glob.glob(MANIFEST + "*.json")):
        for record in json.load(open(path))["materials"]:
            if record["name"] not in materials:
                plain, trip = material(record)
                materials[record["name"]] = plain
                trips.append((plain, trip))
    built = []
    for crop in CROPS:
        name = crop[0]
        if names and name not in names:
            continue
        pictures = {name + "Seed": picture(name + "Seed"), name: picture(name)}
        produce = build_produce(crop, materials, pictures)
        plant = build_plant(crop, materials, pictures, produce)
        seed = build_seed(crop, materials, pictures, plant)
        built.append({"crop": crop, "seed": seed, "plant": plant, "produce": produce, "pictures": pictures})
        print(f"{name}: seed {seed[0]}, plant {plant[0]}, produce {produce[0]}")
    print(f"{len(built)} crops, {len(materials)} materials written")
    register([b["crop"][0] for b in built])


if __name__ == "__main__":
    import sys
    main(sys.argv[1:])
