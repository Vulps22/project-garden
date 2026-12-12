using Fusion;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Motion;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>
    /// The thing a player actually takes: a carrot pulled from the ground, a pumpkin cut from its
    /// vine. Along with Seed it is one of only two things in the garden a hand can touch.
    ///
    /// It ripens on its own clock, derived from a timestamp exactly as plant growth is, and it is
    /// not grabbable until it is ripe. Once harvested it becomes a loose object in the world and
    /// behaves like a dropped seed — that is when its HoveringEntity is allowed to start, and not
    /// a moment before. Until then it belongs to a plant or to a PlantSlot and should sit perfectly
    /// still, which is rule 2 applied at the right seam.
    /// </summary>
    public class Produce : MonoBehaviour, IHeldObject, IKinematicSource, IAuthoritySource,
                           ILifecycleNotifier, ISaleSource, IPlantSlotOccupant
    {
        [SerializeField] public SeedDefinition seedDefinition;
        [SerializeField] public NetworkMessenger networkBridge;
        [SerializeField] protected XRGrabInteractable _grabInteractable;
        [SerializeField] private ItemEntity _item;

        [Tooltip("The body that scales as the produce ripens. Usually the root.")]
        [SerializeField] protected Transform _bodyToScale;

        [SerializeField] protected float _maxScale = 1f;

        public uint NetworkId => networkBridge?.Object == null ? 0u : networkBridge.Object.Id.Raw;

        /// <summary>True once a player has taken this. Loose in the world from here on.</summary>
        public bool IsHarvested { get; private set; }

        /// <summary>A dev item: from the Developer Market, a dev plant or ripened by the grow wand. Sells for practice Thatch.</summary>
        public bool IsDev { get; private set; }

        /// <summary>Master only, between spawning and Init: borne by a dev plant. Init's broadcast carries it.</summary>
        public void InheritDev()
        {
            IsDev = true;
            RecordDev();
        }

        /// <summary>Master only, between spawning and Init: back out of a backpack as big as it went in. Init's broadcast carries it.</summary>
        public void KeepCropScale(float scale)
        {
            if (scale > 0f) _cropScale = scale;
        }

        /// <summary>Master only: made a dev item after it was spawned (the grow wand, the Developer Market).</summary>
        public void MarkDev()
        {
            if (!HasLocalAuthority || IsDev) return;
            IsDev = true;
            RecordDev();
            broadcastState();
        }

        /// <summary>Tells the database this is a dev item, so it sells for practice Thatch.</summary>
        private void RecordDev()
        {
            if (Persistence.PersistenceBridge.IsConnected && Persistence.PersistenceBridge.InRoom) Persistence.PersistenceBridge.Call("mark_dev_item", NetworkId);
            else Logger.Warn($"RecordDev() '{gameObject.name}' — no database; produce {NetworkId} is not marked as a dev item");
        }

        /// <summary>
        /// Its price, plus the share of its profit that its Plot's upgrades add at the moment of sale, the profit and
        /// that share then multiplied by its crop scale, floored (docs/economy.md → Crop scale).
        /// </summary>
        public int SellValue
        {
            get
            {
                if (seedDefinition == null || !seedDefinition.IsLoaded) return 0;
                PlotStateManager grownIn = GrownIn;
                float bonus = grownIn == null ? 0f : grownIn.UpgradeBonus;
                float profit = seedDefinition.ProfitPerFruit;
                // To the hundredth, then up: 7.01 → 8, 7.001 → 7.
                int hundredths = Mathf.RoundToInt(bonus * profit * 100f);
                int upgrade = (hundredths + 99) / 100;
                int scale = Mathf.Max(1, Mathf.FloorToInt(CropScale + 0.0001f));
                return seedDefinition.sellValue + upgrade + Mathf.FloorToInt((scale - 1) * (profit + upgrade));
            }
        }

        /// <summary>Only ripe produce is offered for sale.</summary>
        public bool ReadyToSell => IsRipe;

        /// <summary>
        /// How many times bigger and more profitable the buffs it grew under made it, unfloored: stamped by the master when
        /// it ripens, worked out from its Plot's buffs until then (docs/economy.md → Crop scale).
        /// </summary>
        public float CropScale
        {
            get
            {
                if (_cropScale > 0f) return _cropScale;
                PlotStateManager grownIn = GrownIn;
                if (grownIn == null || _ripenTimestamp == 0) return 1f;
                long from = GrowthStart;
                return grownIn.BuffScale(from, RipeAt, System.DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            }
        }

        // When its growing began: at planting for a rooted crop, when it was borne for a bearing one.
        private long GrowthStart => _growthStart != 0 ? _growthStart : _ripenTimestamp;
        private long RipeAt => _ripenTimestamp + (long)Mathf.Ceil(Mathf.Max(0.01f, RipenSeconds > 0f ? RipenSeconds : 1f));

        /// <summary>How long this takes to ripen: as its plant was planted with, or the crop's own for one grown outside a Plot; 0 while unknown.</summary>
        private float RipenSeconds => _ripenSeconds > 0f ? _ripenSeconds
            : seedDefinition != null && seedDefinition.IsLoaded ? seedDefinition.ripenDuration : 0f;
        private float _ripenSeconds;
        private long _growthStart;
        private float _cropScale;   // 0 until the master stamps it

        /// <summary>The Plot it grew in, on every client and after it is picked; null for one that grew in none.</summary>
        private PlotStateManager GrownIn
        {
            get
            {
                if (_grownIn == null && _grownInId != 0) _grownIn = WorldManager.Find<PlotStateManager>(_grownInId);
                return _grownIn;
            }
        }
        private uint _grownInId;
        private PlotStateManager _grownIn;

        /// <summary>
        /// Raised on the master when this is taken. A bearing plant listens so it can empty the
        /// socket and decide whether to wither or bear again.
        /// </summary>
        public event System.Action Harvested;

        public event System.Action LifecycleChanged;

        /// <summary>
        /// Any produce anywhere changed state, on every client — the static twin of
        /// <see cref="LifecycleChanged"/>, for things that care about produce in general rather
        /// than one they hold a reference to.
        ///
        /// Static because a produce is spawned at runtime, so nothing outside the PlantSlot that grew it
        /// can subscribe to the instance event in time. Raised from the same places, which means a
        /// listener sees both the harvest itself and the grabber RPC that names the holder — and
        /// those two arrive in either order, so a listener asking "did *I* just harvest this"
        /// cannot rely on catching only one of them.
        ///
        /// Deliberately not the master-only <see cref="Harvested"/>: that one exists so a bearing
        /// plant can empty its socket, and it never fires on the client that did the harvesting
        /// unless they happen to be the master.
        /// </summary>
        public static event System.Action<Produce> AnyLifecycleChanged;

        private void RaiseLifecycleChanged()
        {
            LifecycleChanged?.Invoke();
            AnyLifecycleChanged?.Invoke(this);
        }

        /// <summary>
        /// Anchored until it is picked. A produce hanging on a vine or sitting in the earth must
        /// not fall, drift or be pushed; once it is in a hand it is an ordinary physical object.
        /// </summary>
        public virtual bool ShouldBeKinematic => !IsHarvested;
        public virtual bool ShouldUseGravity => IsHarvested;

        /// <summary>Whether a hand may take it once it is ripe. A rain cloud raining over a Plot may not be.</summary>
        protected virtual bool MayBeGrabbed => true;

        /// <summary>The master keeps unharvested produce with its plant; once picked it follows a hand, then its sector.</summary>
        public AuthorityRule Authority =>
            !string.IsNullOrEmpty(HolderId) ? AuthorityRule.Holder :
            !IsHarvested ? AuthorityRule.Master : AuthorityRule.Sector;

        public string HolderId => _grabber.Id;
        public bool IsHeld => _grabInteractable != null && _grabInteractable.isSelected;

        /// <summary>
        /// True while there is a live NetworkObject to send on. Fusion throws
        /// "Behaviour not initialized: Object not set." from an RPC on a detached object, and an
        /// XRI teardown deselect arrives *after* Fusion has detached this one — a produce is
        /// despawned by the sale that happens while it is still in the player's hand. The throw
        /// escaped UnregisterInteractable before it dropped this interactable from the manager's
        /// list, leaving XRInteractionManager to throw every frame for the rest of the session.
        /// </summary>
        private bool CanSendRpc => networkBridge != null && networkBridge.Object != null;

        public bool HasLocalAuthority =>
            networkBridge != null && networkBridge.Object != null && networkBridge.Object.HasStateAuthority;

        protected long _ripenTimestamp;
        private PlayerIdentity _grabber;
        private HoveringEntity _hovering;

        /// <summary>The Plot this holds, if any, and which of its slots. Only a RootedProduce has
        /// one — a BearingPlant's socket-hung fruit occupies no slot at all. Master-side.</summary>
        protected PlotStateManager _plot;
        protected int _slotIndex = -1;

        /// <summary>Ripeness [0,1], derived from the clock on every client.</summary>
        public float GetRipeness()
        {
            if (_ripenTimestamp == 0 || RipenSeconds <= 0f) return 0f;
            float duration = Mathf.Max(0.01f, RipenSeconds);
            long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Mathf.Clamp01((now - _ripenTimestamp) / duration);
        }

        public bool IsRipe => GetRipeness() >= 1f;

        /// <summary>A produce ripened on this client (every client sees its own). Not raised for one that arrived ripe.</summary>
        public static event System.Action<Produce> AnyRipened;
        private bool _seenUnripe, _announcedRipe;

        protected virtual void Awake()
        {
            _hovering = GetComponent<HoveringEntity>();

            // Awake, not Start: Fusion raises Spawned() during instantiation of a runtime-spawned
            // prefab, before Unity reaches Start. See runtime-spawn.md.
            networkBridge.OnSpawned += OnSpawned;
            networkBridge.OnStateAuthorityChanged += OnStateAuthorityChanged;
            networkBridge.MessageToAll += OnMessageToAll;
            networkBridge.MessageToProxies += OnMessageToProxies;
            networkBridge.MessageToController += OnMessageToController;
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
            PlayerManager.PlayerLeft += OnPlayerLeft;
            _grabInteractable.selectEntered.AddListener(OnGrabSelected);
            _grabInteractable.selectExited.AddListener(OnGrabDeselected);

            SetGrabbable(false);          // nothing is grabbable before it is ripe
        }

        protected virtual void OnDestroy()
        {
            if (networkBridge != null)
            {
                networkBridge.OnSpawned -= OnSpawned;
                networkBridge.OnStateAuthorityChanged -= OnStateAuthorityChanged;
                networkBridge.MessageToAll -= OnMessageToAll;
                networkBridge.MessageToProxies -= OnMessageToProxies;
                networkBridge.MessageToController -= OnMessageToController;
            }
            PlayerManager.OtherPlayerJoined -= OnOtherPlayerJoined;
            PlayerManager.PlayerLeft -= OnPlayerLeft;
            _grabInteractable.selectEntered.RemoveListener(OnGrabSelected);
            _grabInteractable.selectExited.RemoveListener(OnGrabDeselected);
        }

        /// <summary>
        /// A departed player is holding nothing. A correction rather than cleanup — leaving their
        /// id set makes SingleHolderFilter refuse this to everyone for the rest of the session.
        /// </summary>
        private void OnPlayerLeft(string playerId)
        {
            if (!_grabber.Exists || _grabber.Id != playerId) return;
            _grabber = PlayerIdentity.None;
            RaiseLifecycleChanged();
        }

        /// <summary>The owner's state sent at the moment of spawning can reach a proxy before the object does: a proxy asks for it.</summary>
        // This client holds the real state: it spawned this, or a state sync has arrived. A blank copy is never broadcast.
        private bool _stateKnown;

        private void OnSpawned()
        {
            if (networkBridge.Object != null && networkBridge.Object.HasStateAuthority) _stateKnown = true;
            ApplyRipeness();
            RaiseLifecycleChanged();
            NetworkObject obj = networkBridge.Object;
            if (obj != null && obj.IsValid && !obj.HasStateAuthority)
                networkBridge.SendToController((byte)ProduceMessageType.stateRequest, new byte[0]);
        }

        private void OnMessageToController(byte id, byte[] data)
        {
            if ((ProduceMessageType)id == ProduceMessageType.stateRequest) broadcastState();
        }

        private void OnOtherPlayerJoined() => broadcastState();

        private void OnStateAuthorityChanged(bool hasAuthority)
        {
            if (hasAuthority && PlayerManager.IsMaster) broadcastState();
        }

        /// <summary>
        /// Called by whatever bore this, on the master, immediately after spawning — before any
        /// other client has the object — so the first state broadcast describes something true.
        ///
        /// Deliberately does *not* take a SeedDefinition. A produce carries its own on its prefab,
        /// and the obvious-looking alternative — letting the plant hand over the one it is holding
        /// — is a trap: a RootedPlant despawns itself in the very next statement, so the produce
        /// would spend its life pointing at a component on a destroyed GameObject. Unity's
        /// overloaded null then makes every `seedDefinition != null` read false, which is how a
        /// carrot came to sell for nothing while its ripening still looked correct by coincidence.
        /// </summary>
        public void Init(PlotStateManager plot, int slotIndex, long ripenTimestamp, PlotStateManager grownIn = null, long growthStart = 0, float ripenSeconds = 0f)
        {
            _growthStart = growthStart;
            _ripenSeconds = ripenSeconds;
            _grownIn = grownIn;
            _grownInId = grownIn == null ? 0u : grownIn.NetworkId;
            if (seedDefinition == null)
                Logger.Error($"Init() '{gameObject.name}' — no SeedDefinition on this prefab; it will be worthless and ripen instantly");

            _plot = plot;
            _slotIndex = slotIndex;
            _ripenTimestamp = ripenTimestamp;
            ApplyRipeness();
            broadcastState();
        }

        protected virtual void Update()
        {
            ApplyRipeness();
            StampCropScale();
        }

        /// <summary>Ripe and still on its plant: the master fixes its crop scale, so it outlives the buffs it grew under.</summary>
        private void StampCropScale()
        {
            if (_cropScale > 0f || IsHarvested || !IsRipe || !PlayerManager.IsMaster || !HasLocalAuthority) return;
            _cropScale = CropScale;
            if (_cropScale > 1f) Logger.Info($"StampCropScale() '{gameObject.name}' — grew under buffs: crop scale {_cropScale:F2}");
            broadcastState();
        }

        /// <summary>The grow wand touched it. Whoever simulates it moves the ripening start back so it is ripe now, and says so.</summary>
        public void RipenNow()
        {
            if (!HasLocalAuthority || IsRipe || RipenSeconds <= 0f) return;
            float duration = Mathf.Max(0.01f, RipenSeconds);
            _ripenTimestamp = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)Mathf.Ceil(duration) - 1;
            ApplyRipeness();
            broadcastState();
        }

        /// <summary>
        /// Scales from the clock and opens the grab the moment it is ripe. Runs on every client and
        /// sends nothing — ripeness is a derivation, not an event, so a proxy needs no message to
        /// agree about when the fruit became takeable.
        /// </summary>
        private void ApplyRipeness()
        {
            ApplyScale();

            // A sale in progress owns the grab and the renderers, and this runs every frame — so
            // without this the next frame would hand the grab straight back and the object would
            // reappear in the seller's hand halfway through being bought.
            if (_item != null && _item.IsPending) return;

            bool ripe = IsRipe;
            // Ripened here, having been seen unripe: one that arrives ripe (a late joiner, the Developer Market) is not news.
            if (!ripe && _ripenTimestamp != 0) _seenUnripe = true;   // 0 is "state not here yet", not unripe
            else if (_seenUnripe && !_announcedRipe) { _announcedRipe = true; AnyRipened?.Invoke(this); }
            bool grabbable = ripe && MayBeGrabbed;
            if (_grabInteractable != null && _grabInteractable.enabled != grabbable) SetGrabbable(grabbable);
        }

        /// <summary>
        /// How big this is right now. Separate from the grab and sell gating above so a subclass
        /// can change the shape of its growth without having to remember to re-run the rest.
        /// </summary>
        protected virtual void ApplyScale()
        {
            if (_bodyToScale == null || IsHarvested) return;
            _bodyToScale.localScale = Vector3.one * Mathf.Max(0.001f, GetRipeness() * _maxScale * CropScale);
        }

        private void SetGrabbable(bool grabbable)
        {
            if (_grabInteractable != null) _grabInteractable.enabled = grabbable;
        }

        // ── Harvest ───────────────────────────────────────────────────────────────

        /// <summary>
        /// Asks the master to let this be taken.
        ///
        /// The holder asks because only the holder knows its own hand closed on the fruit — and it
        /// must be asked for explicitly, never inferred from authority: NetworkGrabbable takes
        /// authority on *grab* and never gives it back, so the last player to have touched a ripe
        /// pumpkin still holds it,
        /// having harvested nothing.
        /// </summary>
        public void RequestHarvest()
        {
            if (IsHarvested || !IsRipe) return;
            string harvester = PlayerManager.LocalPlayerId ?? string.Empty;
            var writer = new BytesWriter(sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(harvester));
            writer.AddAutoString(harvester);
            networkBridge.SendToAll((byte)ProduceMessageType.harvestRequest, writer.Data);
        }

        /// <summary>Whether this player may take this from where it grew: anyone, once harvested; otherwise only a player with access to its Plot.</summary>
        public bool MayBeHarvestedBy(string playerId) => IsHarvested || GrownIn == null || GrownIn.CanBeUsedBy(playerId);

        /// <summary>The master decides, and refuses a harvester with no access to the Plot. Everyone else ignores the request.</summary>
        private void OnHarvestRequested(string harvester)
        {
            if (!PlayerManager.IsMaster) return;
            if (IsHarvested || !IsRipe) return;
            if (!MayBeHarvestedBy(harvester))
            {
                Logger.Warn($"OnHarvestRequested() '{gameObject.name}' — '{harvester}' has no access to its Plot; refused");
                return;
            }

            networkBridge.SendToAll((byte)ProduceMessageType.harvested, new byte[0]);
        }

        /// <summary>
        /// Applied on every client including the sender, which is why the decider announces rather
        /// than writing flags locally: broadcastState() self-gates on authority and the master
        /// usually is not this object's authority by the time it decides.
        /// </summary>
        private void ApplyHarvested()
        {
            if (IsHarvested) return;
            IsHarvested = true;

            // Loose in the world now, so it may float. Not before: while it is on the plant it has
            // to sit exactly where it was put.
            if (_hovering != null && !_hovering.IsHovering) _hovering.BeginHovering(shouldFallFirst: false);

            RaiseLifecycleChanged();

            // Pulled from its slot, on every client: the Plot's owner frees it in the database, wherever they are, and
            // nobody's client remembers it standing there.
            if (_plot != null)
            {
                _plot.Done(_slotIndex);
                _plot.Release(_slotIndex);
                _plot = null;
                _slotIndex = -1;
            }

            if (!PlayerManager.IsMaster) return;
            Harvested?.Invoke();
            broadcastState();
        }

        /// <summary>
        /// Spawned already picked, loose and falling: canes knocked off a sugar cane stalk. The master spawned it, so it
        /// holds the state and says so.
        /// </summary>
        public void Loosen()
        {
            if (!HasLocalAuthority) return;
            ApplyHarvested();
            broadcastState();
        }

        /// <summary>
        /// Cleared away with the garden it grew in, because its owner's lease expired. Only ever
        /// reaches unharvested produce — once a player has taken it, it is theirs and is no longer
        /// standing in anybody's PlantSlot.
        /// </summary>
        public void Uproot()
        {
            if (!PlayerManager.IsMaster) return;
            _plot = null;
            _slotIndex = -1;

            NetworkObject obj = networkBridge == null ? null : networkBridge.Object;
            WorldManager.DespawnIfStateAuthority(obj);
        }

        // ── State ─────────────────────────────────────────────────────────────────

        public void broadcastState()
        {
            if (networkBridge == null || networkBridge.Object == null) return;
            if (!networkBridge.Object.HasStateAuthority || !_stateKnown) return;

            BytesWriter writer = new BytesWriter(BytesWriter.IntSize * 5 + BytesWriter.ByteSize * 3 + BytesWriter.FloatSize * 2);
            writer.AddInt((int)(_ripenTimestamp >> 32));
            writer.AddInt((int)(_ripenTimestamp & 0xFFFFFFFFL));
            writer.AddByte(IsHarvested ? (byte)1 : (byte)0);
            writer.AddInt((int)_grownInId);
            writer.AddByte((byte)(_slotIndex < 0 ? 255 : _slotIndex));   // the slot it stands in, for a new master to free
            writer.AddInt((int)(_growthStart >> 32));
            writer.AddInt((int)(_growthStart & 0xFFFFFFFFL));
            writer.AddFloat(_cropScale);
            writer.AddFloat(_ripenSeconds);
            writer.AddByte(IsDev ? (byte)1 : (byte)0);
            networkBridge.SendToProxies((byte)ProduceMessageType.stateSync, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            switch ((ProduceMessageType)id)
            {
                case ProduceMessageType.grabber:
                    BytesReader grabReader = new BytesReader(data);
                    bool hasGrabber = grabReader.NextByte() == 1;
                    // Temporary instrumentation — see the matching note in Seed.OnMessageToAll.
                    string grabberId = hasGrabber ? grabReader.NextAutoString() : null;
                    _grabber = hasGrabber ? PlayerManager.GetPlayer(grabberId) : PlayerIdentity.None;
                    Logger.Info($"OnMessageToAll() '{gameObject.name}' — grabber id='{grabberId ?? "<none>"}' resolved={_grabber.Exists} HolderId='{HolderId ?? "<null>"}' authority={HasLocalAuthority}");
                    RaiseLifecycleChanged();
                    break;
                case ProduceMessageType.harvestRequest:
                    BytesReader harvestReader = new BytesReader(data);
                    OnHarvestRequested(harvestReader.IsValid ? harvestReader.NextAutoString() : string.Empty);
                    break;
                case ProduceMessageType.harvested:
                    ApplyHarvested();
                    break;
                default:
                    if (!OnOtherMessage(id, data)) Logger.Warn($"OnMessageToAll() '{gameObject.name}' — unknown message id={id}");
                    break;
            }
        }

        private void OnMessageToProxies(byte id, byte[] data)
        {
            if ((ProduceMessageType)id != ProduceMessageType.stateSync) return;
            _stateKnown = true;

            BytesReader reader = new BytesReader(data);
            long high = reader.NextInt();
            long low = (uint)reader.NextInt();
            _ripenTimestamp = (high << 32) | low;

            bool harvested = reader.NextByte() == 1;
            uint grownInId = (uint)reader.NextInt();
            if (grownInId != _grownInId) { _grownInId = grownInId; _grownIn = null; }
            int slotIndex = reader.NextByte();
            high = reader.NextInt();
            low = (uint)reader.NextInt();
            _growthStart = (high << 32) | low;
            _cropScale = reader.NextFloat();
            _ripenSeconds = reader.NextFloat();
            IsDev = reader.NextByte() == 1;
            if (!harvested && !IsHarvested && slotIndex != 255 && _plot == null && GrownIn != null)
            {
                _plot = GrownIn;
                _slotIndex = slotIndex;
                _plot.SetOccupant(_slotIndex, this);
            }
            if (harvested && !IsHarvested) ApplyHarvested();

            ApplyRipeness();
            RaiseLifecycleChanged();
        }

        public PlayerIdentity GetGrabber() => _grabber;

        /// <summary>A message to everyone this class does not know: a subclass's own (ids from 16). True if it was handled.</summary>
        protected virtual bool OnOtherMessage(byte id, byte[] data) => false;

        /// <summary>
        /// Taking it is the harvest. The request goes out from the machine whose hand closed on it;
        /// the fruit is already in that hand, and the master confirms a couple of hundred
        /// milliseconds later. A decision may be slow. A hand must not be.
        /// </summary>
        public void OnGrabSelected(SelectEnterEventArgs args)
        {
            _grabber = PlayerManager.GetLocalPlayer();

            if (!_grabber.Exists)
            {
                Logger.Warn($"OnGrabSelected() '{gameObject.name}' — local player unavailable, grabber not broadcast");
            }
            else if (CanSendRpc)
            {
                string id = _grabber.Id;
                int size = BytesWriter.ByteSize + sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(id);
                var writer = new BytesWriter(size);
                writer.AddByte(1);
                writer.AddAutoString(id);
                networkBridge.SendToAll((byte)ProduceMessageType.grabber, writer.Data);
            }

            if (IsHarvested) return;
            if (!MayBeHarvestedBy(PlayerManager.LocalPlayerId))
            {
                // Not theirs to take: the hand lets go, and the produce stays where it grew.
                vNotifier.Push("That's not your Plot");
                StartCoroutine(LetGoNextFrame(args.interactorObject));
                return;
            }
            RequestHarvest();
        }

        private System.Collections.IEnumerator LetGoNextFrame(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor hand)
        {
            yield return null;
            if (_grabInteractable != null && _grabInteractable.isSelected && _grabInteractable.interactionManager != null)
                _grabInteractable.interactionManager.SelectExit(hand, _grabInteractable);
        }

        public virtual void OnGrabDeselected(SelectExitEventArgs args)
        {
            // A teardown deselect is not a player letting go, and there is nothing to announce:
            // the despawn already tells every peer this produce is gone. See CanSendRpc.
            if (!CanSendRpc) return;

            var writer = new BytesWriter(BytesWriter.ByteSize);
            writer.AddByte(0);
            networkBridge.SendToAll((byte)ProduceMessageType.grabber, writer.Data);
        }

        protected virtual void OnValidate()
        {
            if (networkBridge == null) networkBridge = GetComponent<NetworkMessenger>();
            if (_grabInteractable == null) _grabInteractable = GetComponent<XRGrabInteractable>();
            if (_item == null) _item = GetComponent<ItemEntity>();
            if (_bodyToScale == null) _bodyToScale = transform;
        }
    }

    /// <summary>Scoped to the produce's own NetworkMessenger, so starting at 0 collides with nothing.</summary>
    enum ProduceMessageType : byte
    {
        stateSync = 0,
        grabber = 1,
        harvestRequest = 2,
        harvested = 3,
        stateRequest = 4    // a proxy that has just spawned asks the owner for its state
    }
}
