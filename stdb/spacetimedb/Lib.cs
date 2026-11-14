using SpacetimeDB;

/// <summary>
/// Grow a Garden's database. Filled in one migration step at a time: docs/persistence.md.
/// </summary>
public static partial class Module
{
    private const string STARTING_BALANCE = "starting_balance";
    private const long LOG_KEEP_MICROS = 30L * 24 * 60 * 60 * 1_000_000;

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
        [Default("")]
        [SpacetimeDB.Index.BTree]
        public string Room;
    }

    /// <summary>Every change to a player's Thatch: who, how much, why, which crop, which room. Kept 30 days.</summary>
    [Table(Accessor = "ThatchLog")]
    public partial struct ThatchLog
    {
        [PrimaryKey]
        [AutoInc]
        public ulong Id;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public long Amount;
        public string Reason;
        public string SeedId;
        public string Room;
        public long BalanceAfter;
        [SpacetimeDB.Index.BTree]
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>Runs TrimThatchLog once a day.</summary>
    [Table(Accessor = "ThatchLogTrim", Scheduled = "TrimThatchLog", ScheduledAt = "ScheduledAt")]
    public partial struct ThatchLogTrim
    {
        [PrimaryKey]
        [AutoInc]
        public ulong ScheduledId;
        public ScheduleAt ScheduledAt;
    }

    /// <summary>What the scoreboard shows of a player in the caller's room.</summary>
    [SpacetimeDB.Type]
    public partial struct RoomPlayer
    {
        public string SomniumId;
        public string Name;
        public long Thatch;
    }

    [Reducer(ReducerKind.Init)]
    public static void Init(ReducerContext ctx)
    {
        Log.Info("Grow a Garden database initialised");
    }

    /// <summary>Binds the caller's identity to a Somnium id, making the player on first sight.</summary>
    [Reducer]
    public static void Join(ReducerContext ctx, string somniumId, string name, string room)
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
            if (login.SomniumId == somniumId && login.Room == room) return;
            if (login.SomniumId != somniumId) Log.Info($"{ctx.Sender}: rebound from {login.SomniumId} to {somniumId}");
            login.SomniumId = somniumId;
            login.Room = room;
            login.UpdatedAt = ctx.Timestamp;
            ctx.Db.Login.Identity.Update(login);
            return;
        }
        ctx.Db.Login.Insert(new Login { Identity = ctx.Sender, SomniumId = somniumId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp, Room = room });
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

    /// <summary>A connection that closes leaves its room, so it drops off that room's scoreboard.</summary>
    [Reducer(ReducerKind.ClientDisconnected)]
    public static void ClientDisconnected(ReducerContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return;
        login.Room = "";
        login.UpdatedAt = ctx.Timestamp;
        ctx.Db.Login.Identity.Update(login);
    }

    /// <summary>The caller pays for a seed at the crop table's price.</summary>
    [Reducer]
    public static void Buy(ReducerContext ctx, string seedId, string room)
    {
        Player player = CallerOf(ctx);
        Crop crop = ctx.Db.Crop.SeedId.Find(seedId) ?? throw new Exception($"no crop '{seedId}'");
        if (!crop.IsPublic) throw new Exception($"'{seedId}' is not for sale");
        if (player.Thatch < crop.BuyPrice) throw new Exception("cannot afford");
        Change(ctx, player, -crop.BuyPrice, "buy", seedId, room);
    }

    /// <summary>
    /// The caller is paid for a crop. The value comes from the world, which knows the Plot's upgrades and buffs; it must
    /// lie between the crop's sell value and what the strongest buff and every upgrade together could make of it.
    /// </summary>
    [Reducer]
    public static void Sell(ReducerContext ctx, string seedId, long value, string room)
    {
        Player player = CallerOf(ctx);
        Crop crop = ctx.Db.Crop.SeedId.Find(seedId) ?? throw new Exception($"no crop '{seedId}'");
        double strongestBuff = 1, allUpgrades = 0;
        foreach (Crop other in ctx.Db.Crop.Iter())
        {
            strongestBuff = Math.Max(strongestBuff, other.BuffMultiplier);
            allUpgrades += other.UpgradeBonus;
        }
        long cap = (long)Math.Ceiling(crop.SellValue * strongestBuff * (1 + allUpgrades));
        if (value < crop.SellValue || value > cap) throw new Exception($"value {value} outside {crop.SellValue}-{cap}");
        Change(ctx, player, value, "sell", seedId, room);
    }

    /// <summary>Drops audit rows older than 30 days.</summary>
    [Reducer]
    public static void TrimThatchLog(ReducerContext ctx, ThatchLogTrim timer)
    {
        if (!ctx.SenderAuth.IsInternal) throw new Exception("the scheduler's alone");
        Timestamp cutoff = new Timestamp(ctx.Timestamp.MicrosecondsSinceUnixEpoch - LOG_KEEP_MICROS);
        List<ulong> old = ctx.Db.ThatchLog.CreatedAt.Filter((new Timestamp(0), cutoff)).Select(row => row.Id).ToList();
        foreach (ulong id in old) ctx.Db.ThatchLog.Id.Delete(id);
        if (old.Count > 0) Log.Info($"audit trim: {old.Count} rows older than 30 days");
    }

    /// <summary>Name and Thatch of everyone connected in the caller's room, for the scoreboard.</summary>
    [View(Accessor = "RoomPlayers", Public = true)]
    public static List<RoomPlayer> RoomPlayers(ViewContext ctx)
    {
        List<RoomPlayer> players = new List<RoomPlayer>();
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } me || me.Room.Length == 0) return players;
        HashSet<string> seen = new HashSet<string>();
        foreach (Login login in ctx.Db.Login.Room.Filter(me.Room))
        {
            if (!seen.Add(login.SomniumId) || ctx.Db.Player.SomniumId.Find(login.SomniumId) is not { } player) continue;
            players.Add(new RoomPlayer { SomniumId = player.SomniumId, Name = player.Name, Thatch = player.Thatch });
        }
        return players;
    }

    private static void Change(ReducerContext ctx, Player player, long amount, string reason, string seedId, string room)
    {
        player.Thatch += amount;
        player.UpdatedAt = ctx.Timestamp;
        ctx.Db.Player.SomniumId.Update(player);
        ctx.Db.ThatchLog.Insert(new ThatchLog
        {
            Id = 0,
            SomniumId = player.SomniumId,
            Amount = amount,
            Reason = reason,
            SeedId = seedId,
            Room = room,
            BalanceAfter = player.Thatch,
            CreatedAt = ctx.Timestamp,
            UpdatedAt = ctx.Timestamp,
        });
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
