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

    private static long ConfigLong(ReducerContext ctx, string key, long fallback)
    {
        if (ctx.Db.Config.Key.Find(key) is { } row && long.TryParse(row.Value, out long value)) return value;
        Log.Warn($"config '{key}' missing or not a number; using {fallback}");
        return fallback;
    }
}
