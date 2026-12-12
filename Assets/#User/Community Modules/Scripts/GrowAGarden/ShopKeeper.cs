using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// Every buy point, keyed by <see cref="BuyPointId"/>. The database's buy point rows are the fact (docs/persistence.md): what each buy point
    /// stocks, whether it has sold this cycle, and which spawned seed is its stock. Every client mirrors the rows; the master
    /// spawns the seed a row names and tells the database its network id. The purchase is asked here and paid for in the
    /// database. See docs/shop.md.
    /// </summary>
    public class ShopKeeper : MonoBehaviour
    {
        private const string BUY_POINTS = "my_buy_points";
        private const string INSTANCE = "my_instance";
        private const byte PAY_REQUEST_ID = 24;   // master -> buyer: seed id, buyer id, crop id, buy point id
        private const byte PAID_ID = 25;          // buyer -> master: seed id
        private const byte UNPAID_ID = 26;        // buyer -> master: seed id, the database's reason

        /// <summary>How long the master waits for the buyer's database to answer before putting the seed back.</summary>
        private const float PAYMENT_TIMEOUT_SECONDS = 5f;

        /// <summary>A buy point's seed is spawned once a player is this close to it, in metres.</summary>
        private const float SPAWN_RADIUS = 30f;

        /// <summary>An unsold seed with no player this close, in metres, for DESPAWN_SECONDS goes until someone approaches again.</summary>
        private const float DESPAWN_RADIUS = 45f;
        private const float DESPAWN_SECONDS = 10f;
        private const float NEAR_CHECK_SECONDS = 0.5f;

        [Tooltip("SceneManager's messenger. Message ids 24-26 on it; WorldSeed uses 1, SectorManager 2; 0, 3-6, 11, 16-19, 22 and 23 are retired.")]
        [SerializeField] private NetworkMessenger _bridge;

        /// <summary>One buy point's database row, by the module's column order.</summary>
        private readonly struct BuyPointRow
        {
            public readonly string ItemId;
            public readonly bool Sold;
            public readonly bool Pinned;
            public readonly uint ItemNetId;
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;

            public BuyPointRow(JArray row)
            {
                ItemId = (string)row[3];
                Sold = (bool)row[4];
                Pinned = (bool)row[5];
                ItemNetId = (uint)row[7];
                Position = new Vector3((float)(double)row[8], (float)(double)row[9], (float)(double)row[10]);
                Rotation = new Quaternion((float)(double)row[11], (float)(double)row[12], (float)(double)row[13], (float)(double)row[14]);
            }
        }

        private static ShopKeeper _instance;
        private static readonly Dictionary<BuyPointId, BuyPointRow> _rows = new Dictionary<BuyPointId, BuyPointRow>();
        private static readonly Dictionary<BuyPointId, uint> _stock = new Dictionary<BuyPointId, uint>();   // buy point → its seed's network id
        private static readonly Dictionary<uint, BuyPointId> _buyPointOf = new Dictionary<uint, BuyPointId>();
        private static readonly Dictionary<BuyPointId, string> _stockItem = new Dictionary<BuyPointId, string>();   // what kind each buy point's stock is
        private static readonly HashSet<BuyPointId> _taken = new HashSet<BuyPointId>();
        private static readonly Dictionary<BuyPointId, Action> _watchers = new Dictionary<BuyPointId, Action>();
        private static readonly HashSet<BuyPointId> _registering = new HashSet<BuyPointId>();
        private static readonly Dictionary<BuyPointId, uint> _awaitingRow = new Dictionary<BuyPointId, uint>();   // master: the net id a stocked/emptied call will leave the row with
        private static long _nextRestockMs;

        /// <summary>Some buy point's stock or sold-out mark changed. Every client.</summary>
        public static event Action StockChanged;

        /// <summary>Seconds to this instance's next restock, or a negative number before the database has said.</summary>
        public static float SecondsToRestock =>
            _nextRestockMs <= 0 ? -1f : Mathf.Max(0f, (_nextRestockMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000f);

        /// <summary>The seed stocking a buy point, or null: none, or not spawned on this client yet.</summary>
        public static Seed StockAt(BuyPointId buyPoint)
        {
            if (!_stock.TryGetValue(buyPoint, out uint id)) return null;
            Seed seed = SeedById(id);
            return seed != null && IsExpectedKind(buyPoint, seed) ? seed : null;
        }

        /// <summary>The kind the row says a buy point's stock is ("seed.tomato"), or empty if unknown.</summary>
        public static string ItemAt(BuyPointId buyPoint) => _stockItem.TryGetValue(buyPoint, out string item) ? item : string.Empty;

        private static bool IsExpectedKind(BuyPointId buyPoint, Seed seed)
        {
            string expected = ItemAt(buyPoint);
            return expected.Length == 0 || expected == seed.ItemId;
        }

        /// <summary>
        /// Whether the rows have moved this seed's buy point on to a different seed: it is left over (an old cycle's stock, or one
        /// a master spawned and could not report). An empty buy point is not enough, since a new seed can arrive before its row names it.
        /// </summary>
        public static bool IsSuperseded(Seed seed)
        {
            if (seed == null || !seed.HasBuyPoint || !HasTable || _asked.ContainsKey(seed)) return false;
            return _stock.TryGetValue(seed.BuyPointId, out uint id) && id != seed.NetworkId;
        }

        private static Seed SeedById(uint id) =>
            _arrived.TryGetValue(id, out Seed seed) && seed != null ? seed : WorldManager.Find<Seed>(id);

        // Stock seeds as they spawn here, by id: the runner may not find a seed from inside its own spawn.
        private static readonly Dictionary<uint, Seed> _arrived = new Dictionary<uint, Seed>();

        // Every client: purchases asked for and not yet bought, so a new master can decide what the old one left open.
        private static readonly Dictionary<Seed, string> _asked = new Dictionary<Seed, string>();   // purchase requests, with their buyer

        /// <summary>Whether a buy point's row names a spawned seed, whether or not it has reached this client yet.</summary>
        public static bool HasStock(BuyPointId buyPoint) => _stock.ContainsKey(buyPoint);

        /// <summary>The crop a buy point's row names, sold or not, or null without a row.</summary>
        public static SeedDefinition CropAt(BuyPointId buyPoint) =>
            _rows.TryGetValue(buyPoint, out BuyPointRow row) && row.ItemId.Length > 0 ? Definition(row.ItemId) : null;

        /// <summary>Whether the database has a row for this buy point in this instance.</summary>
        public static bool HasRow(BuyPointId buyPoint) => _rows.ContainsKey(buyPoint);

        /// <summary>The buy point the rows name a seed as stocking, if any.</summary>
        public static bool TryGetBuyPoint(uint seedId, out BuyPointId buyPoint) => _buyPointOf.TryGetValue(seedId, out buyPoint);

        /// <summary>Whether this client has its instance's buy point rows: connected, and joined with its room.</summary>
        public static bool HasTable => PersistenceBridge.IsConnected && PersistenceBridge.InRoom;

        /// <summary>Whether a buy point has sold this cycle and will not restock until the next. Pinned buy points are never taken.</summary>
        public static bool IsTaken(BuyPointId buyPoint) => _taken.Contains(buyPoint);

        /// <summary>Buy points this client knows of stocking a crop right now, unsold.</summary>
        public static int Stocked(string seedId)
        {
            int count = 0;
            foreach (KeyValuePair<BuyPointId, uint> pair in _stock)
            {
                if (_taken.Contains(pair.Key)) continue;
                Seed seed = WorldManager.Find<Seed>(pair.Value);
                if (seed != null && !seed.IsDiscarded && seed.seedDefinition != null && seed.seedDefinition.seedId == seedId) count++;
            }
            return count;
        }

        /// <summary>A buy point hears whenever its row changes. One listener per buy point.</summary>
        public static void Watch(BuyPointId buyPoint, Action changed) => _watchers[buyPoint] = changed;
        public static void Unwatch(BuyPointId buyPoint, Action changed)
        {
            if (_watchers.TryGetValue(buyPoint, out Action current) && current == changed) _watchers.Remove(buyPoint);
        }

        /// <summary>A buy point this instance has no row for: the database rolls it (or pins it) and keeps its pose, so the master can stock it unloaded.</summary>
        public static void RegisterBuyPoint(BuyPointId buyPoint, Vector3 position, Quaternion rotation, float rarityMultiplier, string pinnedSeedId)
        {
            if (!HasTable || _rows.ContainsKey(buyPoint) || !_registering.Add(buyPoint)) return;
            PersistenceBridge.Call("register_buy_point", (registered, why) =>
            {
                _registering.Remove(buyPoint);
                if (!registered) Logger.Warn($"RegisterBuyPoint() 'ShopKeeper' — {buyPoint} not registered: {why}");
            }, buyPoint.ToString(), pinnedSeedId ?? string.Empty, (double)rarityMultiplier,
               (double)position.x, (double)position.y, (double)position.z,
               (double)rotation.x, (double)rotation.y, (double)rotation.z, (double)rotation.w);
        }

        /// <summary>A seed spawned on this client: if a row already names it, it takes its buy point now.</summary>
        public static void OnSeedSpawned(Seed seed)
        {
            if (seed == null) return;
            _arrived[seed.NetworkId] = seed;
            if (!_buyPointOf.TryGetValue(seed.NetworkId, out BuyPointId buyPoint)) return;
            seed.ApplyBuyPoint(buyPoint);
            Raise(buyPoint);
        }

        /// <summary>A seed is going. If it was a buy point's unsold stock, the master tells the database the buy point is empty.</summary>
        public static void OnSeedGone(Seed seed)
        {
            _asked.Remove(seed);
            if (seed != null && _arrived.TryGetValue(seed.NetworkId, out Seed known) && known == seed) _arrived.Remove(seed.NetworkId);
            if (_instance == null || seed == null || !PlayerManager.IsMaster || seed.IsBought) return;
            if (!_buyPointOf.TryGetValue(seed.NetworkId, out BuyPointId buyPoint)) return;
            Empty(buyPoint, seed.NetworkId);
        }

        /// <summary>A buyer asked for this seed. Every client remembers the ask; the master decides it.</summary>
        public static void OnPurchaseRequested(Seed seed, string buyerId)
        {
            if (seed == null || seed.IsBought || !seed.InShop) return;
            if (string.IsNullOrEmpty(buyerId)) { Logger.Warn($"OnPurchaseRequested() 'ShopKeeper' — seed {seed.NetworkId} asked for with no buyer; ignored"); return; }
            _asked[seed] = buyerId;
            if (_instance == null || !PlayerManager.IsMaster) return;
            if (IsSuperseded(seed))
            {
                // Left over from an earlier stock: never sold; it ends itself once let go, and the buy point already has its real stock.
                _instance.Refuse(seed, $"is left over at {seed.BuyPointId}, which holds {_stock[seed.BuyPointId]} '{ItemAt(seed.BuyPointId)}'");
                return;
            }
            if (!seed.HasBuyPoint || !_stock.TryGetValue(seed.BuyPointId, out uint id) || id != seed.NetworkId)
            {
                // Said out loud: a dropped request leaves the seed in the buyer's hand, unbought and unplantable.
                _instance.Refuse(seed, $"is not its buy point's stock (the buy point holds {(seed.HasBuyPoint && _stock.TryGetValue(seed.BuyPointId, out uint other) ? other.ToString() : "nothing")})");
                return;
            }
            _instance.Resolve(seed, buyerId);
        }

        private void Awake()
        {
            _instance = this;
            ClearRows();
            _arrived.Clear();
            _watchers.Clear();
            _asked.Clear();
            _trying.Clear();
            _refusals.Clear();
            _registering.Clear();
            PersistenceBridge.Subscribe($"SELECT * FROM {BUY_POINTS}", $"SELECT * FROM {INSTANCE}");
        }

        private void Start()
        {
            _bridge.MessageToAll += OnMessageToAll;
            PlayerManager.BecameWorldMaster += DecideOpenPurchases;
            PlayerManager.BecameWorldMaster += StockMissing;
            Seed.AnyPurchased += OnAnyPurchased;
            Seed.AnyRestoredToShop += OnAnyRestoredToShop;
            WorldBridge.NetworkReady += StockMissing;
            ItemCatalog.CatalogChanged += StockMissing;
            PersistenceBridge.TableChanged += OnTableChanged;
            PersistenceBridge.RoomJoined += ApplyRows;
            PersistenceBridge.PersistenceLost += OnPersistenceLost;
            ApplyRows();
            ReadInstance();
        }

        private void OnDestroy()
        {
            if (_bridge != null) _bridge.MessageToAll -= OnMessageToAll;
            PlayerManager.BecameWorldMaster -= DecideOpenPurchases;
            PlayerManager.BecameWorldMaster -= StockMissing;
            Seed.AnyPurchased -= OnAnyPurchased;
            Seed.AnyRestoredToShop -= OnAnyRestoredToShop;
            WorldBridge.NetworkReady -= StockMissing;
            ItemCatalog.CatalogChanged -= StockMissing;
            PersistenceBridge.TableChanged -= OnTableChanged;
            PersistenceBridge.RoomJoined -= ApplyRows;
            PersistenceBridge.PersistenceLost -= OnPersistenceLost;
            if (_instance == this) _instance = null;
            ClearRows();
            _arrived.Clear();
            _watchers.Clear();
            _asked.Clear();
            StockChanged = null;
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            switch (id)
            {
                case PAY_REQUEST_ID: OnPayRequested(data); break;
                case PAID_ID: OnPaid(data); break;
                case UNPAID_ID: OnUnpaid(data); break;
            }
        }

        /// <summary>Tells one buy point's listener, and anything showing totals, that the buy point changed.</summary>
        private static void Raise(BuyPointId buyPoint)
        {
            if (_watchers.TryGetValue(buyPoint, out Action changed)) changed?.Invoke();
            StockChanged?.Invoke();
        }

        private static void RaiseAll()
        {
            foreach (Action changed in new List<Action>(_watchers.Values)) changed?.Invoke();
            StockChanged?.Invoke();
        }

        // ── The rows, on every client ─────────────────────────────────────────────

        private void OnTableChanged(string table)
        {
            if (table == BUY_POINTS) ApplyRows();
            else if (table == INSTANCE) ReadInstance();
        }

        private static void ReadInstance()
        {
            JArray row = null;
            foreach (JArray r in PersistenceBridge.Rows(INSTANCE)) row = r;
            _nextRestockMs = row == null ? 0 : (long)row[2];
        }

        private static void ClearRows()
        {
            _rows.Clear();
            _stock.Clear();
            _buyPointOf.Clear();
            _stockItem.Clear();
            _taken.Clear();
            _awaitingRow.Clear();
            _nextRestockMs = 0;
        }

        /// <summary>Mirrors the instance's buy point rows into the table every buy point and seed reads, then the master stocks what is missing.</summary>
        private void ApplyRows()
        {
            _rows.Clear();
            _stock.Clear();
            _buyPointOf.Clear();
            _stockItem.Clear();
            _taken.Clear();
            if (HasTable)
            {
                foreach (JArray r in PersistenceBridge.Rows(BUY_POINTS))
                {
                    if (!BuyPointId.TryParse((string)r[2], out BuyPointId buyPoint)) { Logger.Warn($"ApplyRows() 'ShopKeeper' — unreadable buy point id '{r[2]}'"); continue; }
                    BuyPointRow row = new BuyPointRow(r);
                    _rows[buyPoint] = row;
                    if (row.Sold) _taken.Add(buyPoint);
                    if (_awaitingRow.TryGetValue(buyPoint, out uint expected) && expected == row.ItemNetId) _awaitingRow.Remove(buyPoint);
                    if (row.ItemNetId == 0) continue;
                    _stock[buyPoint] = row.ItemNetId;
                    _buyPointOf[row.ItemNetId] = buyPoint;
                    _stockItem[buyPoint] = row.ItemId;
                    SeedById(row.ItemNetId)?.ApplyBuyPoint(buyPoint);
                }
            }
            foreach (Seed seed in new List<Seed>(_arrived.Values)) seed?.CheckSuperseded();
            RaiseAll();
            StockMissing();
        }

        // ── Stocking (master) ─────────────────────────────────────────────────────

        private readonly List<Vector3> _heads = new List<Vector3>();
        private readonly Dictionary<BuyPointId, float> _unwatchedSince = new Dictionary<BuyPointId, float>();
        private float _nextNearCheck;

        private void Update()
        {
            if (Time.time < _nextNearCheck) return;
            _nextNearCheck = Time.time + NEAR_CHECK_SECONDS;
            if (!PlayerManager.IsMaster || !HasTable) return;
            GatherHeads();
            StockMissing();
            DespawnUnwatched();
        }

        /// <summary>Where every player's head is, as the master sees them.</summary>
        private void GatherHeads()
        {
            _heads.Clear();
            PlayerManager.OtherPlayerHeads(_heads);
            Transform local = PlayerManager.LocalPlayerHead;
            if (local != null) _heads.Add(local.position);
        }

        private bool AnyoneWithin(Vector3 point, float radius)
        {
            float sqr = radius * radius;
            foreach (Vector3 head in _heads)
                if ((head - point).sqrMagnitude <= sqr) return true;
            return false;
        }

        /// <summary>An unsold seed nobody has been near for a while goes; its row keeps the crop, so the same one comes back when someone approaches.</summary>
        private void DespawnUnwatched()
        {
            foreach (KeyValuePair<BuyPointId, BuyPointRow> pair in _rows)
            {
                BuyPointId buyPoint = pair.Key;
                BuyPointRow row = pair.Value;
                Seed seed = row.ItemNetId == 0 || row.Sold ? null : SeedById(row.ItemNetId);
                if (seed == null || seed.IsDiscarded || seed.IsHeld || seed.IsBought || !seed.InShop || AnyoneWithin(row.Position, DESPAWN_RADIUS))
                {
                    _unwatchedSince.Remove(buyPoint);
                    continue;
                }
                if (!_unwatchedSince.TryGetValue(buyPoint, out float since)) { _unwatchedSince[buyPoint] = Time.time; continue; }
                if (Time.time - since < DESPAWN_SECONDS) continue;
                _unwatchedSince.Remove(buyPoint);
                Logger.Info($"DespawnUnwatched() '{gameObject.name}' — nobody near {buyPoint}; its seed goes until someone approaches");
                seed.RequestDiscard();
            }
        }

        /// <summary>The master spawns the crop each unsold row names, once a player is near it, and reports the seed it got.</summary>
        private void StockMissing()
        {
            if (!PlayerManager.IsMaster || !HasTable || !WorldManager.CanSpawn || !ItemCatalog.IsLoaded) return;
            GatherHeads();
            foreach (KeyValuePair<BuyPointId, BuyPointRow> pair in new List<KeyValuePair<BuyPointId, BuyPointRow>>(_rows))
            {
                BuyPointId buyPoint = pair.Key;
                BuyPointRow row = pair.Value;
                if (row.Sold || row.ItemId.Length == 0 || _awaitingRow.ContainsKey(buyPoint) || IsBeingBought(buyPoint)) continue;

                if (row.ItemNetId != 0)
                {
                    // Its seed went with a closed shop or a master that left: the buy point is empty, and stocks on the next update.
                    if (SeedById(row.ItemNetId) == null) Empty(buyPoint, row.ItemNetId);
                    continue;
                }

                if (!AnyoneWithin(row.Position, SPAWN_RADIUS)) continue;

                SeedDefinition definition = Definition(row.ItemId);
                if (definition == null || !definition.IsLoaded || definition.seedPrefab == null || !definition.MayBeStocked) continue;

                NetworkObject spawned = WorldManager.Spawn(definition.seedPrefab, row.Position, row.Rotation, $"StockMissing() '{gameObject.name}' {buyPoint}");
                Seed seed = spawned == null ? null : spawned.GetComponent<Seed>();
                if (seed == null)
                {
                    if (spawned != null) Logger.Error($"StockMissing() '{gameObject.name}' — spawned '{spawned.name}' has no Seed component");
                    continue;
                }

                seed.PlaceInShop(row.Position, row.Rotation);
                uint id = spawned.Id.Raw;
                _arrived[id] = seed;
                _awaitingRow[buyPoint] = id;
                Logger.Info($"StockMissing() '{gameObject.name}' — stocked {buyPoint} with '{row.ItemId}' (seed {id})");
                PersistenceBridge.Call("stocked", (ok, why) =>
                {
                    if (ok) return;
                    _awaitingRow.Remove(buyPoint);
                    Logger.Warn($"StockMissing() 'ShopKeeper' — {buyPoint} stocked with seed {id}, but the database refused it: {why}");
                }, buyPoint.ToString(), id);
            }
        }

        /// <summary>
        /// A purchase of this buy point's seed is under way. The database clears a pinned row's seed the moment the buyer pays,
        /// well before the buyer's word reaches the master over Photon; restocking then ended the paid-for seed as left over.
        /// </summary>
        private static bool IsBeingBought(BuyPointId buyPoint)
        {
            foreach (Seed seed in _asked.Keys)
                if (seed != null && seed.HasBuyPoint && seed.BuyPointId.Equals(buyPoint)) return true;
            return false;
        }

        /// <summary>Tells the database a buy point's seed went unsold. By seed as well as buy point, so a late one never empties the next stock.</summary>
        private static void Empty(BuyPointId buyPoint, uint seedNetId)
        {
            _awaitingRow[buyPoint] = 0;
            PersistenceBridge.Call("emptied", (ok, why) => { if (!ok) _awaitingRow.Remove(buyPoint); }, buyPoint.ToString(), seedNetId);
        }

        private static SeedDefinition Definition(string itemId)
        {
            WorldManager world = WorldManager.Instance;
            if (world == null || world.Buyables == null) return null;
            foreach (SeedDefinition definition in world.Buyables)
                if (definition != null && definition.ItemId == itemId) return definition;
            Logger.Warn($"Definition() 'ShopKeeper' — seed '{itemId}' is not in WorldManager's buyables");
            return null;
        }

        /// <summary>The shop closes with the database: every stocked seed goes, and every client forgets the rows until it returns.</summary>
        private void OnPersistenceLost()
        {
            if (PlayerManager.IsMaster)
            {
                Logger.Info($"OnPersistenceLost() '{gameObject.name}' — the database is gone; closing the shop, discarding {_stock.Count} seed(s)");
                foreach (uint id in new List<uint>(_stock.Values)) WorldManager.Find<Seed>(id)?.RequestDiscard();
            }
            ClearRows();
            RaiseAll();
        }

        // ── Deciding a sale (master) ──────────────────────────────────────────────

        private static void OnAnyPurchased(Seed seed)
        {
            _asked.Remove(seed);
            if (_trying.ContainsKey(seed))
            {
                bool mine = seed.OwnerId == PlayerManager.LocalPlayerId;
                FinishTry(seed, mine, mine ? null : "Someone else bought it");
            }
        }

        private static void OnAnyRestoredToShop(Seed seed)
        {
            _asked.Remove(seed);
            seed.CheckSuperseded();
            if (!_trying.ContainsKey(seed)) return;
            _refusals.TryGetValue(seed, out string why);
            FinishTry(seed, false, why ?? "Couldn't buy that. Try again");
        }

        /// <summary>A new master decides the purchases the old one left open: asked for and still stock.</summary>
        private void DecideOpenPurchases()
        {
            var open = new List<KeyValuePair<Seed, string>>(_asked);
            _asked.Clear();
            foreach (KeyValuePair<Seed, string> ask in open)
            {
                if (ask.Key == null || ask.Key.IsBought || !ask.Key.InShop) continue;
                Logger.Info($"DecideOpenPurchases() '{gameObject.name}' — deciding '{ask.Key.name}' for '{ask.Value}', left open by the last master");
                OnPurchaseRequested(ask.Key, ask.Value);
            }
        }

        // ── Trying a sale (buyer) ─────────────────────────────────────────────────

        private const float TRY_TIMEOUT_SECONDS = 10f;

        private static readonly Dictionary<Seed, Action<bool, string>> _trying = new Dictionary<Seed, Action<bool, string>>();
        private static readonly Dictionary<Seed, string> _refusals = new Dictionary<Seed, string>();

        /// <summary>
        /// Asks to buy a buy point's seed for the local player. done: whether it was bought, and if not, a line to show the
        /// player. Bought means the seed is theirs; it is not moved anywhere.
        /// </summary>
        public static void TrySale(Seed seed, Action<bool, string> done)
        {
            string me = PlayerManager.LocalPlayerId;
            if (seed == null || seed.IsBought || !seed.InShop) { done?.Invoke(false, "That is not for sale"); return; }
            if (!PersistenceBridge.IsConnected) { done?.Invoke(false, "The shop is closed"); return; }
            if (string.IsNullOrEmpty(me) || _instance == null) { done?.Invoke(false, "Couldn't buy that. Try again"); return; }
            if (_trying.ContainsKey(seed)) return;

            _trying[seed] = done;
            _refusals.Remove(seed);
            Logger.Info($"TrySale() 'ShopKeeper' — asking to buy '{seed.name}' at {(seed.HasBuyPoint ? seed.BuyPointId.ToString() : "no buyPoint")}");
            seed.RequestPurchase(me);
            _instance.StartCoroutine(_instance.TryTimeout(seed));
        }

        private IEnumerator TryTimeout(Seed seed)
        {
            yield return new WaitForSeconds(TRY_TIMEOUT_SECONDS);
            if (_trying.ContainsKey(seed)) FinishTry(seed, false, "The shop did not answer. Try again");
        }

        private static void FinishTry(Seed seed, bool bought, string why)
        {
            if (!_trying.TryGetValue(seed, out Action<bool, string> done)) return;
            _trying.Remove(seed);
            _refusals.Remove(seed);
            Logger.Info($"FinishTry() 'ShopKeeper' — '{(seed == null ? "?" : seed.name)}' {(bought ? "bought" : $"not bought: {why}")}");
            done?.Invoke(bought, why);
        }

        /// <summary>
        /// Asks the named buyer to pay, or refuses. Any refusal puts the seed back without charging: an uncharged sale
        /// cannot be undone, whereas a player can try again.
        /// </summary>
        private void Resolve(Seed seed, string buyerId)
        {
            if (seed == null || seed.IsBought || !seed.InShop) return;

            // Priced from the seed itself, so a cycle mid-sale never charges for a different crop.
            SeedDefinition sold = seed.seedDefinition;
            if (sold == null) { Refuse(seed, "has no definition, so it has no price"); return; }
            if (!sold.IsLoaded) { Refuse(seed, "has no price until the item tables arrive"); return; }

            // The database decides the money and checks the seed against the buy point's row: the buyer's client pays, then tells the master.
            if (_awaitingPayment.ContainsKey(seed.NetworkId)) return;
            _awaitingPayment[seed.NetworkId] = (seed, buyerId);
            string cropId = sold.ItemId;
            string buyPointId = seed.BuyPointId.ToString();
            var writer = new BytesWriter(BytesWriter.IntSize + sizeof(short) * 3 + System.Text.Encoding.UTF8.GetByteCount(buyerId)
                + System.Text.Encoding.UTF8.GetByteCount(cropId) + System.Text.Encoding.UTF8.GetByteCount(buyPointId));
            writer.AddInt((int)seed.NetworkId);
            writer.AddAutoString(buyerId);
            writer.AddAutoString(cropId);
            writer.AddAutoString(buyPointId);
            _bridge.SendToAll(PAY_REQUEST_ID, writer.Data);
            StartCoroutine(PaymentTimeout(seed.NetworkId));
            Logger.Info($"Resolve() '{gameObject.name}' — asked '{buyerId}' to pay for {buyPointId} '{cropId}'");
        }

        // ── Payment ───────────────────────────────────────────────────────────────

        private readonly Dictionary<uint, (Seed seed, string buyerId)> _awaitingPayment = new Dictionary<uint, (Seed, string)>();

        /// <summary>Only the buyer's client acts: it asks the database to take the price, and tells the master how that went.</summary>
        private void OnPayRequested(byte[] data)
        {
            var reader = new BytesReader(data);
            uint seedId = (uint)reader.NextInt();
            string buyerId = reader.NextAutoString();
            string cropId = reader.NextAutoString();
            string buyPointId = reader.NextAutoString();
            if (buyerId != PlayerManager.LocalPlayerId) return;

            PersistenceBridge.Buy(buyPointId, seedId, cropId, (paid, why) =>
            {
                if (!paid && WorldManager.Find<Seed>(seedId) is Seed asked)
                    _refusals[asked] = why == "cannot afford" ? "Not enough Thatch"
                                     : why == "wrong seed" ? "Something went wonky. Seed updated. Please try again"
                                     : "Couldn't buy that. Try again";
                if (!_bridge.CanSend) return;
                if (paid)
                {
                    var answer = new BytesWriter(BytesWriter.IntSize);
                    answer.AddInt((int)seedId);
                    _bridge.SendToAll(PAID_ID, answer.Data);
                    return;
                }
                string reason = why ?? "refused";
                var refusal = new BytesWriter(BytesWriter.IntSize + sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(reason));
                refusal.AddInt((int)seedId);
                refusal.AddAutoString(reason);
                _bridge.SendToAll(UNPAID_ID, refusal.Data);
            });
        }

        /// <summary>The buyer has paid, and the database has already marked the buy point: the seed becomes theirs.</summary>
        private void OnPaid(byte[] data)
        {
            if (!PlayerManager.IsMaster) return;
            uint seedId = (uint)new BytesReader(data).NextInt();
            if (!_awaitingPayment.TryGetValue(seedId, out var awaited))
            {
                Logger.Warn($"OnPaid() '{gameObject.name}' — seed {seedId} was paid for but this master was not waiting on it; see thatch_log to refund");
                return;
            }
            _awaitingPayment.Remove(seedId);

            Seed seed = awaited.seed;
            if (seed == null || seed.IsBought || !seed.InShop)
            {
                Logger.Warn($"OnPaid() '{gameObject.name}' — '{awaited.buyerId}' paid for seed {seedId}, which is no longer in the shop; see thatch_log to refund");
                return;
            }

            Logger.Info($"OnPaid() '{gameObject.name}' — sold {seed.BuyPointId} '{(seed.seedDefinition == null ? "?" : seed.seedDefinition.seedId)}' to '{awaited.buyerId}'");
            seed.Purchase(awaited.buyerId);
        }

        /// <summary>The database refused the payment: the seed goes back (and if it was the wrong seed, the row's own stock replaces it).</summary>
        private void OnUnpaid(byte[] data)
        {
            if (!PlayerManager.IsMaster) return;
            var reader = new BytesReader(data);
            uint seedId = (uint)reader.NextInt();
            string reason = reader.NextAutoString();
            if (!_awaitingPayment.TryGetValue(seedId, out var awaited)) return;
            _awaitingPayment.Remove(seedId);
            if (awaited.seed != null) Refuse(awaited.seed, $"was not paid for: {reason}");
        }

        private IEnumerator PaymentTimeout(uint seedId)
        {
            yield return new WaitForSeconds(PAYMENT_TIMEOUT_SECONDS);
            if (!_awaitingPayment.TryGetValue(seedId, out var awaited)) yield break;
            _awaitingPayment.Remove(seedId);
            if (awaited.seed != null) Refuse(awaited.seed, $"had no answer from the buyer's database within {PAYMENT_TIMEOUT_SECONDS} s");
        }

        /// <summary>Puts a seed back into shop state on every client; each buy point recalls its own stock.</summary>
        private void Refuse(Seed seed, string why)
        {
            Logger.Warn($"Refuse() '{gameObject.name}' — seed '{seed.name}' {why}; not a sale");
            seed.RestoreToShop();
        }

        private void OnValidate()
        {
            if (_bridge == null) _bridge = GetComponent<NetworkMessenger>();
        }
    }
}
