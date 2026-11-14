using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using Vulps.GrowAGarden.Ownership;
using Vulps.GrowAGarden.Persistence;

namespace Vulps.GrowAGarden
{
    /// <summary>
    /// Every stall, keyed by <see cref="StallId"/>. The database's stall rows are the fact (docs/persistence.md): what each stall
    /// stocks, whether it has sold this cycle, and which spawned seed is its stock. Every client mirrors the rows; the master
    /// spawns the seed a row names and tells the database its network id. The purchase is asked here and paid for in the
    /// database. See docs/shop.md.
    /// </summary>
    public class ShopKeeper : MonoBehaviour
    {
        private const string STALLS = "my_stalls";
        private const string INSTANCE = "my_instance";
        private const byte PAY_REQUEST_ID = 24;   // master -> buyer: seed id, buyer id, crop id, stall id
        private const byte PAID_ID = 25;          // buyer -> master: seed id
        private const byte UNPAID_ID = 26;        // buyer -> master: seed id, the database's reason

        /// <summary>How long the master waits for the buyer's database to answer before putting the seed back.</summary>
        private const float PAYMENT_TIMEOUT_SECONDS = 5f;

        [Tooltip("SceneManager's messenger. Message ids 24-26 on it; WorldSeed uses 1, SectorManager 2; 0, 3-6, 11, 16-19, 22 and 23 are retired.")]
        [SerializeField] private NetworkMessenger _bridge;

        /// <summary>One stall's database row, by the module's column order.</summary>
        private readonly struct StallRow
        {
            public readonly string SeedId;
            public readonly bool Sold;
            public readonly bool Pinned;
            public readonly uint SeedNetId;
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;

            public StallRow(JArray row)
            {
                SeedId = (string)row[3];
                Sold = (bool)row[4];
                Pinned = (bool)row[5];
                SeedNetId = (uint)row[7];
                Position = new Vector3((float)(double)row[8], (float)(double)row[9], (float)(double)row[10]);
                Rotation = new Quaternion((float)(double)row[11], (float)(double)row[12], (float)(double)row[13], (float)(double)row[14]);
            }
        }

        private static ShopKeeper _instance;
        private static readonly Dictionary<StallId, StallRow> _rows = new Dictionary<StallId, StallRow>();
        private static readonly Dictionary<StallId, uint> _stock = new Dictionary<StallId, uint>();   // stall → its seed's network id
        private static readonly Dictionary<uint, StallId> _stallOf = new Dictionary<uint, StallId>();
        private static readonly Dictionary<StallId, string> _stockItem = new Dictionary<StallId, string>();   // what kind each stall's stock is
        private static readonly HashSet<StallId> _taken = new HashSet<StallId>();
        private static readonly Dictionary<StallId, Action> _watchers = new Dictionary<StallId, Action>();
        private static readonly HashSet<StallId> _registering = new HashSet<StallId>();
        private static readonly Dictionary<StallId, uint> _awaitingRow = new Dictionary<StallId, uint>();   // master: the net id a stocked/emptied call will leave the row with
        private static long _nextRestockMs;

        /// <summary>Some stall's stock or sold-out mark changed. Every client.</summary>
        public static event Action StockChanged;

        /// <summary>Seconds to this instance's next restock, or a negative number before the database has said.</summary>
        public static float SecondsToRestock =>
            _nextRestockMs <= 0 ? -1f : Mathf.Max(0f, (_nextRestockMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000f);

        /// <summary>The seed stocking a stall, or null: none, or not spawned on this client yet.</summary>
        public static Seed StockAt(StallId stall)
        {
            if (!_stock.TryGetValue(stall, out uint id)) return null;
            Seed seed = SeedById(id);
            return seed != null && IsExpectedKind(stall, seed) ? seed : null;
        }

        /// <summary>The kind the row says a stall's stock is ("seed.tomato"), or empty if unknown.</summary>
        public static string ItemAt(StallId stall) => _stockItem.TryGetValue(stall, out string item) ? item : string.Empty;

        private static bool IsExpectedKind(StallId stall, Seed seed)
        {
            string expected = ItemAt(stall);
            return expected.Length == 0 || expected == seed.ItemId;
        }

        /// <summary>
        /// Whether the rows have moved this seed's stall on to a different seed: it is left over (an old cycle's stock, or one
        /// a master spawned and could not report). An empty stall is not enough, since a new seed can arrive before its row names it.
        /// </summary>
        public static bool IsSuperseded(Seed seed)
        {
            if (seed == null || !seed.HasStall || !HasTable) return false;
            return _stock.TryGetValue(seed.Stall, out uint id) && id != seed.NetworkId;
        }

        private static Seed SeedById(uint id) =>
            _arrived.TryGetValue(id, out Seed seed) && seed != null ? seed : WorldManager.Find<Seed>(id);

        // Stock seeds as they spawn here, by id: the runner may not find a seed from inside its own spawn.
        private static readonly Dictionary<uint, Seed> _arrived = new Dictionary<uint, Seed>();

        // Every client: purchases asked for and not yet bought, so a new master can decide what the old one left open.
        private static readonly Dictionary<Seed, string> _asked = new Dictionary<Seed, string>();   // purchase requests, with their buyer

        /// <summary>Whether a stall's row names a spawned seed, whether or not it has reached this client yet.</summary>
        public static bool HasStock(StallId stall) => _stock.ContainsKey(stall);

        /// <summary>Whether the database has a row for this stall in this instance.</summary>
        public static bool HasRow(StallId stall) => _rows.ContainsKey(stall);

        /// <summary>The stall the rows name a seed as stocking, if any.</summary>
        public static bool TryGetStall(uint seedId, out StallId stall) => _stallOf.TryGetValue(seedId, out stall);

        /// <summary>Whether this client has its instance's stall rows: connected, and joined with its room.</summary>
        public static bool HasTable => PersistenceBridge.IsConnected && PersistenceBridge.InRoom;

        /// <summary>Whether a stall has sold this cycle and will not restock until the next. Pinned stalls are never taken.</summary>
        public static bool IsTaken(StallId stall) => _taken.Contains(stall);

        /// <summary>Stalls this client knows of stocking a crop right now, unsold.</summary>
        public static int Stocked(string seedId)
        {
            int count = 0;
            foreach (KeyValuePair<StallId, uint> pair in _stock)
            {
                if (_taken.Contains(pair.Key)) continue;
                Seed seed = WorldManager.Find<Seed>(pair.Value);
                if (seed != null && !seed.IsDiscarded && seed.seedDefinition != null && seed.seedDefinition.seedId == seedId) count++;
            }
            return count;
        }

        /// <summary>A stall hears whenever its row changes. One listener per stall.</summary>
        public static void Watch(StallId stall, Action changed) => _watchers[stall] = changed;
        public static void Unwatch(StallId stall, Action changed)
        {
            if (_watchers.TryGetValue(stall, out Action current) && current == changed) _watchers.Remove(stall);
        }

        /// <summary>A stall this instance has no row for: the database rolls it (or pins it) and keeps its pose, so the master can stock it unloaded.</summary>
        public static void RegisterStall(StallId stall, Vector3 position, Quaternion rotation, float rarityMultiplier, string pinnedSeedId)
        {
            if (!HasTable || _rows.ContainsKey(stall) || !_registering.Add(stall)) return;
            PersistenceBridge.Call("register_stall", (registered, why) =>
            {
                _registering.Remove(stall);
                if (!registered) Logger.Warn($"RegisterStall() 'ShopKeeper' — {stall} not registered: {why}");
            }, stall.ToString(), pinnedSeedId ?? string.Empty, (double)rarityMultiplier,
               (double)position.x, (double)position.y, (double)position.z,
               (double)rotation.x, (double)rotation.y, (double)rotation.z, (double)rotation.w);
        }

        /// <summary>A seed spawned on this client: if a row already names it, it takes its stall now.</summary>
        public static void OnSeedSpawned(Seed seed)
        {
            if (seed == null) return;
            _arrived[seed.NetworkId] = seed;
            if (!_stallOf.TryGetValue(seed.NetworkId, out StallId stall)) return;
            seed.ApplyStall(stall);
            Raise(stall);
        }

        /// <summary>A seed is going. If it was a stall's unsold stock, the master tells the database the stall is empty.</summary>
        public static void OnSeedGone(Seed seed)
        {
            _asked.Remove(seed);
            if (seed != null && _arrived.TryGetValue(seed.NetworkId, out Seed known) && known == seed) _arrived.Remove(seed.NetworkId);
            if (_instance == null || seed == null || !PlayerManager.IsMaster || seed.IsBought) return;
            if (!_stallOf.TryGetValue(seed.NetworkId, out StallId stall)) return;
            Empty(stall, seed.NetworkId);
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
                // Left over from an earlier stock: never sold; it ends itself once let go, and the stall already has its real stock.
                _instance.Refuse(seed, $"is left over at {seed.Stall}, which holds {_stock[seed.Stall]} '{ItemAt(seed.Stall)}'");
                return;
            }
            if (!seed.HasStall || !_stock.TryGetValue(seed.Stall, out uint id) || id != seed.NetworkId)
            {
                // Said out loud: a dropped request leaves the seed in the buyer's hand, unbought and unplantable.
                _instance.Refuse(seed, $"is not its stall's stock (the stall holds {(seed.HasStall && _stock.TryGetValue(seed.Stall, out uint other) ? other.ToString() : "nothing")})");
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
            PersistenceBridge.Subscribe($"SELECT * FROM {STALLS}", $"SELECT * FROM {INSTANCE}");
        }

        private void Start()
        {
            _bridge.MessageToAll += OnMessageToAll;
            PlayerManager.BecameWorldMaster += DecideOpenPurchases;
            PlayerManager.BecameWorldMaster += StockMissing;
            Seed.AnyPurchased += OnAnyPurchased;
            Seed.AnyRestoredToShop += OnAnyRestoredToShop;
            WorldBridge.NetworkReady += StockMissing;
            CropCatalog.CropsChanged += StockMissing;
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
            CropCatalog.CropsChanged -= StockMissing;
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

        /// <summary>Tells one stall's listener, and anything showing totals, that the stall changed.</summary>
        private static void Raise(StallId stall)
        {
            if (_watchers.TryGetValue(stall, out Action changed)) changed?.Invoke();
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
            if (table == STALLS) ApplyRows();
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
            _stallOf.Clear();
            _stockItem.Clear();
            _taken.Clear();
            _awaitingRow.Clear();
            _nextRestockMs = 0;
        }

        /// <summary>Mirrors the instance's stall rows into the table every stall and seed reads, then the master stocks what is missing.</summary>
        private void ApplyRows()
        {
            _rows.Clear();
            _stock.Clear();
            _stallOf.Clear();
            _stockItem.Clear();
            _taken.Clear();
            if (HasTable)
            {
                foreach (JArray r in PersistenceBridge.Rows(STALLS))
                {
                    if (!StallId.TryParse((string)r[2], out StallId stall)) { Logger.Warn($"ApplyRows() 'ShopKeeper' — unreadable stall id '{r[2]}'"); continue; }
                    StallRow row = new StallRow(r);
                    _rows[stall] = row;
                    if (row.Sold) _taken.Add(stall);
                    if (_awaitingRow.TryGetValue(stall, out uint expected) && expected == row.SeedNetId) _awaitingRow.Remove(stall);
                    if (row.SeedNetId == 0) continue;
                    _stock[stall] = row.SeedNetId;
                    _stallOf[row.SeedNetId] = stall;
                    _stockItem[stall] = "seed." + row.SeedId;
                    SeedById(row.SeedNetId)?.ApplyStall(stall);
                }
            }
            foreach (Seed seed in new List<Seed>(_arrived.Values)) seed?.CheckSuperseded();
            RaiseAll();
            StockMissing();
        }

        // ── Stocking (master) ─────────────────────────────────────────────────────

        /// <summary>The master spawns the crop each unsold row names and has no seed for, and reports the seed it got.</summary>
        private void StockMissing()
        {
            if (!PlayerManager.IsMaster || !HasTable || !WorldManager.CanSpawn || !CropCatalog.IsLoaded) return;
            foreach (KeyValuePair<StallId, StallRow> pair in new List<KeyValuePair<StallId, StallRow>>(_rows))
            {
                StallId stall = pair.Key;
                StallRow row = pair.Value;
                if (row.Sold || row.SeedId.Length == 0 || _awaitingRow.ContainsKey(stall)) continue;

                if (row.SeedNetId != 0)
                {
                    // Its seed went with a closed shop or a master that left: the stall is empty, and stocks on the next update.
                    if (SeedById(row.SeedNetId) == null) Empty(stall, row.SeedNetId);
                    continue;
                }

                SeedDefinition definition = Definition(row.SeedId);
                if (definition == null || !definition.IsLoaded || definition.seedPrefab == null || !definition.MayBeStocked) continue;

                NetworkObject spawned = WorldManager.Spawn(definition.seedPrefab, row.Position, row.Rotation, $"StockMissing() '{gameObject.name}' {stall}");
                Seed seed = spawned == null ? null : spawned.GetComponent<Seed>();
                if (seed == null)
                {
                    if (spawned != null) Logger.Error($"StockMissing() '{gameObject.name}' — spawned '{spawned.name}' has no Seed component");
                    continue;
                }

                seed.PlaceInShop(row.Position, row.Rotation);
                uint id = spawned.Id.Raw;
                _arrived[id] = seed;
                _awaitingRow[stall] = id;
                Logger.Info($"StockMissing() '{gameObject.name}' — stocked {stall} with '{row.SeedId}' (seed {id})");
                PersistenceBridge.Call("stocked", (ok, why) =>
                {
                    if (ok) return;
                    _awaitingRow.Remove(stall);
                    Logger.Warn($"StockMissing() 'ShopKeeper' — {stall} stocked with seed {id}, but the database refused it: {why}");
                }, stall.ToString(), id);
            }
        }

        /// <summary>Tells the database a stall's seed went unsold. By seed as well as stall, so a late one never empties the next stock.</summary>
        private static void Empty(StallId stall, uint seedNetId)
        {
            _awaitingRow[stall] = 0;
            PersistenceBridge.Call("emptied", (ok, why) => { if (!ok) _awaitingRow.Remove(stall); }, stall.ToString(), seedNetId);
        }

        private static SeedDefinition Definition(string seedId)
        {
            WorldManager world = WorldManager.Instance;
            if (world == null || world.Buyables == null) return null;
            foreach (SeedDefinition definition in world.Buyables)
                if (definition != null && definition.seedId == seedId) return definition;
            Logger.Warn($"Definition() 'ShopKeeper' — crop '{seedId}' is not in WorldManager's buyables");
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
        /// Asks to buy a stall's seed for the local player. done: whether it was bought, and if not, a line to show the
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
            Logger.Info($"TrySale() 'ShopKeeper' — asking to buy '{seed.name}' at {(seed.HasStall ? seed.Stall.ToString() : "no stall")}");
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
            if (!sold.IsLoaded) { Refuse(seed, "has no price until the crop table arrives"); return; }

            // The database decides the money and checks the seed against the stall's row: the buyer's client pays, then tells the master.
            if (_awaitingPayment.ContainsKey(seed.NetworkId)) return;
            _awaitingPayment[seed.NetworkId] = (seed, buyerId);
            string cropId = sold.seedId;
            string stallId = seed.Stall.ToString();
            var writer = new BytesWriter(BytesWriter.IntSize + sizeof(short) * 3 + System.Text.Encoding.UTF8.GetByteCount(buyerId)
                + System.Text.Encoding.UTF8.GetByteCount(cropId) + System.Text.Encoding.UTF8.GetByteCount(stallId));
            writer.AddInt((int)seed.NetworkId);
            writer.AddAutoString(buyerId);
            writer.AddAutoString(cropId);
            writer.AddAutoString(stallId);
            _bridge.SendToAll(PAY_REQUEST_ID, writer.Data);
            StartCoroutine(PaymentTimeout(seed.NetworkId));
            Logger.Info($"Resolve() '{gameObject.name}' — asked '{buyerId}' to pay for {stallId} '{cropId}'");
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
            string stallId = reader.NextAutoString();
            if (buyerId != PlayerManager.LocalPlayerId) return;

            PersistenceBridge.Buy(stallId, seedId, cropId, (paid, why) =>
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

        /// <summary>The buyer has paid, and the database has already marked the stall: the seed becomes theirs.</summary>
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

            Logger.Info($"OnPaid() '{gameObject.name}' — sold {seed.Stall} '{(seed.seedDefinition == null ? "?" : seed.seedDefinition.seedId)}' to '{awaited.buyerId}'");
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

        /// <summary>Puts a seed back into shop state on every client; each stall recalls its own stock.</summary>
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
