using System.Collections.Generic;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden.Islands
{
    /// <summary>How big an island may be; the field treats every island as its category's full size.</summary>
    public enum IslandCategory
    {
        Outcrop,
        Island,
        Landmark,
    }

    /// <summary>Marks an island the field placed (built from its database row) and says which size category it belongs to.</summary>
    public class SpawnableIsland : MonoBehaviour
    {
        [Tooltip("The size category. The field reserves this category's full box for the island, whatever it actually contains.")]
        [SerializeField] private IslandCategory _category = IslandCategory.Outcrop;


        private const float LOOT_SHARE = 0.12f;            // of an ordinary island's open sockets, how many hold an item
        private const float LANDMARK_LOOT_SHARE = 0.3f;    // and of a landmark's

        private BuyPointSocket[] _sockets;

        /// <summary>The grid cell the field placed this in. Set at runtime; a prefab or a hand-placed island has none.</summary>
        public Vector2Int Cell { get; private set; }

        /// <summary>Whether the field placed this, and so has a cell.</summary>
        public bool HasCell { get; private set; }

        /// <summary>The database row this island was built from, 0 for none.</summary>
        public ulong IslandId { get; private set; }

        /// <summary>Sets the row and size category of an island built at runtime from its database row.</summary>
        public void Define(ulong islandId, IslandCategory category)
        {
            IslandId = islandId;
            _category = category;
        }

        /// <summary>Records which cell the field placed this in.</summary>
        public void PlacedIn(Vector2Int cell)
        {
            Cell = cell;
            HasCell = true;
        }

        /// <summary>This island's buy point sockets, in hierarchy order: a buy point's id is its socket's place in this list.</summary>
        public BuyPointSocket[] Sockets => _sockets ??= GetComponentsInChildren<BuyPointSocket>(true);

        /// <summary>
        /// Puts buy points on the sockets a hash picks, each with a rarity from 1 to 100; same hash, same buy points, on every
        /// client. An ordinary island opens none to all, leaning common. A landmark opens at least half, leaning to all, and
        /// leans rare: none below x10, about half above x40. Of the sockets opened, the hash gives a few an item instead
        /// (docs/items.md), more on a landmark; buy points stay far the commoner.
        /// </summary>
        public void OpenBuyPoints(ulong hash, BuyPoint prefab, bool landmark = false)
        {
            BuyPointSocket[] sockets = Sockets;
            if (sockets.Length == 0 || prefab == null) return;

            int least = landmark ? (sockets.Length + 1) / 2 : 0;
            float lean = landmark ? Mathf.Sqrt(IslandField.Unit(hash, 0)) : IslandField.Unit(hash, 0);
            int count = Mathf.Min(sockets.Length, least + (int)(lean * (sockets.Length - least + 1)));

            var order = new List<int>(sockets.Length);
            for (int i = 0; i < sockets.Length; i++) order.Add(i);
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = Mathf.Min(i, (int)(IslandField.Unit(hash, (uint)(i + 1)) * (i + 1)));
                (order[i], order[j]) = (order[j], order[i]);
            }

            for (int i = 0; i < count; i++)
            {
                int socket = order[i];
                if (HasCell && IslandField.Unit(hash, (uint)(2000 + socket)) < (landmark ? LANDMARK_LOOT_SHARE : LOOT_SHARE))
                {
                    sockets[socket].OpenLoot(BuyPointId.Island(Cell, (byte)socket), IslandField.Unit(hash, (uint)(3000 + socket)));
                    continue;
                }
                // Most buy points lean common and a few lean rare: x1 to x100, half of them x7 or below.
                float u = IslandField.Unit(hash, (uint)(1000 + socket));
                int rarity = landmark ? 10 + Mathf.Min(90, (int)(Mathf.Pow(u, 1.6f) * 91f)) : 1 + Mathf.Min(99, (int)(Mathf.Pow(u, 4f) * 100f));
                sockets[socket].Open(prefab, rarity);
            }
        }

        /// <summary>A socket's place among this island's sockets, or -1.</summary>
        public int SocketIndex(BuyPointSocket socket) => System.Array.IndexOf(Sockets, socket);

        /// <summary>This island's size category.</summary>
        public IslandCategory Category => _category;


        /// <summary>The largest an island of a category may be: width (X), height (Y), depth (Z), in metres.</summary>
        public static Vector3 MaxSize(IslandCategory category)
        {
            switch (category)
            {
                case IslandCategory.Island:   return new Vector3(90f, 100f, 90f);
                case IslandCategory.Landmark: return new Vector3(250f, 180f, 250f);
                default:                      return new Vector3(35f, 60f, 35f);
            }
        }

        private void OnDrawGizmos()
        {
            Vector3 size = MaxSize(_category);
            Color colour = _category == IslandCategory.Landmark ? new Color(1f, 0.55f, 0.2f)
                         : _category == IslandCategory.Island ? new Color(0.3f, 0.6f, 1f)
                         : new Color(0.3f, 0.9f, 0.4f);

            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.color = new Color(colour.r, colour.g, colour.b, 0.08f);
            Gizmos.DrawCube(Vector3.zero, size);
            Gizmos.color = colour;
            Gizmos.DrawWireCube(Vector3.zero, size);
            Gizmos.matrix = Matrix4x4.identity;
        }

        private void OnValidate()
        {
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);

            Vector3 max = MaxSize(_category);
            if (bounds.size.x > max.x || bounds.size.y > max.y || bounds.size.z > max.z)
                Logger.Warn($"OnValidate() '{gameObject.name}' — contents {bounds.size:F0} exceed {_category}'s {max:F0}; it may overlap its neighbours");
        }
    }
}
