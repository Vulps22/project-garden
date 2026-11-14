using System;
using System.Collections;
using Fusion;
using UnityEngine;
using Vulps.GrowAGarden.Ownership;

namespace Vulps.GrowAGarden
{
    /// <summary>
    /// The world's heartbeat, and the catalogue of what can be stocked.
    ///
    /// Every N seconds it raises StockRecycled and ShopKeeper clears every stall, so an exploration area
    /// stops being one-and-done and the map is worth re-walking because it is a different map
    /// now. Roadmap step 4.
    ///
    /// The master decides the cycle. It sends the seconds to the next one on every cycle and to late joiners, so every
    /// client keeps the same deadline: the restock timer shows it, and a new master carries it on.
    /// </summary>
    public class WorldManager : MonoBehaviour
    {
        public static WorldManager Instance { get; private set; }

        /// <summary>Re-roll every slot in the world. Master only; see the class note.</summary>
        public static event Action StockRecycled;

        [Tooltip("Everything a slot can stock. SeedDefinition is a MonoBehaviour, so these are " +
                 "component references — put one of each crop on a child of this object. A plain " +
                 "array of references rather than a [Serializable] wrapper class, because arrays " +
                 "of those arrive empty from the bundle export.")]
        [SerializeField] private SeedDefinition[] _buyables;

        [Tooltip("Seconds between world-wide stock cycles.")]
        [SerializeField] private float _recycleSeconds = 300f;

        [Tooltip("SceneManager's messenger. Message id 11 on it, the restock clock.")]
        [SerializeField] private NetworkMessenger _bridge;

        private const byte CLOCK_ID = 11;

        /// <summary>Seconds to the next restock, or a negative number until the master has said.</summary>
        public static float SecondsToRestock =>
            Instance == null || !Instance._clockKnown ? -1f : Mathf.Max(0f, Instance._nextRecycleAt - Time.time);

        private bool _clockKnown;


        public System.Collections.Generic.IReadOnlyList<SeedDefinition> Buyables => _buyables;

        // ── Object lifecycle ──────────────────────────────────────────────────────
        //
        // The callsite for anything entering or leaving the world. Components and
        // orchestrators come here; WorldBridge is one layer further down and is theirs to
        // reach only through this. Managers call the bridge directly — a manager calling a
        // manager is the sideways call the layering forbids.

        /// <summary>
        /// Puts a registered prefab into the world, master-owned, at a pose. Null on any
        /// failure, having logged it against <paramref name="context"/>.
        /// </summary>
        public static NetworkObject Spawn(NetworkObject prefab, Vector3 position, Quaternion rotation, string context)
            => WorldBridge.Spawn(prefab, position, rotation, context);

        /// <summary>
        /// Takes an object out of the world. False, and loud, if it could not — Fusion's own
        /// Despawn does nothing without state authority and says nothing about it.
        /// </summary>
        public static bool Despawn(NetworkObject obj, string context)
            => WorldBridge.Despawn(obj, context);

        /// <summary>Whether Fusion can create an object right now.</summary>
        public static bool CanSpawn => WorldBridge.CanSpawn;

        /// <summary>The spawned object with this network id, or null.</summary>
        public static NetworkObject Find(uint rawId) => WorldBridge.Find(rawId);

        /// <summary>The component of type T on the object with this network id, or null.</summary>
        public static T Find<T>(uint rawId) where T : Component => WorldBridge.Find<T>(rawId);

        /// <summary>
        /// Takes an object out of the world only if this client simulates it, silently. For the
        /// line every client runs where exactly one should act.
        /// </summary>
        public static bool DespawnIfStateAuthority(NetworkObject obj)
            => WorldBridge.DespawnIfStateAuthority(obj);

        /// <summary>
        /// Asks for state authority over an object and waits for it, reporting the outcome
        /// through <paramref name="granted"/>. How long it waits is not the caller's to say.
        /// </summary>
        public static IEnumerator TakeAuthority(NetworkObject obj, Action<bool> granted)
            => WorldBridge.TakeAuthority(obj, granted);

        /// <summary>The wait, for callers that want to name it in a message.</summary>
        public static float AuthorityTimeout => WorldBridge.AuthorityTimeout;

        private float _nextRecycleAt = float.PositiveInfinity;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Logger.Warn($"Awake() '{gameObject.name}' — a second WorldManager; destroying this one");
                Destroy(this);
                return;
            }
            Instance = this;

            // First thing this assembly prints, so everything after it belongs to this run.
            Logger.BeginSession();

            if (_buyables != null) foreach (SeedDefinition definition in _buyables) Persistence.CropCatalog.Register(definition);
        }

        private void OnEnable()
        {
            // Deliberately not Awake. The first cycle spawns, and spawning before Fusion has
            // given this peer a player index makes it instantiate the prefab and *then* throw
            // out of Simulation.GetNextId(), leaving an orphan nothing will ever clean up.
            if (WorldBridge.IsNetworkReady) BeginCycling();
            else WorldBridge.NetworkReady += BeginCycling;
        }

        private void OnDisable() => WorldBridge.NetworkReady -= BeginCycling;

        private void Start()
        {
            if (_bridge == null) { Logger.Warn($"Start() '{gameObject.name}' — no messenger; the restock clock stays on the master"); return; }
            _bridge.MessageToAll += OnMessageToAll;
            PlayerManager.OtherPlayerJoined += SendClock;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_buyables != null) foreach (SeedDefinition definition in _buyables) Persistence.CropCatalog.Unregister(definition);
            if (_bridge != null) _bridge.MessageToAll -= OnMessageToAll;
            PlayerManager.OtherPlayerJoined -= SendClock;

            // Static events outlive the scene that filled them. SceneNetworking clears its own
            // for the same reason; a stale subscriber here would be a destroyed ShopKeeper.
            StockRecycled = null;
        }

        /// <summary>
        /// Stocks the world once, immediately, and starts the clock.
        ///
        /// Stalls ask for their own stock, so the first cycle has nothing to clear; it starts the clock.
        /// </summary>
        private void BeginCycling()
        {
            // Deferred a frame rather than cycled here. StockRecycled is a static event and
            // ShopKeeper subscribes in its own Start, whose order against this one is undefined
            // — and IsNetworkReady is a static that outlives the scene it describes, so on a world
            // transition this can be true before a single stall exists. Firing into no subscribers
            // leaves every stall empty until the next cycle, minutes later.
            //
            // EconomyManager defers its own first broadcast for the same reason.
            StartCoroutine(BeginNextFrame());
        }

        private System.Collections.IEnumerator BeginNextFrame()
        {
            yield return null;
            if (!_clockKnown) _nextRecycleAt = Time.time + _recycleSeconds;
            Recycle();
        }

        private void Update()
        {
            if (Time.time < _nextRecycleAt) return;
            _nextRecycleAt = Time.time + _recycleSeconds;
            Recycle();
        }

        private void Recycle()
        {
            if (!PlayerManager.IsMaster) return;

            _clockKnown = true;
            SendClock();
            Logger.Info($"Recycle() '{gameObject.name}' — cycling world stock, {(_buyables == null ? 0 : _buyables.Length)} buyables");
            StockRecycled?.Invoke();
        }

        // ── The clock ─────────────────────────────────────────────────────────────

        /// <summary>The master tells everyone how long until the next cycle.</summary>
        private void SendClock()
        {
            if (!PlayerManager.IsMaster || !_clockKnown || _bridge == null || !_bridge.CanSend) return;
            var writer = new BytesWriter(BytesWriter.FloatSize);
            writer.AddFloat(Mathf.Max(0f, _nextRecycleAt - Time.time));
            _bridge.SendToAll(CLOCK_ID, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            if (id != CLOCK_ID || PlayerManager.IsMaster) return;
            _nextRecycleAt = Time.time + new BytesReader(data).NextFloat();
            _clockKnown = true;
        }

        private void OnValidate()
        {
            if (_recycleSeconds < 1f) _recycleSeconds = 1f;
        }
    }
}
