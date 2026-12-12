// Run in the open Editor by unity_prefabs.py (unity command eval_file): registers crops in the open scene and saves it.
var names = new[] { "RainCloud" };
var displays = new[] { "Rain Cloud" };
const string P = "Assets/#User/GrowAGarden/prefabs_crops/", M = "Assets/#User/GrowAGarden/Textures/Market/";
var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
var all = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(b => b != null).ToArray();
MonoBehaviour Find(string type) => all.First(b => b.GetType().Name == type);
bool Has(SerializedProperty l, UnityEngine.Object v) { for (int i = 0; i < l.arraySize; i++) if (l.GetArrayElementAtIndex(i).objectReferenceValue == v) return true; return false; }
UnityEngine.Object Net(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponents<Component>().First(c => c.GetType().Name == "NetworkObject");
int nets = 0, buys = 0, market = 0;

var sn = new SerializedObject(Find("SceneNetworking"));
var list = sn.FindProperty("_networkPrefabs"); var guids = sn.FindProperty("_networkPrefabsGuid");
foreach (var n in names) foreach (var kind in new[] { "Seed_", "Plant_", "Produce_" })
{
    var o = Net(P + kind + n + ".prefab");
    if (Has(list, o)) continue;
    list.arraySize++; guids.arraySize = list.arraySize;
    list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = o;
    guids.GetArrayElementAtIndex(guids.arraySize - 1).stringValue = System.Guid.NewGuid().ToString();
    nets++;
}
sn.ApplyModifiedProperties();

var world = Find("WorldManager");
var carrot = all.First(b => b.gameObject.name == "Buyable_Carrot");
var ws = new SerializedObject(world); var buyables = ws.FindProperty("_buyables");
var asm = carrot.GetType().Assembly;
for (int i = 0; i < names.Length; i++)
{
    var n = names[i];
    var go = carrot.transform.parent.Find("Buyable_" + n)?.gameObject;
    if (go == null) { go = new GameObject("Buyable_" + n); Undo.RegisterCreatedObjectUndo(go, "seed expansion"); go.transform.SetParent(carrot.transform.parent, false); }
    var type = asm.GetType("Vulps22.Test.GrowAGarden.Seeds." + n + "Seed");
    var def = go.GetComponent(type) ?? go.AddComponent(type);
    var ds = new SerializedObject(def);
    ds.FindProperty("displayName").stringValue = displays[i];
    ds.FindProperty("picture").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(M + n + "Seed.png");
    ds.FindProperty("seedPrefab").objectReferenceValue = Net(P + "Seed_" + n + ".prefab");
    ds.ApplyModifiedProperties();
    if (!Has(buyables, def)) { buyables.arraySize++; buyables.GetArrayElementAtIndex(buyables.arraySize - 1).objectReferenceValue = def; buys++; }
}
ws.ApplyModifiedProperties();

var ms = new SerializedObject(Find("DeveloperMarket"));
var items = ms.FindProperty("_items"); var labels = ms.FindProperty("_names"); var pics = ms.FindProperty("_previews");
void Add(UnityEngine.Object o, string label, string pic)
{
    if (Has(items, o)) return;
    int k = items.arraySize; items.arraySize = labels.arraySize = pics.arraySize = k + 1;
    items.GetArrayElementAtIndex(k).objectReferenceValue = o; labels.GetArrayElementAtIndex(k).stringValue = label;
    pics.GetArrayElementAtIndex(k).objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(pic); market++;
}
for (int i = 0; i < names.Length; i++)
{
    Add(Net(P + "Seed_" + names[i] + ".prefab"), displays[i] + " Seed", M + names[i] + "Seed.png");
    Add(Net(P + "Produce_" + names[i] + ".prefab"), displays[i], M + names[i] + ".png");
}
ms.ApplyModifiedProperties();

int trips = 0;
var ts = new SerializedObject(Find("TripManager"));
var plain = ts.FindProperty("_materials"); var twin = ts.FindProperty("_tripMaterials");
foreach (var path in System.IO.Directory.GetFiles("Assets/#User/GrowAGarden/Models/CropKit/manifest~", "*.json"))
foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(System.IO.File.ReadAllText(path), "\"name\": \"([^\"]+)\",\\s*\"colour\""))
{
    var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/#User/GrowAGarden/Materials/" + m.Groups[1].Value + ".mat");
    var t = AssetDatabase.LoadAssetAtPath<Material>("Assets/#User/GrowAGarden/Materials/Trip/" + m.Groups[1].Value + "_Trip.mat");
    if (mat == null || t == null || Has(plain, mat)) continue;
    plain.arraySize++; twin.arraySize = plain.arraySize;
    plain.GetArrayElementAtIndex(plain.arraySize - 1).objectReferenceValue = mat;
    twin.GetArrayElementAtIndex(twin.arraySize - 1).objectReferenceValue = t; trips++;
}
ts.ApplyModifiedProperties();

UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
bool saved = UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
return $"prefabs +{nets} (now {list.arraySize}, guids {guids.arraySize}), buyables +{buys} (now {buyables.arraySize}), market +{market} (now {items.arraySize}), trip +{trips} (now {plain.arraySize}), saved {saved}";
