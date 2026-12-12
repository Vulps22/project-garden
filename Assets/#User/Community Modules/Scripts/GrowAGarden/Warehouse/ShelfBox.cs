using Fusion;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.Warehouse
{
    /// <summary>
    /// One 0.5 m box on a warehouse shelf (docs/warehouse-interior.md), on its owner's client only. A bought seed let go
    /// inside it (WarehouseShed hears the release) or handed to it with F (2D) is stored: the database records it on this box's socket, then the seed
    /// leaves the world. What is stored is shown by WarehouseShed from the owner's rows.
    /// </summary>
    public class ShelfBox : MonoBehaviour, IItemReceiver
    {
        // Seeds asked to be stored and not yet gone: a seed brushing two boxes asks once.
        private static readonly HashSet<uint> _storing = new HashSet<uint>();

        /// <summary>This box's number in the warehouse: bay × 8 + box. Never changes as the warehouse grows.</summary>
        public uint Socket { get; private set; }

        /// <summary>Something is stored here, or on its way.</summary>
        public bool Filled { get; set; }

        public void Init(uint socket) => Socket = socket;

        public string VerbFor(GameObject item) =>
            item != null && item.TryGetComponent(out Seed seed) && Storable(seed) ? "Store" : null;

        public void Receive(GameObject item)
        {
            if (item == null || !item.TryGetComponent(out Seed seed)) return;
            if (seed.IsDev) { vNotifier.Push("Dev items can't be stored"); return; }
            Store(seed);
        }

        public Vector3 ReceivePoint => transform.position;

        /// <summary>Whether a point is inside this box.</summary>
        public bool Holds(Vector3 point) => TryGetComponent(out Collider box) && box.bounds.Contains(point);

        private bool Storable(Seed seed) =>
            !Filled && seed.IsBought && !seed.IsDev && !seed.IsPlanted && !seed.IsDiscarded && !string.IsNullOrEmpty(seed.ItemId);

        /// <summary>Asks the database to put the seed here; once it has, the seed leaves the world.</summary>
        public void Store(Seed seed)
        {
            uint id = seed.NetworkId;
            if (!Storable(seed) || id == 0 || !_storing.Add(id)) return;
            Filled = true;
            string itemId = seed.ItemId;
            uint socket = Socket;
            Logger.Info($"Store() '{gameObject.name}' — storing '{itemId}' (seed {id}) in box {socket}");
            PersistenceBridge.Call("store", (stored, why) =>
            {
                if (!stored)
                {
                    _storing.Remove(id);
                    if (this != null) Filled = false;
                    Logger.Warn($"Store() 'ShelfBox' — '{itemId}' not stored in box {socket}: {why}");
                    vNotifier.Push(why == "box taken" ? "That box is taken" : "Couldn't store that. Try again");
                    return;
                }
                if (seed != null) seed.StartCoroutine(Remove(seed, id));
                else _storing.Remove(id);
            }, socket, itemId);
        }

        /// <summary>The stored seed leaves every hand and the world. Its authority is taken first: despawning needs it.</summary>
        private static IEnumerator Remove(Seed seed, uint id)
        {
            seed.ForceRelease();
            foreach (Renderer r in seed.GetComponentsInChildren<Renderer>(true)) if (r != null) r.enabled = false;
            foreach (Collider c in seed.GetComponentsInChildren<Collider>(true)) if (c != null) c.enabled = false;

            NetworkObject obj = seed.GetComponent<NetworkObject>();
            bool granted = false;
            yield return WorldBridge.TakeAuthority(obj, r => granted = r);
            if (granted) WorldBridge.Despawn(obj, $"Remove() 'ShelfBox' stored seed {id}");
            else Logger.Warn($"Remove() 'ShelfBox' — no authority over stored seed {id}; it stays hidden here only");
            _storing.Remove(id);
        }
    }
}
