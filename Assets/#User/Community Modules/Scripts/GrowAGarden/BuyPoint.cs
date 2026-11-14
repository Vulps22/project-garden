using UnityEngine;
using Vulps.GrowAGarden.Interaction;
using Vulps.GrowAGarden.Islands;
using Vulps.GrowAGarden.Ownership;

namespace Vulps.GrowAGarden
{
    /// <summary>
    /// A shop buy point, on whichever clients have it loaded. It shows the crop its database row names and holds the seed
    /// the master spawned for it. It registers itself with the database only once the local player is in its island
    /// cell, or at its Garden, so only buy points someone is near have rows. What is stocked, what it costs and whether a
    /// sale happened are the database's (<see cref="ShopKeeper"/>, docs/shop.md).
    ///
    /// Every buy point behaves the same, Garden or island: one sale per cycle, rerolled when its instance restocks. A
    /// pinned buy point (Override set) restocks after every sale.
    /// </summary>
    public class BuyPoint : MonoBehaviour
    {
        [Tooltip("The socket this buy point stocks. It holds the goods; the ShopKeeper decides what they are and what they cost.")]
        [SerializeField] private Socket _socket;

        [Tooltip("Pin this buy point to one crop: it always stocks this rather than rolling, and restocks after every sale. Must be in WorldManager's buyables.")]
        [SerializeField] private SeedDefinition _override;

        [Tooltip("How much this buy point favours rare stock. 1 leaves the world's weights alone; higher makes uncommon things more likely.")]
        [SerializeField] private float _rarityMultiplier = 1f;

        [Tooltip("The sign. Optional — a buy point with no sign simply does not show its prices.")]
        [SerializeField] private BuyPointDisplay _display;

        [Tooltip("The trigger round the buy point that plays a special seed's voiceover. On only while it holds such a seed.")]
        [SerializeField] private ApproachVoiceZone _voiceZone;

        private const float GARDEN_REACH = 110f;   // a Garden's clear zone: being this near its centre counts as at the Garden
        private const float NEAR_CHECK_SECONDS = 1f;

        private Seed _currentSeed;
        private bool _hasId;
        private BuyPointId _id;
        private SpawnableIsland _island;
        private Garden _garden;
        private bool _near;
        private float _nextNearCheck;

        /// <summary>Sets how much this buy point favours rare stock; an island's buy point gets this from the world seed.</summary>
        public void SetRarityMultiplier(float multiplier) => _rarityMultiplier = Mathf.Max(1f, multiplier);

        /// <summary>This buy point's id, once it can be worked out.</summary>
        public bool TryGetId(out BuyPointId id)
        {
            id = _id;
            return _hasId;
        }

        private void OnEnable()
        {
            if (_socket != null) _socket.Leaving += OnLeaving;
        }

        private void OnDisable()
        {
            if (_socket != null) _socket.Leaving -= OnLeaving;
        }

        // Start, not Awake: an island buy point is given its cell by the island after it is instantiated.
        private void Start()
        {
            if (_socket == null) return;
            if (!ResolveId()) { Logger.Warn($"Start() '{gameObject.name}' — could not work out this buy point's id; it will not stock"); return; }
            ShopKeeper.Watch(_id, OnBuyPointChanged);
            _nextNearCheck = Time.time + Random.value * NEAR_CHECK_SECONDS;
            OnBuyPointChanged();
        }

        private void Update()
        {
            if (!_hasId || Time.time < _nextNearCheck) return;
            _nextNearCheck = Time.time + NEAR_CHECK_SECONDS;
            bool near = LocalPlayerIsNear();
            if (near == _near) return;
            _near = near;
            if (near) OnBuyPointChanged();
        }

        /// <summary>The local player is in this buy point's island cell, or at its Garden.</summary>
        private bool LocalPlayerIsNear()
        {
            Transform head = PlayerManager.LocalPlayerHead;
            if (head == null) return false;
            if (_island != null && _island.HasCell)
                return IslandField.TryCellAt(head.position, out Vector2Int cell) && cell == _island.Cell;
            Vector3 centre = _garden != null ? _garden.transform.position : transform.position;
            return Garden.FlatSqr(centre, head.position) <= GARDEN_REACH * GARDEN_REACH;
        }

        private void OnDestroy()
        {
            if (_hasId) ShopKeeper.Unwatch(_id, OnBuyPointChanged);
            SetCurrentSeed(null);
        }

        /// <summary>This buy point's row changed: show its crop, take its seed onto the shelf, and register it if the local player is near and the database has no row for it.</summary>
        private void OnBuyPointChanged()
        {
            Seed stock = ShopKeeper.StockAt(_id);
            if (stock != _currentSeed) Adopt(stock);
            if (_currentSeed == null && _display != null) _display.Show(ShopKeeper.CropAt(_id));

            if (!_near || !ShopKeeper.HasTable || ShopKeeper.HasRow(_id)) return;
            ShopKeeper.RegisterBuyPoint(_id, _socket.transform.position, _socket.transform.rotation, _rarityMultiplier,
                                     _override == null ? null : _override.seedId);
        }

        /// <summary>
        /// Works out this buy point's id from where it is: the island cell it stands on, else the
        /// Garden in its sector; and its socket's place on that island, or its place among the
        /// Garden's buy points.
        /// </summary>
        private bool ResolveId()
        {
            if (!SectorManager.IsReady) return false;

            SpawnableIsland island = GetComponentInParent<SpawnableIsland>();
            BuyPointSocket socket = GetComponentInParent<BuyPointSocket>();
            Garden garden = island == null ? GetComponentInParent<Garden>() : null;
            int index;
            if (island != null && socket != null)
                index = island.SocketIndex(socket);
            else
                index = System.Array.IndexOf((garden != null ? garden.transform : transform.root).GetComponentsInChildren<BuyPoint>(true), this);
            if (index < 0 || index > byte.MaxValue) return false;

            // A Garden's buy points are named by where the Garden stands, to the metre: several Gardens share a sector.
            Vector3 at = garden != null ? garden.transform.position : transform.root.position;
            _island = island;
            _garden = garden;
            _id = island != null && island.HasCell
                ? BuyPointId.Island(island.Cell, (byte)index)
                : BuyPointId.Garden(new Vector2Int(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.z)), (byte)index);
            _hasId = true;
            Logger.Info($"ResolveId() '{gameObject.name}' — buy point {_id}, rarity x{_rarityMultiplier:0}");
            return true;
        }

        /// <summary>Takes the buy point's current stock onto the shelf, letting go of anything it held before.</summary>
        private void Adopt(Seed stock)
        {
            if (_currentSeed != null)
            {
                SetCurrentSeed(null);
                _socket.Release();
            }

            if (stock == null) return;

            SetCurrentSeed(stock);
            _socket.Hold(stock.gameObject);
        }

        /// <summary>
        /// The stock has genuinely left the socket in a VR hand: the holder's client asks to buy it, because only that
        /// machine knows its own hand is on the seed. A seed shoved out with nobody holding it is not a sale: the socket's
        /// auto-recall brings it back on whichever client simulates it. Refused, the seed goes back to the buy point.
        /// </summary>
        private void OnLeaving(GameObject leaving)
        {
            if (leaving == null || !leaving.TryGetComponent(out Seed seed)) return;
            // By buy point, not by _currentSeed: a peer's buy point can lag a restock, and a seed it has not adopted yet must still sell.
            if (!seed.HasBuyPoint || !_hasId || !seed.BuyPointId.Equals(_id) || seed.IsBought || !seed.InShop) return;
            if (seed.IsHeld) TrySale(seed, (bought, why) => { if (!bought) Notifications.Notifier.Push(why); });
        }

        /// <summary>
        /// Asks to buy a buy point's seed for the local player; done says whether it was bought, or what to tell them. The one
        /// way to buy, for a VR hand pulling the seed out and a 2D player pressing F alike.
        /// </summary>
        public static void TrySale(Seed seed, System.Action<bool, string> done) => ShopKeeper.TrySale(seed, done);

        private void SetCurrentSeed(Seed seed)
        {
            if (_currentSeed == seed) return;
            if (_currentSeed != null) _currentSeed.LifecycleChanged -= OnCurrentSeedLifecycleChanged;

            _currentSeed = seed;
            if (_voiceZone != null) _voiceZone.Show(_currentSeed != null ? _currentSeed.seedDefinition : null);
            if (_currentSeed == null) return;

            _currentSeed.LifecycleChanged += OnCurrentSeedLifecycleChanged;
            if (_display != null) _display.Show(_currentSeed.seedDefinition);
        }

        /// <summary>A refused sale puts the seed back into shop state on every client; this brings it home.</summary>
        private void OnCurrentSeedLifecycleChanged()
        {
            Seed seed = _currentSeed;
            if (seed == null || !seed.InShop || seed.IsHeld || !string.IsNullOrEmpty(seed.HolderId)) return;
            if (_socket.HasLeft(seed.gameObject)) _socket.RecallHere();
        }

        private void OnValidate()
        {
            if (_socket == null) _socket = GetComponentInChildren<Socket>(true);
            if (_display == null) _display = GetComponentInChildren<BuyPointDisplay>(true);
            if (_voiceZone == null) _voiceZone = GetComponentInChildren<ApproachVoiceZone>(true);
            if (_rarityMultiplier < 1f) _rarityMultiplier = 1f;
            if (_override != null && _override.seedPrefab == null)
                Logger.Warn($"OnValidate() '{gameObject.name}' — override '{_override.seedId}' names no seedPrefab; buy point cannot stock");
        }
    }
}
