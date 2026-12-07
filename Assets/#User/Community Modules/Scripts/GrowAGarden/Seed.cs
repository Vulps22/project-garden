using Fusion;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using Vulps.GrowAGarden.Interaction;
using Vulps.GrowAGarden.Motion;
using Vulps.GrowAGarden.Ownership;

namespace Vulps.GrowAGarden
{
    /// <summary>
    /// A seed: shop stock, then a bought thing a player carries, then something they put in the
    /// ground. That is its whole life — it never grows, is never sold, and stops existing the
    /// moment it is planted.
    ///
    /// This is the half of the old PlantSeed that happened above ground. The other half became
    /// <see cref="Plant"/>. Splitting them deleted IsSeed, SetState(bool) and UpdateVisuals(bool)
    /// outright: those existed only because one pooled object had to be a seed and a crop by
    /// turns, and nothing has to do that any more.
    /// </summary>
    public class Seed : MonoBehaviour, IHeldObject, IKinematicSource, IAuthoritySource,
                        ILifecycleNotifier, IPlantable
    {
        [SerializeField] public SeedDefinition seedDefinition;
        [SerializeField] public NetworkMessenger networkBridge;
        [SerializeField] protected XRGrabInteractable _grabInteractable;

        [Tooltip("What grows when this is planted. Must also be listed on SceneNetworking.")]
        [SerializeField] private NetworkObject _plantPrefab;

        public bool InShop { get; private set; }
        public bool IsBought { get; private set; }

        /// <summary>The master has told every client this is going: no buy point counts it as stock from here on.</summary>
        public bool IsDiscarded { get; private set; }

        /// <summary>The buy point that stocked this, replicated so every client can find a buy point's stock by id.</summary>
        public BuyPointId BuyPointId { get; private set; }

        /// <summary>Whether this was stocked by a buy point at all.</summary>
        public bool HasBuyPoint { get; private set; }

        /// <summary>
        /// Who paid for this. Set by the master at the moment of purchase and replicated, because
        /// ownership is a fact and facts come from the master.
        ///
        /// Deliberately not Fusion state authority. Authority follows a grab but never comes back
        /// on release, so a player who put this down ten minutes ago is still simulating it.
        /// Authority answers "who is simulating this"; this answers "whose is it", and those have
        /// different lifetimes.
        /// </summary>
        public string OwnerId { get; private set; }

        public uint NetworkId => networkBridge?.Object == null ? _spawnedId : networkBridge.Object.Id.Raw;

        /// <summary>From the Developer Market or bought with practice Thatch, as the database's dev seed rows say.</summary>
        public bool IsDev => Persistence.PersistenceBridge.IsDevSeed(NetworkId);

        /// <summary>What kind of seed this is ("seed.tomato"), from its prefab's ItemIdentity; empty if it has none.</summary>
        public string ItemId => _itemId ??= ItemIdentity.Of(this);
        private string _itemId;

        /// <summary>
        /// Left over from a buy point the table has moved on to another seed: the client simulating it ends it. Asked whenever the
        /// table changes, this client takes over simulating it, its state arrives or a hand lets go, so one nobody simulates
        /// goes as soon as someone does. Never while held: a purchase may be under way.
        /// </summary>
        public void CheckSuperseded()
        {
            if (IsDiscarded || IsBought || !InShop || IsHeld || _grabber.Exists) return;
            if (!HasLocalAuthority || !ShopKeeper.IsSuperseded(this)) return;
            Logger.Info($"CheckSuperseded() '{gameObject.name}' — seed {NetworkId} '{ItemId}' is left over at {BuyPointId}; ending it");
            IsDiscarded = true;
            ForceRelease();
            WorldManager.DespawnIfStateAuthority(networkBridge.Object);
        }
        private uint _spawnedId;   // kept from the spawn, so the id is still known while the object is being destroyed
        public NetworkObject PlantPrefab => _plantPrefab;
        public bool CanBePlanted => IsBought && !InShop;
        public string CropId => seedDefinition == null ? null : seedDefinition.seedId;

        public event System.Action LifecycleChanged;

        /// <summary>Any seed was bought, on every client, once its new owner is set (OwnerId; HasBuyPoint: from a buy point).</summary>
        public static event System.Action<Seed> AnyPurchased;

        /// <summary>Any seed went back into shop state, on every client: a purchase of it was refused.</summary>
        public static event System.Action<Seed> AnyRestoredToShop;

        /// <summary>Any seed was planted, on every client, as the master's yes arrives; OwnerId is still its buyer.</summary>
        public static event System.Action<Seed> AnyPlanted;

        /// <summary>This client's own hand (or a 2D player's) took a seed, or let one go. Local only; the planting beam follows these.</summary>
        public static event System.Action<Seed> LocalGrabbed;
        public static event System.Action<Seed> LocalReleased;

        /// <summary>A seed is a physical object wherever it is; nothing about it is anchored.</summary>
        public bool ShouldBeKinematic => false;

        /// <summary>
        /// Shop stock hangs at its slot, so the tether holds position instead of fighting a
        /// constant downward pull. A bought seed loose in the world has weight.
        /// </summary>
        public bool ShouldUseGravity => !InShop;

        /// <summary>
        /// Stays with a hand while held; otherwise a player in its sector simulates it, so the
        /// ground under it is loaded. A planted seed is the master's to despawn.
        /// </summary>
        public AuthorityRule Authority =>
            _planted ? AuthorityRule.Master :
            !string.IsNullOrEmpty(HolderId) ? AuthorityRule.Holder : AuthorityRule.Sector;

        private bool _planted;

        /// <summary>The master has said it is planted; it is on its way out.</summary>
        public bool IsPlanted => _planted;

        private HoveringEntity _hovering;
        private PlayerIdentity _grabber;

        /// <summary>Bought, on the ground, and in nobody's hand. The one condition that floats.</summary>
        private bool IsLooseInWorld => !InShop && !IsHeld;

        public string HolderId => _grabber.Id;
        public bool IsHeld => _grabInteractable != null && _grabInteractable.isSelected;

        /// <summary>
        /// True while there is a live NetworkObject to send on. Fusion throws
        /// "Behaviour not initialized: Object not set." from an RPC on a detached object, and an
        /// XRI teardown deselect arrives *after* Fusion has detached this one: despawning a seed
        /// runs OnDisable -> UnregisterWithInteractionManager -> SelectCancel -> OnGrabDeselected.
        /// The throw escaped UnregisterInteractable before it dropped this interactable from the
        /// manager's list, so the destroyed component stayed registered and XRInteractionManager
        /// threw a NullReferenceException every frame for the rest of the session.
        /// </summary>
        private bool CanSendRpc => networkBridge != null && networkBridge.Object != null;

        public bool HasLocalAuthority =>
            networkBridge != null && networkBridge.Object != null && networkBridge.Object.HasStateAuthority;

        public bool HasKnownAuthority =>
            networkBridge != null && networkBridge.Object != null && !networkBridge.Object.StateAuthority.IsNone;

        /// <summary>
        /// Awake, not Start: Fusion raises Spawned() while instantiating a networked prefab, which
        /// for a runtime spawn is the frame it is created — before Unity reaches Start. A seed that
        /// subscribed in Start missed its own spawn callback. See runtime-spawn.md.
        /// </summary>
        private void Awake()
        {
            _hovering = GetComponent<HoveringEntity>();
            LifecycleChanged += UpdateHovering;

            networkBridge.OnSpawned += OnSpawned;
            networkBridge.OnStateAuthorityChanged += OnStateAuthorityChanged;
            networkBridge.MessageToAll += OnMessageToAll;
            networkBridge.MessageToProxies += OnMessageToProxies;
            networkBridge.MessageToController += OnMessageToController;
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
            PlayerManager.PlayerLeft += OnPlayerLeft;
            _grabInteractable.selectEntered.AddListener(OnGrabSelected);
            _grabInteractable.selectExited.AddListener(OnGrabDeselected);
        }

        private void OnDestroy()
        {
            LifecycleChanged -= UpdateHovering;
            ShopKeeper.OnSeedGone(this);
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
        /// A player who has left is holding nothing. Clearing this at once is a correction, not
        /// cleanup — leaving a departed player's id in place makes SingleHolderFilter refuse this
        /// seed to everyone for the rest of the session. Every client learns of the departure
        /// locally, so no message is needed.
        /// </summary>
        private void OnPlayerLeft(string playerId)
        {
            if (!_grabber.Exists || _grabber.Id != playerId) return;
            _grabber = PlayerIdentity.None;
            LifecycleChanged?.Invoke();
        }

        private void UpdateHovering()
        {
            if (_hovering == null) return;

            if (IsLooseInWorld)
            {
                if (!_hovering.IsHovering) _hovering.BeginHovering(shouldFallFirst: true);
            }
            else if (_hovering.IsHovering)
            {
                _hovering.StopHovering();
            }
        }

        /// <summary>
        /// Re-sends state once a transfer lands, but only on the master.
        ///
        /// A client that has just gained authority knows least about the object — it was a proxy a
        /// moment ago, and may hold authority only because it was the last to grab this. The master
        /// is the one client whose view is authoritative, so it is the only one allowed to assert.
        /// </summary>
        private void OnStateAuthorityChanged(bool hasAuthority)
        {
            if (hasAuthority && PlayerManager.IsMaster) broadcastState();
            if (hasAuthority) CheckSuperseded();
        }

        /// <summary>
        /// Spawned on this client. The owner's state sent at the moment of spawning can reach a proxy before the object
        /// does, so a proxy asks the owner for it now; and if the stock table already names this seed, it takes its buy point.
        /// </summary>
        // This client holds the real state: it spawned this, or a state sync has arrived. A blank copy is never broadcast.
        private bool _stateKnown;

        private void OnSpawned()
        {
            _spawnedId = networkBridge.Object.Id.Raw;
            if (networkBridge.Object.HasStateAuthority) { _stateKnown = true; LifecycleChanged?.Invoke(); }
            else if (CanSendRpc) networkBridge.SendToController((byte)SeedMessageType.stateRequest, new byte[0]);
            ShopKeeper.OnSeedSpawned(this);
        }

        private void OnMessageToController(byte id, byte[] data)
        {
            if ((SeedMessageType)id == SeedMessageType.stateRequest) broadcastState();
        }

        private void OnOtherPlayerJoined() => broadcastState();

        // ── Shop ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Asks the master to sell this seed to the named buyer. Sent through BuyPoint.TrySale, to all rather than to the
        /// controller: it is the master that decides, and every client remembers the ask in case the master changes.
        /// </summary>
        public void RequestPurchase(string buyerId)
        {
            var writer = new BytesWriter(sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(buyerId ?? string.Empty));
            writer.AddAutoString(buyerId ?? string.Empty);
            networkBridge.SendToAll((byte)SeedMessageType.purchaseRequest, writer.Data);
        }

        /// <summary>Puts this at a buy point's socket. Master only, straight after spawning; ShopKeeper tells every client which buy point.</summary>
        public void PlaceInShop(Vector3 position, Quaternion rotation)
        {
            transform.position = position;
            transform.rotation = rotation;
        }

        /// <summary>The stock table names this seed as a buy point's stock (ShopKeeper, every client). Unbought, it is shop stock.</summary>
        public void ApplyBuyPoint(BuyPointId buyPoint)
        {
            BuyPointId = buyPoint;
            HasBuyPoint = true;
            if (!IsBought) ApplyRestoreToShop();
            else LifecycleChanged?.Invoke();
        }

        /// <summary>Takes this out of the world. Master only; whichever client simulates it does the despawn, so nobody fights for authority.</summary>
        public void RequestDiscard()
        {
            if (!PlayerManager.IsMaster || !CanSendRpc) return;
            ForceRelease();
            networkBridge.SendToAll((byte)SeedMessageType.discard, new byte[0]);
        }

        private void ApplyDiscard()
        {
            IsDiscarded = true;
            ForceRelease();
            NetworkObject obj = networkBridge == null ? null : networkBridge.Object;
            if (WorldManager.DespawnIfStateAuthority(obj)) return;
            if (PlayerManager.IsMaster && !HasKnownAuthority) StartCoroutine(TakeAuthorityAndDiscard());
        }

        /// <summary>Nobody simulates this, so nobody would despawn it: the master takes it and does.</summary>
        private System.Collections.IEnumerator TakeAuthorityAndDiscard()
        {
            NetworkObject obj = networkBridge == null ? null : networkBridge.Object;
            bool granted = false;
            yield return WorldManager.TakeAuthority(obj, r => granted = r);
            if (granted) WorldManager.DespawnIfStateAuthority(obj);
            else Logger.Warn($"TakeAuthorityAndDiscard() '{gameObject.name}' — no authority within {WorldManager.AuthorityTimeout}s; left standing");
        }

        /// <summary>
        /// Puts this back into shop-stock state where it currently stands, without moving it —
        /// teleporting it would defeat the point of gliding it back.
        /// </summary>
        public void RestoreToShop()
        {
            networkBridge.SendToAll((byte)SeedMessageType.restoredToShop, new byte[0]);
        }

        private void ApplyRestoreToShop()
        {
            InShop = true;
            IsBought = false;
            OwnerId = null;

            // A seed that is stock again is in nobody's hand. Disabling the interactable cancels
            // any select in progress, and because this runs from an RPC it runs on the holder's
            // machine too — which is what actually takes it back.
            _grabInteractable.enabled = false;

            var ret = GetComponent<ReturnableEntity>();
            if (ret == null || !ret.KeepGrabUntilArrival()) _grabInteractable.enabled = true;


            LifecycleChanged?.Invoke();
            AnyRestoredToShop?.Invoke(this);
            broadcastState();
        }

        /// <summary>
        /// Sold to the named player. Announced by RPC rather than written locally and pushed with
        /// broadcastState(), because the master is almost never this object's state authority when
        /// it decides a sale — NetworkGrabbable takes authority as the buyer's hand approaches, so
        /// by the time the seed leaves the slot the buyer owns it. broadcastState() self-gates on
        /// HasStateAuthority, so the master's writes would stay on the master, silently.
        /// </summary>
        public void Purchase(string buyerId)
        {
            int size = sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(buyerId ?? string.Empty);
            var writer = new BytesWriter(size);
            writer.AddAutoString(buyerId ?? string.Empty);
            networkBridge.SendToAll((byte)SeedMessageType.purchased, writer.Data);
        }

        private void ApplyPurchase(byte[] data)
        {
            var reader = new BytesReader(data);
            OwnerId = reader.IsValid ? reader.NextAutoString() : null;
            InShop = false;
            IsBought = true;
            ClearShopClaim();
            LifecycleChanged?.Invoke();
            AnyPurchased?.Invoke(this);
            broadcastState();
        }

        /// <summary>
        /// Lets go of any shop slot's claim on this seed.
        ///
        /// ReturnableEntity and AlignableEntity are armed by the buy point's Socket, and only
        /// the successful-purchase path used to clear them. Every other way a seed stops being
        /// stock left a live return target pointing at the shop, so the slot would drag the seed
        /// back out of the PlantSlot it had just been planted in, and keep doing it. Runs on every
        /// client because each undoes its own local components, and is idempotent.
        /// </summary>
        private void ClearShopClaim()
        {
            var ret = GetComponent<ReturnableEntity>();
            if (ret != null)
            {
                ret.SetAutoRecall(false);
                ret.ClearReturnTarget();
            }

            var align = GetComponent<AlignableEntity>();
            if (align != null)
            {
                align.SetAutoRealign(false);
                align.ClearAlignTarget();
            }
        }

        // ── Planting ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Offers this seed to a PlantSlot as the holder carries it in.
        ///
        /// The holder asks and the master decides, for the same reason a purchase works that way:
        /// only this machine knows its own hand is on the seed. Every other client sees the same
        /// trigger and correctly does nothing.
        /// </summary>
        private void OnTriggerEnter(Collider other)
        {
            if (!IsHeld || !CanBePlanted) return;
            if (!other.TryGetComponent(out PlantSlot slot)) return;
            slot.RequestPlant(this);
        }

        /// <summary>
        /// The master said yes. Runs on every client, so the seed leaves the player's hand
        /// everywhere at once; the master despawns it a moment later once it has taken ownership.
        /// </summary>
        public void ApplyPlanted()
        {
            if (!_planted) AnyPlanted?.Invoke(this);
            _planted = true;
            ClearShopClaim();
            _grabInteractable.enabled = false;

            foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) if (r != null) r.enabled = false;
            foreach (Collider c in GetComponentsInChildren<Collider>(true)) if (c != null) c.enabled = false;

            _grabber = PlayerIdentity.None;
            LifecycleChanged?.Invoke();
        }

        /// <summary>
        /// Removed because its owner's garden lease expired. Master only — despawning needs state
        /// authority, and by this point nobody is holding it to have taken authority away.
        /// </summary>
        /// <summary>
        /// Removes this from the world, and says whether it managed to.
        ///
        /// Fusion's Despawn silently does nothing without state authority, and a caller counting
        /// successes it never checked reports cleanup that did not happen. A seed dropped by a
        /// player who then leaves can end up with no authority at all, which is exactly when this
        /// fails and exactly when nobody is watching.
        /// </summary>
        public bool Discard()
        {
            if (!PlayerManager.IsMaster) return false;

            NetworkObject obj = networkBridge == null ? null : networkBridge.Object;
            if (obj == null)
            {
                Logger.Warn($"Discard() '{gameObject.name}' — no NetworkObject; nothing despawned");
                return false;
            }

            return WorldManager.Despawn(obj, $"Discard() '{gameObject.name}' (authority known={HasKnownAuthority})");
        }

        // ── State ─────────────────────────────────────────────────────────────────

        public void broadcastState()
        {
            if (networkBridge.Object == null) return;
            if (!networkBridge.Object.HasStateAuthority || !_stateKnown) return;

            string owner = OwnerId ?? string.Empty;
            int size = BytesWriter.ByteSize * 3 + sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(owner) + BuyPointId.Size;
            BytesWriter writer = new BytesWriter(size);
            writer.AddByte(InShop ? (byte)1 : (byte)0);
            writer.AddByte(IsBought ? (byte)1 : (byte)0);
            writer.AddAutoString(owner);
            writer.AddByte(HasBuyPoint ? (byte)1 : (byte)0);
            BuyPointId.Write(writer);
            networkBridge.SendToProxies((byte)SeedMessageType.stateSync, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            switch ((SeedMessageType)id)
            {
                case SeedMessageType.grabber:
                    BytesReader grabReader = new BytesReader(data);
                    bool hasGrabber = grabReader.NextByte() == 1;
                    // Temporary instrumentation. Every decision about who may buy, plant or recall
                    // this seed reads HolderId, and until now nothing recorded whether the id on
                    // the wire ever resolved to a player — a lookup miss and an empty hand are
                    // indistinguishable downstream, and both read as "nobody is holding it".
                    string grabberId = hasGrabber ? grabReader.NextAutoString() : null;
                    _grabber = hasGrabber ? PlayerManager.GetPlayer(grabberId) : PlayerIdentity.None;
                    Logger.Info($"OnMessageToAll() '{gameObject.name}' — grabber id='{grabberId ?? "<none>"}' resolved={_grabber.Exists} HolderId='{HolderId ?? "<null>"}' authority={HasLocalAuthority}");
                    // Who holds it is lifecycle. This is the one place _grabber changes on every
                    // client, so raising here lets AuthorityController reclaim a shop seed the
                    // moment it leaves a player's hand.
                    LifecycleChanged?.Invoke();
                    if (!hasGrabber) CheckSuperseded();
                    break;
                case SeedMessageType.purchaseRequest:
                    BytesReader buyReader = new BytesReader(data);
                    ShopKeeper.OnPurchaseRequested(this, buyReader.IsValid ? buyReader.NextAutoString() : null);
                    break;
                case SeedMessageType.purchased:
                    ApplyPurchase(data);
                    break;
                case SeedMessageType.restoredToShop:
                    ApplyRestoreToShop();
                    break;
                case SeedMessageType.discard:
                    ApplyDiscard();
                    break;
                default:
                    Logger.Warn($"OnMessageToAll() '{gameObject.name}' — unknown message id={id}");
                    break;
            }
        }

        private void OnMessageToProxies(byte id, byte[] data)
        {
            if ((SeedMessageType)id != SeedMessageType.stateSync) return;
            _stateKnown = true;

            BytesReader reader = new BytesReader(data);
            InShop = reader.NextByte() == 1;
            IsBought = reader.NextByte() == 1;
            string owner = reader.NextAutoString();
            OwnerId = string.IsNullOrEmpty(owner) ? null : owner;
            HasBuyPoint = reader.NextByte() == 1;
            BuyPointId = BuyPointId.Read(reader);
            // The table is the fact: an owner that has not matched this seed to its buy point yet must not unmatch it here.
            if (!HasBuyPoint && ShopKeeper.TryGetBuyPoint(NetworkId, out BuyPointId buyPoint)) { BuyPointId = buyPoint; HasBuyPoint = true; }

            _grabInteractable.enabled = true;
            LifecycleChanged?.Invoke();
            CheckSuperseded();
        }

        public void SetGrabEnabled(bool enabled)
        {
            if (_grabInteractable != null) _grabInteractable.enabled = enabled;
        }

        public void ForceRelease()
        {
            if (_grabInteractable != null) _grabInteractable.enabled = false;
        }

        public PlayerIdentity GetGrabber() => _grabber;

        public void OnGrabSelected(SelectEnterEventArgs args)
        {
            _grabber = PlayerManager.GetLocalPlayer();
            if (!_grabber.Exists)
            {
                Logger.Warn($"OnGrabSelected() '{gameObject.name}' — local player unavailable, grabber not broadcast");
                return;
            }

            if (!CanSendRpc) return;
            LocalGrabbed?.Invoke(this);

            string id = _grabber.Id;
            int size = BytesWriter.ByteSize + sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(id);
            var writer = new BytesWriter(size);
            writer.AddByte(1);
            writer.AddAutoString(id);
            networkBridge.SendToAll((byte)SeedMessageType.grabber, writer.Data);
        }

        public void OnGrabDeselected(SelectExitEventArgs args)
        {
            // A teardown deselect is not a player letting go, and there is nothing to announce:
            // the despawn already tells every peer this seed is gone. See CanSendRpc.
            if (!CanSendRpc) return;
            LocalReleased?.Invoke(this);

            var writer = new BytesWriter(BytesWriter.ByteSize);
            writer.AddByte(0);
            networkBridge.SendToAll((byte)SeedMessageType.grabber, writer.Data);
        }

        private void OnValidate()
        {
            if (networkBridge == null) networkBridge = GetComponent<NetworkMessenger>();
            if (_grabInteractable == null) _grabInteractable = GetComponent<XRGrabInteractable>();
        }
    }

    /// <summary>
    /// Message ids are scoped per NetworkMessenger, so this starts at 0 without colliding with
    /// PlantMessageType or ProduceMessageType. Append new values, never insert — these are wire
    /// ids, and renumbering makes two builds disagree about what a message means.
    /// </summary>
    enum SeedMessageType : byte
    {
        stateSync = 0,
        grabber = 1,
        purchaseRequest = 2,
        purchased = 3,
        restoredToShop = 4,
        stocked = 5,        // unused: the stock table (ShopKeeper) says which buy point a seed stocks
        discard = 6,
        stateRequest = 7    // a proxy that has just spawned asks the owner for its state
    }
}
