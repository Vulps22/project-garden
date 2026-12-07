using SpacetimeDB;

/// <summary>
/// Practice Thatch (docs/dev-tools.md → Practice Thatch): what dev items earn stays in the instance they earned it in and goes
/// when it closes. Never in Player.Thatch, never in the ThatchLog.
/// </summary>
public static partial class Module
{
    /// <summary>One player's practice Thatch in one instance.</summary>
    [Table(Accessor = "DevThatch")]
    public partial struct DevThatch
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public string SomniumId;
        public long Amount;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>A seed in one instance that is a dev item: from the Developer Market, or bought with practice Thatch.</summary>
    [Table(Accessor = "DevSeed")]
    public partial struct DevSeed
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public uint SeedNetId;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>The master spawned a seed from the Developer Market: it is a dev item for as long as it lives.</summary>
    [Reducer]
    public static void MarkDevSeed(ReducerContext ctx, uint seedNetId)
    {
        CallerOf(ctx);
        AddDevSeed(ctx, CallerInstance(ctx), seedNetId);
    }

    /// <summary>The caller sold a dev item: paid in practice Thatch, checked as a real sale is.</summary>
    [Reducer]
    public static void SellDev(ReducerContext ctx, string seedId, long value)
    {
        Player player = CallerOf(ctx);
        string instance = CallerInstance(ctx);
        Crop crop = ctx.Db.Crop.SeedId.Find(seedId) ?? throw new Exception($"no crop '{seedId}'");
        if (value < 0 || value > SellCap(ctx, crop)) throw new Exception($"value {value} outside 0-{SellCap(ctx, crop)}");
        string key = DevThatchKey(instance, player.SomniumId);
        if (ctx.Db.DevThatch.Key.Find(key) is { } row)
        {
            row.Amount += value;
            row.UpdatedAt = ctx.Timestamp;
            ctx.Db.DevThatch.Key.Update(row);
        }
        else ctx.Db.DevThatch.Insert(new DevThatch { Key = key, InstanceId = instance, SomniumId = player.SomniumId, Amount = value, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    /// <summary>Every dev seed in the caller's instance, so each client knows which seeds pay practice Thatch.</summary>
    [View(Accessor = "MyDevSeeds", Public = true)]
    public static List<DevSeed> MyDevSeeds(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<DevSeed>();
        return ctx.Db.DevSeed.InstanceId.Filter(InstanceOf(login.Room)).ToList();
    }

    private static string DevThatchKey(string instance, string somniumId) => instance + "|" + somniumId;

    private static string DevSeedKey(string instance, uint seedNetId) => instance + "|" + seedNetId;

    private static void AddDevSeed(ReducerContext ctx, string instance, uint seedNetId)
    {
        if (seedNetId == 0 || ctx.Db.DevSeed.Key.Find(DevSeedKey(instance, seedNetId)) is not null) return;
        ctx.Db.DevSeed.Insert(new DevSeed { Key = DevSeedKey(instance, seedNetId), InstanceId = instance, SeedNetId = seedNetId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    private static bool IsDevSeed(ReducerContext ctx, string instance, uint seedNetId) =>
        ctx.Db.DevSeed.Key.Find(DevSeedKey(instance, seedNetId)) is not null;

    /// <summary>Spends up to the price from the player's practice Thatch in the instance; returns what is left to pay for real.</summary>
    private static long SpendPractice(ReducerContext ctx, string instance, string somniumId, long price)
    {
        if (ctx.Db.DevThatch.Key.Find(DevThatchKey(instance, somniumId)) is not { } row || row.Amount <= 0) return price;
        long spent = Math.Min(row.Amount, price);
        row.Amount -= spent;
        row.UpdatedAt = ctx.Timestamp;
        ctx.Db.DevThatch.Key.Update(row);
        return price - spent;
    }

    private static void CloseDev(ReducerContext ctx, string instance)
    {
        foreach (string key in ctx.Db.DevThatch.InstanceId.Filter(instance).Select(row => row.Key).ToList()) ctx.Db.DevThatch.Key.Delete(key);
        foreach (string key in ctx.Db.DevSeed.InstanceId.Filter(instance).Select(row => row.Key).ToList()) ctx.Db.DevSeed.Key.Delete(key);
    }
}
