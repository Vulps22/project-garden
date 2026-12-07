using Fusion;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using Vulps.GrowAGarden.Motion;

namespace Vulps.GrowAGarden.Interaction
{
    /// <summary>
    /// Anything that can be dropped in the world, named by a scoped id ("seed.tomato", "crop.tomato", "item.deed") that
    /// has a row in the database's table of that scope. See docs/items.md.
    /// </summary>
    [RequireComponent(typeof(XRGrabInteractable))]
    [RequireComponent(typeof(HoveringEntity))]
    [RequireComponent(typeof(SellableEntity))]
    public class ItemEntity : MonoBehaviour
    {
        [Tooltip("Stable scoped id: seed.<name>, crop.<name> or item.<name>. Never change one once players have stored it.")]
        [SerializeField] private string _id;

        private NetworkObject _networkObject;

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
            ItemEntity item = thing.GetComponentInParent<ItemEntity>();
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
