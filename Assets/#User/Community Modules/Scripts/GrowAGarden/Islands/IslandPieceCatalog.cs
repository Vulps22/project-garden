using System.Collections.Generic;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden.Islands
{
    /// <summary>
    /// The pieces islands are built from (docs/persistence.md → Islands): our own plain prefabs, each named by its id
    /// ("rock.granite_01"), from Assets/#User/IslandPieces. The database and the build name pieces only by id, so changing
    /// a piece's mesh means changing its prefab alone. This world's only island code that names prefabs.
    /// </summary>
    public class IslandPieceCatalog : MonoBehaviour
    {
        [Tooltip("Every piece an island may name. A prefab's name is its id; never rename one an island uses.")]
        [SerializeField] private GameObject[] _pieces = new GameObject[0];

        private Dictionary<string, GameObject> _byId;

        /// <summary>The prefab an id names, or null.</summary>
        public GameObject Find(string id)
        {
            if (_byId == null)
            {
                _byId = new Dictionary<string, GameObject>();
                foreach (GameObject piece in _pieces) if (piece != null) _byId[piece.name] = piece;
            }
            return id != null && _byId.TryGetValue(id, out GameObject prefab) ? prefab : null;
        }
    }
}
