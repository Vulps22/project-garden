using Fusion;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Persistence;
using Vulps22.Test.GrowAGarden.Warehouse;

namespace Vulps22.Test.GrowAGarden.Islands
{
    /// <summary>
    /// Items found on islands (docs/items.md → The design). The world seed gives some buy point sockets an item instead
    /// of a buy point; the first client to load such a socket registers it with the database, naming the item the seed
    /// picks from the lootable table. The master spawns each item once, hanging at its socket until someone takes it, and
    /// never again in that instance: a found item stays found.
    /// </summary>
    public class LootKeeper : MonoBehaviour
    {
        private const string MY_LOOT = "my_loot";
        private const float SPAWN_RADIUS = 30f;
        private const float CHECK_SECONDS = 1f;
        private static readonly Vector3 HANG = new Vector3(0f, 0.4f, 0f);

        private static readonly HashSet<BuyPointSocket> _sockets = new HashSet<BuyPointSocket>();

        private readonly Dictionary<string, (string item, uint netId, Vector3 at, Quaternion turn)> _rows = new Dictionary<string, (string, uint, Vector3, Quaternion)>();
        private readonly HashSet<string> _asked = new HashSet<string>();
        private readonly List<Vector3> _heads = new List<Vector3>();
        private float _nextCheck;

        /// <summary>A loot socket on a loaded island.</summary>
        public static void Add(BuyPointSocket socket) => _sockets.Add(socket);

        public static void Remove(BuyPointSocket socket) => _sockets.Remove(socket);

        /// <summary>The loot item a roll from 0 to 1 picks, by the lootable table's weights in id order; empty before it arrives.</summary>
        public static string Pick(float roll)
        {
            IReadOnlyList<(string id, float weight)> loot = ItemCatalog.Loot;
            float total = 0f;
            foreach ((string _, float weight) in loot) total += Mathf.Max(0f, weight);
            if (total <= 0f) return string.Empty;
            float at = roll * total;
            foreach ((string id, float weight) in loot)
            {
                at -= Mathf.Max(0f, weight);
                if (at < 0f) return id;
            }
            return loot[loot.Count - 1].id;
        }

        private void Awake()
        {
            PersistenceBridge.Subscribe($"SELECT * FROM {MY_LOOT}");
        }

        private void Update()
        {
            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + CHECK_SECONDS;
            if (!PersistenceBridge.IsConnected || !PersistenceBridge.InRoom || !ItemCatalog.IsLoaded) return;
            ReadRows();
            RegisterSockets();
            if (!PlayerManager.IsMaster || !WorldManager.CanSpawn) return;
            GatherHeads();
            SpawnMissing();
            HandOver();
        }

        private void ReadRows()
        {
            _rows.Clear();
            foreach (JArray r in PersistenceBridge.Rows(MY_LOOT))
                _rows[(string)r[2]] = ((string)r[3], (uint)(long)r[4],
                    new Vector3((float)(double)r[5], (float)(double)r[6], (float)(double)r[7]),
                    new Quaternion((float)(double)r[8], (float)(double)r[9], (float)(double)r[10], (float)(double)r[11]));
        }

        /// <summary>Any client: a loaded loot socket this instance has no row for yet is registered with the item its seed picks.</summary>
        private void RegisterSockets()
        {
            _sockets.RemoveWhere(socket => socket == null);
            foreach (BuyPointSocket socket in _sockets)
            {
                string id = socket.LootId.ToString();
                if (_rows.ContainsKey(id) || !_asked.Add(id)) continue;
                string item = Pick(socket.LootRoll);
                if (item.Length == 0) { _asked.Remove(id); continue; }
                Vector3 at = socket.transform.position;
                Quaternion turn = socket.transform.rotation;
                PersistenceBridge.Call("register_loot", (registered, why) =>
                {
                    if (!registered) { _asked.Remove(id); Logger.Warn($"RegisterSockets() 'LootKeeper' — {id} not registered: {why}"); }
                }, id, item, (double)at.x, (double)at.y, (double)at.z, (double)turn.x, (double)turn.y, (double)turn.z, (double)turn.w);
            }
        }

        private void GatherHeads()
        {
            _heads.Clear();
            PlayerManager.OtherPlayerHeads(_heads);
            Transform local = PlayerManager.LocalPlayerHead;
            if (local != null) _heads.Add(local.position);
        }

        private bool AnyoneWithin(Vector3 point)
        {
            foreach (Vector3 head in _heads)
                if ((head - point).sqrMagnitude <= SPAWN_RADIUS * SPAWN_RADIUS) return true;
            return false;
        }

        /// <summary>Master: an unspawned loot item someone is near is spawned, hanging at its socket, and recorded as spawned for good.</summary>
        private void SpawnMissing()
        {
            foreach (KeyValuePair<string, (string item, uint netId, Vector3 at, Quaternion turn)> pair in _rows)
            {
                (string item, uint netId, Vector3 at, Quaternion turn) = pair.Value;
                if (netId != 0 || !AnyoneWithin(at) || !_asked.Add("spawn " + pair.Key)) continue;
                NetworkObject prefab = WarehouseCourier.PrefabFor(item);
                if (prefab == null) { Logger.Warn($"SpawnMissing() 'LootKeeper' — no prefab for '{item}'"); continue; }
                Vector3 hang = at + turn * HANG;
                NetworkObject spawned = WorldManager.Spawn(prefab, hang, turn, $"SpawnMissing() 'LootKeeper' {pair.Key}");
                if (spawned == null) { _asked.Remove("spawn " + pair.Key); continue; }
                if (spawned.TryGetComponent(out CollectibleEntity collectible)) collectible.PlaceInDispenser(hang, turn);
                string socket = pair.Key;
                uint id = spawned.Id.Raw;
                Logger.Info($"SpawnMissing() 'LootKeeper' — '{item}' at {socket} (item {id})");
                PersistenceBridge.Call("loot_spawned", (ok, why) =>
                {
                    if (!ok) Logger.Warn($"SpawnMissing() 'LootKeeper' — {socket} spawned item {id}, but the database refused it: {why}");
                }, socket, id);
            }
        }

        /// <summary>Master: a loot item someone has taken hold of is theirs; it leaves its socket.</summary>
        private void HandOver()
        {
            foreach ((string _, uint netId, Vector3 _, Quaternion _) in _rows.Values)
            {
                if (netId == 0) continue;
                CollectibleEntity item = WorldManager.Find<CollectibleEntity>(netId);
                if (item != null && item.InDispenser && !string.IsNullOrEmpty(item.HolderId)) item.Take(item.HolderId);
            }
        }
    }
}
