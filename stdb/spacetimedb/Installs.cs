using SpacetimeDB;

/// <summary>
/// Item points (docs/items.md → Item points): what each install needs, and how much of it each player has put in. A
/// complete install is for good; a key.* install writes its key.
/// </summary>
public static partial class Module
{
    private const string INSTALLING_NEVER_TAKES = "installing_never_takes";
    private const string THATCH = "currency.thatch";
    private const string WAREHOUSE_BAY = "warehouse.bay";
    private const uint MAX_BAYS = 110;

    /// <summary>One thing an install needs, and how many: an item, a currency, one day a plant.</summary>
    [Table(Accessor = "Installable", Public = true)]
    public partial struct Installable
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstallId;
        public string RequiresId;
        public long Qty;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>How much of one requirement a player has put in, kept between sessions.</summary>
    [Table(Accessor = "PlayerInstalled")]
    public partial struct PlayerInstalled
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        public string InstallId;
        public string RequiresId;
        public long Qty;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>The caller's own progress on every install, and nobody else's.</summary>
    [View(Accessor = "MyInstalled", Public = true)]
    public static List<PlayerInstalled> MyInstalled(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login) return new List<PlayerInstalled>();
        return ctx.Db.PlayerInstalled.SomniumId.Filter(login.SomniumId).ToList();
    }

    /// <summary>The caller puts one item into an install. A dev item never counts here; its client keeps it for the session.</summary>
    [Reducer]
    public static void InstallItem(ReducerContext ctx, string installId, string itemId, uint netId)
    {
        Player player = CallerOf(ctx);
        if (IsDevItem(ctx, CallerInstance(ctx), netId)) throw new Exception("dev item");
        Installable need = Requirement(ctx, installId, itemId);
        if (IsDone(ctx, player, installId)) throw new Exception("installed");
        if (!IsOpenTo(ctx, player, installId)) throw new Exception("not yet");
        if (Put(ctx, player.SomniumId, need) >= Need(player, need)) throw new Exception("full");
        Add(ctx, player.SomniumId, need, 1);
        Complete(ctx, player.SomniumId, installId);
    }

    /// <summary>
    /// The caller adds currency to an install: as much as it still needs, never leaving them with less than the
    /// installing_never_takes config value. Thatch is the only currency.
    /// </summary>
    [Reducer]
    public static void InstallCurrency(ReducerContext ctx, string installId, string currencyId, string room)
    {
        Player player = CallerOf(ctx);
        if (currencyId != THATCH) throw new Exception($"no currency '{currencyId}'");
        Installable need = Requirement(ctx, installId, currencyId);
        if (IsDone(ctx, player, installId)) throw new Exception("installed");
        if (!IsOpenTo(ctx, player, installId)) throw new Exception("not yet");
        long amount = Math.Min(Need(player, need) - Put(ctx, player.SomniumId, need), player.Thatch - ConfigLong(ctx, INSTALLING_NEVER_TAKES, 10));
        if (amount <= 0) throw new Exception("nothing to add");
        Change(ctx, player, -amount, "install", installId, room);
        Add(ctx, player.SomniumId, need, amount);
        Complete(ctx, player.SomniumId, installId);
    }

    /// <summary>The caller spends practice Thatch on an install; what it counts for is kept by their client for the session.</summary>
    [Reducer]
    public static void SpendPracticeThatch(ReducerContext ctx, long amount)
    {
        Player player = CallerOf(ctx);
        string instance = CallerInstance(ctx);
        if (amount <= 0) throw new Exception("nothing to spend");
        long held = ctx.Db.DevThatch.Key.Find(DevThatchKey(instance, player.SomniumId))?.Amount ?? 0;
        if (held < amount) throw new Exception("not enough practice Thatch");
        SpendPractice(ctx, instance, player.SomniumId, amount);
    }

    /// <summary>Sets what an install needs of one thing; 0 removes the requirement.</summary>
    [Reducer]
    public static void AdminSetInstallable(ReducerContext ctx, string installId, string requiresId, long qty)
    {
        string admin = Admin(ctx);
        if (qty < 0) throw new Exception("negative value");
        string key = installId + "|" + requiresId;
        if (qty == 0)
        {
            ctx.Db.Installable.Key.Delete(key);
            Log.Info($"{admin}: {installId} no longer needs {requiresId}");
            return;
        }
        if (ctx.Db.Installable.Key.Find(key) is { } row)
        {
            row.Qty = qty;
            row.UpdatedAt = ctx.Timestamp;
            ctx.Db.Installable.Key.Update(row);
        }
        else ctx.Db.Installable.Insert(new Installable { Key = key, InstallId = installId, RequiresId = requiresId, Qty = qty, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{admin}: {installId} needs {qty} {requiresId}");
    }

    private static Installable Requirement(ReducerContext ctx, string installId, string requiresId) =>
        ctx.Db.Installable.Key.Find(installId + "|" + requiresId) ?? throw new Exception("not needed");

    private static string InstalledKey(string somniumId, string installId, string requiresId) => somniumId + "|" + installId + "|" + requiresId;

    /// <summary>How much of a requirement a player has put in.</summary>
    private static long Put(ReducerContext ctx, string somniumId, Installable need) =>
        ctx.Db.PlayerInstalled.Key.Find(InstalledKey(somniumId, need.InstallId, need.RequiresId))?.Qty ?? 0;

    private static void Add(ReducerContext ctx, string somniumId, Installable need, long amount)
    {
        string key = InstalledKey(somniumId, need.InstallId, need.RequiresId);
        if (ctx.Db.PlayerInstalled.Key.Find(key) is { } row)
        {
            row.Qty += amount;
            row.UpdatedAt = ctx.Timestamp;
            ctx.Db.PlayerInstalled.Key.Update(row);
        }
        else ctx.Db.PlayerInstalled.Insert(new PlayerInstalled { Key = key, SomniumId = somniumId, InstallId = need.InstallId, RequiresId = need.RequiresId, Qty = amount, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    /// <summary>
    /// How much of a requirement a player needs now. A warehouse bay costs more each time: bay n needs its items
    /// doubled n − 1 times, and its currency × 10 for each two bays before it, × 5 more on an even bay (docs/items.md →
    /// The warehouse). Too large to pay saturates rather than overflowing.
    /// </summary>
    private static long Need(Player player, Installable need) =>
        need.InstallId == WAREHOUSE_BAY ? BayCost(need.RequiresId, need.Qty, player.Bays + 1) : need.Qty;

    private static long BayCost(string requiresId, long baseQty, long bay)
    {
        double cost = ScopeOf(requiresId) == "currency"
            ? baseQty * Math.Pow(10, (bay - 1) / 2) * (bay % 2 == 0 ? 5 : 1)
            : baseQty * Math.Pow(2, bay - 1);
        return cost >= long.MaxValue ? long.MaxValue : (long)cost;
    }

    /// <summary>Whether every requirement of an install is full for a player.</summary>
    private static bool IsFull(ReducerContext ctx, Player player, string installId)
    {
        bool any = false;
        foreach (Installable need in ctx.Db.Installable.InstallId.Filter(installId))
        {
            any = true;
            if (Put(ctx, player.SomniumId, need) < Need(player, need)) return false;
        }
        return any;
    }

    /// <summary>Whether an install can take nothing more: done for good, or every bay built.</summary>
    private static bool IsDone(ReducerContext ctx, Player player, string installId) =>
        installId == WAREHOUSE_BAY ? player.Bays >= MAX_BAYS : IsFull(ctx, player, installId);

    /// <summary>A complete install takes effect: a key.* install writes its key; a warehouse bay adds a bay and starts the next from nothing.</summary>
    private static void Complete(ReducerContext ctx, string somniumId, string installId)
    {
        Player player = ctx.Db.Player.SomniumId.Find(somniumId) ?? throw new Exception("no player");
        if (!IsFull(ctx, player, installId)) return;
        if (installId == WAREHOUSE_BAY)
        {
            player.Bays += 1;
            player.UpdatedAt = ctx.Timestamp;
            ctx.Db.Player.SomniumId.Update(player);
            foreach (PlayerInstalled row in ctx.Db.PlayerInstalled.SomniumId.Filter(somniumId).Where(row => row.InstallId == WAREHOUSE_BAY).ToList())
                ctx.Db.PlayerInstalled.Key.Delete(row.Key);
            Log.Info($"{somniumId}: built warehouse bay {player.Bays}");
            return;
        }
        if (ScopeOf(installId) != "key") return;
        if (ctx.Db.Keys.SomniumId.Filter(somniumId).Any(row => row.Key == installId)) return;
        ctx.Db.Keys.Insert(new Keys { SomniumId = somniumId, Key = installId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{somniumId}: installed {installId}");
    }
}
