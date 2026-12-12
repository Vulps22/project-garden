using Fusion;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using Vulps22.Test.GrowAGarden.Motion;

namespace Vulps22.Test.GrowAGarden.Interaction
{
    /// <summary>
    /// Anything that can be dropped in the world, named by a scoped id ("seed.tomato", "crop.tomato", "item.deed") that
    /// has a row in the database's table of that scope. Any item may be offered at a sell point; the database decides.
    /// This owns the item's half of a sale: leave the world when offered, come back if refused, end when sold.
    /// See docs/items.md.
    /// </summary>
    [RequireComponent(typeof(XRGrabInteractable))]
    [RequireComponent(typeof(HoveringEntity))]
    public class ItemEntity : MonoBehaviour
    {
        [Tooltip("Stable scoped id: seed.<name>, crop.<name> or item.<name>. Never change one once players have stored it.")]
        [SerializeField] private string _id;

        private NetworkObject _networkObject;
        private ISaleSource _source;
        private Renderer[] _renderers;
        private Collider[] _colliders;
        private XRGrabInteractableRef _grab;

        /// <summary>A hand on this client let go of an item: where it was dropped decides what happens to it (an item point).</summary>
        public static event System.Action<ItemEntity> LocalReleased;

        /// <summary>Raised on every client once the database has paid for it, before it ends.</summary>
        public event System.Action Sold;

        /// <summary>Where the sell point that bought this puts anything a sale gives back. Set just before <see cref="Sold"/>.</summary>
        public Transform GivenBackAt { get; private set; }

        /// <summary>What the world says it is worth (a crop's buffs and upgrades); 0 leaves the price to the database.</summary>
        public int SellValue => _source != null ? _source.SellValue : 0;

        /// <summary>Whether it is in a state to be offered (produce once ripe); whether it sells is the database's.</summary>
        public bool CanBeSold => _source == null || _source.ReadyToSell;

        /// <summary>True between being offered at a sell point and the answer.</summary>
        public bool IsPending { get; private set; }

        /// <summary>True only on the machine holding it.</summary>
        public bool IsHeld => _grab.IsHeld;

        private void Awake()
        {
            _source = GetComponent<ISaleSource>();
            _grab = new XRGrabInteractableRef(gameObject);
            if (TryGetComponent(out XRGrabInteractable grab)) grab.selectExited.AddListener(OnReleased);
        }

        private void OnDestroy()
        {
            if (TryGetComponent(out XRGrabInteractable grab)) grab.selectExited.RemoveListener(OnReleased);
        }

        private void OnReleased(SelectExitEventArgs args) => LocalReleased?.Invoke(this);

        /// <summary>Takes the item out of the world while a sale is decided, or puts it back. Runs on every client.</summary>
        public void SetPending(bool pending)
        {
            if (IsPending == pending) return;
            IsPending = pending;
            _renderers ??= GetComponentsInChildren<Renderer>(true);
            _colliders ??= GetComponentsInChildren<Collider>(true);
            foreach (Renderer r in _renderers) if (r != null) r.enabled = !pending;
            foreach (Collider c in _colliders) if (c != null) c.enabled = !pending;
            _grab.SetEnabled(!pending);
        }

        /// <summary>The database paid: raises Sold, then its owner (the shop by now) despawns it. Runs on every client.</summary>
        public void Sell(Transform givenBackAt = null)
        {
            GivenBackAt = givenBackAt;
            Sold?.Invoke();
            WorldManager.DespawnIfStateAuthority(_networkObject ??= GetComponent<NetworkObject>());
        }

        public string Id => _id ?? string.Empty;

        /// <summary>The table the id names: "seed", "crop" or "item".</summary>
        public string Scope => ItemIds.ScopeOf(Id);

        /// <summary>The id without its scope ("tomato").</summary>
        public string Name => ItemIds.NameOf(Id);

        /// <summary>This spawned item's network id, or 0 before it is spawned.</summary>
        public uint NetworkId => (_networkObject ??= GetComponent<NetworkObject>()) != null && _networkObject.Id.IsValid ? _networkObject.Id.Raw : 0;

        /// <summary>Spawned from the dev market, or grown from something that was: the database's DevItem says so.</summary>
        public bool IsDev => Persistence.PersistenceBridge.IsDevItem(NetworkId);

        /// <summary>The scoped id of an object, or empty if it is not an item.</summary>
        public static string Of(Component thing)
        {
            if (thing == null) return string.Empty;
            ItemEntity item = thing.GetComponent<ItemEntity>();
            if (item == null) item = thing.GetComponentInParent<ItemEntity>(true);   // a prefab asset is inactive, which the plain lookup skips
            return item == null ? string.Empty : item.Id;
        }
    }

    /// <summary>Reads scoped ids ("seed.tomato").</summary>
    public static class ItemIds
    {
        /// <summary>The scope of an id, or empty when it has none.</summary>
        public static string ScopeOf(string id)
        {
            int dot = id == null ? -1 : id.IndexOf('.');
            return dot < 0 ? string.Empty : id.Substring(0, dot);
        }

        /// <summary>An id without its scope.</summary>
        public static string NameOf(string id)
        {
            int dot = id == null ? -1 : id.IndexOf('.');
            return dot < 0 ? id ?? string.Empty : id.Substring(dot + 1);
        }
    }
}
