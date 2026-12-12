using UnityEngine;
using Vulps22.Test.GrowAGarden.Interaction;

namespace Vulps22.Test.GrowAGarden.Backpacks
{
    /// <summary>
    /// One bubble of the local player's open backpack: a 2D player hands an item to it with F (docs/2d-players.md); a VR
    /// hand lets go of it inside, which BackpackKeeper hears. One item per bubble.
    /// </summary>
    public class BackpackBubble : MonoBehaviour, IItemReceiver
    {
        private BackpackKeeper _keeper;
        private int _slot;

        public void Init(BackpackKeeper keeper, int slot)
        {
            _keeper = keeper;
            _slot = slot;
        }

        public string VerbFor(GameObject item) => _keeper != null && _keeper.CanPut(_slot, Entity(item), out _) ? "Put in" : null;

        public void Receive(GameObject item)
        {
            if (_keeper != null) _keeper.Put(_slot, Entity(item));
        }

        public Vector3 ReceivePoint => transform.position;

        private static ItemEntity Entity(GameObject item) => item == null ? null : item.GetComponentInParent<ItemEntity>();
    }
}
