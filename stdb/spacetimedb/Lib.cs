using SpacetimeDB;

/// <summary>
/// Grow a Garden's database. Filled in one migration step at a time: docs/persistence.md.
/// </summary>
public static partial class Module
{
    private const string STARTING_BALANCE = "starting_balance";

    /// <summary>World settings, one row per setting; code casts each value to the type it expects.</summary>
    [Table(Accessor = "Config", Public = true)]
    public partial struct Config
    {
        [PrimaryKey]
        public string Key;
        public string Value;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>A crop's numbers and text. Its behaviour, models and the counts they are built around stay in the world.</summary>
    [Table(Accessor = "Crop", Public = true)]
    public partial struct Crop
    {
        [PrimaryKey]
        public string SeedId;
        public string DisplayName;
        public string Tagline;
        public string Description;
        public long BuyPrice;
        public long SellValue;
        public double SpawnWeight;
        public double GrowthDuration;
        public double RipenDuration;
        public double WitherDuration;
        public double UpgradeBonus;
        public double BuffMultiplier;
        public bool IsPublic;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>A player, keyed by the one thing about them that never changes.</summary>
    [Table(Accessor = "Player")]
    public partial struct Player
    {
        [PrimaryKey]
        public string SomniumId;
        public string Name;
        public long Thatch;
        public uint WarehouseSlots;
        public bool WarehouseUnlocked;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>Which player a database identity is. One per identity; a player may have several (several PCs).</summary>
    [Table(Accessor = "Login")]
    public partial struct Login
    {
        [PrimaryKey]
        public Identity Identity;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    [Reducer(ReducerKind.Init)]
    public static void Init(ReducerContext ctx)
    {
        SeedConfig(ctx, STARTING_BALANCE, "10");
        SeedCrops(ctx);
        Log.Info("Grow a Garden database initialised");
    }

    /// <summary>Binds the caller's identity to a Somnium id, making the player on first sight.</summary>
    [Reducer]
    public static void Join(ReducerContext ctx, string somniumId, string name)
    {
        if (string.IsNullOrWhiteSpace(somniumId)) throw new Exception("no Somnium id");

        if (ctx.Db.Player.SomniumId.Find(somniumId) is { } player)
        {
            if (player.Name != name)
            {
                player.Name = name;
                player.UpdatedAt = ctx.Timestamp;
                ctx.Db.Player.SomniumId.Update(player);
            }
        }
        else
        {
            long balance = ConfigLong(ctx, STARTING_BALANCE, 10);
            ctx.Db.Player.Insert(new Player
            {
                SomniumId = somniumId,
                Name = name,
                Thatch = balance,
                WarehouseSlots = 0,
                WarehouseUnlocked = false,
                CreatedAt = ctx.Timestamp,
                UpdatedAt = ctx.Timestamp,
            });
            Log.Info($"{name} ({somniumId}): new player, {balance} Thatch");
        }

        if (ctx.Db.Login.Identity.Find(ctx.Sender) is { } login)
        {
            if (login.SomniumId == somniumId) return;
            Log.Info($"{ctx.Sender}: rebound from {login.SomniumId} to {somniumId}");
            login.SomniumId = somniumId;
            login.UpdatedAt = ctx.Timestamp;
            ctx.Db.Login.Identity.Update(login);
            return;
        }
        ctx.Db.Login.Insert(new Login { Identity = ctx.Sender, SomniumId = somniumId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{name} ({somniumId}): bound to {ctx.Sender}");
    }

    /// <summary>The caller's own player row, and nobody else's.</summary>
    [View(Accessor = "MyPlayer", Public = true)]
    public static List<Player> MyPlayer(ViewContext ctx)
    {
        List<Player> mine = new List<Player>();
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is { } login && ctx.Db.Player.SomniumId.Find(login.SomniumId) is { } player)
            mine.Add(player);
        return mine;
    }

    /// <summary>The player the caller is bound to; refuses an identity that has not joined.</summary>
    private static Player CallerOf(ReducerContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login) throw new Exception("not joined");
        return ctx.Db.Player.SomniumId.Find(login.SomniumId) ?? throw new Exception($"no player {login.SomniumId}");
    }

    /// <summary>The crops as they were in the world's code when they moved here (2026-11-14).</summary>
    private static void SeedCrops(ReducerContext ctx)
    {
        SeedCrop(ctx, "carrot", "Carrot", "quick to grow, quick to sell",
            "The staple. Ready in seconds and always wanted at the sell point: plant a row and keep the Thatch coming.",
            10, 15, 1, 10, 1, 0);
        SeedCrop(ctx, "corn", "Corn", "three cobs a stalk",
            "A tall stalk bearing three cobs at once. Each cob sells on its own.",
            30, 55, 0.2, 20, 15, 20);
        SeedCrop(ctx, "eggplant", "Eggplant", "did someone say SPS? ;)",
            "Fruits three times on three branches: nine to sell from one seed. Some say it has other uses.",
            90, 50, 0.08, 40, 25, 20);
        SeedCrop(ctx, "moonflower", "Moonflower", "brings the night",
            "Grown, it beams into the sky and closes a black dome over the Garden, a light show to the screen's music. Grow two and the beams meet overhead.",
            600, 0, 0.008, 60, 0, 0, upgradeBonus: 0.30);
        SeedCrop(ctx, "popcorn", "Popcorn", "grows a cinema screen",
            "Not for eating. Grown, it sends its popcorn flying to build the Garden's cinema screen.",
            400, 0, 0.045, 60, 0, 0, upgradeBonus: 0.05);
        SeedCrop(ctx, "pumpkin", "Pumpkin", "big, slow and worth it",
            "A long wait for one big fruit, and the best price a single crop fetches.",
            60, 75, 0.25, 60, 60, 30);
        SeedCrop(ctx, "spotlight_tulip", "Spotlight Tulip", "a stage light for the Garden",
            "A stage light on a stem. It rises over the Garden and sweeps it in time with the music.",
            250, 0, 0.04, 40, 0, 0, upgradeBonus: 0.07);
        SeedCrop(ctx, "tomato", "Tomato", "fruits three times",
            "A cheap plant that fruits three times before it withers, so one seed keeps paying.",
            20, 22, 0.5, 20, 15, 20);
        SeedCrop(ctx, "turnip", "Turnip", "a little slower, a little richer",
            "The carrot's patient cousin: a few seconds longer in the ground, a few more Thatch when you sell it.",
            18, 26, 0.6, 15, 1, 0);
        SeedCrop(ctx, "weed", "Weed", "sell the bloom, or eat it raw",
            "Thanks DamDamDaaam for the models! You can sell it for a spliff OR eat it!",
            200, 140, 0.02, 90, 60, 30);
        SeedCrop(ctx, "yggdrasil", "Yggdrasil", "the world tree",
            "Grows a sapling that raises the world tree behind your Plot. For thirty minutes everything your Plot grows grows huge, and worth as much more. Then it falls.",
            2000, 0, 0.0008, 180, 0, 34, buffMultiplier: 20);
    }

    private static void SeedCrop(ReducerContext ctx, string seedId, string name, string tagline, string description,
        long buyPrice, long sellValue, double spawnWeight, double growth, double ripen, double wither,
        double upgradeBonus = 0, double buffMultiplier = 1)
    {
        if (ctx.Db.Crop.SeedId.Find(seedId) is not null) return;
        ctx.Db.Crop.Insert(new Crop
        {
            SeedId = seedId,
            DisplayName = name,
            Tagline = tagline,
            Description = description,
            BuyPrice = buyPrice,
            SellValue = sellValue,
            SpawnWeight = spawnWeight,
            GrowthDuration = growth,
            RipenDuration = ripen,
            WitherDuration = wither,
            UpgradeBonus = upgradeBonus,
            BuffMultiplier = buffMultiplier,
            IsPublic = true,
            CreatedAt = ctx.Timestamp,
            UpdatedAt = ctx.Timestamp,
        });
    }

    private static void SeedConfig(ReducerContext ctx, string key, string value)
    {
        if (ctx.Db.Config.Key.Find(key) is null)
            ctx.Db.Config.Insert(new Config { Key = key, Value = value, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    private static long ConfigLong(ReducerContext ctx, string key, long fallback)
    {
        if (ctx.Db.Config.Key.Find(key) is { } row && long.TryParse(row.Value, out long value)) return value;
        Log.Warn($"config '{key}' missing or not a number; using {fallback}");
        return fallback;
    }
}
