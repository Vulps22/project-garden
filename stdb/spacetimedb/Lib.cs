using SpacetimeDB;

/// <summary>
/// Grow a Garden's database. Filled in one migration step at a time: docs/persistence.md.
/// </summary>
public static partial class Module
{
    private const string STARTING_BALANCE = "starting_balance";
    private const string RESTOCK_SECONDS = "restock_seconds";
    private const string PLOT_GRACE_SECONDS = "plot_grace_seconds";
    private const int MAX_TEAMMATES = 4;
    private const string WAREHOUSE_KEY = "warehouse";
    private const long ISLAND_PURGE_MICROS = 48L * 60 * 60 * 1_000_000;
    private const uint WAREHOUSE_WIDTH = 11;
    private const uint BOXES_PER_BAY = 8;
    private const string VULPS = "effa171e-b6a2-43c2-8b71-ee1a312e706d";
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
        [Default(false)]
        public bool Singleton;
        [Default(true)]
        public bool Available;
        [Default("")]
        public string SentTo;
    }

    /// <summary>A player, keyed by the one thing about them that never changes.</summary>
    [Table(Accessor = "Player")]
    public partial struct Player
    {
        [PrimaryKey]
        public string SomniumId;
        public string Name;
        public long Thatch;
        public uint Bays;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
        [Default(true)]
        public bool CanCreate;
    }

    /// <summary>Something a player has unlocked for good ("warehouse"): having the row is having the key.</summary>
    [Table(Accessor = "Keys")]
    public partial struct Keys
    {
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public string Key;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>One item on one shelf box of a player's warehouse: the box by its socket number (bay × 8 + box), the item by its stable id ("seed.carrot").</summary>
    [Table(Accessor = "Warehouse")]
    public partial struct Warehouse
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public uint Socket;
        public string ItemId;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>
    /// One island type the field may place, built from its definition (JSON: pieces by id with position, rotation and scale,
    /// and buy point sockets by position and rotation). Never edited. A seed uses only islands created before its
    /// midnight and not deleted before it; a deleted row goes 48 hours after its delete (docs/persistence.md → Islands).
    /// </summary>
    [Table(Accessor = "Island", Public = true)]
    public partial struct Island
    {
        [PrimaryKey]
        [AutoInc]
        public ulong IslandId;
        public string Name;
        public string Category;
        public string Definition;
        public long DeletedAtMs;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
        [Default(false)]
        public bool Reported;
        [Default("")]
        public string Uploader;
        [Default(0L)]
        public long PublishedAtMs;   // 0 while a draft; when set, sessions created after it may place the island
    }

    /// <summary>Removes a deleted island's row once every instance that could still be using it has outlived it.</summary>
    [Table(Accessor = "IslandPurge", Scheduled = "PurgeIsland", ScheduledAt = "ScheduledAt")]
    public partial struct IslandPurge
    {
        [PrimaryKey]
        [AutoInc]
        public ulong ScheduledId;
        public ulong IslandId;
        public ScheduleAt ScheduledAt;
    }

    /// <summary>
    /// One player's record of one crop in the Almanac (docs/almanac.md). Only buying the crop's seed at a buy point creates
    /// it, so having the row is having collected the crop; planting, harvesting and selling only count on a row there is.
    /// </summary>
    [Table(Accessor = "AlmanacEntry")]
    public partial struct AlmanacEntry
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public string SeedId;
        public uint Planted;
        public uint Harvested;
        public uint Sold;
        public long BestSale;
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

    /// <summary>One world instance: its stock cycle and when the next restock is. Made when its first buy point registers, gone with its last connection.</summary>
    [Table(Accessor = "Instance")]
    public partial struct Instance
    {
        [PrimaryKey]
        public string InstanceId;
        public ulong Cycle;
        public long NextRestockMs;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>One buy point in one instance: the crop it stocks, whether it has sold this cycle, and the seed the master spawned for it.</summary>
    [Table(Accessor = "BuyPoint")]
    public partial struct BuyPoint
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public string BuyPointId;
        public string SeedId;
        public bool Sold;
        public bool Pinned;
        public double Rarity;
        public uint SeedNetId;
        public double X;
        public double Y;
        public double Z;
        public double QX;
        public double QY;
        public double QZ;
        public double QW;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>A claimed Plot in one instance and who owns it; no row while it is free. Keyed by instance and plot: the Gardens are the same in every instance.</summary>
    [Table(Accessor = "Plot")]
    public partial struct Plot
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public string PlotId;
        public string OwnerSomniumId;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>One player who may plant and harvest on a Plot in one instance: its owner, and each teammate.</summary>
    [Table(Accessor = "PlotAccess")]
    public partial struct PlotAccess
    {
        [PrimaryKey]
        [AutoInc]
        public ulong Id;
        [SpacetimeDB.Index.BTree]
        public string PlotKey;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public string PlotId;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>What stands in one slot of a claimed Plot in one instance, with the crop's durations as they were at planting.</summary>
    [Table(Accessor = "PlantSlot")]
    public partial struct PlantSlot
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public string PlotId;
        public uint SlotIndex;
        public string SeedId;
        public uint SeedNetId;
        public string PlanterSomniumId;
        public long PlantedAt;
        public double GrowthSeconds;
        public double RipenSeconds;
        public double WitherSeconds;
        [SpacetimeDB.Index.BTree]
        public string PlotKey;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
        [Default(false)]
        public bool Dev;   // grown from a dev seed: what it bears pays practice Thatch, and it is never saved to a warehouse
    }

    /// <summary>Frees a departed player's Plots and access in one instance after the grace, unless they come back first.</summary>
    [Table(Accessor = "PlotRelease", Scheduled = "ReleasePlayer", ScheduledAt = "ScheduledAt")]
    public partial struct PlotRelease
    {
        [PrimaryKey]
        [AutoInc]
        public ulong ScheduledId;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public string InstanceId;
        public ScheduleAt ScheduledAt;
    }

    /// <summary>Restocks one instance on its own interval.</summary>
    [Table(Accessor = "RestockTimer", Scheduled = "Restock", ScheduledAt = "ScheduledAt")]
    public partial struct RestockTimer
    {
        [PrimaryKey]
        [AutoInc]
        public ulong ScheduledId;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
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

    /// <summary>Whether the caller may create islands in Garden Creator.</summary>
    [SpacetimeDB.Type]
    public partial struct CreatorStatus
    {
        public bool CanCreate;
    }

    /// <summary>What Vulps's key page shows of a player in his room.</summary>
    [SpacetimeDB.Type]
    public partial struct DevPlayer
    {
        public string SomniumId;
        public string Name;
        public uint Bays;
        public List<string> Keys;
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
                Bays = 0,
                CanCreate = true,
                CreatedAt = ctx.Timestamp,
                UpdatedAt = ctx.Timestamp,
            });
            Log.Info($"{name} ({somniumId}): new player, {balance} Thatch");
        }

        if (InstanceOf(room).Length > 0) EnsureInstance(ctx, InstanceOf(room));   // its created_at decides which islands it places

        if (ctx.Db.Login.Identity.Find(ctx.Sender) is { } login)
        {
            if (login.SomniumId == somniumId && login.Room == room) return;
            if (login.SomniumId != somniumId) Log.Info($"{ctx.Sender}: rebound from {login.SomniumId} to {somniumId}");
            login.SomniumId = somniumId;
            login.Room = room;
            login.UpdatedAt = ctx.Timestamp;
            ctx.Db.Login.Identity.Update(login);
            CancelRelease(ctx, somniumId, InstanceOf(room));
            return;
        }
        ctx.Db.Login.Insert(new Login { Identity = ctx.Sender, SomniumId = somniumId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp, Room = room });
        CancelRelease(ctx, somniumId, InstanceOf(room));
        Log.Info($"{name} ({somniumId}): bound to {ctx.Sender}");
    }

    /// <summary>Vulps gives a player a key.</summary>
    [Reducer]
    public static void GrantKey(ReducerContext ctx, string somniumId, string key)
    {
        Player vulps = Vulps(ctx);
        if (ctx.Db.Player.SomniumId.Find(somniumId) is null) throw new Exception($"no player {somniumId}");
        if (string.IsNullOrWhiteSpace(key)) throw new Exception("no key");
        if (ctx.Db.Keys.SomniumId.Filter(somniumId).Any(row => row.Key == key)) return;
        ctx.Db.Keys.Insert(new Keys { SomniumId = somniumId, Key = key, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{vulps.Name}: gave {somniumId} the {key} key");
    }

    /// <summary>Vulps takes a key away.</summary>
    [Reducer]
    public static void RevokeKey(ReducerContext ctx, string somniumId, string key)
    {
        Player vulps = Vulps(ctx);
        foreach (Keys row in ctx.Db.Keys.SomniumId.Filter(somniumId).Where(row => row.Key == key).ToList())
            ctx.Db.Keys.Delete(row);
        Log.Info($"{vulps.Name}: took the {key} key from {somniumId}");
    }

    /// <summary>Vulps sets how many warehouse bays a player has.</summary>
    [Reducer]
    public static void SetBays(ReducerContext ctx, string somniumId, uint bays)
    {
        Vulps(ctx);
        if (ctx.Db.Player.SomniumId.Find(somniumId) is not { } player) throw new Exception($"no player {somniumId}");
        player.Bays = bays;
        player.UpdatedAt = ctx.Timestamp;
        ctx.Db.Player.SomniumId.Update(player);
    }

    /// <summary>For Vulps only, everyone else gets nothing: each player in his room with their bays and keys.</summary>
    [View(Accessor = "DevRoomPlayers", Public = true)]
    public static List<DevPlayer> DevRoomPlayers(ViewContext ctx)
    {
        List<DevPlayer> players = new List<DevPlayer>();
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } me || me.SomniumId != VULPS || me.Room.Length == 0) return players;
        HashSet<string> seen = new HashSet<string>();
        foreach (Login login in ctx.Db.Login.Room.Filter(me.Room))
        {
            if (!seen.Add(login.SomniumId) || ctx.Db.Player.SomniumId.Find(login.SomniumId) is not { } player) continue;
            players.Add(new DevPlayer
            {
                SomniumId = player.SomniumId,
                Name = player.Name,
                Bays = player.Bays,
                Keys = ctx.Db.Keys.SomniumId.Filter(player.SomniumId).Select(row => row.Key).ToList(),
            });
        }
        return players;
    }

    /// <summary>The caller puts an item on a free shelf box of their own warehouse.</summary>
    [Reducer]
    public static void Store(ReducerContext ctx, uint socket, string itemId)
    {
        Player player = CallerOf(ctx);
        if (!ctx.Db.Keys.SomniumId.Filter(player.SomniumId).Any(row => row.Key == WAREHOUSE_KEY)) throw new Exception("no warehouse");
        if (!IsShelfSocket(player.Bays, socket)) throw new Exception("not a shelf");
        if (string.IsNullOrWhiteSpace(itemId)) throw new Exception("no item");
        string key = ShelfKey(player.SomniumId, socket);
        if (ctx.Db.Warehouse.Key.Find(key) is not null) throw new Exception("box taken");
        ctx.Db.Warehouse.Insert(new Warehouse { Key = key, SomniumId = player.SomniumId, Socket = socket, ItemId = itemId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    /// <summary>The caller takes an item off a shelf box of their own warehouse.</summary>
    [Reducer]
    public static void Take(ReducerContext ctx, uint socket)
    {
        Player player = CallerOf(ctx);
        string key = ShelfKey(player.SomniumId, socket);
        if (ctx.Db.Warehouse.Key.Find(key) is null) throw new Exception("box empty");
        ctx.Db.Warehouse.Key.Delete(key);
    }

    /// <summary>The caller's own warehouse, and nobody else's.</summary>
    [View(Accessor = "MyWarehouse", Public = true)]
    public static List<Warehouse> MyWarehouse(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login) return new List<Warehouse>();
        return ctx.Db.Warehouse.SomniumId.Filter(login.SomniumId).ToList();
    }

    /// <summary>
    /// The caller uploads an island from Garden Creator (docs/persistence.md → Islands): its category and its definition
    /// (pieces and sockets as JSON). The uploader is the caller's player, never a parameter. It enters the next midnight's
    /// seed. Refused for a player who may not create, an unknown category, or a definition with no pieces.
    /// </summary>
    [Reducer]
    public static void PublishIsland(ReducerContext ctx, string category, string definition)
    {
        Player player = CallerOf(ctx);
        if (!player.CanCreate) throw new Exception("not allowed to create");
        int pieces = CheckIsland(category, definition, allowNoPieces: false);
        ctx.Db.Island.Insert(new Island
        {
            IslandId = 0, Name = "", Category = category, Definition = definition, DeletedAtMs = 0,
            CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp, Reported = false, Uploader = player.SomniumId, PublishedAtMs = Ms(ctx.Timestamp),
        });
        Log.Info($"{player.Name} ({player.SomniumId}): published a {category} of {pieces} pieces");
    }

    /// <summary>
    /// The caller saves an island from Garden Creator as a draft (never placed): islandId 0 starts a new one; their own
    /// draft is updated in place; their own published island, which is never edited, gets a new draft beside it.
    /// </summary>
    [Reducer]
    public static void SaveIsland(ReducerContext ctx, ulong islandId, string category, string definition) =>
        SaveDraft(ctx, islandId, category, definition, publish: false);

    /// <summary>As save_island, then publishes the resulting row (now): sessions created after it may place it. islandId must not be 0.</summary>
    [Reducer]
    public static void PublishDraft(ReducerContext ctx, ulong islandId, string category, string definition)
    {
        if (islandId == 0) throw new Exception("no island");
        SaveDraft(ctx, islandId, category, definition, publish: true);
    }

    private static void SaveDraft(ReducerContext ctx, ulong islandId, string category, string definition, bool publish)
    {
        Player player = CallerOf(ctx);
        if (!player.CanCreate) throw new Exception("not allowed to create");
        CheckIsland(category, definition, allowNoPieces: true);
        long published = publish ? Ms(ctx.Timestamp) : 0;
        if (islandId != 0)
        {
            if (ctx.Db.Island.IslandId.Find(islandId) is not { } own || own.Uploader != player.SomniumId || own.DeletedAtMs != 0)
                throw new Exception("not your island");
            if (own.PublishedAtMs == 0)
            {
                own.Category = category;
                own.Definition = definition;
                own.PublishedAtMs = published;
                own.UpdatedAt = ctx.Timestamp;
                ctx.Db.Island.IslandId.Update(own);
                Log.Info($"{player.Name}: {(publish ? "published" : "saved")} draft {islandId}");
                return;
            }
        }
        ctx.Db.Island.Insert(new Island
        {
            IslandId = 0, Name = "", Category = category, Definition = definition, DeletedAtMs = 0,
            CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp, Reported = false, Uploader = player.SomniumId, PublishedAtMs = published,
        });
        Log.Info($"{player.Name}: {(publish ? "published" : "saved")} a new {category}{(islandId != 0 ? $" from island {islandId}" : "")}");
    }

    /// <summary>Refuses an unknown category or a definition that is not JSON, has a piece with no id, or has nothing in it.</summary>
    private static int CheckIsland(string category, string definition, bool allowNoPieces)
    {
        if (category != "outcrop" && category != "island" && category != "landmark") throw new Exception($"unknown category '{category}'");
        int pieces, sockets = 0;
        try
        {
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(definition);
            System.Text.Json.JsonElement root = doc.RootElement;
            pieces = 0;
            if (root.TryGetProperty("pieces", out System.Text.Json.JsonElement list) && list.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                pieces = list.GetArrayLength();
                foreach (System.Text.Json.JsonElement piece in list.EnumerateArray())
                    if (!piece.TryGetProperty("id", out System.Text.Json.JsonElement id) || string.IsNullOrWhiteSpace(id.GetString())) throw new Exception("a piece has no id");
            }
            if (root.TryGetProperty("sockets", out System.Text.Json.JsonElement s) && s.ValueKind == System.Text.Json.JsonValueKind.Array) sockets = s.GetArrayLength();
        }
        catch (System.Text.Json.JsonException) { throw new Exception("definition is not JSON"); }
        if (pieces == 0 && (!allowNoPieces || sockets == 0)) throw new Exception("no pieces");
        return pieces;
    }

    /// <summary>Vulps lets a player create islands, or stops them.</summary>
    [Reducer]
    public static void SetCanCreate(ReducerContext ctx, string somniumId, bool canCreate)
    {
        Player vulps = Vulps(ctx);
        if (ctx.Db.Player.SomniumId.Find(somniumId) is not { } player) throw new Exception($"no player {somniumId}");
        player.CanCreate = canCreate;
        player.UpdatedAt = ctx.Timestamp;
        ctx.Db.Player.SomniumId.Update(player);
        Log.Info($"{vulps.Name}: {somniumId} {(canCreate ? "may" : "may not")} create islands");
    }

    /// <summary>Whether the caller may create islands: true with no player row yet.</summary>
    [View(Accessor = "MyCreatorStatus", Public = true)]
    public static List<CreatorStatus> MyCreatorStatus(ViewContext ctx)
    {
        bool can = true;
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is { } login && ctx.Db.Player.SomniumId.Find(login.SomniumId) is { } player) can = player.CanCreate;
        return new List<CreatorStatus> { new CreatorStatus { CanCreate = can } };
    }

    /// <summary>Vulps, or the island's uploader, deletes an island: seeds from the next midnight leave it out, and the row goes 48 hours later.</summary>
    [Reducer]
    public static void DeleteIsland(ReducerContext ctx, ulong islandId)
    {
        Player caller = CallerOf(ctx);
        if (ctx.Db.Island.IslandId.Find(islandId) is not { } island) throw new Exception($"no island {islandId}");
        if (caller.SomniumId != VULPS && (island.Uploader.Length == 0 || island.Uploader != caller.SomniumId)) throw new Exception("not your island");
        if (island.DeletedAtMs != 0) return;
        island.DeletedAtMs = Ms(ctx.Timestamp);
        island.UpdatedAt = ctx.Timestamp;
        ctx.Db.Island.IslandId.Update(island);
        ctx.Db.IslandPurge.Insert(new IslandPurge
        {
            ScheduledId = 0,
            IslandId = islandId,
            ScheduledAt = new ScheduleAt.Time(new Timestamp(ctx.Timestamp.MicrosecondsSinceUnixEpoch + ISLAND_PURGE_MICROS)),
        });
        Log.Info($"{caller.Name}: deleted island {islandId} '{island.Name}'");
    }

    /// <summary>A deleted island's 48 hours are up: its row goes.</summary>
    [Reducer]
    public static void PurgeIsland(ReducerContext ctx, IslandPurge purge)
    {
        if (!ctx.SenderAuth.IsInternal) throw new Exception("the scheduler's alone");
        ctx.Db.Island.IslandId.Delete(purge.IslandId);
        Log.Info($"island {purge.IslandId} purged");
    }

    /// <summary>The caller harvested a crop: counted in their Almanac if they have collected it. Harvesting happens on the master, so the harvester's client says so.</summary>
    [Reducer]
    public static void AlmanacHarvested(ReducerContext ctx, string seedId)
    {
        Player player = CallerOf(ctx);
        Almanac(ctx, player.SomniumId, seedId, entry => { entry.Harvested += 1; return entry; });
    }

    /// <summary>The caller's own Almanac, and nobody else's.</summary>
    [View(Accessor = "MyAlmanac", Public = true)]
    public static List<AlmanacEntry> MyAlmanac(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login) return new List<AlmanacEntry>();
        return ctx.Db.AlmanacEntry.SomniumId.Filter(login.SomniumId).ToList();
    }

    /// <summary>Any player reports the island they stand on: every client hides it at once; placement is untouched, so a gap is left.</summary>
    [Reducer]
    public static void ReportIsland(ReducerContext ctx, ulong islandId)
    {
        Player player = CallerOf(ctx);
        if (ctx.Db.Island.IslandId.Find(islandId) is not { } island) throw new Exception($"no island {islandId}");
        if (island.Reported) return;
        island.Reported = true;
        island.UpdatedAt = ctx.Timestamp;
        ctx.Db.Island.IslandId.Update(island);
        Log.Info($"{player.Name} ({player.SomniumId}): reported island {islandId} '{island.Name}'");
    }

    /// <summary>The caller's own keys, and nobody else's.</summary>
    [View(Accessor = "MyKeys", Public = true)]
    public static List<Keys> MyKeys(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login) return new List<Keys>();
        return ctx.Db.Keys.SomniumId.Filter(login.SomniumId).ToList();
    }

    /// <summary>The caller's own player row, and nobody else's.</summary>
    [View(Accessor = "MyPlayer", Public = true)]
    public static List<Player> MyPlayer(ViewContext ctx)
    {
        List<Player> mine = new List<Player>();
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is { } login && ctx.Db.Player.SomniumId.Find(login.SomniumId) is { } player)
        {
            player.Thatch += ctx.Db.DevThatch.Key.Find(DevThatchKey(InstanceOf(login.Room), player.SomniumId))?.Amount ?? 0;   // practice Thatch shows while it lasts
            mine.Add(player);
        }
        return mine;
    }

    /// <summary>A connection that closes leaves its room, so it drops off that room's scoreboard; the last one out closes the instance.</summary>
    [Reducer(ReducerKind.ClientDisconnected)]
    public static void ClientDisconnected(ReducerContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return;
        string room = login.Room;
        login.Room = "";
        login.UpdatedAt = ctx.Timestamp;
        ctx.Db.Login.Identity.Update(login);
        if (ctx.Db.Login.Room.Filter(room).Any())
        {
            ScheduleRelease(ctx, login.SomniumId, InstanceOf(room));
            return;
        }
        CloseInstance(ctx, InstanceOf(room));
    }

    /// <summary>The caller pays for the seed in a buy point. The seed must be the one the buy point's row names, unsold, or it is refused as "wrong seed".</summary>
    [Reducer]
    public static void Buy(ReducerContext ctx, string buyPointId, uint seedNetId, string seedId, string room)
    {
        Player player = CallerOf(ctx);
        string key = BuyPointKey(CallerInstance(ctx), buyPointId);
        if (ctx.Db.BuyPoint.Key.Find(key) is not { } buyPoint || buyPoint.SeedNetId != seedNetId || buyPoint.SeedId != seedId || buyPoint.Sold)
            throw new Exception("wrong seed");
        Crop crop = ctx.Db.Crop.SeedId.Find(seedId) ?? throw new Exception($"no crop '{seedId}'");
        string instance = CallerInstance(ctx);
        long practice = ctx.Db.DevThatch.Key.Find(DevThatchKey(instance, player.SomniumId))?.Amount ?? 0;
        if (player.Thatch + Math.Max(0, practice) < crop.BuyPrice) throw new Exception("cannot afford");
        long real = SpendPractice(ctx, instance, player.SomniumId, crop.BuyPrice);
        if (real > 0) Change(ctx, player, -real, "buy", seedId, room);
        if (real < crop.BuyPrice) AddDevSeed(ctx, instance, seedNetId);   // bought with practice Thatch: a dev item
        else if (ctx.Db.AlmanacEntry.Key.Find(AlmanacKey(player.SomniumId, seedId)) is null)
            ctx.Db.AlmanacEntry.Insert(new AlmanacEntry { Key = AlmanacKey(player.SomniumId, seedId), SomniumId = player.SomniumId, SeedId = seedId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        buyPoint.Sold = !buyPoint.Pinned;
        buyPoint.SeedNetId = 0;
        buyPoint.UpdatedAt = ctx.Timestamp;
        ctx.Db.BuyPoint.Key.Update(buyPoint);
    }

    /// <summary>A buy point the caller's instance has no row for yet: rolled now (or pinned), with its pose so the master can stock it unloaded.</summary>
    [Reducer]
    public static void RegisterBuyPoint(ReducerContext ctx, string buyPointId, string pinnedSeedId, double rarity,
        double x, double y, double z, double qx, double qy, double qz, double qw)
    {
        string instance = CallerInstance(ctx);
        EnsureInstance(ctx, instance);
        string key = BuyPointKey(instance, buyPointId);
        if (ctx.Db.BuyPoint.Key.Find(key) is not null) return;
        bool pinned = pinnedSeedId.Length > 0 && ctx.Db.Crop.SeedId.Find(pinnedSeedId) is not null;
        double rare = Math.Max(1, rarity);
        ctx.Db.BuyPoint.Insert(new BuyPoint
        {
            Key = key,
            InstanceId = instance,
            BuyPointId = buyPointId,
            SeedId = pinned ? pinnedSeedId : Roll(ctx, rare, instance),
            Sold = false,
            Pinned = pinned,
            Rarity = rare,
            SeedNetId = 0,
            X = x, Y = y, Z = z, QX = qx, QY = qy, QZ = qz, QW = qw,
            CreatedAt = ctx.Timestamp,
            UpdatedAt = ctx.Timestamp,
        });
    }

    /// <summary>The master spawned this buy point's seed; every client finds it by this id.</summary>
    [Reducer]
    public static void Stocked(ReducerContext ctx, string buyPointId, uint seedNetId)
    {
        string key = BuyPointKey(CallerInstance(ctx), buyPointId);
        if (ctx.Db.BuyPoint.Key.Find(key) is not { } buyPoint) throw new Exception($"no buy point {buyPointId}");
        if (buyPoint.SeedNetId == seedNetId) return;
        buyPoint.SeedNetId = seedNetId;
        buyPoint.UpdatedAt = ctx.Timestamp;
        ctx.Db.BuyPoint.Key.Update(buyPoint);
    }

    /// <summary>This buy point's seed went without being sold; the master stocks it again. A late one never empties the next seed.</summary>
    [Reducer]
    public static void Emptied(ReducerContext ctx, string buyPointId, uint seedNetId)
    {
        string key = BuyPointKey(CallerInstance(ctx), buyPointId);
        if (ctx.Db.BuyPoint.Key.Find(key) is not { } buyPoint || buyPoint.SeedNetId != seedNetId) return;
        buyPoint.SeedNetId = 0;
        buyPoint.UpdatedAt = ctx.Timestamp;
        ctx.Db.BuyPoint.Key.Update(buyPoint);
    }

    /// <summary>One instance's cycle turns: every buy point may sell again, and every unpinned buy point rolls new stock.</summary>
    [Reducer]
    public static void Restock(ReducerContext ctx, RestockTimer timer)
    {
        if (!ctx.SenderAuth.IsInternal) throw new Exception("the scheduler's alone");
        if (ctx.Db.Instance.InstanceId.Find(timer.InstanceId) is not { } instance)
        {
            ctx.Db.RestockTimer.ScheduledId.Delete(timer.ScheduledId);
            return;
        }
        instance.Cycle += 1;
        instance.NextRestockMs = Ms(ctx.Timestamp) + ConfigLong(ctx, RESTOCK_SECONDS, 300) * 1000;
        instance.UpdatedAt = ctx.Timestamp;
        ctx.Db.Instance.InstanceId.Update(instance);
        foreach (BuyPoint buyPoint in ctx.Db.BuyPoint.InstanceId.Filter(instance.InstanceId).ToList())
        {
            BuyPoint next = buyPoint;
            next.Sold = false;
            if (!buyPoint.Pinned)
            {
                next.SeedId = Roll(ctx, buyPoint.Rarity, instance.InstanceId);
                next.SeedNetId = 0;
            }
            next.UpdatedAt = ctx.Timestamp;
            ctx.Db.BuyPoint.Key.Update(next);
        }
    }

    /// <summary>The caller claims a free Plot in their own instance, and may use it.</summary>
    [Reducer]
    public static void ClaimPlot(ReducerContext ctx, string plotId)
    {
        Player player = CallerOf(ctx);
        string instance = CallerInstance(ctx);
        string key = PlotKey(instance, plotId);
        if (ctx.Db.Plot.Key.Find(key) is not null) throw new Exception("already claimed");
        ctx.Db.Plot.Insert(new Plot { Key = key, InstanceId = instance, PlotId = plotId, OwnerSomniumId = player.SomniumId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        GrantAccess(ctx, key, instance, plotId, player.SomniumId);
        Log.Info($"{player.Name}: claimed {plotId} in {instance}");
    }

    /// <summary>The owner gives up their Plot; everyone loses access to it.</summary>
    [Reducer]
    public static void RelinquishPlot(ReducerContext ctx, string plotId)
    {
        Plot plot = OwnedPlot(ctx, plotId);
        FreePlot(ctx, plot.Key);
    }

    /// <summary>The owner lets another player use their Plot. Four at most.</summary>
    [Reducer]
    public static void AddTeammate(ReducerContext ctx, string plotId, string somniumId)
    {
        Plot plot = OwnedPlot(ctx, plotId);
        List<PlotAccess> access = ctx.Db.PlotAccess.PlotKey.Filter(plot.Key).ToList();
        if (access.Any(row => row.SomniumId == somniumId)) return;
        if (access.Count(row => row.SomniumId != plot.OwnerSomniumId) >= MAX_TEAMMATES) throw new Exception("already four teammates");
        GrantAccess(ctx, plot.Key, plot.InstanceId, plotId, somniumId);
    }

    /// <summary>The owner takes a teammate's access away.</summary>
    [Reducer]
    public static void RemoveTeammate(ReducerContext ctx, string plotId, string somniumId)
    {
        Plot plot = OwnedPlot(ctx, plotId);
        if (somniumId == plot.OwnerSomniumId) return;
        foreach (ulong id in ctx.Db.PlotAccess.PlotKey.Filter(plot.Key).Where(row => row.SomniumId == somniumId).Select(row => row.Id).ToList())
            ctx.Db.PlotAccess.Id.Delete(id);
    }

    /// <summary>A departed player's grace ran out: their Plots are freed and their access elsewhere is gone, in that instance only.</summary>
    [Reducer]
    public static void ReleasePlayer(ReducerContext ctx, PlotRelease release)
    {
        if (!ctx.SenderAuth.IsInternal) throw new Exception("the scheduler's alone");
        foreach (string key in ctx.Db.Plot.InstanceId.Filter(release.InstanceId).Where(plot => plot.OwnerSomniumId == release.SomniumId).Select(plot => plot.Key).ToList())
        {
            SaveUpgrades(ctx, ctx.Db.PlantSlot.PlotKey.Filter(key).ToList());
            FreePlot(ctx, key);
        }
        foreach (ulong id in ctx.Db.PlotAccess.SomniumId.Filter(release.SomniumId).Where(row => row.InstanceId == release.InstanceId).Select(row => row.Id).ToList())
            ctx.Db.PlotAccess.Id.Delete(id);
        Log.Info($"{release.SomniumId}: grace over in {release.InstanceId}; plots and access released");
    }

    /// <summary>The caller plants a seed in a free slot of a Plot they may use. One seed, one plant: a seed already in the ground in this instance is refused.</summary>
    [Reducer]
    public static void Plant(ReducerContext ctx, string plotId, uint slotIndex, string seedId, uint seedNetId)
    {
        Player player = CallerOf(ctx);
        string instance = CallerInstance(ctx);
        string plotKey = PlotKey(instance, plotId);
        if (ctx.Db.Plot.Key.Find(plotKey) is null) throw new Exception("not claimed");
        if (!ctx.Db.PlotAccess.PlotKey.Filter(plotKey).Any(row => row.SomniumId == player.SomniumId)) throw new Exception("not your Plot");
        string key = SlotKey(plotKey, slotIndex);
        if (ctx.Db.PlantSlot.Key.Find(key) is not null) throw new Exception("slot taken");
        Crop crop = ctx.Db.Crop.SeedId.Find(seedId) ?? throw new Exception($"no crop '{seedId}'");
        if (seedNetId == 0 || ctx.Db.PlantSlot.InstanceId.Filter(instance).Any(row => row.SeedNetId == seedNetId)) throw new Exception("already planted");
        bool dev = IsDevSeed(ctx, instance, seedNetId);
        ctx.Db.PlantSlot.Insert(new PlantSlot
        {
            Key = key,
            InstanceId = instance,
            PlotId = plotId,
            SlotIndex = slotIndex,
            SeedId = seedId,
            SeedNetId = seedNetId,
            PlanterSomniumId = player.SomniumId,
            PlantedAt = ctx.Timestamp.MicrosecondsSinceUnixEpoch / 1_000_000,
            GrowthSeconds = crop.GrowthDuration,
            RipenSeconds = crop.RipenDuration,
            WitherSeconds = crop.WitherDuration,
            PlotKey = plotKey,
            CreatedAt = ctx.Timestamp,
            UpdatedAt = ctx.Timestamp,
            Dev = dev,
        });
        if (!dev) Almanac(ctx, player.SomniumId, seedId, entry => { entry.Planted += 1; return entry; });
    }

    /// <summary>The Plot's owner frees a slot whose crop is done: withered away, harvested for the last time, or grown into something that takes no slot.</summary>
    [Reducer]
    public static void ClearSlot(ReducerContext ctx, string plotId, uint slotIndex)
    {
        Plot plot = OwnedPlot(ctx, plotId);
        ctx.Db.PlantSlot.Key.Delete(SlotKey(plot.Key, slotIndex));
    }

    /// <summary>What stands in every slot in the caller's instance.</summary>
    [View(Accessor = "MyPlantSlots", Public = true)]
    public static List<PlantSlot> MyPlantSlots(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<PlantSlot>();
        return ctx.Db.PlantSlot.InstanceId.Filter(InstanceOf(login.Room)).ToList();
    }

    /// <summary>Every claimed Plot in the caller's instance.</summary>
    [View(Accessor = "MyPlots", Public = true)]
    public static List<Plot> MyPlots(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<Plot>();
        return ctx.Db.Plot.InstanceId.Filter(InstanceOf(login.Room)).ToList();
    }

    /// <summary>Who may use which Plot in the caller's instance.</summary>
    [View(Accessor = "MyPlotAccess", Public = true)]
    public static List<PlotAccess> MyPlotAccess(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<PlotAccess>();
        return ctx.Db.PlotAccess.InstanceId.Filter(InstanceOf(login.Room)).ToList();
    }

    /// <summary>The caller's instance row.</summary>
    [View(Accessor = "MyInstance", Public = true)]
    public static List<Instance> MyInstance(ViewContext ctx)
    {
        List<Instance> mine = new List<Instance>();
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is { } login && login.Room.Length > 0
            && ctx.Db.Instance.InstanceId.Find(InstanceOf(login.Room)) is { } instance)
            mine.Add(instance);
        return mine;
    }

    /// <summary>Every buy point in the caller's instance.</summary>
    [View(Accessor = "MyBuyPoints", Public = true)]
    public static List<BuyPoint> MyBuyPoints(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<BuyPoint>();
        return ctx.Db.BuyPoint.InstanceId.Filter(InstanceOf(login.Room)).ToList();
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
        long cap = SellCap(ctx, crop);
        if (value < crop.SellValue || value > cap) throw new Exception($"value {value} outside {crop.SellValue}-{cap}");
        Change(ctx, player, value, "sell", seedId, room);
        Almanac(ctx, player.SomniumId, seedId, entry => { entry.Sold += 1; entry.BestSale = Math.Max(entry.BestSale, value); return entry; });
    }

    /// <summary>The most a crop can sell for: its sell value under every buff and every upgrade at once.</summary>
    private static long SellCap(ReducerContext ctx, Crop crop)
    {
        double allBuffs = 1, allUpgrades = 0;
        foreach (Crop other in ctx.Db.Crop.Iter())
        {
            allBuffs += Math.Max(0, other.BuffMultiplier - 1);   // buffs of different kinds add up (economy → Crop scale)
            allUpgrades += other.UpgradeBonus;
        }
        return (long)Math.Ceiling(crop.SellValue * allBuffs * (1 + allUpgrades));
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
            long practice = ctx.Db.DevThatch.Key.Find(DevThatchKey(InstanceOf(me.Room), player.SomniumId))?.Amount ?? 0;
            players.Add(new RoomPlayer { SomniumId = player.SomniumId, Name = player.Name, Thatch = player.Thatch + practice });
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

    /// <summary>An instance's key: the middle of the Photon room name (salt:instance:world), or the whole name if it is not that shape.</summary>
    private static string InstanceOf(string room)
    {
        if (string.IsNullOrEmpty(room)) return "";
        string[] parts = room.Split(':');
        return parts.Length == 3 ? parts[1] : room;
    }

    /// <summary>The instance the caller is in; refuses a caller with no room yet.</summary>
    private static string CallerInstance(ReducerContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login) throw new Exception("not joined");
        string instance = InstanceOf(login.Room);
        return instance.Length > 0 ? instance : throw new Exception("not in a room");
    }

    private static string BuyPointKey(string instance, string buyPointId) => instance + "|" + buyPointId;

    private static string PlotKey(string instance, string plotId) => instance + "|" + plotId;

    private static string AlmanacKey(string somniumId, string seedId) => somniumId + "|" + seedId;

    /// <summary>Changes a player's Almanac entry for a crop, if they have one; nothing for a crop they have not collected.</summary>
    private static void Almanac(ReducerContext ctx, string somniumId, string seedId, Func<AlmanacEntry, AlmanacEntry> change)
    {
        if (ctx.Db.AlmanacEntry.Key.Find(AlmanacKey(somniumId, seedId)) is not { } entry) return;
        entry = change(entry);
        entry.UpdatedAt = ctx.Timestamp;
        ctx.Db.AlmanacEntry.Key.Update(entry);
    }

    private static string ShelfKey(string somniumId, uint socket) => somniumId + "|" + socket;

    /// <summary>
    /// Whether a socket is a box on a shelf the player has: its bay is one of theirs and stands in a shelf column. The bays
    /// run left to right up to 11 wide, then row by row; every other column, from the first, is shelving (WarehouseShed).
    /// </summary>
    private static bool IsShelfSocket(uint bays, uint socket)
    {
        uint bay = socket / BOXES_PER_BAY;
        if (bay >= bays) return false;
        uint width = Math.Min(Math.Max(bays, 2u), WAREHOUSE_WIDTH);
        return bay % width % 2 == 0;
    }

    private static string SlotKey(string plotKey, uint slotIndex) => plotKey + "|" + slotIndex;

    /// <summary>A Plot in the caller's instance that the caller owns.</summary>
    private static Plot OwnedPlot(ReducerContext ctx, string plotId)
    {
        Player player = CallerOf(ctx);
        Plot plot = ctx.Db.Plot.Key.Find(PlotKey(CallerInstance(ctx), plotId)) ?? throw new Exception("not claimed");
        return plot.OwnerSomniumId == player.SomniumId ? plot : throw new Exception("not your Plot");
    }

    private static void GrantAccess(ReducerContext ctx, string plotKey, string instance, string plotId, string somniumId) =>
        ctx.Db.PlotAccess.Insert(new PlotAccess { Id = 0, PlotKey = plotKey, InstanceId = instance, PlotId = plotId, SomniumId = somniumId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });

    /// <summary>
    /// Planted upgrade seeds (a crop with an upgrade bonus) about to be cleared with their session go back to their planter's
    /// warehouse, each on its lowest free shelf box. One whose planter has no warehouse key or no free box is lost, as are
    /// upgrade seeds never planted or stored (accepted, 2026-11-19).
    /// </summary>
    private static void SaveUpgrades(ReducerContext ctx, List<PlantSlot> slots)
    {
        foreach (PlantSlot slot in slots)
        {
            if (slot.Dev || ctx.Db.Crop.SeedId.Find(slot.SeedId) is not { } crop || crop.UpgradeBonus <= 0) continue;
            string owner = slot.PlanterSomniumId;
            string itemId = "seed." + slot.SeedId;
            if (ctx.Db.Player.SomniumId.Find(owner) is not { } player
                || !ctx.Db.Keys.SomniumId.Filter(owner).Any(row => row.Key == WAREHOUSE_KEY)
                || FreeShelfSocket(ctx, player) is not uint socket)
            {
                Log.Warn($"{owner}: planted upgrade {itemId} lost with {slot.PlotId} (no warehouse or no free box)");
                continue;
            }
            ctx.Db.Warehouse.Insert(new Warehouse { Key = ShelfKey(owner, socket), SomniumId = owner, Socket = socket, ItemId = itemId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
            Log.Info($"{player.Name}: planted upgrade {itemId} saved from {slot.PlotId} to box {socket}");
        }
    }

    /// <summary>The lowest shelf box of a player's warehouse with nothing on it, or null when every box is full.</summary>
    private static uint? FreeShelfSocket(ReducerContext ctx, Player player)
    {
        HashSet<uint> taken = new HashSet<uint>(ctx.Db.Warehouse.SomniumId.Filter(player.SomniumId).Select(row => row.Socket));
        for (uint socket = 0; socket < player.Bays * BOXES_PER_BAY; socket++)
            if (IsShelfSocket(player.Bays, socket) && !taken.Contains(socket)) return socket;
        return null;
    }

    /// <summary>Deletes a Plot's claim, every access to it and what stands in its slots.</summary>
    private static void FreePlot(ReducerContext ctx, string plotKey)
    {
        foreach (string key in ctx.Db.PlantSlot.PlotKey.Filter(plotKey).Select(row => row.Key).ToList()) ctx.Db.PlantSlot.Key.Delete(key);
        foreach (ulong id in ctx.Db.PlotAccess.PlotKey.Filter(plotKey).Select(row => row.Id).ToList()) ctx.Db.PlotAccess.Id.Delete(id);
        ctx.Db.Plot.Key.Delete(plotKey);
    }

    /// <summary>A player who left an instance where they hold Plots or access gets a grace before they are released there.</summary>
    private static void ScheduleRelease(ReducerContext ctx, string somniumId, string instance)
    {
        if (instance.Length == 0 || !ctx.Db.PlotAccess.SomniumId.Filter(somniumId).Any(row => row.InstanceId == instance)) return;
        CancelRelease(ctx, somniumId, instance);
        long seconds = ConfigLong(ctx, PLOT_GRACE_SECONDS, 180);
        ctx.Db.PlotRelease.Insert(new PlotRelease
        {
            ScheduledId = 0,
            SomniumId = somniumId,
            InstanceId = instance,
            ScheduledAt = new ScheduleAt.Time(new Timestamp(ctx.Timestamp.MicrosecondsSinceUnixEpoch + seconds * 1_000_000)),
        });
    }

    /// <summary>A player back in the instance keeps their Plots: any pending release for them there is dropped.</summary>
    private static void CancelRelease(ReducerContext ctx, string somniumId, string instance)
    {
        if (instance.Length == 0) return;
        foreach (ulong id in ctx.Db.PlotRelease.SomniumId.Filter(somniumId).Where(release => release.InstanceId == instance).Select(release => release.ScheduledId).ToList())
            ctx.Db.PlotRelease.ScheduledId.Delete(id);
    }

    private static long Ms(Timestamp at) => at.MicrosecondsSinceUnixEpoch / 1000;

    /// <summary>Opens an instance on first sight: cycle 1, and its own restock timer.</summary>
    private static void EnsureInstance(ReducerContext ctx, string instance)
    {
        if (ctx.Db.Instance.InstanceId.Find(instance) is not null) return;
        long seconds = ConfigLong(ctx, RESTOCK_SECONDS, 300);
        ctx.Db.Instance.Insert(new Instance
        {
            InstanceId = instance,
            Cycle = 1,
            NextRestockMs = Ms(ctx.Timestamp) + seconds * 1000,
            CreatedAt = ctx.Timestamp,
            UpdatedAt = ctx.Timestamp,
        });
        ctx.Db.RestockTimer.Insert(new RestockTimer { ScheduledId = 0, InstanceId = instance, ScheduledAt = new ScheduleAt.Interval(TimeSpan.FromSeconds(seconds)) });
        Log.Info($"instance {instance} opened, restocking every {seconds} s");
    }

    /// <summary>Deletes an instance with its buy points, timer, plots and slots; a singleton sent to it comes back unless it is in a warehouse slot.</summary>
    private static void CloseInstance(ReducerContext ctx, string instance)
    {
        if (instance.Length == 0) return;
        foreach (string key in ctx.Db.BuyPoint.InstanceId.Filter(instance).Select(point => point.Key).ToList()) ctx.Db.BuyPoint.Key.Delete(key);
        foreach (ulong id in ctx.Db.RestockTimer.InstanceId.Filter(instance).Select(timer => timer.ScheduledId).ToList()) ctx.Db.RestockTimer.ScheduledId.Delete(id);
        foreach (string key in ctx.Db.Plot.InstanceId.Filter(instance).Select(plot => plot.Key).ToList()) ctx.Db.Plot.Key.Delete(key);
        foreach (ulong id in ctx.Db.PlotAccess.InstanceId.Filter(instance).Select(access => access.Id).ToList()) ctx.Db.PlotAccess.Id.Delete(id);
        foreach (ulong id in ctx.Db.PlotRelease.Iter().Where(release => release.InstanceId == instance).Select(release => release.ScheduledId).ToList()) ctx.Db.PlotRelease.ScheduledId.Delete(id);
        SaveUpgrades(ctx, ctx.Db.PlantSlot.InstanceId.Filter(instance).ToList());
        foreach (string key in ctx.Db.PlantSlot.InstanceId.Filter(instance).Select(slot => slot.Key).ToList()) ctx.Db.PlantSlot.Key.Delete(key);
        CloseDev(ctx, instance);
        foreach (Crop crop in ctx.Db.Crop.Iter().Where(crop => crop.Singleton && crop.SentTo == instance).ToList())
        {
            Crop back = crop;
            back.Available = true;
            back.SentTo = "";
            back.UpdatedAt = ctx.Timestamp;
            ctx.Db.Crop.SeedId.Update(back);
            Log.Info($"singleton {crop.SeedId} back from {instance}");
        }
        if (ctx.Db.Instance.InstanceId.Find(instance) is not null)
        {
            ctx.Db.Instance.InstanceId.Delete(instance);
            Log.Info($"instance {instance} closed");
        }
    }

    /// <summary>A weighted pick of a public crop; the rarer the crop, the more a rare buy point favours it. A singleton rolled is out, sent to this instance, until it closes.</summary>
    private static string Roll(ReducerContext ctx, double rarity, string instance)
    {
        List<(string id, double weight)> pool = new List<(string, double)>();
        double total = 0;
        foreach (Crop crop in ctx.Db.Crop.Iter())
        {
            if (crop.Singleton && !crop.Available) continue;
            double weight = WeightOf(crop, rarity);
            if (weight <= 0) continue;
            pool.Add((crop.SeedId, weight));
            total += weight;
        }
        if (total <= 0) return "";
        double pick = ctx.Rng.NextDouble() * total;
        string picked = pool[pool.Count - 1].id;
        foreach ((string id, double weight) in pool)
        {
            pick -= weight;
            if (pick <= 0) { picked = id; break; }
        }
        if (ctx.Db.Crop.SeedId.Find(picked) is { Singleton: true } singleton)
        {
            singleton.Available = false;
            singleton.SentTo = instance;
            singleton.UpdatedAt = ctx.Timestamp;
            ctx.Db.Crop.SeedId.Update(singleton);
            Log.Info($"singleton {picked} sent to {instance}");
        }
        return picked;
    }

    /// <summary>weight × rarity^(1 − weight) under 1, the weight itself at 1 or more, nothing for a crop that is not public.</summary>
    private static double WeightOf(Crop crop, double rarity)
    {
        if (!crop.IsPublic || crop.SpawnWeight <= 0) return 0;
        if (crop.SpawnWeight >= 1) return crop.SpawnWeight;
        return crop.SpawnWeight * Math.Pow(Math.Max(1, rarity), 1 - crop.SpawnWeight);
    }

    /// <summary>The caller, if they are Vulps; refuses anyone else.</summary>
    private static Player Vulps(ReducerContext ctx)
    {
        Player player = CallerOf(ctx);
        return player.SomniumId == VULPS ? player : throw new Exception("Vulps only");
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
