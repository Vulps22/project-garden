using System;
using System.Collections.Generic;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Crops;
using Newtonsoft.Json.Linq;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.Almanac
{
    /// <summary>
    /// The Almanac's contents: a numbered entry for every crop (the buy point pool first, then the ones listed as coming soon), each crop's rarity in the pool, and the local player's own record of each.
    /// The crops are the scene's definitions; the record is the database's (my_almanac). See docs/almanac.md.
    /// </summary>
    public class AlmanacBook : MonoBehaviour
    {
        private const string ALMANAC = "my_almanac";

        /// <summary>One crop's page.</summary>
        public sealed class Entry
        {
            public int Number;
            public SeedDefinition Crop;
            public bool InPool;
            public float Share;    // of all buy point rolls, 0..1; 0 outside the pool
            public string Kind;
        }

        [Tooltip("Crops not in the buy points yet, shown as coming soon: their definitions, wherever they live. A crop added to " +
                 "the buy point pool (WorldManager) moves to its place there by itself.")]
        [SerializeField] private SeedDefinition[] _comingSoon = new SeedDefinition[0];

        private static AlmanacBook _instance;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly HashSet<int> _harvestedSeen = new HashSet<int>();

        /// <summary>The record or the entries changed: an open page redraws.</summary>
        public static event Action Changed;

        public static IReadOnlyList<Entry> Entries => _instance == null ? (IReadOnlyList<Entry>)Array.Empty<Entry>() : _instance.Build();

        /// <summary>A named tier for a share of the buy point rolls.</summary>
        public static string Tier(float share) =>
            share >= 0.15f ? "Common" : share >= 0.05f ? "Uncommon" : share >= 0.01f ? "Rare" : "Very Rare";

        /// <summary>Whether this player has bought the crop's seed from a buy point: they have an entry for it (the Developer Market and the warehouse do not count).</summary>
        public static bool Collected(string plantId) => RowOf(plantId) != null;

        /// <summary>This player's planted, harvested and sold counts for a crop, and their best single sale.</summary>
        public static (int planted, int harvested, int sold, int best) Record(string plantId)
        {
            JArray row = RowOf(plantId);
            return row == null ? (0, 0, 0, 0) : ((int)(long)row[3], (int)(long)row[4], (int)(long)row[5], (int)(long)row[6]);
        }

        private void Awake()
        {
            _instance = this;
            PersistenceBridge.Subscribe($"SELECT * FROM {ALMANAC}");
        }

        private void OnEnable()
        {
            Produce.AnyLifecycleChanged += OnProduceChanged;
            PersistenceBridge.TableChanged += OnTableChanged;
        }

        private void OnDisable()
        {
            Produce.AnyLifecycleChanged -= OnProduceChanged;
            PersistenceBridge.TableChanged -= OnTableChanged;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            Changed = null;
        }

        private void OnTableChanged(string table)
        {
            if (table == ALMANAC) Changed?.Invoke();
        }

        // ── The pages ─────────────────────────────────────────────────────────────

        private IReadOnlyList<Entry> Build()
        {
            if (_entries.Count > 0) return _entries;
            var pool = new List<SeedDefinition>();
            if (WorldManager.Instance != null) foreach (SeedDefinition d in WorldManager.Instance.Buyables) if (d != null) pool.Add(d);
            var rest = new List<SeedDefinition>();
            foreach (SeedDefinition d in _comingSoon)
                if (d != null && !pool.Exists(p => p.seedId == d.seedId) && !rest.Exists(r => r.seedId == d.seedId)) rest.Add(d);

            float total = 0f;
            foreach (SeedDefinition d in pool) total += Mathf.Max(0f, d.spawnWeight);
            foreach (SeedDefinition d in pool) Add(d, true, total > 0f ? Mathf.Max(0f, d.spawnWeight) / total : 0f);
            foreach (SeedDefinition d in rest) Add(d, false, 0f);
            return _entries;
        }

        private void Add(SeedDefinition crop, bool inPool, float share) =>
            _entries.Add(new Entry { Number = _entries.Count + 1, Crop = crop, InPool = inPool, Share = share, Kind = KindOf(crop) });

        /// <summary>What the crop's plant is: from the plant its seed grows.</summary>
        private static string KindOf(SeedDefinition crop)
        {
            Seed seed = crop.seedPrefab == null ? null : crop.seedPrefab.GetComponent<Seed>();
            GameObject plant = seed == null || seed.PlantPrefab == null ? null : seed.PlantPrefab.gameObject;
            if (plant == null) return "Crop";
            if (crop.buffMultiplier > 1f) return "Buff";
            if (plant.GetComponent<StandingPlant>() != null) return "Upgrade";
            if (plant.GetComponent<RootedPlant>() != null) return "Root crop";
            if (plant.GetComponent<MultiHarvestPlant>() != null) return $"Regrowing crop · fruits {crop.harvestCount} times";
            return "Crop";
        }

        // ── The record ────────────────────────────────────────────────────────────
        // The database keeps it (docs/almanac.md, my_almanac): buying at a buy point creates a crop's entry, and planting and
        // selling count on it there. Only the harvest happens out of the database's sight, on the master, so the harvester's
        // client reports it.

        private static JArray RowOf(string seedId)
        {
            if (string.IsNullOrEmpty(seedId)) return null;
            foreach (JArray row in PersistenceBridge.Rows(ALMANAC)) if ((string)row[2] == seedId) return row;
            return null;
        }

        // The harvest and the RPC naming the holder arrive in either order: counted once, when both have.
        private void OnProduceChanged(Produce produce)
        {
            if (produce == null || !produce.IsHarvested || produce.seedDefinition == null) return;
            string me = PlayerManager.LocalPlayerId;
            if (string.IsNullOrEmpty(me) || produce.HolderId != me) return;
            if (!_harvestedSeen.Add(produce.GetInstanceID())) return;
            string plantId = produce.seedDefinition.PlantId;
            if (RowOf(plantId) != null) PersistenceBridge.Call("almanac_harvested", plantId);
        }
    }
}
