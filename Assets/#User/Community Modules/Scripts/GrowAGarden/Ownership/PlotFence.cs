using Newtonsoft.Json.Linq;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.Ownership
{
    /// <summary>
    /// A Plot's fence and its wood upgrade (docs/items.md → The fence): three sides, left, back and right, each made full
    /// height and solid by its own key, key.fence_&lt;side&gt;_wood. Every client shows each side from the Plot holder's keys
    /// (plot_keys); the holder's own client counts a session install too, and shows an item point on each side not yet
    /// done, a hologram panel in each of its places. The gap stays open.
    /// </summary>
    public class PlotFence : MonoBehaviour
    {
        private const string PLOT_KEYS = "plot_keys";
        private const string PANEL = "item.fence_panel";
        private const int PANELS = 4;
        private const float THICKNESS = 0.2f;
        private const float ZONE_DEPTH = 1f;

        [SerializeField] private PlotLeaseManager _lease;

        [Tooltip("The fence's sides as seen from the gap: left, back, right. Side n is made solid by key.fence_<n>_wood.")]
        [SerializeField] private Transform[] _sides = System.Array.Empty<Transform>();

        [Tooltip("How many times its low height a solid side stands.")]
        [SerializeField] private float _heightScale = 2f;

        [Tooltip("The item point copied onto each side: requirements, Add Thatch and the drop zone; the holograms are set here.")]
        [SerializeField] private ItemPoint _pointPrefab;

        [Tooltip("What a fence panel looks like: the hologram in each panel's place.")]
        [SerializeField] private GameObject _panelModel;

        private class Side
        {
            public string key;
            public Transform fence;
            public Vector3 low;
            public BoxCollider solid;
            public GameObject point;
            public bool isSolid;
        }

        private Side[] _built;

        /// <summary>The key that makes a side solid: side 0 is the left, key.fence_1_wood.</summary>
        public static string KeyOf(int side) => $"key.fence_{side + 1}_wood";

        private void OnValidate()
        {
            if (_lease == null) _lease = GetComponent<PlotLeaseManager>();
        }

        private void Awake() => PersistenceBridge.Subscribe($"SELECT * FROM {PLOT_KEYS}");

        private void Start()
        {
            Build();
            if (_lease != null) _lease.OwnerChanged += OnOwnerChanged;
            PersistenceBridge.TableChanged += OnTableChanged;
            PersistenceBridge.RoomJoined += Apply;
            PersistenceBridge.PersistenceConnected += Apply;
            PlayerManager.LocalPlayerJoined += OnLocalPlayerJoined;
            InstallSession.Changed += Apply;
            Apply();
        }

        private void OnDestroy()
        {
            if (_lease != null) _lease.OwnerChanged -= OnOwnerChanged;
            PersistenceBridge.TableChanged -= OnTableChanged;
            PersistenceBridge.RoomJoined -= Apply;
            PersistenceBridge.PersistenceConnected -= Apply;
            PlayerManager.LocalPlayerJoined -= OnLocalPlayerJoined;
            InstallSession.Changed -= Apply;
        }

        private void OnOwnerChanged(PlotLeaseManager lease) => Apply();

        private void OnLocalPlayerJoined(string id, string name) => Apply();

        private void OnTableChanged(string table)
        {
            if (table == PLOT_KEYS) Apply();
        }

        /// <summary>A collider for each side, off until it is solid, and the holder's item point for it, hidden until wanted.</summary>
        private void Build()
        {
            if (_lease == null) Logger.Error($"Build() '{gameObject.name}' — no PlotLeaseManager; the fence follows nobody's keys");
            Bounds panel = _panelModel == null ? default : LocalBounds(_panelModel.transform);
            if (_pointPrefab == null || panel.size.x <= 0f) Logger.Warn($"Build() '{gameObject.name}' — no item point or panel model; the fence can't be installed here");
            _built = new Side[_sides.Length];
            for (int i = 0; i < _sides.Length; i++)
            {
                Transform fence = _sides[i];
                if (fence == null) { Logger.Warn($"Build() '{gameObject.name}' — fence side {i + 1} not wired"); continue; }
                Bounds b = LocalBounds(fence);
                var side = new Side { key = KeyOf(i), fence = fence, low = fence.localScale };
                side.solid = fence.gameObject.AddComponent<BoxCollider>();
                side.solid.center = b.center;
                side.solid.size = new Vector3(b.size.x, b.size.y, Mathf.Max(b.size.z, THICKNESS / Mathf.Max(0.01f, Mathf.Abs(fence.localScale.z))));
                side.solid.enabled = false;
                if (_pointPrefab != null && panel.size.x > 0f) side.point = BuildPoint(i, fence, b, panel);
                _built[i] = side;
            }
        }

        /// <summary>
        /// The side's item point, under an inactive holder at the middle of the side: four panel holograms filling the side at
        /// its full height, each turning solid as a panel goes in, and a drop zone the size of the side.
        /// </summary>
        private GameObject BuildPoint(int i, Transform fence, Bounds b, Bounds panel)
        {
            Vector3 s = fence.localScale;
            float length = b.size.x * s.x, height = b.size.y * s.y * _heightScale;

            var holder = new GameObject($"Fence point {i + 1}");
            holder.SetActive(false);
            holder.transform.SetParent(fence.parent, false);
            holder.transform.SetLocalPositionAndRotation(fence.localPosition + fence.localRotation * new Vector3(b.center.x * s.x, b.min.y * s.y, b.center.z * s.z), fence.localRotation);

            ItemPoint point = Instantiate(_pointPrefab, holder.transform);
            point.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            var scale = new Vector3(length / PANELS / panel.size.x, height / panel.size.y, b.size.z * s.z / Mathf.Max(0.001f, panel.size.z));
            var models = new GameObject[PANELS];
            var requires = new string[PANELS];
            var positions = new Vector3[PANELS];
            var scales = new Vector3[PANELS];
            for (int p = 0; p < PANELS; p++)
            {
                var centre = new Vector3((b.min.x + (p + 0.5f) * b.size.x / PANELS - b.center.x) * s.x, height / 2f, 0f);
                models[p] = _panelModel;
                requires[p] = PANEL;
                scales[p] = scale;
                positions[p] = centre - Vector3.Scale(scale, panel.center);
            }
            point.Configure(KeyOf(i), models, requires, positions, scales, WhenFilled.Solid);
            if (point.TryGetComponent(out BoxCollider zone))
            {
                zone.center = new Vector3(0f, height / 2f, 0f);
                zone.size = new Vector3(length, height, ZONE_DEPTH);
            }
            return holder;
        }

        /// <summary>Each side solid or low from its key; the holder's own item points on the sides still to do.</summary>
        private void Apply()
        {
            if (_built == null) return;
            string owner = _lease == null ? null : _lease.OwnerId;
            bool mine = !string.IsNullOrEmpty(owner) && owner == PlayerManager.LocalPlayerId;
            foreach (Side side in _built)
            {
                if (side == null) continue;
                bool solid = !string.IsNullOrEmpty(owner) && (mine ? InstallSession.IsInstalled(side.key) : Holds(owner, side.key));
                if (solid != side.isSolid)
                {
                    side.isSolid = solid;
                    side.fence.localScale = solid ? new Vector3(side.low.x, side.low.y * _heightScale, side.low.z) : side.low;
                    side.solid.enabled = solid;
                    Logger.Info($"Apply() '{gameObject.name}' — {side.key} {(solid ? "solid" : "low")} for '{owner}'");
                }
                if (side.point != null) side.point.SetActive(mine && !solid);
            }
        }

        private static bool Holds(string somniumId, string key)
        {
            foreach (JArray row in PersistenceBridge.Rows(PLOT_KEYS))
                if ((string)row[0] == somniumId && (string)row[1] == key) return true;
            return false;
        }

        /// <summary>The box round every mesh under root, in root's own space: its size before root's scale.</summary>
        private static Bounds LocalBounds(Transform root)
        {
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            bool any = false;
            var bounds = new Bounds();
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Matrix4x4 local = toRoot * filter.transform.localToWorldMatrix;
                Bounds mesh = filter.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = local.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, new Vector3(c & 1, (c >> 1) & 1, (c >> 2) & 1) * 2f - Vector3.one));
                    if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; }
                    else bounds.Encapsulate(corner);
                }
            }
            return bounds;
        }
    }
}
