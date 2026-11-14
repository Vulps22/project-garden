using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;

namespace Vulps.GrowAGarden.Persistence
{
    /// <summary>One crop's row in the database's crop table, in the module's column order. See docs/persistence.md.</summary>
    public readonly struct CropValues
    {
        public readonly string DisplayName;
        public readonly string Tagline;
        public readonly string Description;
        public readonly int BuyPrice;
        public readonly int SellValue;
        public readonly float SpawnWeight;
        public readonly float GrowthDuration;
        public readonly float RipenDuration;
        public readonly float WitherDuration;
        public readonly float UpgradeBonus;
        public readonly float BuffMultiplier;
        public readonly bool IsPublic;

        public CropValues(JArray row)
        {
            DisplayName = (string)row[1];
            Tagline = (string)row[2];
            Description = (string)row[3];
            BuyPrice = (int)(long)row[4];
            SellValue = (int)(long)row[5];
            SpawnWeight = (float)(double)row[6];
            GrowthDuration = (float)(double)row[7];
            RipenDuration = (float)(double)row[8];
            WitherDuration = (float)(double)row[9];
            UpgradeBonus = (float)(double)row[10];
            BuffMultiplier = (float)(double)row[11];
            IsPublic = (bool)row[12];
        }
    }

    /// <summary>
    /// The crop table, applied to every SeedDefinition: each live definition registers itself, and WorldManager
    /// registers the prefab definitions it stocks from, which never run OnEnable. Until the table arrives nothing is loaded, and the
    /// world does not stock, plant, sell or grow. See docs/persistence.md.
    /// </summary>
    public static class CropCatalog
    {
        private const string TABLE = "crop";

        private static readonly Dictionary<string, CropValues> _crops = new Dictionary<string, CropValues>();
        private static readonly HashSet<SeedDefinition> _registered = new HashSet<SeedDefinition>();
        private static bool _subscribed;

        /// <summary>The crop table has arrived at least once.</summary>
        public static bool IsLoaded { get; private set; }

        /// <summary>The crop table arrived or changed; every definition has its new values.</summary>
        public static event Action CropsChanged;

        /// <summary>A crop's values by its seed id.</summary>
        public static bool TryGet(string seedId, out CropValues values) => _crops.TryGetValue(seedId ?? string.Empty, out values);

        /// <summary>A live definition: gets its values now if the table is in, and on every change.</summary>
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
            PersistenceBridge.Subscribe($"SELECT * FROM {TABLE}");
            PersistenceBridge.TableChanged += OnTableChanged;
            if (PersistenceBridge.IsConnected) OnTableChanged(TABLE);
        }

        private static void OnTableChanged(string table)
        {
            if (table != TABLE) return;

            _crops.Clear();
            foreach (JArray row in PersistenceBridge.Rows(TABLE))
            {
                try
                {
                    _crops[(string)row[0]] = new CropValues(row);
                }
                catch (Exception e)
                {
                    Logger.Error($"OnTableChanged() 'CropCatalog' — unreadable crop row {row.ToString(Newtonsoft.Json.Formatting.None)}: {e.Message}");
                }
            }
            IsLoaded = true;

            _registered.RemoveWhere(definition => definition == null);
            foreach (SeedDefinition definition in _registered) ApplyTo(definition);

            Logger.Info($"OnTableChanged() 'CropCatalog' — {_crops.Count} crops");
            CropsChanged?.Invoke();
        }

        private static void ApplyTo(SeedDefinition definition)
        {
            if (definition == null || !IsLoaded) return;
            if (_crops.TryGetValue(definition.seedId ?? string.Empty, out CropValues values)) definition.Apply(values);
            else Logger.Warn($"ApplyTo() 'CropCatalog' — no crop row for '{definition.seedId}'; it stays unloaded");
        }
    }
}
