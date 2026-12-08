"""Writes the backpack's prefabs and the coat rack's from their models' manifests (docs/items.md → Item points).

prefab_items/Backpack.prefab: the networked item, built from Splif_Weed's root (grab, hover, authority, collectible,
ItemEntity) without the splif's smoke, holding the backpack model. prefab_items/Backpack_Model.prefab: the model alone,
for an ItemPoint to show. Prefabs_world/Coatrack.prefab: the wall coat rack.
Run from the project root after the models' Blender scripts: python3 "Assets/#User/GrowAGarden/Models/CropKit/item_prefabs.py"
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import unity_prefabs as u

ITEMS = u.ART + "prefab_items/"
TEMPLATE = ITEMS + "Splif_Weed.prefab"
EMPTY_HEAD = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"


def materials_of(name):
    mesh = u.manifest(name)
    return mesh, [u.material(record)[0] for record in mesh["materials"]]


def model_prefab(path, name, layer=0):
    """A prefab that is only the model: a root drawing the mesh."""
    mesh, mats = materials_of(name)
    docs = []
    go, tr, _ = u.model(docs, name, 0, layer, mesh, mats)
    guid = u.guid_of(path)
    u.write(path, u.render(EMPTY_HEAD, docs))
    if not os.path.exists(path + ".meta"):
        u.write(path + ".meta", f"fileFormatVersion: 2\nguid: {guid}\nPrefabImporter:\n  externalObjects: {{}}\n"
                                "  userData: \n  assetBundleName: \n  assetBundleVariant: \n")
    u.check_refs(path, docs)
    return guid


def backpack():
    head, docs, root_go, root_t, layer = u.strip_to_root(TEMPLATE, "Backpack")
    smoke = u.component(docs, "SmokeableEntity")
    docs.remove(smoke)
    root = next(d for d in docs if d.id == root_go)
    root.body = root.body.replace("\n  - component: {fileID: %d}" % smoke.id, "")
    u.network_object(docs)
    u.component(docs, u.ITEM_ENTITY_GUID).set("_id", "item.backpack")
    mesh, mats = materials_of("Backpack")
    _, body_t, _ = u.model(docs, "Body", root_t.id, layer, mesh, mats)
    root_t.set_list("m_Children", ["{fileID: %d}" % body_t.id])
    box = next(d for d in docs if d.type == 65)
    box.set("m_Size", u.vec([e * 2 for e in mesh["extent"]]))
    box.set("m_Center", u.vec(mesh["centre"]))
    return u.save_prefab(ITEMS + "Backpack.prefab", TEMPLATE, head, docs)


if __name__ == "__main__":
    print("Backpack", backpack())
    print("Backpack_Model", model_prefab(ITEMS + "Backpack_Model.prefab", "Backpack"))
    print("Coatrack", model_prefab(u.ART + "Prefabs_world/Coatrack.prefab", "Coatrack"))
