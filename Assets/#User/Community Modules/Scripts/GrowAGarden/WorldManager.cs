using System;
using System.Collections;
using Fusion;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// The catalogue of what can be stocked, and the door through which anything enters or leaves the world. The stock
    /// cycle is the database's, per instance (docs/persistence.md); ShopKeeper reads it.
    /// </summary>
    public class WorldManager : MonoBehaviour
    {
        public static WorldManager Instance { get; private set; }

        [Tooltip("Everything a slot can stock. SeedDefinition is a MonoBehaviour, so these are " +
                 "component references — put one of each crop on a child of this object. A plain " +
                 "array of references rather than a [Serializable] wrapper class, because arrays " +
                 "of those arrive empty from the bundle export.")]
        [SerializeField] private SeedDefinition[] _buyables;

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

            if (_buyables != null) foreach (SeedDefinition definition in _buyables) Persistence.ItemCatalog.Register(definition);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_buyables != null) foreach (SeedDefinition definition in _buyables) Persistence.ItemCatalog.Unregister(definition);
        }
    }
}
