using Fusion;
using Newtonsoft.Json.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Crops;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.Ownership
{
    /// <summary>
    /// A Plot's 24 PlantSlots. What stands in each is the database's row for this instance (my_plant_slots;
    /// docs/persistence.md → Gardens), mirrored here on every client: the planter's client asks to plant, the master
    /// spawns the plant when the row appears, and the Plot's owner clears the slot when its crop is done. Growth is still
    /// derived on every client from the planted time, with the durations stamped on the row. Its upgrades and buffs are
    /// local facts every client keeps for itself.
    /// </summary>
    public class PlotStateManager : MonoBehaviour
    {
        private const string SLOTS = "my_plant_slots";

        [SerializeField] private NetworkMessenger _networkBridge;

        [Tooltip("The Plot's ownership: its id names the slot rows, and planting asks whether the planter may use it.")]
        [SerializeField] private PlotLeaseManager _lease;


        private PlantSlotState[] _slots = System.Array.Empty<PlantSlotState>();
        private Dictionary<PlantSlot, int> _slotIndices;

        public uint NetworkId => _networkBridge?.Object == null ? 0u : _networkBridge.Object.Id.Raw;

        // Upgrades standing here, on every client: each registers itself once it knows its Plot.
        private readonly HashSet<IPlotUpgrade> _upgrades = new HashSet<IPlotUpgrade>();

        // Buffs that have stood here, on every client, kept after their source is gone: a crop grown under one still knows.
        private readonly Dictionary<object, (float multiplier, long start, long end)> _buffs = new Dictionary<object, (float, long, long)>();

        /// <summary>A buff stands here from start until end (Unix seconds; end 0 while it is open). Its source calls this again as either changes.</summary>
        public void SetBuff(object source, float multiplier, long start, long end) => _buffs[source] = (multiplier, start, end);

        /// <summary>
        /// The crop scale of a crop growing from `from` to `to`, counting its growing up to `until`: 1, plus each buff's
        /// multiplier less 1 for the share of the whole growing it overlapped (docs/economy.md → Crop scale). Unfloored.
        /// </summary>
        public float BuffScale(long from, long to, long until)
        {
            float total = Mathf.Max(1f, to - from);
            long last = System.Math.Min(to, until);
            float scale = 1f;
            foreach ((float multiplier, long start, long end) in _buffs.Values)
            {
                long stop = end == 0 ? last : System.Math.Min(end, last);
                long overlap = stop - System.Math.Max(from, start);
                if (overlap > 0) scale += (multiplier - 1f) * overlap / total;
            }
            return scale;
        }

        public void AddUpgrade(IPlotUpgrade upgrade) => _upgrades.Add(upgrade);
        public void RemoveUpgrade(IPlotUpgrade upgrade) => _upgrades.Remove(upgrade);

        /// <summary>The share of profit this Plot's grown upgrades add, each kind counted once.</summary>
        public float UpgradeBonus
        {
            get
            {
                var best = new Dictionary<string, float>();
                foreach (IPlotUpgrade u in _upgrades)
                {
                    float b = u.ActiveBonus;
                    if (b > 0f && (!best.TryGetValue(u.Kind, out float had) || b > had)) best[u.Kind] = b;
                }
                float total = 0f;
                foreach (float b in best.Values) total += b;
                return total;
            }
        }

        private void Awake()
        {
            PlantSlot[] slots = GetComponentsInChildren<PlantSlot>(true);
            _slots = new PlantSlotState[slots.Length];
            _slotIndices = new Dictionary<PlantSlot, int>(slots.Length);

            for (int i = 0; i < slots.Length; i++)
            {
                _slots[i] = new PlantSlotState(slots[i].transform);
                _slotIndices[slots[i]] = i;
                slots[i].AttachTo(this);
            }
            PersistenceBridge.Subscribe($"SELECT * FROM {SLOTS}");
        }

        private void Start()
        {
            if (_networkBridge == null) Logger.Error($"Start() '{gameObject.name}' — no NetworkMessenger; its plants can never find this Plot");
            PersistenceBridge.TableChanged += OnTableChanged;
            PersistenceBridge.RoomJoined += ApplyRows;
            ApplyRows();
        }

        private void OnDestroy()
        {
            PersistenceBridge.TableChanged -= OnTableChanged;
            PersistenceBridge.RoomJoined -= ApplyRows;
        }

        private void OnTableChanged(string table)
        {
            if (table == SLOTS) ApplyRows();
        }

        /// <summary>How many slots this Plot has.</summary>
        public int SlotCount => _slots.Length;

        /// <summary>Which of this Plot's slots a PlantSlot is, or -1.</summary>
        public int IndexOf(PlantSlot slot) =>
            _slotIndices != null && slot != null && _slotIndices.TryGetValue(slot, out int index) ? index : -1;

        /// <summary>What stands in a slot, as this client knows it: a plant, a rooted produce, or null.</summary>
        public IPlantSlotOccupant OccupantOf(int slotIndex) =>
            slotIndex >= 0 && slotIndex < _slots.Length && _slots[slotIndex].Occupant is Object occupant && occupant != null ? _slots[slotIndex].Occupant : null;

        public Transform AnchorFor(int slotIndex) =>
            (slotIndex >= 0 && slotIndex < _slots.Length) ? _slots[slotIndex].Anchor : null;

        /// <summary>Something stands in this slot: the database has a row for it. The database alone decides; what this client remembers standing there does not.</summary>
        public bool IsTaken(int slotIndex) =>
            slotIndex >= 0 && slotIndex < _slots.Length && _slots[slotIndex].HasRow;

        /// <summary>The durations the crop in this slot was planted with, so a live change to the crop never moves it.</summary>
        public bool TryGetTimes(int slotIndex, out CropTimes times)
        {
            bool known = slotIndex >= 0 && slotIndex < _slots.Length && _slots[slotIndex].HasRow;
            times = known ? _slots[slotIndex].Times : default;
            return known;
        }

        /// <summary>Whether this player may plant and harvest here: the owner, or an accepted teammate.</summary>
        public bool CanBeUsedBy(string playerId) =>
            _lease != null && _lease.IsClaimed
            && (_lease.OwnerId == playerId || _lease.TeammateIds.Contains(playerId));

        // ── Planting ──────────────────────────────────────────────────────────────

        // Seeds this client has asked to plant and not heard back about: a seed brushing two slots asks once.
        private static readonly HashSet<uint> _asking = new HashSet<uint>();

        /// <summary>The holder's client asks the database to plant this here (PlantSlot.RequestPlant). The row appearing is the yes.</summary>
        public void RequestPlant(PlantSlot slot, IPlantable plantable)
        {
            if (plantable == null || plantable.NetworkId == 0 || plantable.IsPlanted || _lease == null || _lease.PlotId == null) return;
            if (_slotIndices == null || !_slotIndices.TryGetValue(slot, out int slotIndex) || IsTaken(slotIndex)) return;
            uint seedNetId = plantable.NetworkId;
            if (_asking.Contains(seedNetId)) return;
            if (!PersistenceBridge.IsConnected || !PersistenceBridge.InRoom)
            {
                vNotifier.Push("Waiting for the database. Try again in a moment");
                return;
            }
            if (!CanBeUsedBy(PlayerManager.LocalPlayerId))
            {
                vNotifier.Push("That's not your Plot");
                return;
            }

            _asking.Add(seedNetId);
            string plotId = _lease.PlotId;
            PersistenceBridge.Call("plant", (planted, why) =>
            {
                _asking.Remove(seedNetId);
                if (planted) return;
                Logger.Warn($"RequestPlant() '{gameObject.name}' — seed {seedNetId} not planted in {plotId} slot {slotIndex}: {why}");
                if (why == "slot taken" || why == "already planted") return;
                vNotifier.Push(why == "not your Plot" || why == "not claimed" ? "That's not your Plot" : "Couldn't plant that. Try again");
            }, plotId, (uint)slotIndex, plantable.ItemId ?? string.Empty, seedNetId);
        }

        /// <summary>Takes this Plot's slots from this instance's rows. A new row takes its seed out of every hand; the master grows it.</summary>
        private void ApplyRows()
        {
            if (_lease == null || _lease.PlotId == null || !PersistenceBridge.IsConnected || !PersistenceBridge.InRoom) return;

            var rows = new JArray[_slots.Length];
            foreach (JArray row in PersistenceBridge.Rows(SLOTS))
            {
                if ((string)row[2] != _lease.PlotId) continue;
                int index = (int)(long)row[3];
                if (index >= 0 && index < rows.Length) rows[index] = row;
            }

            for (int i = 0; i < _slots.Length; i++)
            {
                PlantSlotState slot = _slots[i];
                JArray row = rows[i];
                if (row == null)
                {
                    slot.HasRow = false;   // what stood here ends itself; a freed Plot is uprooted by PlotLeaseManager
                    slot.PlantedAt = 0;
                    continue;
                }

                long plantedAt = (long)row[7];
                if (slot.HasRow && slot.PlantedAt == plantedAt) continue;
                slot.HasRow = true;
                slot.PlantedAt = plantedAt;
                slot.SeedNetId = (uint)(long)row[5];
                slot.Times = new CropTimes((float)(double)row[8], (float)(double)row[9], (float)(double)row[10]);
                slot.Dev = row.Count > 14 && (bool)row[14];
                Grow(i, slot);
            }
        }

        // Seeds this master has planted and not yet despawned.
        private static readonly HashSet<uint> _sown = new HashSet<uint>();

        /// <summary>A slot row this client has not seen: its seed, if still here and unplanted, leaves every hand, and the master spawns the plant.</summary>
        private void Grow(int slotIndex, PlantSlotState slot)
        {
            IPlantable plantable = FindPlantable(slot.SeedNetId);
            if (plantable == null || plantable.IsPlanted) return;   // planted before this client heard: its plant is already standing
            plantable.ApplyPlanted();
            if (!PlayerManager.IsMaster || OccupantOf(slotIndex) != null || _sown.Contains(slot.SeedNetId)) return;

            Plant plant = SpawnPlant(plantable.PlantPrefab, slot.Anchor);
            if (plant == null) return;
            _sown.Add(slot.SeedNetId);
            slot.Occupant = plant;
            plant.Init(this, slotIndex, slot.PlantedAt, slot.Dev || plantable.IsDev);
            Logger.Info($"Grow() '{gameObject.name}' — planted '{plant.name}' at slot {slotIndex}");
            StartCoroutine(TakeOwnershipAndDespawn(slot.SeedNetId));
        }

        private IEnumerator TakeOwnershipAndDespawn(uint plantableId)
        {
            try { yield return Despawn(plantableId); }
            finally { _sown.Remove(plantableId); }
        }

        private IEnumerator Despawn(uint plantableId)
        {
            NetworkObject obj = FindObject(plantableId);
            if (obj == null) yield break;

            bool granted = false;
            yield return WorldBridge.TakeAuthority(obj, r => granted = r);

            if (!granted)
            {
                Logger.Warn($"TakeOwnershipAndDespawn() '{gameObject.name}' — could not take ownership of the seed within {WorldBridge.AuthorityTimeout}s; it will linger invisible");
                yield break;
            }

            WorldBridge.Despawn(obj, $"TakeOwnershipAndDespawn() '{gameObject.name}'");
        }

        private Plant SpawnPlant(NetworkObject prefab, Transform anchor)
        {
            NetworkObject spawned = WorldBridge.Spawn(prefab, anchor.position, anchor.rotation, $"SpawnPlant() '{gameObject.name}'");
            if (spawned == null) return null;

            Plant plant = spawned.GetComponent<Plant>();
            if (plant == null) Logger.Error($"SpawnPlant() '{gameObject.name}' — '{spawned.name}' has no Plant component");
            return plant;
        }

        // ── Occupancy ─────────────────────────────────────────────────────────────

        /// <summary>Hands a slot from one occupant to the next without ever freeing it — see RootedPlant.OnFullyGrown.</summary>
        public void SetOccupant(int slotIndex, IPlantSlotOccupant occupant)
        {
            if (slotIndex < 0 || slotIndex >= _slots.Length) return;
            _slots[slotIndex].Occupant = occupant;
        }

        /// <summary>Whatever stood here has gone, on this client. The slot stays taken until its row goes (Done).</summary>
        public void Release(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _slots.Length) return;
            _slots[slotIndex].Occupant = null;
        }

        /// <summary>
        /// What stands in this slot is done: withered away, harvested for the last time, or grown into something that takes
        /// no slot. Called on every client; only the Plot's owner tells the database, once per planting.
        /// </summary>
        public void Done(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _slots.Length || _lease == null || _lease.PlotId == null) return;
            PlantSlotState slot = _slots[slotIndex];
            if (!slot.HasRow || slot.ClearAsked == slot.PlantedAt || _lease.OwnerId != PlayerManager.LocalPlayerId) return;
            slot.ClearAsked = slot.PlantedAt;
            Logger.Info($"Done() '{gameObject.name}' — clearing {_lease.PlotId} slot {slotIndex}");
            PersistenceBridge.Call("clear_slot", _lease.PlotId, (uint)slotIndex);
        }

        /// <summary>Uproots every occupant: the Plot has been freed, and the database has dropped its slot rows with it. Master only.</summary>
        public void UprootAll()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Occupant is Object occupant && occupant != null) _slots[i].Occupant.Uproot();   // not one already destroyed
                _slots[i].Occupant = null;
            }
        }

        private NetworkObject FindObject(uint rawId) => WorldBridge.Find(rawId);

        private IPlantable FindPlantable(uint rawId)
        {
            NetworkObject obj = rawId == 0 ? null : FindObject(rawId);
            return obj == null ? null : obj.GetComponent<IPlantable>();
        }

        private void OnValidate()
        {
            if (_networkBridge == null) _networkBridge = GetComponent<NetworkMessenger>();
            if (_lease == null) _lease = GetComponent<PlotLeaseManager>();
        }
    }
}
