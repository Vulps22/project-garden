using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Islands
{
    /// <summary>Places islands from the world seed on an unbounded grid around the local player's sector; every client derives the same layout.</summary>
    public class IslandField : MonoBehaviour
    {
        [Tooltip("The pieces islands are built from, by id. The islands themselves are the database's island rows.")]
        [SerializeField] private IslandPieceCatalog _pieces;

        private const string ISLANDS = "island";
        private const string INSTANCE = "my_instance";

        // The islands this seed may place, by id: created before the seed's midnight and not deleted before it. Order is
        // part of the layout, so it is the rows' ids, which never change.
        private readonly List<IslandDefinition> _islands = new List<IslandDefinition>();
        private readonly Dictionary<ulong, float> _radius = new Dictionary<ulong, float>();
        private float _largestRadius;

        [Tooltip("Width of one grid cell, in metres. Each cell proposes at most one island.")]
        [SerializeField] private float _cellSize = 150f;

        [Tooltip("Chance that a cell holds an island.")]
        [Range(0f, 1f)]
        [SerializeField] private float _density = 0.9f;

        [Tooltip("Gap kept between an island's proposed centre and its cell's edge, in metres.")]
        [SerializeField] private float _cellMargin = 0f;

        [Tooltip("Islands sit between -this and +this metres of the field's height. Gardens always sit at the field's height.")]
        [SerializeField] private float _heightRange = 25f;

        [Tooltip("No island's footprint reaches inside this radius of any Garden in the scene.")]
        [SerializeField] private float _gardenClearRadius = 110f;

        [Tooltip("The buy point the seed puts on an island's chosen buy point sockets.")]
        [SerializeField] private BuyPoint _buyPoint;

        [Tooltip("Cells within this distance of the player are loaded, on top of every island touching the player's sector.")]
        [SerializeField] private float _viewRadius = 1200f;


        private readonly Dictionary<Vector2Int, GameObject> _placed = new Dictionary<Vector2Int, GameObject>();
        private readonly List<Vector2Int> _leaving = new List<Vector2Int>();
        private readonly HashSet<Vector2Int> _wanted = new HashSet<Vector2Int>();
        private readonly Dictionary<Vector2Int, Placement> _resolved = new Dictionary<Vector2Int, Placement>();
        private static IslandField _instance;

        /// <summary>Raised after islands are placed or removed: whatever stood on missing ground can look again.</summary>
        public static event System.Action GroundChanged;

        /// <summary>Whether this client has the ground at a world point: its island cell is loaded, or it is on a Garden.</summary>
        public static bool HasGroundAt(Vector3 world)
        {
            foreach (Garden garden in Garden.All)
                if (garden != null && Garden.FlatSqr(garden.transform.position, world) <= GARDEN_GROUND * GARDEN_GROUND) return true;
            return _instance != null && _instance._placed.ContainsKey(_instance.CellOf(world - _instance.transform.position));
        }

        private const float GARDEN_GROUND = 60f;   // a Garden's island reaches about this far from its centre

        /// <summary>Which island a cell holds, where it sits and how much room it takes; null prefab for an empty cell.</summary>
        public readonly struct Placement
        {
            public readonly IslandDefinition Island;
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly float Radius;
            public readonly ulong Rank;

            public Placement(IslandDefinition island, Vector3 position, Quaternion rotation, float radius, ulong rank)
            {
                Island = island;
                Position = position;
                Rotation = rotation;
                Radius = radius;
                Rank = rank;
            }

            public Placement MovedTo(Vector3 position) => new Placement(Island, position, Rotation, Radius, Rank);
        }

        // Refreshed only when something it depends on changes: the player's cell or sector, the seed, the draw distance.
        private void Awake() => Persistence.PersistenceBridge.Subscribe($"SELECT * FROM {ISLANDS}", $"SELECT * FROM {INSTANCE}");

        private void OnEnable()
        {
            _instance = this;
            Persistence.PersistenceBridge.TableChanged += OnTableChanged;
            WorldSeed.SeedKnown += OnSeedKnown;
            SectorManager.LocalSectorChanged += OnLocalSectorChanged;
            Settings.GameSettings.Changed += OnSettingsChanged;
            PlayerTracker.Watch("IslandField", p => CellOf(p - transform.position), OnPlayerMoved);
        }

        private void OnDisable()
        {
            Persistence.PersistenceBridge.TableChanged -= OnTableChanged;
            WorldSeed.SeedKnown -= OnSeedKnown;
            SectorManager.LocalSectorChanged -= OnLocalSectorChanged;
            Settings.GameSettings.Changed -= OnSettingsChanged;
            PlayerTracker.Unwatch(OnPlayerMoved);
            Clear();
            if (_instance == this) _instance = null;
        }

        private void OnSeedKnown(long seed)
        {
            ReadIslands();
            Clear();
            RefreshAroundPlayer();
        }

        private void OnTableChanged(string table)
        {
            if ((table != ISLANDS && table != INSTANCE) || !ReadIslands()) return;
            Clear();
            RefreshAroundPlayer();
        }

        /// <summary>
        /// The islands this session may place, from the rows: published before the session (this instance's row) was created,
        /// and not deleted before it. Every client in the instance reads the same session time, so all share a map; an island
        /// uploaded now appears in the next new session. Until the session's row arrives, none. Whether the set changed.
        /// </summary>
        private bool ReadIslands()
        {
            if (!WorldSeed.HasSeed) return false;
            JArray session = null;
            foreach (JArray row in Persistence.PersistenceBridge.Rows(INSTANCE)) session = row;
            if (session == null) return false;
            long sessionMs = CreatedMs(session[3]);
            var rows = new List<JArray>();
            foreach (JArray row in Persistence.PersistenceBridge.Rows(ISLANDS))
            {
                long deletedMs = (long)row[4];
                long publishedMs = row.Count > 9 ? (long)row[9] : 0;   // 0: a draft (Garden Creator's save), never placed
                if (publishedMs > 0 && publishedMs < sessionMs && (deletedMs == 0 || deletedMs >= sessionMs)) rows.Add(row);
            }
            rows.Sort((a, b) => ((ulong)(long)a[0]).CompareTo((ulong)(long)b[0]));

            TellVulps();
            bool same = rows.Count == _islands.Count;
            for (int i = 0; same && i < rows.Count; i++) same = _islands[i].Id == (ulong)(long)rows[i][0] && _islands[i].Reported == Reported(rows[i]);
            if (same) return false;

            _islands.Clear();
            _radius.Clear();
            _largestRadius = 0f;
            foreach (JArray row in rows)
            {
                IslandDefinition island = IslandDefinition.Parse((ulong)(long)row[0], (string)row[1], (string)row[2], (string)row[3], Reported(row));
                if (island == null) continue;
                _islands.Add(island);
                _radius[island.Id] = Radius(island);
                _largestRadius = Mathf.Max(_largestRadius, _radius[island.Id]);
            }
            Logger.Info($"ReadIslands() '{gameObject.name}' — {_islands.Count} island type(s) for this session");
            return true;
        }

        private const float SPACING = 10f;   // the least open sky between two islands' furthest rock

        /// <summary>
        /// How far an island's rocks reach from its centre, flat, plus half the spacing: its pieces' meshes, at their pose,
        /// measured once when the rows arrive. Not capped by its category's box: an island older than Garden Creator's box
        /// check may overflow it, and still needs its real room.
        /// </summary>
        private float Radius(IslandDefinition island)
        {
            float reach = 0f;
            foreach (IslandDefinition.Piece piece in island.Pieces)
            {
                GameObject prefab = _pieces.Find(piece.Id);
                if (prefab == null) continue;
                Matrix4x4 pose = Matrix4x4.TRS(piece.Position, piece.Rotation, piece.Scale) * prefab.transform.worldToLocalMatrix;
                foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.sharedMesh == null) continue;
                    Bounds b = filter.sharedMesh.bounds;
                    Matrix4x4 m = pose * filter.transform.localToWorldMatrix;
                    for (int c = 0; c < 8; c++)
                    {
                        Vector3 corner = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((c & 1) * 2 - 1, (c & 2) - 1, ((c >> 2) & 1) * 2 - 1)));
                        reach = Mathf.Max(reach, new Vector2(corner.x, corner.z).magnitude);
                    }
                }
            }
            return reach + SPACING * 0.5f;
        }

        private static bool Reported(JArray row) => row.Count > 7 && (bool)row[7];

        private static bool _toldVulps;

        /// <summary>Vulps, once a session: there are reported islands to review (docs/persistence.md → Moderation).</summary>
        private static void TellVulps()
        {
            if (_toldVulps || PlayerManager.LocalPlayerId != DevTools.Developer.ID) return;
            foreach (JArray row in Persistence.PersistenceBridge.Rows(ISLANDS))
                if (Reported(row) && (long)row[4] == 0)
                {
                    _toldVulps = true;
                    vNotifier.Push("There are reported islands in need of your review");
                    return;
                }
        }

        /// <summary>The island under a world point (a ray straight down), or null: what a player is standing on.</summary>
        public static SpawnableIsland IslandUnder(Vector3 world)
        {
            if (!Physics.Raycast(world + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore)) return null;
            return hit.collider.GetComponentInParent<SpawnableIsland>();
        }

        /// <summary>A row's created_at in Unix milliseconds: the protocol sends a timestamp as microseconds, bare or wrapped.</summary>
        private static long CreatedMs(JToken stamp)
        {
            JToken micros = stamp is JObject o ? o.First?.First : stamp is JArray a && a.Count > 0 ? a[0] : stamp;
            return micros == null ? 0 : (long)micros / 1000L;
        }

        private void OnPlayerMoved(Vector3 at) => RefreshAroundPlayer();
        private void OnLocalSectorChanged() => RefreshAroundPlayer();

        private float _refreshedFor = -1f;

        private void OnSettingsChanged()
        {
            if (Mathf.Approximately(ViewRadius, _refreshedFor)) return;
            RefreshAroundPlayer();
        }

        private void RefreshAroundPlayer()
        {
            if (!WorldSeed.HasSeed || !PlayerTracker.HasPosition) return;
            if (_islands == null || _islands.Count == 0) return;
            _refreshedFor = ViewRadius;
            Refresh(PlayerTracker.Position);
        }

        /// <summary>The player's draw distance from World Settings, or the scene's radius without settings (docs/detail.md).</summary>
        private float ViewRadius
        {
            get
            {
                Settings.GameSettings settings = Settings.GameSettings.GetInstance();
                return settings != null ? settings.DrawDistance : _viewRadius;
            }
        }

        /// <summary>Loads every island touching the local sector, plus every cell within view, and removes the rest.</summary>
        private void Refresh(Vector3 around)
        {
            Vector3 origin = transform.position;
            _wanted.Clear();

            float view = ViewRadius;
            int reach = Mathf.CeilToInt(view / _cellSize);
            Vector2Int centre = CellOf(around - origin);
            float viewSqr = view * view;
            for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                var cell = new Vector2Int(centre.x + dx, centre.y + dz);
                if (FlatDistanceSqr(CellCentre(cell) + origin, around) <= viewSqr) _wanted.Add(cell);
            }
            AddLocalSectorCells(origin);

            int added = 0;
            foreach (Vector2Int cell in _wanted)
            {
                if (_placed.ContainsKey(cell)) continue;
                added++;
                Placement p = Resolve(WorldSeed.Seed, cell);
                if (p.Island == null || p.Island.Reported) { _placed[cell] = null; continue; }   // a reported island leaves a gap
                SpawnableIsland island = Build(p.Island, p.Position + origin, p.Rotation);
                island.PlacedIn(cell);
                island.OpenBuyPoints(Mix(Hash(WorldSeed.Seed, cell.x, cell.y) ^ 0xBu), _buyPoint, p.Island.Category == IslandCategory.Landmark);
                _placed[cell] = island.gameObject;
            }

            float leaveSqr = (view + _cellSize) * (view + _cellSize);
            _leaving.Clear();
            foreach (var pair in _placed)
                if (!_wanted.Contains(pair.Key) && FlatDistanceSqr(CellCentre(pair.Key) + origin, around) > leaveSqr) _leaving.Add(pair.Key);

            foreach (Vector2Int cell in _leaving)
            {
                if (_placed[cell] != null) Destroy(_placed[cell]);
                _placed.Remove(cell);
            }
            if (added > 0 || _leaving.Count > 0) GroundChanged?.Invoke();
        }

        /// <summary>
        /// Builds an island from its definition: its pieces from the catalog, then its buy point sockets in the row's order
        /// (a buy point's id is its socket's place), all climbable. Same work as instantiating a prefab of the same rocks
        /// (measured 2026-11-20: 0.18 ms built, 0.20 ms as a prefab, for the 14-rock island in the Editor).
        /// </summary>
        private SpawnableIsland Build(IslandDefinition definition, Vector3 position, Quaternion rotation)
        {
            var root = new GameObject(definition.Name);
            root.transform.SetParent(transform, false);
            root.transform.SetPositionAndRotation(position, rotation);
            foreach (IslandDefinition.Piece piece in definition.Pieces)
            {
                GameObject prefab = _pieces == null ? null : _pieces.Find(piece.Id);
                if (prefab == null) { Logger.Warn($"Build() '{gameObject.name}' — island '{definition.Name}' names piece '{piece.Id}', which this world does not have"); continue; }
                GameObject placed = Instantiate(prefab, root.transform);
                placed.transform.SetLocalPositionAndRotation(piece.Position, piece.Rotation);
                placed.transform.localScale = piece.Scale;
            }
            for (int i = 0; i < definition.Sockets.Count; i++)
            {
                var socket = new GameObject($"BuyPointSocket {i + 1}", typeof(BuyPointSocket));
                socket.transform.SetParent(root.transform, false);
                socket.transform.SetLocalPositionAndRotation(definition.Sockets[i].Position, definition.Sockets[i].Rotation);
            }
            root.AddComponent<Climbing.Climbable>();
            SpawnableIsland island = root.AddComponent<SpawnableIsland>();
            island.Define(definition.Id, definition.Category);
            return island;
        }

        /// <summary>Adds every cell whose island reaches into the local sector, so the whole sector is always loaded.</summary>
        private void AddLocalSectorCells(Vector3 origin)
        {
            if (!SectorManager.HasLocalSector) return;

            Vector3 centre = SectorManager.SectorCentre(SectorManager.LocalSector) - origin;
            float half = SectorManager.SectorSize * 0.5f;
            float pad = _cellSize + 2f * _largestRadius;
            Vector2Int min = CellOf(centre - new Vector3(half + pad, 0f, half + pad));
            Vector2Int max = CellOf(centre + new Vector3(half + pad, 0f, half + pad));

            for (int z = min.y; z <= max.y; z++)
            for (int x = min.x; x <= max.x; x++)
            {
                var cell = new Vector2Int(x, z);
                if (_wanted.Contains(cell)) continue;
                Placement p = Resolve(WorldSeed.Seed, cell);
                if (p.Island == null) continue;
                float dx = Mathf.Max(Mathf.Abs(p.Position.x - centre.x) - half, 0f);
                float dz = Mathf.Max(Mathf.Abs(p.Position.z - centre.z) - half, 0f);
                if (dx * dx + dz * dz < p.Radius * p.Radius) _wanted.Add(cell);
            }
        }

        /// <summary>
        /// A cell's final island: its proposal, pushed clear of every higher-ranked neighbour, or nothing if it cannot be. Kept
        /// until the seed changes (Clear): it depends on nothing else, and working the field out again on every cell crossed
        /// cost about 200 ms a crossing (2026-11-17).
        /// </summary>
        private Placement Resolve(long seed, Vector2Int cell)
        {
            if (_resolved.TryGetValue(cell, out Placement known)) return known;

            Placement me = Propose(seed, cell);
            if (me.Island == null) return _resolved[cell] = me;

            int reach = Mathf.CeilToInt(2f * _largestRadius / _cellSize);
            var above = new List<Placement>();
            for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                var other = new Vector2Int(cell.x + dx, cell.y + dz);
                Placement proposal = Propose(seed, other);
                if (proposal.Island == null || !Outranks(proposal, other, me, cell)) continue;

                Placement settled = Resolve(seed, other);
                if (settled.Island != null) above.Add(settled);
            }

            Vector3 position = me.Position;
            foreach (Placement other in above)
            {
                Vector3 apart = Flat(position - other.Position);
                float needed = me.Radius + other.Radius;
                float distance = apart.magnitude;
                if (distance >= needed) continue;

                Vector3 direction = distance > 0.001f ? apart / distance : AwayDirection(me.Rank);
                position += direction * (needed - distance);
            }

            foreach (Placement other in above)
                if (Flat(position - other.Position).magnitude < me.Radius + other.Radius - 0.01f)
                    return _resolved[cell] = default;

            if (TouchesGardenSite(position, me.Radius)) return _resolved[cell] = default;

            return _resolved[cell] = me.MovedTo(position);
        }

        private const int REGION = 6;                 // landmarks: at most one per region of 6 × 6 cells (about 900 m)
        private const float LANDMARK_CHANCE = 0.5f;   // the chance a region has one
        private const float OUTCROP_SHARE = 0.65f;    // of ordinary cells; islands take the rest

        /// <summary>
        /// What a cell holds, by category first (docs/procgen-islands.md → Curated sky): a region's landmark in its one
        /// landmark cell, and elsewhere an outcrop or an island by their shares; neighbours are pushed clear of a landmark. A category
        /// with no islands falls back to the other ordinary one. Then an island of that category, by the hash.
        /// </summary>
        private IslandDefinition Choose(long seed, Vector2Int cell, ulong h, out bool landmark)
        {
            landmark = false;
            if (LandmarkCell(seed, cell, out Vector2Int at))
            {
                if (cell == at && Pick(IslandCategory.Landmark, h) is IslandDefinition big) { landmark = true; return big; }
            }
            if (Unit(h, 0) >= _density) return null;
            IslandCategory first = Unit(h, 6) < OUTCROP_SHARE ? IslandCategory.Outcrop : IslandCategory.Island;
            IslandCategory other = first == IslandCategory.Outcrop ? IslandCategory.Island : IslandCategory.Outcrop;
            return Pick(first, h) ?? Pick(other, h);
        }

        /// <summary>The landmark cell of the region a cell is in, if the seed gives that region one: one of its middle cells, so its room stays inside the region and neighbouring landmarks stay apart.</summary>
        private bool LandmarkCell(long seed, Vector2Int cell, out Vector2Int at)
        {
            var region = new Vector2Int(Mathf.FloorToInt(cell.x / (float)REGION), Mathf.FloorToInt(cell.y / (float)REGION));
            ulong r = Hash(seed ^ 0x4C414E44L, region.x, region.y);
            at = new Vector2Int(region.x * REGION + 2 + (int)(Unit(r, 1) * (REGION - 4)), region.y * REGION + 2 + (int)(Unit(r, 2) * (REGION - 4)));   // middle cells: landmarks at least ~750 m apart
            return Unit(r, 0) < LANDMARK_CHANCE;
        }

        /// <summary>An island of a category, by the hash, or null when there is none.</summary>
        private IslandDefinition Pick(IslandCategory category, ulong h)
        {
            int count = 0;
            foreach (IslandDefinition island in _islands) if (island.Category == category && !island.Reported) count++;
            if (count == 0) return null;
            int n = (int)(Mix(h ^ 0x1u) % (ulong)count);
            foreach (IslandDefinition island in _islands)
                if (island.Category == category && !island.Reported && n-- == 0) return island;
            return null;
        }

        /// <summary>What a cell would hold before any neighbour is considered.</summary>
        private Placement Propose(long seed, Vector2Int cell)
        {
            ulong h = Hash(seed, cell.x, cell.y);

            IslandDefinition island = Choose(seed, cell, h, out bool landmark);
            if (island == null) return default;

            float half = Mathf.Max(0f, _cellSize * 0.5f - _cellMargin);
            Vector3 centre = CellCentre(cell);
            var position = new Vector3(
                centre.x + Mathf.Lerp(-half, half, Unit(h, 2)),
                Mathf.Lerp(-_heightRange, _heightRange, Unit(h, 3)),
                centre.z + Mathf.Lerp(-half, half, Unit(h, 4)));
            Quaternion rotation = Quaternion.Euler(0f, Unit(h, 5) * 360f, 0f);
            float radius = _radius[island.Id];

            if (TouchesGardenSite(position, radius)) return default;
            return new Placement(island, position, rotation, radius, landmark ? ulong.MaxValue : Mix(h ^ 0x7u));   // a landmark is never pushed aside
        }

        /// <summary>Whether proposal a stays put when it meets proposal b; ties go to the larger cell coordinate.</summary>
        private static bool Outranks(Placement a, Vector2Int cellA, Placement b, Vector2Int cellB)
        {
            if (a.Rank != b.Rank) return a.Rank > b.Rank;
            if (cellA.x != cellB.x) return cellA.x > cellB.x;
            return cellA.y > cellB.y;
        }

        /// <summary>A flat direction for two islands proposed at exactly the same spot.</summary>
        private static Vector3 AwayDirection(ulong rank)
        {
            float angle = Unit(rank, 9) * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>Every island within a radius of a world point, in world space, derived from the seed alone.</summary>
        public void PlacementsNear(Vector3 worldCentre, float radius, List<Placement> results)
        {
            results.Clear();
            if (!WorldSeed.HasSeed || _islands == null || _islands.Count == 0) return;

            Vector3 origin = transform.position;
            Vector2Int centre = CellOf(worldCentre - origin);
            int reach = Mathf.CeilToInt(radius / _cellSize) + 1;
            float radiusSqr = radius * radius;

            for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                Placement p = Resolve(WorldSeed.Seed, new Vector2Int(centre.x + dx, centre.y + dz));
                if (p.Island == null || p.Island.Reported) continue;
                Placement world = p.MovedTo(p.Position + origin);
                if (FlatDistanceSqr(world.Position, worldCentre) <= radiusSqr) results.Add(world);
            }
        }

        // Gardens are placed in the scene (docs/towns.md), so islands clear around the real ones, nowhere else.
        private bool TouchesGardenSite(Vector3 local, float radius)
        {
            Vector3 world = local + transform.position;
            float reach = _gardenClearRadius + radius;
            foreach (Garden garden in Garden.All)
                if (garden != null && Garden.FlatSqr(garden.transform.position, world) < reach * reach) return true;
            return false;
        }

        /// <summary>The island cell a world point is in, once the field exists.</summary>
        public static bool TryCellAt(Vector3 world, out Vector2Int cell)
        {
            cell = default;
            if (_instance == null) return false;
            cell = _instance.CellOf(world - _instance.transform.position);
            return true;
        }

        private Vector2Int CellOf(Vector3 local) =>
            new Vector2Int(Mathf.FloorToInt(local.x / _cellSize), Mathf.FloorToInt(local.z / _cellSize));

        private Vector3 CellCentre(Vector2Int cell) =>
            new Vector3((cell.x + 0.5f) * _cellSize, 0f, (cell.y + 0.5f) * _cellSize);

        private static float FlatDistanceSqr(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x, z = a.z - b.z;
            return x * x + z * z;
        }

        /// <summary>Mixes the seed and a cell into one 64-bit value.</summary>
        private static ulong Hash(long seed, int x, int z)
        {
            unchecked
            {
                ulong h = Mix((ulong)seed);
                h = Mix(h ^ ((ulong)(uint)x * 0x9E3779B97F4A7C15UL));
                h = Mix(h ^ ((ulong)(uint)z * 0xC2B2AE3D27D4EB4FUL));
                return h;
            }
        }

        /// <summary>A value in [0, 1) drawn from a hash and a stream index.</summary>
        internal static float Unit(ulong h, uint stream) =>
            (Mix(h ^ (stream * 0xD6E8FEB86659FD93UL)) >> 40) / 16777216f;

        /// <summary>SplitMix64's finaliser.</summary>
        internal static ulong Mix(ulong z)
        {
            unchecked
            {
                z += 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        private void Clear()
        {
            foreach (GameObject island in _placed.Values)
                if (island != null) Destroy(island);
            _placed.Clear();
            _resolved.Clear();
            GroundChanged?.Invoke();
        }

        private void OnValidate()
        {
            if (_cellSize < 1f) _cellSize = 1f;
            if (_cellMargin < 0f) _cellMargin = 0f;
            if (_viewRadius < _cellSize) _viewRadius = _cellSize;
            if (_heightRange < 0f) _heightRange = 0f;
        }
    }
}
