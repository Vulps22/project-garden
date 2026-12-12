using System.Collections;
using System.Collections.Generic;
using Fusion;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.Warehouse
{
    /// <summary>
    /// The warehouse shed on a Garden (docs/warehouse-interior.md). Everyone sees the same small derelict shed. A player who
    /// holds the warehouse key sees its door open and the boards gone on every shed, and the shed nearest them holds their
    /// interior: local scenery built from their bays, which nobody else has. Given the key while here, they watch it happen:
    /// the boards fall and fade, the door swings open.
    ///
    /// The interior is a grid of 1 m tiles behind the door, growing away from the plot beside it: a walkway along the front
    /// wall, then rows of tiles counted left to right (door end to far end), up to 11 wide, and further rows back. Shelf
    /// runs go front to back on every other column; a row not yet full is made up with aisle tiles, so the room is always a
    /// rectangle. From outside it shows only through the doorway (a stencil mask, GrowAGarden/WarehouseDoorMask and
    /// GrowAGarden/WarehouseInterior); the shed is hollow, so its own walls never hide it from inside the door.
    /// </summary>
    public class WarehouseShed : MonoBehaviour
    {
        private const string KEY = "key.warehouse";
        private const string STORED = "my_warehouse";
        private const int BOXES_PER_BAY = 8;
        private const float SHOWN_SIZE = 0.45f;   // a stored item is shrunk to fit its 0.5 m box if bigger
        private const float BOX_FACE = 0.48f;     // a box's trigger and its stored item's collider, across
        private const float BOX_DEPTH = 0.6f;     // and front to back: 5 cm proud of the shelf's 0.5 m collider each side, so they are met first
        private const float BOX_FLOOR = 0.25f;    // from a box's centre down to its shelf board, where a stored item sits
        private const int MAX_WIDTH = 11;
        private const int MAX_ROWS = 10;
        private const float STOREY = 3f;
        private const float DOOR_HALF = 0.825f;
        private const float DOOR_HEIGHT = 2.92f;
        private const float NEAR = 40f;
        private const float NEAR_STEP = 5f;   // which shed is nearest is asked again each time the player crosses this grid
        private const float DOOR_OPEN_DEGREES = -90f;   // hinged away from the plot: open, it lies along the buy zone's fence
        private const float LAMP_RANGE = 6f;
        private const float LAMP_INTENSITY = 2.5f;
        private const float DOOR_DELAY = 0.35f;
        private const float DOOR_SECONDS = 1.2f;
        private const float BOARDS_REST = 2.5f;
        private const float BOARDS_FADE = 1.5f;
        private const float WEDGE_DEGREES = -12f;
        private const float WEDGE_SECONDS = 0.6f;
        private const string HAMMER = "item.hammer";
        private const string CROWBAR = "item.crowbar";
        private const string PLANK = "item.plank";
        private static readonly int StencilComp = Shader.PropertyToID("_StencilComp");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        [Header("Tiles (Models/Warehouse)")]
        [SerializeField] private GameObject _shelf;
        [SerializeField] private GameObject _aisle;
        [SerializeField] private GameObject _wall;
        [SerializeField] private GameObject _doorWall;
        [SerializeField] private GameObject _roof;

        [Header("Materials")]
        [Tooltip("GrowAGarden/WarehouseInterior, the planks' colour: the interior shows only through the doorway mask.")]
        [SerializeField] private Material _interiorWood;
        [Tooltip("GrowAGarden/WarehouseInterior, the frame timber's colour.")]
        [SerializeField] private Material _interiorFrame;
        [Tooltip("GrowAGarden/WarehouseDoorMask: the doorway, marking where the interior may show.")]
        [SerializeField] private Material _doorMask;
        [Tooltip("A plank's material, transparent, for fading it away once it has fallen.")]
        [SerializeField] private Material _boardsFade;

        [Header("The shed")]
        [Tooltip("The door leaf, pivoting on its hinge: opened for a player who holds the warehouse key.")]
        [SerializeField] private Transform _door;
        [Tooltip("The planks nailed across the doorway, top first: a hammer put into the door takes each off.")]
        [SerializeField] private GameObject[] _planks = System.Array.Empty<GameObject>();
        [Tooltip("The item point in front of the door: key.warehouse, holograms of the hammers and the crowbar.")]
        [SerializeField] private ItemPoint _doorPoint;
        [Tooltip("The item point for the next bay (warehouse.bay): placed in the interior's next cell, a column of plank holograms.")]
        [SerializeField] private ItemPoint _bayPoint;
        [Tooltip("The shed's walls and roof: hidden while its owner is inside, where the interior takes their place.")]
        [SerializeField] private Renderer _body;
        [Tooltip("The shed's side, back and roof colliders: off where this shed holds the interior, so its owner can walk in.")]
        [SerializeField] private Collider[] _bodyColliders;

        private static readonly List<WarehouseShed> _sheds = new List<WarehouseShed>();

        /// <summary>The shed whose interior the local camera is in, or null. What stands in the interior's space hides while it is set.</summary>
        public static WarehouseShed ViewIn { get; private set; }

        /// <summary>The shed whose interior the local player's body is in, or null. What stands in the interior's space stops colliding while it is set.</summary>
        public static WarehouseShed BodyIn { get; private set; }

        /// <summary>ViewIn or BodyIn changed.</summary>
        public static event System.Action InsideChanged;

        private static void SetIn(WarehouseShed shed, bool inside, bool view)
        {
            WarehouseShed now = view ? ViewIn : BodyIn;
            WarehouseShed next = inside ? shed : now == shed ? null : now;
            if (next == now) return;
            if (view) ViewIn = next; else BodyIn = next;
            InsideChanged?.Invoke();
        }

        private Transform _interior;
        private Material _wood;
        private Material _frame;
        private int _builtBays = -1;
        private int _width;
        private int _rows;
        private bool _known;
        private bool _open;
        private bool _bodyInside;
        private bool _drawnInside;
        private Collider[] _interiorColliders = System.Array.Empty<Collider>();
        private Vector3[] _plankAt;
        private Quaternion[] _plankTurn;
        private Material[][][] _plankMaterials;
        private Coroutine[] _falling;
        private Coroutine _unlocking;
        private Coroutine _wedging;
        private GameObject _backdrop;
        private readonly Dictionary<uint, ShelfBox> _boxes = new Dictionary<uint, ShelfBox>();
        private readonly Dictionary<uint, (string item, GameObject shown)> _shown = new Dictionary<uint, (string, GameObject)>();
        private Transform _stored;

        private void OnEnable()
        {
            _sheds.Add(this);
            PersistenceBridge.KeysChanged += Refresh;
            PersistenceBridge.RoomJoined += Refresh;
            PersistenceBridge.LocalPlayerChanged += Refresh;
            PersistenceBridge.TableChanged += OnTableChanged;
            PlayerTracker.Watch("WarehouseShed", PlayerTracker.Grid(NEAR_STEP), OnPlayerMoved);
            PlayerTracker.Watch("WarehouseShed body", p => Key(p), OnBodyMoved);
            PlayerTracker.WatchCamera("WarehouseShed view", p => Key(p), OnViewMoved);
            Seed.LocalReleased += OnSeedReleased;
            InstallSession.Changed += Refresh;
            if (_doorPoint != null) _doorPoint.Progressed += OnDoorProgressed;
        }

        private void OnDisable()
        {
            _sheds.Remove(this);
            PersistenceBridge.KeysChanged -= Refresh;
            PersistenceBridge.RoomJoined -= Refresh;
            PersistenceBridge.LocalPlayerChanged -= Refresh;
            PersistenceBridge.TableChanged -= OnTableChanged;
            PlayerTracker.Unwatch(OnPlayerMoved);
            PlayerTracker.Unwatch(OnBodyMoved);
            PlayerTracker.Unwatch(OnViewMoved);
            Seed.LocalReleased -= OnSeedReleased;
            InstallSession.Changed -= Refresh;
            if (_doorPoint != null) _doorPoint.Progressed -= OnDoorProgressed;
        }

        /// <summary>A seed this player let go of inside one of their shelf boxes is stored there. Nothing is stored while still held.</summary>
        private void OnSeedReleased(Seed seed)
        {
            if (_interior == null || seed == null) return;
            Vector3 at = seed.transform.position;
            foreach (ShelfBox box in _boxes.Values)
                if (box.Holds(at)) { box.Store(seed); return; }
        }

        private void OnTableChanged(string table)
        {
            if (table == STORED) ShowStored();
        }

        private void Awake()
        {
            PersistenceBridge.Subscribe($"SELECT * FROM {STORED}");
            int n = _planks.Length;
            _plankAt = new Vector3[n];
            _plankTurn = new Quaternion[n];
            _plankMaterials = new Material[n][][];
            _falling = new Coroutine[n];
            for (int i = 0; i < n; i++)
            {
                if (_planks[i] == null) continue;
                _plankAt[i] = _planks[i].transform.localPosition;
                _plankTurn[i] = _planks[i].transform.localRotation;
                Renderer[] renderers = _planks[i].GetComponentsInChildren<Renderer>();
                _plankMaterials[i] = new Material[renderers.Length][];
                for (int k = 0; k < renderers.Length; k++) _plankMaterials[i][k] = renderers[k].sharedMaterials;
            }
            if (_bayPoint != null) _bayPoint.gameObject.SetActive(false);
        }

        private void Start()
        {
            Refresh();
        }

        private void OnDestroy()
        {
            if (_wood != null) Destroy(_wood);
            if (_frame != null) Destroy(_frame);
            if (_backdrop != null) Destroy(_backdrop.GetComponent<Renderer>().sharedMaterial);
        }

        /// <summary>
        /// Takes the key from the database. The first reading, once this client's join has committed, only sets the shed as it
        /// is; a key arriving after that is an unlock, and plays.
        /// </summary>
        private void Refresh()
        {
            bool joined = PersistenceBridge.IsConnected && PersistenceBridge.LocalPlayer.Exists;
            if (!joined && !InstallSession.IsInstalled(KEY)) return;   // keys are read only once joined; a session install needs no join
            bool has = PersistenceBridge.HasKey(KEY) || InstallSession.IsInstalled(KEY);
            if (!_known)
            {
                _known = true;
                Snap(has);
            }
            else if (has != _open)
            {
                if (has) Unlock();
                else Snap(false);
            }
            else if (!_open) Settle();
            CheckNearest();
        }

        private void CheckNearest()
        {
            PersistedPlayer player = PersistenceBridge.LocalPlayer;
            int bays = _open && player.Exists && IsNearest() ? Mathf.Clamp(InstallCost.Bays, 0, MAX_WIDTH * MAX_ROWS) : -1;
            if (bays != _builtBays)
            {
                Build(bays);
                PlaceBayPoint(bays);
                PlayerTracker.Recheck(OnBodyMoved);   // the interior moved under where the player already is
                PlayerTracker.Recheck(OnViewMoved);
            }
            Backdrop(_open && _interior == null);
        }

        /// <summary>
        /// An open shed with nobody's interior behind it (not the nearest, or too far): the shed is hollow, so without this the
        /// doorway would show straight through it. A dark wall just inside the door instead.
        /// </summary>
        private void Backdrop(bool show)
        {
            if (!show) { if (_backdrop != null) _backdrop.SetActive(false); return; }
            if (_backdrop == null)
            {
                _backdrop = Quad("Backdrop", transform, -0.3f, new Material(_interiorFrame));
                _backdrop.GetComponent<Renderer>().sharedMaterial.SetFloat(StencilComp, (float)UnityEngine.Rendering.CompareFunction.Always);
            }
            _backdrop.SetActive(true);
        }

        /// <summary>Asked again each time the player crosses the near grid: whether this is still the shed nearest them.</summary>
        private void OnPlayerMoved(Vector3 at) => CheckNearest();

        private const int OUTSIDE = 0, APPROACH = 1, DOORWAY = 2, INTERIOR = 3;
        private const float APPROACH_DEPTH = 0.6f;   // in front of the door: deep enough that walking or flying in cannot skip it in a frame

        /// <summary>
        /// Where a point is, as the body and view watchers key on it: outside, in front of the door, in the door frame, or in
        /// the interior's space. With no interior, always outside.
        /// </summary>
        private int Band(Vector3 world)
        {
            if (_interior == null) return OUTSIDE;
            Vector3 local = transform.InverseTransformPoint(world);
            if (local.y > 2f * STOREY) return OUTSIDE;
            bool atDoor = Mathf.Abs(local.x) < DOOR_HALF && local.y < DOOR_HEIGHT + 0.5f;
            if (atDoor && local.z >= 0.05f && local.z < APPROACH_DEPTH) return APPROACH;
            if (atDoor && local.z < 0.05f && local.z > -0.5f) return DOORWAY;
            return local.x < 1f && local.x > 1f - _width && local.z < 0f && local.z > -(_rows + 1) ? INTERIOR : OUTSIDE;
        }

        private Vector2Int Key(Vector3 world) => new Vector2Int(Band(world), 0);

        /// <summary>
        /// The warehouse is only entered through its door: passing in front of it or through its frame sets this, and being
        /// anywhere else outside clears it. Flying into the interior's space through a wall leaves it unset, and the player is
        /// simply in the open air behind the shed.
        /// </summary>
        private bool _entered;

        /// <summary>
        /// Physics follows the body (the head): the interior's walls, floor and shelves are solid only while the player is in
        /// (through the door), and the shed's own sides and back only while they are not. Otherwise the interior's walls would
        /// stand invisible in the air behind the shed for anyone flying past.
        /// </summary>
        private void OnBodyMoved(Vector3 at)
        {
            int band = Band(at);
            if (band == APPROACH || band == DOORWAY) _entered = true;
            else if (band == OUTSIDE) _entered = false;
            bool inside = band == DOORWAY || (band == INTERIOR && _entered);
            if (inside != _bodyInside)
            {
                _bodyInside = inside;
                WarehousePresence.SetLocalInside(inside);
                SetIn(this, inside, false);
                foreach (Collider c in _interiorColliders) if (c != null) c.enabled = inside;
                foreach (Collider c in _bodyColliders) if (c != null) c.enabled = !inside;
            }
            ApplyView();
        }

        private void OnViewMoved(Vector3 at) => ApplyView();

        /// <summary>
        /// What is drawn follows the camera, not the player: a 2D player's camera stands behind their head, so it can be
        /// outside while they are in. The interior draws in full, and the shed's own walls go, only while the camera is in its
        /// frame or its space and the player came in through the door; otherwise it shows through the doorway only.
        /// </summary>
        private void ApplyView()
        {
            if (_interior == null) return;
            int band = PlayerTracker.HasCamera ? Band(PlayerTracker.CameraPosition) : OUTSIDE;
            bool inside = _entered && (band == DOORWAY || band == INTERIOR);
            if (inside == _drawnInside) return;
            _drawnInside = inside;
            if (_bayPoint != null) _bayPoint.gameObject.SetActive(inside && _builtBays >= 0 && _builtBays < MAX_WIDTH * MAX_ROWS);
            SetIn(this, inside, true);
            if (_body != null) _body.enabled = !inside;
            if (_stored != null) _stored.gameObject.SetActive(inside);
            var comp = (float)(inside ? UnityEngine.Rendering.CompareFunction.Always : UnityEngine.Rendering.CompareFunction.Equal);
            _wood.SetFloat(StencilComp, comp);
            _frame.SetFloat(StencilComp, comp);
        }

        private bool IsNearest()
        {
            Transform head = PlayerManager.LocalPlayerHead;
            if (head == null) return false;
            float mine = (head.position - transform.position).sqrMagnitude;
            if (mine > NEAR * NEAR) return false;
            foreach (WarehouseShed other in _sheds)
                if (other != this && (head.position - other.transform.position).sqrMagnitude < mine) return false;
            return true;
        }

        // ── The door ──────────────────────────────────────────────────────────────

        /// <summary>Open or shut at once, with no show: how the shed is found, and a key taken away. Shut, it shows the progress.</summary>
        private void Snap(bool open)
        {
            if (_unlocking != null) StopCoroutine(_unlocking);
            _unlocking = null;
            _open = open;
            Backdrop(open && _interior == null);
            for (int i = 0; i < _planks.Length; i++)
            {
                ResetPlank(i);
                if (_planks[i] != null) _planks[i].SetActive(!open && i >= HammersIn);
            }
            if (_door != null) _door.localRotation = Quaternion.Euler(0f, open ? DOOR_OPEN_DEGREES : Wedge, 0f);
        }

        /// <summary>The key has just been given: any plank still nailed on drops and fades, and the door swings open. Only this player sees it.</summary>
        private void Unlock()
        {
            _open = true;
            Backdrop(_interior == null);
            Logger.Info($"Unlock() '{gameObject.name}' — the warehouse key arrived; opening");
            if (_unlocking != null) StopCoroutine(_unlocking);
            _unlocking = StartCoroutine(Unlocking());
        }

        private IEnumerator Unlocking()
        {
            for (int i = 0; i < _planks.Length; i++)
                if (_planks[i] != null && _planks[i].activeSelf && _falling[i] == null) _falling[i] = StartCoroutine(Drop(i));
            yield return new WaitForSeconds(DOOR_DELAY);
            float from = _door != null ? Mathf.DeltaAngle(0f, _door.localEulerAngles.y) : 0f;
            for (float t = 0f; t < DOOR_SECONDS; t += Time.deltaTime)
            {
                if (_door != null) _door.localRotation = Quaternion.Euler(0f, Mathf.Lerp(from, DOOR_OPEN_DEGREES, Mathf.SmoothStep(0f, 1f, t / DOOR_SECONDS)), 0f);
                yield return null;
            }
            if (_door != null) _door.localRotation = Quaternion.Euler(0f, DOOR_OPEN_DEGREES, 0f);
            _unlocking = null;
        }

        /// <summary>How many hammers this player has put into the door: each takes a plank off, the top one first.</summary>
        private int HammersIn => _doorPoint == null ? 0 : (int)Mathf.Min(_planks.Length, _doorPoint.Has(HAMMER));

        /// <summary>Where the shut door rests: wedged a fraction open once the crowbar is in and both planks are off.</summary>
        private float Wedge => HammersIn >= _planks.Length && _doorPoint != null && _doorPoint.Has(CROWBAR) > 0 ? WEDGE_DEGREES : 0f;

        /// <summary>The shut door as its progress stands, for progress that arrived without a part going in (a join, a reconnect).</summary>
        private void Settle()
        {
            for (int i = 0; i < _planks.Length; i++)
                if (_planks[i] != null && _falling[i] == null) _planks[i].SetActive(i >= HammersIn);
            if (_wedging == null && _door != null) _door.localRotation = Quaternion.Euler(0f, Wedge, 0f);
        }

        /// <summary>A part has gone into the door: a hammer takes the next plank off, the crowbar wedges the door once they are off.</summary>
        private void OnDoorProgressed(ItemPoint point, string requiresId, long have)
        {
            if (_open) return;
            if (requiresId == HAMMER)
                for (int i = 0; i < HammersIn; i++)
                    if (_planks[i] != null && _planks[i].activeSelf && _falling[i] == null) _falling[i] = StartCoroutine(Drop(i));
            if (Wedge != 0f && _door != null && Mathf.Abs(Mathf.DeltaAngle(_door.localEulerAngles.y, Wedge)) > 0.5f)
            {
                if (_wedging != null) StopCoroutine(_wedging);
                _wedging = StartCoroutine(Wedging());
            }
        }

        private IEnumerator Wedging()
        {
            yield return new WaitForSeconds(DOOR_DELAY);
            for (float t = 0f; t < WEDGE_SECONDS; t += Time.deltaTime)
            {
                if (_door != null && !_open) _door.localRotation = Quaternion.Euler(0f, Wedge * Mathf.SmoothStep(0f, 1f, t / WEDGE_SECONDS), 0f);
                yield return null;
            }
            if (_door != null && !_open) _door.localRotation = Quaternion.Euler(0f, Wedge, 0f);
            _wedging = null;
        }

        /// <summary>A plank comes away from the door, falls, rests, fades and is gone.</summary>
        private IEnumerator Drop(int i)
        {
            GameObject plank = _planks[i];
            ResetPlank(i);
            plank.SetActive(true);
            plank.AddComponent<BoxCollider>();
            Rigidbody body = plank.AddComponent<Rigidbody>();
            body.linearVelocity = transform.forward * 1.1f + Vector3.up * 0.4f;
            body.angularVelocity = transform.right * Random.Range(-1.5f, 1.5f) + transform.forward * Random.Range(-1f, 1f);
            yield return new WaitForSeconds(BOARDS_REST);
            if (_boardsFade != null)
            {
                var fade = new Material(_boardsFade);
                foreach (Renderer renderer in plank.GetComponentsInChildren<Renderer>())
                {
                    var faded = new Material[renderer.sharedMaterials.Length];
                    for (int k = 0; k < faded.Length; k++) faded[k] = fade;
                    renderer.sharedMaterials = faded;
                }
                Color colour = fade.GetColor(BaseColor);
                for (float t = 0f; t < BOARDS_FADE; t += Time.deltaTime)
                {
                    colour.a = 1f - t / BOARDS_FADE;
                    fade.SetColor(BaseColor, colour);
                    yield return null;
                }
                Destroy(fade);
            }
            plank.SetActive(false);
            ResetPlank(i);
            _falling[i] = null;
        }

        /// <summary>A plank as placed: back across the doorway, no physics, its own materials.</summary>
        private void ResetPlank(int i)
        {
            GameObject plank = _planks[i];
            if (plank == null) return;
            if (_falling[i] != null && !plank.activeSelf) { StopCoroutine(_falling[i]); _falling[i] = null; }
            if (plank.TryGetComponent(out Rigidbody body)) Destroy(body);
            if (plank.TryGetComponent(out BoxCollider collider)) Destroy(collider);
            plank.transform.SetLocalPositionAndRotation(_plankAt[i], _plankTurn[i]);
            Renderer[] renderers = plank.GetComponentsInChildren<Renderer>();
            for (int k = 0; k < renderers.Length; k++) renderers[k].sharedMaterials = _plankMaterials[i][k];
        }

        // ── The next bay ──────────────────────────────────────────────────────────

        /// <summary>
        /// The bay point stands in the room's next cell, left as floor, with a hologram plank for each plank the bay needs. It
        /// shows only from inside: it is not behind the doorway's mask, so from outside it would float through the walls.
        /// </summary>
        private void PlaceBayPoint(int bays)
        {
            if (_bayPoint == null) return;
            if (_interior == null || bays >= MAX_WIDTH * MAX_ROWS) { _bayPoint.gameObject.SetActive(false); return; }
            int width = Mathf.Clamp(bays + 1, 2, MAX_WIDTH);
            _bayPoint.transform.SetPositionAndRotation(_interior.TransformPoint(Cell(bays % width, bays / width + 1)), _interior.rotation * Quaternion.Euler(0f, 180f, 0f));
            _bayPoint.SetStack(PLANK, (int)Mathf.Min(int.MaxValue, InstallSession.Needs(InstallCost.WAREHOUSE_BAY, PLANK)));
            _bayPoint.gameObject.SetActive(_drawnInside);
        }

        // ── The interior ──────────────────────────────────────────────────────────

        /// <summary>Builds this player's interior from their bays: 0 is the walkway alone. -1 takes it down.</summary>
        private void Build(int bays)
        {
            double started = Time.realtimeSinceStartupAsDouble;
            if (_interior != null) Destroy(_interior.gameObject);
            _interior = null;
            _builtBays = bays;
            if (_bodyInside) WarehousePresence.SetLocalInside(false);
            _bodyInside = false;
            _drawnInside = false;
            SetIn(this, false, false);
            SetIn(this, false, true);
            _interiorColliders = System.Array.Empty<Collider>();
            _boxes.Clear();
            _shown.Clear();
            _stored = null;
            if (_body != null) _body.enabled = true;
            foreach (Collider c in _bodyColliders) if (c != null) c.enabled = true;
            Backdrop(_open && bays < 0);
            if (bays < 0) { _entered = false; return; }

            if (_wood == null) _wood = new Material(_interiorWood);
            if (_frame == null) _frame = new Material(_interiorFrame);
            var outside = (float)UnityEngine.Rendering.CompareFunction.Equal;
            _wood.SetFloat(StencilComp, outside);
            _frame.SetFloat(StencilComp, outside);

            int room = Mathf.Min(bays + 1, MAX_WIDTH * MAX_ROWS);   // one cell more than the bays: the next bay's, left as floor
            _width = Mathf.Clamp(room, 2, MAX_WIDTH);
            _rows = Mathf.CeilToInt(room / (float)_width);
            _interior = new GameObject("Interior").transform;
            _interior.SetParent(transform, false);

            for (int r = 0; r <= _rows; r++)
                for (int c = 0; c < _width; c++)
                {
                    int index = (r - 1) * _width + c;
                    bool shelf = r > 0 && index < bays && c % 2 == 0;
                    GameObject tile = Place(shelf ? _shelf : _aisle, Cell(c, r), shelf ? 90f : 0f, shelf);
                    if (shelf && tile != null) AddBoxes(tile, index);
                }

            for (int layer = 0; layer < 2; layer++)
            {
                float y = layer * STOREY;
                for (int c = 0; c < _width; c++)
                {
                    if (layer > 0 || c > 1) Place(_wall, Cell(c, 0) + Vector3.up * y, 180f);
                    Place(_wall, Cell(c, _rows) + Vector3.up * y, 0f);
                }
                for (int r = 0; r <= _rows; r++)
                {
                    Place(_wall, Cell(0, r) + Vector3.up * y, -90f);
                    Place(_wall, Cell(_width - 1, r) + Vector3.up * y, 90f);
                }
            }
            Place(_doorWall, new Vector3(0f, 0f, -0.5f), 180f);
            for (int r = 0; r <= _rows; r++)
                for (int c = 0; c < _width; c++)
                    Place(_roof, Cell(c, r) + Vector3.up * STOREY, 0f);

            Shell();
            Lamps();
            Mask();
            _stored = new GameObject("Stored").transform;
            _stored.SetParent(_interior, false);
            _stored.gameObject.SetActive(false);
            ShowStored();
            _interiorColliders = _interior.GetComponentsInChildren<Collider>(true);
            foreach (Collider c in _interiorColliders) c.enabled = false;
            Logger.Info($"Build() '{gameObject.name}' — warehouse interior: {bays} bays, {_width} wide, {_rows} rows behind the walkway, built in {(Time.realtimeSinceStartupAsDouble - started) * 1000.0:F1} ms");
        }

        // ── The shelves ───────────────────────────────────────────────────────────

        /// <summary>
        /// A shelf tile's eight boxes (its Socket_0 to Socket_7, from Warehouse.blender.py), numbered bay × 8 + box: a bay's
        /// number never changes as the warehouse grows, so a stored item is always found on the same box. Each takes what
        /// is put in it (ShelfBox); its trigger stands 5 cm proud of the shelf, front and back, so it is met first.
        /// </summary>
        private void AddBoxes(GameObject tile, int bay)
        {
            for (int n = 0; n < BOXES_PER_BAY; n++)
            {
                Transform at = tile.transform.Find("Socket_" + n);
                if (at == null) { Logger.Warn($"AddBoxes() '{gameObject.name}' — shelf tile has no Socket_{n}"); continue; }
                var trigger = at.gameObject.AddComponent<BoxCollider>();
                trigger.isTrigger = true;
                trigger.size = new Vector3(BOX_FACE, BOX_FACE, BOX_DEPTH);
                ShelfBox box = at.gameObject.AddComponent<ShelfBox>();
                box.Init((uint)(bay * BOXES_PER_BAY + n));
                _boxes[box.Socket] = box;
            }
        }

        /// <summary>Shows what this player has stored, from their warehouse rows, on the boxes built; only while inside.</summary>
        private void ShowStored()
        {
            if (_interior == null || _stored == null) return;
            var rows = new Dictionary<uint, string>();
            foreach (JArray row in PersistenceBridge.Rows(STORED)) rows[(uint)(long)row[2]] = (string)row[3];

            var gone = new List<uint>();
            foreach (var pair in _shown)
                if (!rows.TryGetValue(pair.Key, out string item) || item != pair.Value.item) gone.Add(pair.Key);
            foreach (uint socket in gone)
            {
                GameObject shown = _shown[socket].shown;
                bool leaving = shown != null && shown.TryGetComponent(out StoredItem item) && item.Taking;
                if (shown != null && !leaving) Destroy(shown);   // one on its way out stays in the hand until the real one arrives
                _shown.Remove(socket);
            }

            foreach (var pair in _boxes) pair.Value.Filled = rows.ContainsKey(pair.Key);
            foreach (var row in rows)
            {
                if (_shown.ContainsKey(row.Key) || !_boxes.TryGetValue(row.Key, out ShelfBox box)) continue;
                GameObject shown = Show(row.Value, box.transform);
                if (shown != null)
                {
                    NetworkObject prefab = WarehouseCourier.PrefabFor(row.Value);
                    var like = prefab == null ? null : prefab.GetComponentInChildren<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>(true);
                    shown.AddComponent<StoredItem>().Init(row.Key, row.Value, BOX_FACE, BOX_DEPTH, like);
                }
                _shown[row.Key] = (row.Value, shown);
            }
        }

        /// <summary>
        /// A stored item as scenery: the prefab's meshes only, nothing networked (StoredItem makes it grabbable), shrunk to fit its box when it is
        /// bigger, standing on the box's shelf board.
        /// </summary>
        private GameObject Show(string itemId, Transform at)
        {
            NetworkObject prefab = WarehouseCourier.PrefabFor(itemId);
            if (prefab == null) { Logger.Warn($"Show() '{gameObject.name}' — no prefab for stored '{itemId}'"); return null; }

            var shown = new GameObject($"Stored {itemId}");
            shown.transform.SetParent(_stored, false);
            shown.transform.SetPositionAndRotation(at.position, at.rotation);
            var fit = new GameObject("Fit").transform;
            fit.SetParent(shown.transform, false);

            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            bool any = false;
            var bounds = new Bounds();
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || !filter.TryGetComponent(out MeshRenderer source) || !source.enabled) continue;
                Matrix4x4 local = toRoot * filter.transform.localToWorldMatrix;
                var part = new GameObject(filter.name, typeof(MeshFilter), typeof(MeshRenderer));
                part.transform.SetParent(fit, false);
                part.transform.localPosition = local.GetPosition();
                part.transform.localRotation = local.rotation;
                part.transform.localScale = local.lossyScale;
                part.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var renderer = part.GetComponent<MeshRenderer>();
                renderer.sharedMaterials = source.sharedMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                Bounds b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = local.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1) * 2f - Vector3.one));
                    if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; }
                    else bounds.Encapsulate(corner);
                }
            }

            float largest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            float scale = largest > SHOWN_SIZE ? SHOWN_SIZE / largest : 1f;
            fit.localScale = Vector3.one * scale;
            fit.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z) * scale + Vector3.down * BOX_FLOOR;
            return shown;
        }

        /// <summary>The doorway, just outside the door frame: where the interior may be seen from outside.</summary>
        private void Mask() => Quad("Doorway", _interior, 0.08f, _doorMask);

        /// <summary>A doorway-sized quad facing out of the door, z metres in front of the door's plane.</summary>
        private static GameObject Quad(string name, Transform parent, float z, Material material)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[]
            {
                new Vector3(-DOOR_HALF, 0f, z), new Vector3(DOOR_HALF, 0f, z),
                new Vector3(-DOOR_HALF, DOOR_HEIGHT, z), new Vector3(DOOR_HALF, DOOR_HEIGHT, z),
            };
            mesh.triangles = new[] { 0, 1, 2, 1, 3, 2 };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.RecalculateBounds();
            var quad = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            quad.transform.SetParent(parent, false);
            quad.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = quad.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return quad;
        }

        /// <summary>The centre of a cell on the floor: column c from the door end, row r back from the front wall (0 is the walkway).</summary>
        private static Vector3 Cell(int c, int r) => new Vector3(0.5f - c, 0f, -(r + 0.5f));

        private GameObject Place(GameObject tile, Vector3 at, float yaw, bool solid = false)
        {
            if (tile == null) return null;
            GameObject placed = Instantiate(tile, _interior);
            placed.transform.localPosition = at;
            placed.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            foreach (Renderer renderer in placed.GetComponentsInChildren<Renderer>())
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    materials[i] = materials[i] != null && materials[i].name.Contains("Frame") ? _frame : _wood;
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            if (!solid) return placed;
            var box = placed.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.14f, 0f);
            box.size = new Vector3(1f, 2.28f, 0.5f);
            return placed;
        }

        /// <summary>One collider for the floor and one per wall, the front wall less its doorway.</summary>
        private void Shell()
        {
            float east = 1f, west = 1f - _width, back = -(_rows + 1), height = 2f * STOREY;
            Box(new Vector3((east + west) / 2f, -0.04f, back / 2f), new Vector3(_width, 0.08f, -back));
            Box(new Vector3(east + 0.05f, height / 2f, back / 2f), new Vector3(0.1f, height, -back));
            Box(new Vector3(west - 0.05f, height / 2f, back / 2f), new Vector3(0.1f, height, -back));
            Box(new Vector3((east + west) / 2f, height / 2f, back - 0.05f), new Vector3(_width, height, 0.1f));
            Box(new Vector3((east + DOOR_HALF) / 2f, height / 2f, 0.05f), new Vector3(east - DOOR_HALF, height, 0.1f));
            Box(new Vector3((west - DOOR_HALF) / 2f, height / 2f, 0.05f), new Vector3(-DOOR_HALF - west, height, 0.1f));
            Box(new Vector3(0f, (DOOR_HEIGHT + height) / 2f, 0.05f), new Vector3(2f * DOOR_HALF, height - DOOR_HEIGHT, 0.1f));
        }

        /// <summary>A lamp every three cells each way, under the roof: the roof keeps the sun out. No shadows, for cost.</summary>
        private void Lamps()
        {
            for (int r = 1; r <= _rows + 1; r += 3)
                for (int c = 1; c < _width; c += 3)
                {
                    var lamp = new GameObject("Lamp").AddComponent<Light>();
                    lamp.transform.SetParent(_interior, false);
                    lamp.transform.localPosition = Cell(Mathf.Min(c, _width - 1), Mathf.Min(r, _rows)) + Vector3.up * 2.7f;
                    lamp.type = LightType.Point;
                    lamp.range = LAMP_RANGE;
                    lamp.intensity = LAMP_INTENSITY;
                    lamp.color = new Color(1f, 0.86f, 0.66f);
                    lamp.shadows = LightShadows.None;
                }
        }

        private void Box(Vector3 centre, Vector3 size)
        {
            var box = _interior.gameObject.AddComponent<BoxCollider>();
            box.center = centre;
            box.size = size;
        }
    }
}
