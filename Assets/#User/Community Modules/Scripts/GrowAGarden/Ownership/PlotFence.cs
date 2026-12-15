using Newtonsoft.Json.Linq;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.Ownership
{
    /// <summary>
    /// A Plot's fence and its wood upgrade (docs/items.md → The fence): three sides, left, back and right. A free Plot has
    /// no fence; a claimed one has a shin-high fence with no collider, and each side stands full height and solid once its
    /// holder has its key, key.fence_&lt;side&gt;_wood. Every client reads the holder's keys from plot_keys; the holder's own
    /// client counts a session install too, and shows an item point on each side not yet done, a hologram plank in each of
    /// its places. The gap stays open.
    /// </summary>
    public class PlotFence : MonoBehaviour
    {
        private const string PLOT_KEYS = "plot_keys";
        private const string PLANK = "item.plank";
        private const int ZONES = 2;
        private const int RAILS = 2;
        private const float THICKNESS = 0.2f;
        private const float ZONE_DEPTH = 1f;
        private const float LABEL_CLEARANCE = 0.3f;

        [SerializeField] private PlotLeaseManager _lease;

        [Tooltip("The fence's sides as seen from the gap: left, back, right. Side n is made solid by key.fence_<n>_wood.")]
        [SerializeField] private Transform[] _sides = System.Array.Empty<Transform>();

        [Tooltip("A side's height before its key, as a share of its full (authored) height: shin-high.")]
        [SerializeField] private float _lowShare = 0.3f;

        [Tooltip("The item point copied onto each side: requirements, Add Thatch and the drop zone; the holograms are set here.")]
        [SerializeField] private ItemPoint _pointPrefab;

        [Tooltip("A plank's model, as the hologram in each plank's place.")]
        [SerializeField] private GameObject _plankModel;

        private class Side
        {
            public string key;
            public Transform fence;
            public Vector3 full;
            public BoxCollider solid;
            public GameObject point;
            public int state = -1;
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
            Bounds plank = _plankModel == null ? default : LocalBounds(_plankModel.transform);
            if (_pointPrefab == null || plank.size.x <= 0f) Logger.Warn($"Build() '{gameObject.name}' — no item point or plank model; the fence can't be installed here");
            _built = new Side[_sides.Length];
            for (int i = 0; i < _sides.Length; i++)
            {
                Transform fence = _sides[i];
                if (fence == null) { Logger.Warn($"Build() '{gameObject.name}' — fence side {i + 1} not wired"); continue; }
                Bounds b = LocalBounds(fence);
                var side = new Side { key = KeyOf(i), fence = fence, full = fence.localScale };
                side.solid = fence.gameObject.AddComponent<BoxCollider>();
                side.solid.center = b.center;
                side.solid.size = new Vector3(b.size.x, b.size.y, Mathf.Max(b.size.z, THICKNESS / Mathf.Max(0.01f, Mathf.Abs(fence.localScale.z))));
                side.solid.enabled = false;
                if (_pointPrefab != null && plank.size.x > 0f) side.point = BuildPoint(i, fence, b, plank);
                _built[i] = side;
            }
        }

        /// <summary>
        /// The side's item point, under an inactive holder at the middle of the side: in each of its two placement zones, two
        /// plank holograms as rails at the full fence's height, each turning solid as a plank goes in; the requirements and
        /// Add buttons above the full fence; and a drop zone the size of the side.
        /// </summary>
        private GameObject BuildPoint(int i, Transform fence, Bounds b, Bounds plank)
        {
            Vector3 s = fence.localScale;
            float length = b.size.x * s.x, height = b.size.y * s.y;

            var holder = new GameObject($"Fence point {i + 1}");
            holder.SetActive(false);
            holder.transform.SetParent(fence.parent, false);
            holder.transform.SetLocalPositionAndRotation(fence.localPosition + fence.localRotation * new Vector3(b.center.x * s.x, b.min.y * s.y, b.center.z * s.z), fence.localRotation);

            ItemPoint point = Instantiate(_pointPrefab, holder.transform);
            point.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (Transform shown in point.transform) shown.localPosition += Vector3.up * (height + LABEL_CLEARANCE);
            var scale = new Vector3(length / ZONES / plank.size.x, 1f, 1f);
            int count = ZONES * RAILS;
            var models = new GameObject[count];
            var requires = new string[count];
            var positions = new Vector3[count];
            var scales = new Vector3[count];
            for (int zone = 0, n = 0; zone < ZONES; zone++)
                for (int rail = 0; rail < RAILS; rail++, n++)
                {
                    var centre = new Vector3((b.min.x + (zone + 0.5f) * b.size.x / ZONES - b.center.x) * s.x, height * (rail + 1) / (RAILS + 1), 0f);
                    models[n] = _plankModel;
                    requires[n] = PLANK;
                    scales[n] = scale;
                    positions[n] = centre - Vector3.Scale(scale, plank.center);
                }
            point.Configure(KeyOf(i), models, requires, positions, scales, WhenFilled.Solid);
            if (point.TryGetComponent(out BoxCollider zoneBox))
            {
                zoneBox.center = new Vector3(0f, height / 2f, 0f);
                zoneBox.size = new Vector3(length, height, ZONE_DEPTH);
            }
            return holder;
        }

        /// <summary>No fence on a free Plot; each side low or solid from its key; the holder's own item points on the sides still to do.</summary>
        private void Apply()
        {
            if (_built == null) return;
            string owner = _lease == null ? null : _lease.OwnerId;
            bool claimed = !string.IsNullOrEmpty(owner);
            bool mine = claimed && owner == PlayerManager.LocalPlayerId;
            foreach (Side side in _built)
            {
                if (side == null) continue;
                bool solid = claimed && (mine ? InstallSession.IsInstalled(side.key) : Holds(owner, side.key));
                int state = !claimed ? 0 : solid ? 2 : 1;
                if (state != side.state)
                {
                    side.state = state;
                    side.fence.gameObject.SetActive(claimed);
                    side.fence.localScale = solid ? side.full : new Vector3(side.full.x, side.full.y * _lowShare, side.full.z);
                    side.solid.enabled = solid;
                    Logger.Info($"Apply() '{gameObject.name}' — {side.key} {(state == 0 ? "no fence" : solid ? "solid" : "low")}{(claimed ? $" for '{owner}'" : "")}");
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
