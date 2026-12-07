using SpacetimeDB;

/// <summary>
/// The item tables (docs/items.md → The tables, docs/persistence.md → The item tables): a table per scope, every
/// ItemEntity id a row in the one its scope names, and a table per trait that carries data of its own.
/// </summary>
public static partial class Module
{
    /// <summary>A seed: its text, the plant it grows, and whether only one may be out at a time.</summary>
    [Table(Accessor = "Seed", Public = true)]
    public partial struct SeedRow
    {
        [PrimaryKey]
        public string Id;
        public string DisplayName;
        public string Tagline;
        public string Description;
        public string PlantId;
        public bool Singleton;
        public bool Available;
        public string SentTo;
        public bool Storable;
        public bool DevMarket;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>What a seed grows: its clocks, what it does to its Plot, and the crop it bears (empty when it bears none).</summary>
    [Table(Accessor = "Plant", Public = true)]
    public partial struct PlantRow
    {
        [PrimaryKey]
        public string Id;
        public string CropId;
        public double GrowthDuration;
        public double RipenDuration;
        public double WitherDuration;
        public double UpgradeBonus;
        public double BuffMultiplier;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>Produce after harvest.</summary>
    [Table(Accessor = "Crop", Public = true)]
    public partial struct CropRow
    {
        [PrimaryKey]
        public string Id;
        public string DisplayName;
        public bool Storable;
        public bool DevMarket;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>Anything else that can be dropped: scrolls, the splif, the SPS receiver, and items found on islands.</summary>
    [Table(Accessor = "Item", Public = true)]
    public partial struct ItemRow
    {
        [PrimaryKey]
        public string Id;
        public string DisplayName;
        public string Key;
        public bool Stacks;
        public bool Storable;
        public bool DevMarket;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>Something a buy point may stock: its price and its share of the buy point roll.</summary>
    [Table(Accessor = "Buyable", Public = true)]
    public partial struct Buyable
    {
        [PrimaryKey]
        public string Id;
        public long Price;
        public double SpawnWeight;
        public bool IsPublic;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>Something a sell point takes, and its price: a crop's base, which its buffs and upgrades raise.</summary>
    [Table(Accessor = "Sellable", Public = true)]
    public partial struct Sellable
    {
        [PrimaryKey]
        public string Id;
        public long Price;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>Something an island's buy point socket may hold instead of a buy point, and its share of the socket roll.</summary>
    [Table(Accessor = "Lootable", Public = true)]
    public partial struct Lootable
    {
        [PrimaryKey]
        public string Id;
        public double SpawnWeight;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>
    /// The caller sells an item. Only a sellable id sells. A crop's value comes from the world, which knows its buffs and
    /// upgrades, and must lie between its price and what every buff and upgrade together could make of it; anything else
    /// fetches its price. A dev item pays practice Thatch.
    /// </summary>
    [Reducer]
    public static void SellItem(ReducerContext ctx, string itemId, uint netId, long value, string room)
    {
        Player player = CallerOf(ctx);
        string instance = CallerInstance(ctx);
        Sellable sale = ctx.Db.Sellable.Id.Find(itemId) ?? throw new Exception("not sellable");
        bool crop = ScopeOf(itemId) == "crop";
        long paid = sale.Price;
        if (crop)
        {
            long cap = SellCap(ctx, sale.Price);
            if (value < sale.Price || value > cap) throw new Exception($"value {value} outside {sale.Price}-{cap}");
            paid = value;
        }
        if (IsDevItem(ctx, instance, netId))
        {
            AddPractice(ctx, instance, player.SomniumId, paid);
            return;
        }
        Change(ctx, player, paid, "sell", itemId, room);
        if (crop && PlantBearing(ctx, itemId) is { } plant)
            Almanac(ctx, player.SomniumId, plant.Id, entry => { entry.Sold += 1; entry.BestSale = Math.Max(entry.BestSale, paid); return entry; });
    }

    /// <summary>The most a crop priced so can sell for: under every buff and every upgrade at once.</summary>
    private static long SellCap(ReducerContext ctx, long price)
    {
        double allBuffs = 1, allUpgrades = 0;
        foreach (PlantRow plant in ctx.Db.Plant.Iter())
        {
            allBuffs += Math.Max(0, plant.BuffMultiplier - 1);   // buffs of different kinds add up (economy → Crop scale)
            allUpgrades += plant.UpgradeBonus;
        }
        return (long)Math.Ceiling(price * allBuffs * (1 + allUpgrades));
    }

    /// <summary>The scope of an id ("seed" of "seed.tomato"), or empty.</summary>
    private static string ScopeOf(string id)
    {
        int dot = id.IndexOf('.');
        return dot < 0 ? "" : id.Substring(0, dot);
    }

    /// <summary>The plant a seed grows, or null.</summary>
    private static PlantRow? PlantOf(ReducerContext ctx, string seedId) =>
        ctx.Db.Seed.Id.Find(seedId) is { } seed ? ctx.Db.Plant.Id.Find(seed.PlantId) : null;

    /// <summary>The plant that bears a crop, or null.</summary>
    private static PlantRow? PlantBearing(ReducerContext ctx, string cropId)
    {
        foreach (PlantRow plant in ctx.Db.Plant.Iter()) if (plant.CropId == cropId) return plant;
        return null;
    }

    /// <summary>Whether an id has a row in its scope's table and that row may go in a warehouse.</summary>
    private static bool IsStorable(ReducerContext ctx, string id) => ScopeOf(id) switch
    {
        "seed" => ctx.Db.Seed.Id.Find(id) is { Storable: true },
        "crop" => ctx.Db.Crop.Id.Find(id) is { Storable: true },
        "item" => ctx.Db.Item.Id.Find(id) is { Storable: true },
        _ => false,
    };

    /// <summary>One use, admin only: adds a seed with its plant, the crop it bears if any, and their prices (docs/items.md → The tables).</summary>
    [Reducer]
    public static void CatalogSeed(ReducerContext ctx, string name, string displayName, string tagline, string description,
        long buyPrice, bool bears, long sellValue, double spawnWeight, bool isPublic, bool singleton,
        double growth, double ripen, double wither, double upgradeBonus, double buffMultiplier)
    {
        Admin(ctx);
        string seedId = "seed." + name, plantId = "plant." + name, cropId = bears ? "crop." + name : "";
        if (ctx.Db.Seed.Id.Find(seedId) is not null) throw new Exception($"{seedId} exists");
        ctx.Db.Seed.Insert(new SeedRow { Id = seedId, DisplayName = displayName, Tagline = tagline, Description = description, PlantId = plantId, Singleton = singleton, Available = true, SentTo = "", Storable = true, DevMarket = true, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        ctx.Db.Plant.Insert(new PlantRow { Id = plantId, CropId = cropId, GrowthDuration = growth, RipenDuration = ripen, WitherDuration = wither, UpgradeBonus = upgradeBonus, BuffMultiplier = buffMultiplier, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        ctx.Db.Buyable.Insert(new Buyable { Id = seedId, Price = buyPrice, SpawnWeight = spawnWeight, IsPublic = isPublic, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        if (cropId.Length == 0) return;
        ctx.Db.Crop.Insert(new CropRow { Id = cropId, DisplayName = displayName, Storable = true, DevMarket = true, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        if (sellValue > 0) ctx.Db.Sellable.Insert(new Sellable { Id = cropId, Price = sellValue, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    /// <summary>One use, admin only: adds an item; a price above 0 makes it sellable.</summary>
    [Reducer]
    public static void CatalogItem(ReducerContext ctx, string name, string displayName, string key, bool stacks, bool storable, bool devMarket, long sellPrice)
    {
        Admin(ctx);
        string id = "item." + name;
        if (ctx.Db.Item.Id.Find(id) is not null) throw new Exception($"{id} exists");
        ctx.Db.Item.Insert(new ItemRow { Id = id, DisplayName = displayName, Key = key, Stacks = stacks, Storable = storable, DevMarket = devMarket, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        if (sellPrice > 0) ctx.Db.Sellable.Insert(new Sellable { Id = id, Price = sellPrice, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }
}
