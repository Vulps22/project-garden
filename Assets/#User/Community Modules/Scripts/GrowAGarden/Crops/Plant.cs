using Fusion;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Motion;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>
    /// A crop in the ground. Spawned by the master into a PlantSlot, grows there, and is never
    /// touched by a player.
    ///
    /// That last point is what makes this class small. A plant has no XRGrabInteractable, no
    /// NetworkGrabbable, no SingleHolderFilter, no ReturnableEntity, AlignableEntity, HoveringEntity
    /// or KinematicController — six components that exist only for things a hand can reach, and
    /// nothing can reach a plant. What players take is Produce.
    ///
    /// It keeps AuthorityController under the Master rule: a new master client has to be able to
    /// claim one, and a plant needs no ground under it to be simulated from anywhere.
    ///
    /// Growth is derived, never sent: every client compares now against _plantedTimestamp and
    /// arrives at the same scale, so syncing one timestamp syncs the whole thing forever.
    /// </summary>
    public abstract class Plant : MonoBehaviour, IAuthoritySource, ILifecycleNotifier, IPlantSlotOccupant
    {
        [SerializeField] public SeedDefinition seedDefinition;
        [SerializeField] public NetworkMessenger networkBridge;

        [Tooltip("The body that scales as the plant grows. Usually the root.")]
        [SerializeField] protected Transform _bodyToScale;

        [Tooltip("Full size of the body once grown.")]
        [SerializeField] protected float _maxScale = 1f;

        public uint NetworkId => networkBridge?.Object == null ? 0u : networkBridge.Object.Id.Raw;

        /// <summary>A plant has no physics and its decisions are the master's, so the master keeps it wherever it is.</summary>
        public AuthorityRule Authority => AuthorityRule.Master;

        public event System.Action LifecycleChanged;

        /// <summary>Unix seconds when this was planted. The only growth state there is.</summary>
        protected long _plantedTimestamp;

        /// <summary>Unix seconds when withering began, or 0 while the plant is still alive.</summary>
        protected long _witherTimestamp;

        /// <summary>The Plot this occupies, on every client — it is also where the plant is.</summary>
        protected PlotStateManager _plot;

        /// <summary>Which of the Plot's slots this stands in. A Plant is always planted into one,
        /// unlike a Produce, which may have none (a BearingPlant's socket-hung fruit occupies no
        /// slot at all).</summary>
        protected int _slotIndex = -1;

        private bool _hasBorne;
        private bool _ripeAtOnce;   // the grow wand touched it: whatever it bears comes out ripe

        /// <summary>Grown from a dev seed or touched by the grow wand: what it bears pays practice Thatch (docs/dev-tools.md).</summary>
        public bool IsDev { get; private set; }

        public bool HasLocalAuthority =>
            networkBridge != null && networkBridge.Object != null && networkBridge.Object.HasStateAuthority;

        private CropTimes _times;
        private bool _timesStamped;

        /// <summary>
        /// The durations this was planted with: its slot row's, kept once read so they outlast the slot. One planted
        /// outside a Plot (the Developer Market, the tutorial) has the crop's own.
        /// </summary>
        protected bool TryGetTimes(out CropTimes times)
        {
            if (!_timesStamped && _plot != null && _slotIndex >= 0 && _plot.TryGetTimes(_slotIndex, out _times)) _timesStamped = true;
            if (_timesStamped) { times = _times; return true; }
            bool own = seedDefinition != null && seedDefinition.IsLoaded;
            times = own ? new CropTimes(seedDefinition.growthDuration, seedDefinition.ripenDuration, seedDefinition.witherDuration) : default;
            return own;
        }

        /// <summary>How long this takes to grow, as planted; 0 while unknown.</summary>
        protected float GrowthSeconds => TryGetTimes(out CropTimes times) ? times.Growth : 0f;

        /// <summary>How long what this bears takes to ripen, as planted; 0 while unknown.</summary>
        protected float RipenSeconds => TryGetTimes(out CropTimes times) ? times.Ripen : 0f;

        /// <summary>Growth completion [0,1], derived from the clock on every client.</summary>
        public float GetGrowthCompletion()
        {
            if (_plantedTimestamp == 0 || !TryGetTimes(out CropTimes times)) return 0f;
            float duration = Mathf.Max(0.01f, times.Growth);
            long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Mathf.Clamp01((now - _plantedTimestamp) / duration);
        }

        /// <summary>Wither completion [0,1]. Zero while the plant is still alive.</summary>
        public float GetWitherCompletion()
        {
            if (_witherTimestamp == 0 || !TryGetTimes(out CropTimes times)) return 0f;
            float duration = Mathf.Max(0.01f, times.Wither);
            long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Mathf.Clamp01((now - _witherTimestamp) / duration);
        }

        protected virtual void Awake()
        {
            // Awake, not Start: Fusion raises Spawned() while instantiating a runtime-spawned
            // prefab, before Unity reaches Start. See runtime-spawn.md.
            networkBridge.OnSpawned += OnSpawned;
            networkBridge.OnStateAuthorityChanged += OnStateAuthorityChanged;
            networkBridge.MessageToProxies += OnMessageToProxies;
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
        }

        protected virtual void OnDestroy()
        {
            if (networkBridge != null)
            {
                networkBridge.OnSpawned -= OnSpawned;
                networkBridge.OnStateAuthorityChanged -= OnStateAuthorityChanged;
                networkBridge.MessageToProxies -= OnMessageToProxies;
            }
            PlayerManager.OtherPlayerJoined -= OnOtherPlayerJoined;
        }

        private void OnSpawned()
        {
            ApplyBodyScale();
            LifecycleChanged?.Invoke();
        }

        private void OnOtherPlayerJoined() => broadcastState();

        /// <summary>
        /// Only the master re-asserts. A client that has just gained authority knows least about
        /// the object, and asserting its stale copy over everyone else is how the 2026-09-02 bugs
        /// happened.
        /// </summary>
        private void OnStateAuthorityChanged(bool hasAuthority)
        {
            if (hasAuthority && PlayerManager.IsMaster) broadcastState();
        }

        /// <summary>
        /// Called by the master immediately after spawning, before anyone else has this object.
        /// Sets the facts that define the plant so the state broadcast has something true to say.
        /// </summary>
        public void Init(PlotStateManager plot, int slotIndex, long plantedTimestamp, bool dev = false)
        {
            IsDev = dev;
            _plot = plot;
            _slotIndex = slotIndex;
            _plantedTimestamp = plantedTimestamp;
            if (_plot != null) OnPlotKnown(_plot);
            ApplyBodyScale();
            broadcastState();
        }

        private void Update()
        {
            ApplyBodyScale();

            // Withered away: the Plot's owner frees the slot, wherever they are.
            if (_witherTimestamp != 0 && _plot != null && GetWitherCompletion() >= 1f) _plot.Done(_slotIndex);

            // Every decision below belongs to the master. Growth itself is derived, so proxies
            // stay in step without being told anything.
            if (!HasLocalAuthority || !PlayerManager.IsMaster) return;

            if (!_hasBorne && GetGrowthCompletion() >= 1f)
            {
                _hasBorne = true;
                OnFullyGrown();
                return;
            }

            if (_witherTimestamp != 0 && GetWitherCompletion() >= 1f) End();
        }

        /// <summary>
        /// Scales the body from the clock. Runs on every client, every frame, and sends nothing —
        /// this is the derivation tier working as intended.
        /// </summary>
        protected virtual void ApplyBodyScale()
        {
            if (_bodyToScale == null) return;

            float scale = GetGrowthCompletion() * _maxScale;
            if (_witherTimestamp != 0) scale *= 1f - GetWitherCompletion();
            _bodyToScale.localScale = Vector3.one * scale;
        }

        /// <summary>The body has finished growing. Master only. Bear, or become the crop.</summary>
        protected abstract void OnFullyGrown();

        /// <summary>
        /// The Developer Market's grow wand touched it. Master only: moves the planted time back so it is grown now, and
        /// what it bears comes out ripe; already grown, it ripens what hangs on it. The clock does the rest everywhere.
        /// </summary>
        /// <summary>Master only: the grow wand touched it, so it and everything it bears is a dev item from now on.</summary>
        public void MarkDev()
        {
            if (!PlayerManager.IsMaster || !HasLocalAuthority || IsDev) return;
            IsDev = true;
            OnMarkedDev();
            broadcastState();
        }

        /// <summary>It became a dev item: a bearing plant marks what already hangs on it.</summary>
        protected virtual void OnMarkedDev() { }

        public void GrowNow()
        {
            if (!PlayerManager.IsMaster || !HasLocalAuthority || !TryGetTimes(out CropTimes times)) return;
            _ripeAtOnce = true;
            if (_hasBorne) { OnGrownTouched(); return; }
            long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _plantedTimestamp = now - (long)Mathf.Ceil(Mathf.Max(0.01f, times.Growth)) - 1;
            ApplyBodyScale();
            broadcastState();
        }

        /// <summary>What it bears is ripe the moment it appears: a potato dug from under a grown plant.</summary>
        protected virtual bool BearsRipe => false;

        /// <summary>The wand touched a plant that has already grown. Bearing plants ripen what they hold.</summary>
        protected virtual void OnGrownTouched() { }

        /// <summary>When the produce this plant gives starts ripening: now, or already done if the wand touched it or the plant bears ripe.</summary>
        protected long RipenStart()
        {
            long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!(_ripeAtOnce || BearsRipe) || !TryGetTimes(out CropTimes times)) return now;
            return now - (long)Mathf.Ceil(Mathf.Max(0.01f, times.Ripen)) - 1;
        }

        /// <summary>Starts the plant dying. Master only; the clock does the rest on every client.</summary>
        protected void BeginWithering()
        {
            if (_witherTimestamp != 0) return;
            _witherTimestamp = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            broadcastState();
        }

        /// <summary>
        /// Torn out before its time, because its owner's Plot was cleaned up. Everything the
        /// plant put into the world goes with it.
        /// </summary>
        public void Uproot()
        {
            if (!PlayerManager.IsMaster) return;
            OnUprooted();
            _plot = null;           // PlotCleanup clears the Plot itself; End() must not fight it
            _slotIndex = -1;
            End();
        }

        /// <summary>Last chance to take down anything this plant spawned. Master only.</summary>
        protected virtual void OnUprooted() { }

        /// <summary>
        /// The plant's life is over: let the PlantSlot go and stop existing. Despawn destroys this on
        /// every client, so it needs no announcement of its own.
        /// </summary>
        protected void End()
        {
            if (_plot != null) _plot.Release(_slotIndex);

            NetworkObject obj = networkBridge == null ? null : networkBridge.Object;
            WorldManager.DespawnIfStateAuthority(obj);
        }

        public void broadcastState()
        {
            if (networkBridge == null || networkBridge.Object == null) return;
            if (!networkBridge.Object.HasStateAuthority) return;

            // One int for the plot's NetworkId, one byte for which of its slots this stands in —
            // an added field on top of the raw slot id this used to write. Forgetting to grow the
            // pre-sized BytesWriter to match is exactly the trap plot-ownership.md warns about.
            BytesWriter writer = new BytesWriter(BytesWriter.IntSize * 5 + BytesWriter.ByteSize * 2 + GetExtraBroadcastStateSize());
            writer.AddInt((int)(_plot == null ? 0u : _plot.NetworkId));
            writer.AddByte((byte)_slotIndex);
            writer.AddInt((int)(_plantedTimestamp >> 32));
            writer.AddInt((int)(_plantedTimestamp & 0xFFFFFFFFL));
            writer.AddInt((int)(_witherTimestamp >> 32));
            writer.AddInt((int)(_witherTimestamp & 0xFFFFFFFFL));
            writer.AddByte(IsDev ? (byte)1 : (byte)0);
            OnWriteBroadcastState(writer);
            networkBridge.SendToProxies((byte)PlantMessageType.stateSync, writer.Data);
        }

        private void OnMessageToProxies(byte id, byte[] data)
        {
            if ((PlantMessageType)id != PlantMessageType.stateSync) return;

            BytesReader reader = new BytesReader(data);
            AdoptSlot((uint)reader.NextInt(), (int)reader.NextByte());
            long high = reader.NextInt();
            long low = (uint)reader.NextInt();
            _plantedTimestamp = (high << 32) | low;
            high = reader.NextInt();
            low = (uint)reader.NextInt();
            _witherTimestamp = (high << 32) | low;
            IsDev = reader.NextByte() == 1;

            OnReadBroadcastState(reader);
            ApplyBodyScale();
            LifecycleChanged?.Invoke();
        }

        /// <summary>
        /// Which Plot, and which of its slots, this stands in — and therefore where it is.
        ///
        /// Spawn position is not networked: Fusion uses it only for the local instantiation, so a
        /// proxy would otherwise build the plant at the world origin and wait for a transform
        /// component to correct it. A plant never moves, so paying for a NetworkTransform on every
        /// plant in the garden to replicate a value that changes once would be absurd. Naming the
        /// (plot, slot index) pair instead is a derivation: every client already has the Plot and
        /// its slot anchors, so that pair places the plant exactly, forever, with nothing ticking.
        /// </summary>
        private void AdoptSlot(uint plotRawId, int slotIndex)
        {
            if (_plot != null || plotRawId == 0) return;

            _plot = WorldManager.Find<PlotStateManager>(plotRawId);
            if (_plot == null) return;
            _plot.SetOccupant(slotIndex, this);   // every client knows the occupant, so a new master can uproot it
            OnPlotKnown(_plot);

            _slotIndex = slotIndex;
            Transform anchor = _plot.AnchorFor(slotIndex);
            if (anchor == null) return;

            transform.position = anchor.position;
            transform.rotation = anchor.rotation;
        }

        /// <summary>This client has learned which Plot the plant stands in: from Init on the master, from the state elsewhere.</summary>
        protected virtual void OnPlotKnown(PlotStateManager plot) { }

        protected virtual int GetExtraBroadcastStateSize() => 0;
        protected virtual void OnWriteBroadcastState(BytesWriter writer) { }
        protected virtual void OnReadBroadcastState(BytesReader reader) { }

        /// <summary>
        /// Spawns a produce prefab master-owned. Shared by both branches because "make the crop
        /// exist" is the same act whether it replaces the plant or hangs off it.
        /// </summary>
        protected Produce SpawnProduce(NetworkObject prefab, Vector3 position, Quaternion rotation)
        {
            NetworkObject spawned = WorldManager.Spawn(prefab, position, rotation, $"SpawnProduce() '{gameObject.name}'");
            if (spawned == null) return null;

            Produce produce = spawned.GetComponent<Produce>();
            if (produce == null) Logger.Error($"SpawnProduce() '{gameObject.name}' — spawned '{spawned.name}' has no Produce component");
            else if (IsDev) produce.InheritDev();
            if (produce != null) Logger.Info($"SpawnProduce() '{gameObject.name}' — bore '{spawned.name}' at {spawned.transform.position} (asked {position})");
            return produce;
        }

        protected virtual void OnValidate()
        {
            if (networkBridge == null) networkBridge = GetComponent<NetworkMessenger>();
            if (_bodyToScale == null) _bodyToScale = transform;
        }
    }

    /// <summary>Scoped to the plant's own NetworkMessenger, so starting at 0 collides with nothing.</summary>
    enum PlantMessageType : byte
    {
        stateSync = 0
    }
}
