using UnityEngine;

namespace Vulps22.Test.GrowAGarden.Islands
{
    /// <summary>A place on an island where a buy point could stand. The world seed decides whether one does; the buy point stands exactly here.</summary>
    public class BuyPointSocket : MonoBehaviour
    {
        /// <summary>The buy point standing here, or null when the seed left this socket empty.</summary>
        public BuyPoint BuyPointId { get; private set; }

        /// <summary>The seed gave this socket an item instead of a buy point.</summary>
        public bool IsLoot { get; private set; }

        /// <summary>A loot socket's id, named as a buy point's would be.</summary>
        public BuyPointId LootId { get; private set; }

        /// <summary>A loot socket's roll, 0 to 1, that picks its item from the lootable table.</summary>
        public float LootRoll { get; private set; }

        /// <summary>Gives this socket an item instead of a buy point; LootKeeper registers it and the master spawns the item.</summary>
        public void OpenLoot(BuyPointId id, float roll)
        {
            if (BuyPointId != null || IsLoot) return;
            IsLoot = true;
            LootId = id;
            LootRoll = roll;
            LootKeeper.Add(this);
        }

        private void OnDestroy()
        {
            if (IsLoot) LootKeeper.Remove(this);
        }

        /// <summary>Puts a buy point on this socket, favouring rare stock by a rarity from 1 to 100.</summary>
        public void Open(BuyPoint prefab, int rarity)
        {
            if (BuyPointId != null || prefab == null) return;
            BuyPointId = Instantiate(prefab, transform.position, transform.rotation, transform);
            BuyPointId.SetRarityMultiplier(rarity);
        }

        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.25f);
            Gizmos.DrawCube(Vector3.zero, new Vector3(0.9f, 0.72f, 0.8f));
            Gizmos.color = new Color(1f, 0.8f, 0.2f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(0.9f, 0.72f, 0.8f));
            Gizmos.DrawLine(Vector3.zero, new Vector3(0f, 0f, -0.7f));   // the side the seed sits on
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
