using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;

namespace Vulps22.Test.GrowAGarden.Persistence
{
    /// <summary>One crop's numbers and text, joined from its seed, buyable, plant and sellable rows. See docs/persistence.md.</summary>
    public readonly struct ItemValues
    {
        public readonly string DisplayName;
        public readonly string Tagline;
        public readonly string Description;
        public readonly int BuyPrice;
        public readonly float SpawnWeight;
        public readonly bool IsPublic;
        public readonly int SellValue;
        public readonly float GrowthDuration;
        public readonly float RipenDuration;
        public readonly float WitherDuration;
        public readonly float UpgradeBonus;
        public readonly float BuffMultiplier;

        public ItemValues(JArray seed, JArray buyable, JArray plant, JArray sellable)
        {
            DisplayName = (string)seed[1];
            Tagline = (string)seed[2];
            Description = (string)seed[3];
            BuyPrice = buyable == null ? 0 : (int)(long)buyable[1];
            SpawnWeight = buyable == null ? 0f : (float)(double)buyable[2];
            IsPublic = buyable != null && (bool)buyable[3];
            GrowthDuration = (float)(double)plant[2];
            RipenDuration = (float)(double)plant[3];
            WitherDuration = (float)(double)plant[4];
            UpgradeBonus = (float)(double)plant[5];
            BuffMultiplier = (float)(double)plant[6];
            SellValue = sellable == null ? 0 : (int)(long)sellable[1];
        }
    }

    /// <summary>
    /// The database's item tables, applied to every SeedDefinition: each live definition registers itself, and WorldManager
    /// registers the prefab definitions it stocks from, which never run OnEnable. Until the tables arrive nothing is
    /// loaded, and the world does not stock, plant or grow. See docs/persistence.md.
    /// </summary>
    public static class ItemCatalog
    {
        private const string SEED = "seed";
        private const string PLANT = "plant";
        private const string CROP = "crop";
        private const string ITEM = "item";
        private const string BUYABLE = "buyable";
        private const string SELLABLE = "sellable";
        private const string LOOTABLE = "lootable";
        private const string INSTALLABLE = "installable";
        private static readonly string[] TABLES = { SEED, PLANT, CROP, ITEM, BUYABLE, SELLABLE, LOOTABLE, INSTALLABLE };

        private static readonly Dictionary<string, ItemValues> _seeds = new Dictionary<string, ItemValues>();
        private static readonly HashSet<string> _devMarket = new HashSet<string>();
        private static readonly HashSet<string> _sellable = new HashSet<string>();
        private static readonly HashSet<string> _storable = new HashSet<string>();
        private static readonly HashSet<string> _singletons = new HashSet<string>();
        private static readonly List<(string id, float weight)> _loot = new List<(string, float)>();
        private static readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        private static readonly Dictionary<string, List<(string requiresId, long qty)>> _requirements = new Dictionary<string, List<(string, long)>>();
        private static readonly IReadOnlyList<(string requiresId, long qty)> NONE = new List<(string, long)>();
        private static readonly HashSet<SeedDefinition> _registered = new HashSet<SeedDefinition>();
        private static bool _subscribed;

        /// <summary>The item tables have arrived at least once.</summary>
        public static bool IsLoaded { get; private set; }

        /// <summary>The item tables arrived or changed; every definition has its new values.</summary>
        public static event Action CatalogChanged;

        /// <summary>Whether the dev market offers this id.</summary>
        public static bool IsDevMarket(string id) => _devMarket.Contains(id ?? string.Empty);

        /// <summary>Whether the database will buy this id at a sell point.</summary>
        public static bool IsSellable(string id) => _sellable.Contains(id ?? string.Empty);

        /// <summary>Whether its row lets this id be stored (warehouse, backpack).</summary>
        public static bool IsStorable(string id) => _storable.Contains(id ?? string.Empty);

        /// <summary>Whether this id is a singleton seed: one per instance.</summary>
        public static bool IsSingleton(string id) => _singletons.Contains(id ?? string.Empty);

        /// <summary>Whether this id is an upgrade seed: its plant adds an upgrade bonus to its Plot.</summary>
        public static bool IsUpgrade(string id) => _seeds.TryGetValue(id ?? string.Empty, out ItemValues values) && values.UpgradeBonus > 0f;

        /// <summary>What an island socket may hold instead of a buy point, each with its share of the socket roll, in id order.</summary>
        public static IReadOnlyList<(string id, float weight)> Loot => _loot;

        /// <summary>What an install needs, things first and currencies last, each in id order; empty when it is unknown.</summary>
        public static IReadOnlyList<(string requiresId, long qty)> RequirementsOf(string installId) =>
            _requirements.TryGetValue(installId ?? string.Empty, out List<(string, long)> needs) ? needs : NONE;

        /// <summary>
        /// What to call an id: a seed, crop or item by its row, a plant by its seed's name, anything else (a currency) by its
        /// name with each word capitalised ("currency.gold_coin" is "Gold Coin").
        /// </summary>
        public static string DisplayNameOf(string id) => _names.TryGetValue(id ?? string.Empty, out string name) ? name : Words(id);

        /// <summary>An id's name with each word capitalised.</summary>
        public static string Words(string id)
        {
            string[] words = Interaction.ItemIds.NameOf(id).Split('_');
            for (int i = 0; i < words.Length; i++)
                if (words[i].Length > 0) words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
            return string.Join(" ", words);
        }

        /// <summary>A live definition: gets its values now if the tables are in, and on every change.</summary>
        public static void Register(SeedDefinition definition)
        {
            EnsureSubscribed();
            _registered.Add(definition);
            ApplyTo(definition);
        }

        public static void Unregister(SeedDefinition definition) => _registered.Remove(definition);

        private static void EnsureSubscribed()
        {
            if (_subscribed) return;
            _subscribed = true;
            var queries = new string[TABLES.Length];
            for (int i = 0; i < TABLES.Length; i++) queries[i] = $"SELECT * FROM {TABLES[i]}";
            PersistenceBridge.Subscribe(queries);
            PersistenceBridge.TableChanged += OnTableChanged;
            PersistenceBridge.PersistenceConnected += Rebuild;
            if (PersistenceBridge.IsConnected) Rebuild();
        }

        private static void OnTableChanged(string table)
        {
            if (Array.IndexOf(TABLES, table) >= 0) Rebuild();
        }

        private static void Rebuild()
        {
            if (!PersistenceBridge.IsConnected) return;

            Dictionary<string, JArray> buyables = ById(BUYABLE), plants = ById(PLANT), sellables = ById(SELLABLE);
            _seeds.Clear();
            _devMarket.Clear();
            _sellable.Clear();
            _sellable.UnionWith(sellables.Keys);
            _storable.Clear();
            _singletons.Clear();
            AddFlagged(_storable, SEED, 8);
            AddFlagged(_storable, CROP, 2);
            AddFlagged(_storable, ITEM, 4);
            AddFlagged(_singletons, SEED, 5);
            _loot.Clear();
            foreach (JArray row in PersistenceBridge.Rows(LOOTABLE)) _loot.Add(((string)row[0], (float)(double)row[1]));
            _loot.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            ReadNames();
            ReadRequirements();
            foreach (JArray row in PersistenceBridge.Rows(SEED))
            {
                try
                {
                    string id = (string)row[0];
                    if ((bool)row[9]) _devMarket.Add(id);
                    if (!plants.TryGetValue((string)row[4], out JArray plant))
                    {
                        Logger.Warn($"Rebuild() 'ItemCatalog' — seed '{id}' grows '{row[4]}', which has no plant row");
                        continue;
                    }
                    buyables.TryGetValue(id, out JArray buyable);
                    sellables.TryGetValue((string)plant[1], out JArray sellable);
                    _seeds[id] = new ItemValues(row, buyable, plant, sellable);
                }
                catch (Exception e)
                {
                    Logger.Error($"Rebuild() 'ItemCatalog' — unreadable seed row {row.ToString(Newtonsoft.Json.Formatting.None)}: {e.Message}");
                }
            }
            AddDevMarket(CROP, 3);
            AddDevMarket(ITEM, 5);
            IsLoaded = true;

            _registered.RemoveWhere(definition => definition == null);
            foreach (SeedDefinition definition in _registered) ApplyTo(definition);

            Logger.Info($"Rebuild() 'ItemCatalog' — {_seeds.Count} seeds, {_sellable.Count} sellable, {_loot.Count} loot, {_requirements.Count} installs, {_devMarket.Count} on the dev market");
            CatalogChanged?.Invoke();
        }

        private static void ReadNames()
        {
            _names.Clear();
            foreach (JArray row in PersistenceBridge.Rows(SEED))
            {
                _names[(string)row[0]] = (string)row[1];
                _names[(string)row[4]] = (string)row[1];
            }
            foreach (JArray row in PersistenceBridge.Rows(CROP)) _names[(string)row[0]] = (string)row[1];
            foreach (JArray row in PersistenceBridge.Rows(ITEM)) _names[(string)row[0]] = (string)row[1];
        }

        private static void ReadRequirements()
        {
            _requirements.Clear();
            foreach (JArray row in PersistenceBridge.Rows(INSTALLABLE))
            {
                string installId = (string)row[1];
                if (!_requirements.TryGetValue(installId, out List<(string, long)> needs)) _requirements[installId] = needs = new List<(string, long)>();
                needs.Add(((string)row[2], (long)row[3]));
            }
            foreach (List<(string requiresId, long qty)> needs in _requirements.Values)
                needs.Sort((a, b) => IsCurrency(a.requiresId) != IsCurrency(b.requiresId) ? (IsCurrency(a.requiresId) ? 1 : -1) : string.CompareOrdinal(a.requiresId, b.requiresId));
        }

        /// <summary>Whether an id names a currency ("currency.thatch").</summary>
        public static bool IsCurrency(string id) => Interaction.ItemIds.ScopeOf(id) == "currency";

        private static Dictionary<string, JArray> ById(string table)
        {
            var rows = new Dictionary<string, JArray>();
            foreach (JArray row in PersistenceBridge.Rows(table)) rows[(string)row[0]] = row;
            return rows;
        }

        private static void AddDevMarket(string table, int column) => AddFlagged(_devMarket, table, column);

        private static void AddFlagged(HashSet<string> into, string table, int column)
        {
            foreach (JArray row in PersistenceBridge.Rows(table))
                if ((bool)row[column]) into.Add((string)row[0]);
        }

        private static void ApplyTo(SeedDefinition definition)
        {
            if (definition == null || !IsLoaded) return;
            if (_seeds.TryGetValue(definition.ItemId, out ItemValues values)) definition.Apply(values);
            else Logger.Warn($"ApplyTo() 'ItemCatalog' — no seed row for '{definition.ItemId}'; it stays unloaded");
        }
    }
}
