using Fusion;
using System.Collections;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// A free dispenser. Decides nothing about price or rarity because there is none — it always
    /// offers the one CollectibleEntity prefab set on it in the Editor, never rolls, and is not
    /// part of WorldManager's stock cycle. The Socket beneath it holds the stock and knows none of
    /// that.
    ///
    /// The master spawns and decides here directly, unlike a buy point, because a dispenser stands in
    /// the scene and every master has it loaded. The holder-requests/master-decides shape, the
    /// restock-retry loop and the "shoved out with nobody holding it" guard are the buy point's, minus
    /// the money and the catalogue.
    /// </summary>
    public class DispensingEntity : MonoBehaviour
    {
        [Tooltip("The socket this dispenser stocks. It holds the item; this component decides " +
                 "when to spawn a fresh one.")]
        [SerializeField] private Socket _socket;

        [Tooltip("What this dispenser gives out. Always this one prefab — a dispenser never " +
                 "rolls and is not part of the world's stock cycle.")]
        [SerializeField] private NetworkObject _itemPrefab;

        private CollectibleEntity _currentItem;

        /// <summary>A rate-limited retry rather than a per-frame spawn attempt: a failing spawn at
        /// 90 Hz is hundreds of attempts, and hundreds of orphans when Fusion throws.</summary>
        private const float RESTOCK_RETRY_SECONDS = 0.5f;
        private bool _wantsStock;
        private float _lastStockAttempt = float.NegativeInfinity;

        private void OnEnable()
        {
            _wantsStock = true;
            if (_socket == null) return;
            _socket.Entered += OnEntered;
            _socket.Leaving += OnLeaving;
            _socket.Left    += OnLeft;
            CollectibleEntity.AnyInDispenser += OnAnyInDispenser;
        }

        private void OnDisable()
        {
            if (_socket == null) return;
            _socket.Entered -= OnEntered;
            _socket.Leaving -= OnLeaving;
            _socket.Left    -= OnLeft;
            CollectibleEntity.AnyInDispenser -= OnAnyInDispenser;
        }

        private void OnDestroy() => SetCurrentItem(null);   // drops the subscriptions

        private void Update()
        {
            if (!_wantsStock) return;
            if (!PlayerManager.IsMaster) return;
            if (_currentItem != null) { _wantsStock = false; return; }

            if (Time.time - _lastStockAttempt < RESTOCK_RETRY_SECONDS) return;
            _lastStockAttempt = Time.time;
            SpawnStock();
        }

        // ── The socket's three facts ──────────────────────────────────────────────

        private void OnEntered(GameObject candidate)
        {
            if (_currentItem != null) return;
            if (candidate == null || !candidate.TryGetComponent(out CollectibleEntity item)) return;
            if (item.IsTaken || !item.InDispenser) return;

            SetCurrentItem(item);
            _socket.Hold(item.gameObject);
        }

        /// <summary>Two clients care: the holder asks to take it,
        /// because only that machine knows its own hand is on it; the master handles everything
        /// else, off the replicated holder id rather than a local interactable.</summary>
        private void OnLeaving(GameObject leaving)
        {
            if (leaving == null || !leaving.TryGetComponent(out CollectibleEntity item)) return;
            if (item != _currentItem) return;
            if (item.IsTaken || !item.InDispenser) return;

            if (item.IsHeld)
            {
                item.RequestTake();
                return;
            }

            if (!PlayerManager.IsMaster) return;
            if (!string.IsNullOrEmpty(item.HolderId)) return;   // someone else has it; their client will ask

            ReturnToSocket(item, "left the socket with nobody holding it");
        }

        private void OnLeft(GameObject _) => _wantsStock = true;

        /// <summary>An item at this socket became stock: every client adopts it, so a new master does not stock a second.
        /// The socket's trigger fires before that state arrives, so OnEntered alone misses it on most clients.</summary>
        private void OnAnyInDispenser(CollectibleEntity item)
        {
            if (_currentItem != null || _socket == null) return;
            if (item.IsTaken || (item.transform.position - _socket.transform.position).sqrMagnitude > ADOPT_RANGE * ADOPT_RANGE) return;
            SetCurrentItem(item);
            _socket.Hold(item.gameObject);
        }

        private const float ADOPT_RANGE = 0.5f;

        // ── Deciding a take ───────────────────────────────────────────────────────

        private void SetCurrentItem(CollectibleEntity item)
        {
            if (_currentItem == item) return;

            if (_currentItem != null)
            {
                _currentItem.TakeRequested -= OnTakeRequested;
                _currentItem.LifecycleChanged -= OnCurrentItemLifecycleChanged;
            }

            _currentItem = item;

            if (_currentItem != null)
            {
                _currentItem.TakeRequested += OnTakeRequested;
                _currentItem.LifecycleChanged += OnCurrentItemLifecycleChanged;
            }
        }

        /// <summary>Driven by lifecycle rather than
        /// the take path, since releasing the socket is a local physics setting every client has
        /// to do for itself.</summary>
        private void OnCurrentItemLifecycleChanged()
        {
            if (_currentItem == null || _currentItem.InDispenser) return;

            SetCurrentItem(null);
            _socket.Release();
        }

        /// <summary>See ShopKeeper's own TAKE_RETRY_SECONDS/TAKE_RETRY_TIMEOUT_SECONDS — same
        /// reasoning, same values, kept as a second copy for the same reason DispensingEntity and
        /// ShopKeeper are two files rather than one.</summary>
        private const float TAKE_RETRY_SECONDS = 0.15f;
        private const float TAKE_RETRY_TIMEOUT_SECONDS = 1.5f;
        private bool _resolvingTake;

        /// <summary>The holder has asked to take it. Master only, same as a purchase — deciding
        /// this in more than one place is what let a sale commit on the buyer's machine while the
        /// seed was sent home on everyone else's; a free take is no different a decision.</summary>
        private void OnTakeRequested(CollectibleEntity item)
        {
            if (!PlayerManager.IsMaster) return;
            if (item != _currentItem) return;
            if (item.IsTaken || !item.InDispenser) return;
            if (_resolvingTake) return;   // already retrying this exact request

            StartCoroutine(ResolveTakeRequest(item));
        }

        /// <summary>
        /// The taker's grabber RPC and Fusion's own state-authority transfer for the item are two
        /// separate network events with no ordering guarantee against the take-request itself —
        /// over real distance, arriving after it is the common case, not the exception. Bouncing
        /// the item back to the dispenser on the very first miss visibly yanked it out of the
        /// taker's hand for a take that was about to succeed on its own; retrying quietly for a
        /// short window before giving up is invisible when it resolves (which it almost always
        /// does) and only costs the genuinely-stuck case an extra second and a half before it
        /// falls back to the original behaviour.
        /// </summary>
        private IEnumerator ResolveTakeRequest(CollectibleEntity item)
        {
            _resolvingTake = true;

            float waited = 0f;
            PlayerIdentity taker = PlayerIdentity.None;
            while (waited < TAKE_RETRY_TIMEOUT_SECONDS)
            {
                if (item == null || item != _currentItem || item.IsTaken || !item.InDispenser)
                {
                    _resolvingTake = false;
                    yield break;
                }

                taker = item.GetGrabber();
                if (taker.Exists && item.HasKnownAuthority) break;

                yield return new WaitForSeconds(TAKE_RETRY_SECONDS);
                waited += TAKE_RETRY_SECONDS;
            }

            _resolvingTake = false;

            if (!taker.Exists)
            {
                ReturnToSocket(item, "was requested by a taker this client does not know yet");
                yield break;
            }

            if (!item.HasKnownAuthority)
            {
                ReturnToSocket(item, "has no state authority");
                yield break;
            }

            // No price to check — the only thing a purchase's balance gate was ever protecting.
            item.Take(taker.Id);
        }

        private void ReturnToSocket(CollectibleEntity item, string why)
        {
            Logger.Warn($"ReturnToSocket() '{gameObject.name}' — item '{item.name}' {why}; not a take");

            item.RestoreToDispenser();      // dispenser state, but leave it where it stands
            _socket.Recall();
        }

        // ── Spawning ──────────────────────────────────────────────────────────────

        private void SpawnStock()
        {
            if (!PlayerManager.IsMaster) return;
            if (!WorldManager.CanSpawn) return;

            CollectibleEntity spawned = SpawnFreshItem();
            if (spawned == null) return;   // SpawnFreshItem has already said why; Update retries

            Logger.Info($"SpawnStock() '{gameObject.name}' — stocked '{spawned.name}' authority={spawned.HasLocalAuthority} at {_socket.transform.position}");

            _wantsStock = false;
            SetCurrentItem(spawned);
            spawned.PlaceInDispenser(_socket.transform.position, _socket.transform.rotation);
            _socket.Hold(spawned.gameObject);
            StartCoroutine(AnnounceStock(spawned));
        }

        private CollectibleEntity SpawnFreshItem()
        {
            NetworkObject spawned = WorldManager.Spawn(_itemPrefab, _socket.transform.position, _socket.transform.rotation,
                                                      $"SpawnFreshItem() '{gameObject.name}'");
            if (spawned == null) return null;

            CollectibleEntity item = spawned.GetComponent<CollectibleEntity>();
            if (item == null)
                Logger.Error($"SpawnFreshItem() '{gameObject.name}' — spawned '{spawned.name}' has no CollectibleEntity component");

            return item;
        }

        /// <summary>See ShopKeeper.AnnounceStock — same late-registration problem, same crude fix.</summary>
        private IEnumerator AnnounceStock(CollectibleEntity item)
        {
            float[] gaps = { 0.25f, 0.75f, 1f };
            foreach (float gap in gaps)
            {
                yield return new WaitForSeconds(gap);

                if (item == null || item != _currentItem || !item.InDispenser) yield break;

                item.broadcastState();
            }
        }

        private void OnValidate()
        {
            if (_socket == null) _socket = GetComponentInChildren<Socket>(true);
        }
    }
}
