using Fusion;
using System.Collections;
using UnityEngine;
using Vulps.GrowAGarden.Economy;
using Vulps.GrowAGarden.Interaction;
using Vulps.GrowAGarden.Ownership;

namespace Vulps.GrowAGarden
{
    /// <summary>
    /// The sell point: a bundle of barrels with no collider, and a trigger around them. A player puts
    /// something into the trigger and the shop handles the rest: it takes the
    /// thing out of their hands, pays them, takes ownership of it, and ends it.
    ///
    /// It deals in SellableEntity, not in crops. Whether a thing is sellable, what it is worth and
    /// what being sold does to it are all the object's own business — so a produce, a bucket of
    /// milk or a sword all pass through here unchanged, and this file has no idea which it just
    /// bought.
    ///
    /// The seller *offers*; the shop *accepts*. It used to be the other way round — the master
    /// watched its own copy of a plant it did not own cross this trigger and inferred a sale from
    /// that. Its copy is an interpolated shadow driven by the carrier, so at any real ping it
    /// could miss the volume entirely and the sale simply would not happen. Now the only client
    /// whose copy is authoritative — the one holding it — says so, and the shop decides.
    ///
    /// This has its own NetworkMessenger rather than riding the plant's, because the seller is
    /// addressing the shop, not the plant. The plant is named by its NetworkId inside the
    /// payload, so the message survives whatever is happening to the plant itself.
    /// </summary>
    public class SellPoint : MonoBehaviour, IItemReceiver
    {
        [SerializeField] private NetworkMessenger _networkBridge;

        [Tooltip("On the ground in front of the sell point: where anything a sale gives back is put, such as a sold weed bloom's splif.")]
        [SerializeField] private Transform _dropPoint;


        // Master-only: the sales in progress. Each sale's seller and price live in its own coroutine,
        // captured up front because announcing the sale clears the holder. One shared slot let a
        // rejected second item wipe the first sale's seller, which then paid nobody.
        private readonly System.Collections.Generic.HashSet<SellableEntity> _selling = new System.Collections.Generic.HashSet<SellableEntity>();

        // Every client: offers heard and not yet accepted or rejected (item id → seller), so a new master can decide what the old one left open.
        private readonly System.Collections.Generic.Dictionary<uint, string> _offered = new System.Collections.Generic.Dictionary<uint, string>();

        /// <summary>
        /// A sale completed: who made it and what they earned. Raised on every client, because the
        /// master announces it to everyone.
        ///
        /// This used to be a local guess. SaleAccepted carried only the item's NetworkId, so each
        /// client matched it against a set of ids it had offered itself — a client inferring
        /// something it should have been told, which is the exact shape CLAUDE.md's governing rule
        /// warns about, and it silently never matched. The seller is now in the payload, so every
        /// peer is told the whole fact and nobody has to work it out.
        ///
        /// Anything that wants "did *I* just sell something" compares the id against
        /// PlayerManager.LocalPlayerId. Anything that wants "did anyone" ignores it.
        /// </summary>
        public static event System.Action<string, int> SaleCompleted;

        /// <summary>A sale, on every client, with the crop sold: seller, value, the crop's seedId (null if not a crop).</summary>
        public static event System.Action<string, int, string> SaleOfCrop;

        private void Start()
        {
            if (_networkBridge == null)
            {
                Logger.Error($"Start() '{gameObject.name}' — _networkBridge is NULL! Nothing can be sold here.");
                return;
            }
            _networkBridge.MessageToAll += OnMessageToAll;
            PlayerManager.BecameWorldMaster += DecideOpenSales;
        }

        private void OnDestroy()
        {
            if (_networkBridge != null) _networkBridge.MessageToAll -= OnMessageToAll;
            PlayerManager.BecameWorldMaster -= DecideOpenSales;

            // Statics outlive a scene when domain reload is off, and a subscriber from the last
            // session is a destroyed object waiting to be called.
            SaleCompleted = null;
            SaleOfCrop = null;
        }

        // ── Seller's side ─────────────────────────────────────────────────────────

        /// <summary>
        /// Something entered the sell trigger. Only the client actually holding it offers it up.
        ///
        /// isSelected is read here deliberately, and this is the one place it means something:
        /// it is true only on the machine whose hand is on the plant, which is exactly the
        /// machine entitled to say "I am putting this down". Every other client sees the same
        /// trigger fire and correctly does nothing.
        ///
        /// A phantom trigger enter is safe to act on — Unity raises those for volumes the body is
        /// genuinely inside, so a spurious enter states something true. It is exits that lie.
        /// </summary>
        private void OnTriggerEnter(Collider other)
        {
            // InParent, because the collider that enters the trigger may be a child mesh rather
            // than the root that carries the trait.
            Offer(other.GetComponentInParent<SellableEntity>());
        }

        /// <summary>A 2D player's item, handed over with F: sold only if it can be.</summary>
        public string VerbFor(GameObject item)
        {
            SellableEntity sellable = item == null ? null : item.GetComponentInParent<SellableEntity>();
            return sellable != null && sellable.CanBeSold && !sellable.IsPending ? "Sell" : null;
        }

        public void Receive(GameObject item) => Offer(item == null ? null : item.GetComponentInParent<SellableEntity>());

        public Vector3 ReceivePoint => TryGetComponent(out Collider zone) ? zone.bounds.center : transform.position;

        /// <summary>The holder puts this into the shop, by hand or by F.</summary>
        private void Offer(SellableEntity sellable)
        {
            if (sellable == null) return;
            if (!sellable.CanBeSold || sellable.IsPending) return;
            if (!sellable.IsHeld) return;
            if (!Persistence.CropCatalog.IsLoaded)
            {
                vNotifier.Push("Crops are still loading. Try again in a moment");
                return;
            }

            PlayerIdentity seller = PlayerManager.GetLocalPlayer();
            if (!seller.Exists)
            {
                Logger.Warn($"OnTriggerEnter() '{gameObject.name}' — local player unavailable, cannot offer '{sellable.name}' for sale");
                return;
            }

            // The request carries the seller's id rather than leaving the shop to read the
            // replicated holder. Hiding the plant locally ends the grab, which clears the holder
            // on every client, and the two messages travel on different bridges — so their
            // arrival order is not guaranteed and the shop could be handed a plant nobody owns.
            // Naming the seller in the payload makes the whole thing order-independent.
            string id = seller.Id;
            int size = BytesWriter.IntSize + sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(id);
            var writer = new BytesWriter(size);
            writer.AddInt((int)NetworkIdOf(sellable));
            writer.AddAutoString(id);
            _networkBridge.SendToAll((byte)SellMessageType.SellRequest, writer.Data);

            // Optimistic, and only ever local: it is out of my hands the moment I put it down.
            // If the shop refuses, SaleRejected puts it back.
            sellable.SetPending(true);
        }

        // ── Shop's side ───────────────────────────────────────────────────────────

        private void OnMessageToAll(byte id, byte[] data)
        {
            switch ((SellMessageType)id)
            {
                case SellMessageType.SellRequest:
                    OnSellRequested(data);
                    break;
                case SellMessageType.SalePending:
                    SetPendingFromPayload(data, true);
                    break;
                case SellMessageType.SaleRejected:
                    _offered.Remove(ReadId(data));
                    SetPendingFromPayload(data, false);
                    break;
                case SellMessageType.SaleAccepted:
                    _offered.Remove(ReadId(data));
                    ApplySaleAccepted(data);
                    break;
                case SellMessageType.PayRequest:
                    OnPayRequested(data);
                    break;
                case SellMessageType.Paid:
                    OnPaid(ReadId(data));
                    break;
                case SellMessageType.Unpaid:
                    OnUnpaid(data);
                    break;
                default:
                    Logger.Warn($"OnMessageToAll() '{gameObject.name}' — unknown message id={id}");
                    break;
            }
        }

        /// <summary>Every client remembers the offer; the master decides it.</summary>
        private void OnSellRequested(byte[] data)
        {
            var reader = new BytesReader(data);
            if (!reader.IsValid) return;
            uint itemId = (uint)reader.NextInt();
            string sellerId = reader.NextAutoString();
            _offered[itemId] = sellerId;
            DecideSale(itemId, sellerId);
        }

        /// <summary>A new master decides the offers the old one left open, whatever stage it had reached.</summary>
        private void DecideOpenSales()
        {
            var open = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, string>>(_offered);
            foreach (var offer in open)
            {
                Logger.Info($"DecideOpenSales() '{gameObject.name}' — deciding item={offer.Key} from '{offer.Value}', left open by the last master");
                DecideSale(offer.Key, offer.Value);
            }
        }

        /// <summary>Master client only — the shop is the only one who accepts a sale.</summary>
        private void DecideSale(uint itemId, string sellerId)
        {
            if (!PlayerManager.IsMaster) return;

            SellableEntity sellable = FindSellable(itemId);
            if (sellable == null)
            {
                // Nothing to hand back to — the named object cannot be resolved on this client.
                Logger.Warn($"DecideSale() '{gameObject.name}' — nothing sellable with NetworkId={itemId}");
                _offered.Remove(itemId);
                return;
            }

            if (!Persistence.CropCatalog.IsLoaded)
            {
                Reject(sellable, "the crop table has not arrived, so nothing has a price");
                return;
            }

            // A repeat offer of something already being sold is ignored, not rejected: rejecting it
            // would show it again mid-sale.
            if (_selling.Contains(sellable)) return;

            if (!sellable.CanBeSold)
            {
                Reject(sellable, "is not something the shop will take");
                return;
            }

            _selling.Add(sellable);
            Announce(SellMessageType.SalePending, sellable);
            sellable.SetPending(true);

            StartCoroutine(TakeOwnershipAndComplete(sellable, sellerId, sellable.SellValue, sellable.TryGetComponent(out Crops.Produce produce) && produce.IsDev));
        }

        /// <summary>
        /// Takes the plant off the seller and completes the sale.
        ///
        /// Ownership is not optional here: Runner.Despawn silently does nothing unless the caller
        /// holds state authority, so a shop that has not taken the plant off the seller would pay
        /// out and leave the plant standing there. So the shop takes ownership first and acts
        /// second.
        ///
        /// Latency is free here — the plant is already out of the seller's hands and invisible, so
        /// nothing anybody is looking at is waiting on this.
        /// </summary>
        private IEnumerator TakeOwnershipAndComplete(SellableEntity sellable, string sellerId, int value, bool dev)
        {
            NetworkObject obj = ObjectOf(sellable);
            if (obj == null)
            {
                Reject(sellable, "has no spawned network object");
                yield break;
            }

            bool granted = false;
            yield return WorldManager.TakeAuthority(obj, r => granted = r);

            if (!granted)
            {
                Reject(sellable, $"could not be taken into shop ownership within {WorldManager.AuthorityTimeout}s");
                yield break;
            }

            string crop = sellable.TryGetComponent(out Crops.Produce produce) && produce.seedDefinition != null ? produce.seedDefinition.seedId : null;
            if (crop == null)
            {
                Reject(sellable, "is not a crop, and the database prices only crops");
                yield break;
            }

            // The database decides the money: the seller's client collects, then tells the shop.
            uint itemId = NetworkIdOf(sellable);
            _awaitingPayment[itemId] = (sellable, sellerId, value);
            var writer = new BytesWriter(BytesWriter.IntSize * 2 + BytesWriter.ByteSize + sizeof(short) * 2
                + System.Text.Encoding.UTF8.GetByteCount(sellerId) + System.Text.Encoding.UTF8.GetByteCount(crop));
            writer.AddInt((int)itemId);
            writer.AddAutoString(sellerId);
            writer.AddAutoString(crop);
            writer.AddInt(value);
            writer.AddByte(dev ? (byte)1 : (byte)0);
            _networkBridge.SendToAll((byte)SellMessageType.PayRequest, writer.Data);
            Logger.Info($"TakeOwnershipAndComplete() '{gameObject.name}' — asked '{sellerId}' to collect {value} for '{sellable.name}'");

            yield return new WaitForSeconds(PAYMENT_TIMEOUT_SECONDS);
            if (_awaitingPayment.Remove(itemId))
                Reject(sellable, $"had no answer from the seller's database within {PAYMENT_TIMEOUT_SECONDS} s");
        }

        // ── Payment ───────────────────────────────────────────────────────────────

        private const float PAYMENT_TIMEOUT_SECONDS = 5f;

        private readonly System.Collections.Generic.Dictionary<uint, (SellableEntity sellable, string sellerId, int value)> _awaitingPayment =
            new System.Collections.Generic.Dictionary<uint, (SellableEntity, string, int)>();

        /// <summary>Only the seller's client acts: it asks the database to pay it, and tells the shop how that went.</summary>
        private void OnPayRequested(byte[] data)
        {
            var reader = new BytesReader(data);
            uint itemId = (uint)reader.NextInt();
            string sellerId = reader.NextAutoString();
            string crop = reader.NextAutoString();
            int value = reader.NextInt();
            bool dev = reader.NextByte() == 1;
            if (sellerId != PlayerManager.LocalPlayerId) return;

            Persistence.PersistenceBridge.Sell(crop, value, dev, (paid, why) =>
            {
                if (_networkBridge == null || !_networkBridge.CanSend) return;
                if (paid)
                {
                    var answer = new BytesWriter(BytesWriter.IntSize);
                    answer.AddInt((int)itemId);
                    _networkBridge.SendToAll((byte)SellMessageType.Paid, answer.Data);
                    return;
                }
                string reason = why ?? "refused";
                var refusal = new BytesWriter(BytesWriter.IntSize + sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(reason));
                refusal.AddInt((int)itemId);
                refusal.AddAutoString(reason);
                _networkBridge.SendToAll((byte)SellMessageType.Unpaid, refusal.Data);
            });
        }

        /// <summary>The seller has been paid: the sale completes as it always has.</summary>
        private void OnPaid(uint itemId)
        {
            if (!PlayerManager.IsMaster) return;
            if (!_awaitingPayment.TryGetValue(itemId, out var awaited))
            {
                Logger.Warn($"OnPaid() '{gameObject.name}' — item {itemId} was paid for but this shop was not waiting on it; see thatch_log");
                return;
            }
            _awaitingPayment.Remove(itemId);

            // Announced rather than simply despawned, because what a sale *does* to a thing is the
            // thing's own business — a crop disappears, something else might be kept.
            // Every client runs Sell(), which raises the object's Sold event locally before it ends
            // itself; only its owner, which is now the shop, can actually despawn it.
            Logger.Info($"OnPaid() '{gameObject.name}' — sold '{awaited.sellable.name}' for {awaited.value} to '{awaited.sellerId}'");
            AnnounceSale(awaited.sellable, awaited.sellerId, awaited.value);
            _selling.Remove(awaited.sellable);
        }

        /// <summary>The database refused to pay: the item goes back.</summary>
        private void OnUnpaid(byte[] data)
        {
            if (!PlayerManager.IsMaster) return;
            var reader = new BytesReader(data);
            uint itemId = (uint)reader.NextInt();
            string reason = reader.NextAutoString();
            if (!_awaitingPayment.TryGetValue(itemId, out var awaited)) return;
            _awaitingPayment.Remove(itemId);
            if (awaited.sellable != null) Reject(awaited.sellable, $"was not paid for: {reason}");
        }

        /// <summary>Hands it back: the shop is not taking it, so it must reappear. Touches only this item's sale.</summary>
        private void Reject(SellableEntity sellable, string why)
        {
            Logger.Warn($"Reject() '{gameObject.name}' — '{sellable.name}' {why}; sale abandoned");
            Announce(SellMessageType.SaleRejected, sellable);
            sellable.SetPending(false);
            _selling.Remove(sellable);
        }

        private void Announce(SellMessageType type, SellableEntity sellable)
        {
            var writer = new BytesWriter(BytesWriter.IntSize);
            writer.AddInt((int)NetworkIdOf(sellable));
            _networkBridge.SendToAll((byte)type, writer.Data);
        }

        /// <summary>
        /// SaleAccepted carries more than the other two: the item, who sold it, and for how much.
        ///
        /// A separate writer rather than widening <see cref="Announce"/>, because SalePending and
        /// SaleRejected genuinely only need the item — and BytesWriter is pre-sized, so one shared
        /// size calculation covering a field two of the three messages never send is how a payload
        /// silently overflows later.
        /// </summary>
        private void AnnounceSale(SellableEntity sellable, string sellerId, int value)
        {
            sellerId ??= string.Empty;
            int size = BytesWriter.IntSize                                     // item id
                     + sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(sellerId)
                     + BytesWriter.IntSize;                                    // value

            var writer = new BytesWriter(size);
            writer.AddInt((int)NetworkIdOf(sellable));
            writer.AddAutoString(sellerId);
            writer.AddInt(value);
            _networkBridge.SendToAll((byte)SellMessageType.SaleAccepted, writer.Data);
        }

        /// <summary>Applies an accepted sale on every client, the sender included.</summary>
        private void ApplySaleAccepted(byte[] data)
        {
            var reader = new BytesReader(data);
            if (!reader.IsValid) return;

            uint itemId = (uint)reader.NextInt();
            string sellerId = reader.NextAutoString();
            int value = reader.NextInt();

            // Every client ends the object its own way; only its owner can actually despawn it.
            SellableEntity sold = FindSellable(itemId);
            string crop = sold != null && sold.TryGetComponent(out Crops.Produce produce) && produce.seedDefinition != null ? produce.seedDefinition.seedId : null;
            sold?.Sell(_dropPoint);

            // Raised after Sell(), so a listener sees a world where the sale has already happened
            // rather than one mid-transaction.
            Logger.Info($"ApplySaleAccepted() '{gameObject.name}' — item={itemId} seller='{sellerId}' value={value}");
            SaleCompleted?.Invoke(sellerId, value);
            SaleOfCrop?.Invoke(sellerId, value, crop);
        }

        /// <summary>Applies a pending/rejected announcement on every client.</summary>
        private void SetPendingFromPayload(byte[] data, bool pending)
        {
            FindSellable(ReadId(data))?.SetPending(pending);
        }

        private uint ReadId(byte[] data)
        {
            var reader = new BytesReader(data);
            return reader.IsValid ? (uint)reader.NextInt() : 0u;
        }

        private static NetworkObject ObjectOf(SellableEntity sellable) =>
            sellable == null ? null : sellable.GetComponent<NetworkObject>();

        private static uint NetworkIdOf(SellableEntity sellable)
        {
            NetworkObject obj = ObjectOf(sellable);
            return obj == null ? 0u : obj.Id.Raw;
        }

        /// <summary>
        /// Resolves what the seller named. Fusion's own registry rather than a list this component
        /// would have to be given and keep in step with the scene.
        /// </summary>
        private SellableEntity FindSellable(uint rawId)
        {
            return WorldManager.Find<SellableEntity>(rawId);
        }

        private void OnValidate()
        {
            if (_networkBridge == null) _networkBridge = GetComponent<NetworkMessenger>();
        }

        private enum SellMessageType : byte
        {
            SellRequest = 0,    // seller -> shop: item NetworkId + seller id
            SalePending = 1,    // shop -> all: item NetworkId
            SaleRejected = 2,   // shop -> all: item NetworkId
            SaleAccepted = 3,   // shop -> all: item NetworkId
            PayRequest = 4,     // shop -> seller: item NetworkId, seller id, crop id, value, dev item
            Paid = 5,           // seller -> shop: item NetworkId
            Unpaid = 6          // seller -> shop: item NetworkId, the database's reason
        }
    }
}
