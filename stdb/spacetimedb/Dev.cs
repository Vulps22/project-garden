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

    /// <summary>An item in one instance that is a dev item: from the Developer Market, bought with practice Thatch, or grown from either.</summary>
    [Table(Accessor = "DevItem")]
    public partial struct DevItem
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public uint NetId;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>The master made a dev item (the Developer Market, dev produce, the grow wand): it is one for as long as it lives.</summary>
    [Reducer]
    public static void MarkDevItem(ReducerContext ctx, uint netId)
    {
        CallerOf(ctx);
        AddDevItem(ctx, CallerInstance(ctx), netId);
    }

    /// <summary>Every dev item in the caller's instance, so each client knows which items pay practice Thatch.</summary>
    [View(Accessor = "MyDevItems", Public = true)]
    public static List<DevItem> MyDevItems(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<DevItem>();
        return ctx.Db.DevItem.InstanceId.Filter(InstanceOf(login.Room)).ToList();
    }

    private static string DevThatchKey(string instance, string somniumId) => instance + "|" + somniumId;

    private static string DevItemKey(string instance, uint netId) => instance + "|" + netId;

    private static void AddDevItem(ReducerContext ctx, string instance, uint netId)
    {
        if (netId == 0 || ctx.Db.DevItem.Key.Find(DevItemKey(instance, netId)) is not null) return;
        ctx.Db.DevItem.Insert(new DevItem { Key = DevItemKey(instance, netId), InstanceId = instance, NetId = netId, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    private static bool IsDevItem(ReducerContext ctx, string instance, uint netId) =>
        netId != 0 && ctx.Db.DevItem.Key.Find(DevItemKey(instance, netId)) is not null;

    /// <summary>Pays a player practice Thatch in the instance.</summary>
    private static void AddPractice(ReducerContext ctx, string instance, string somniumId, long amount)
    {
        string key = DevThatchKey(instance, somniumId);
        if (ctx.Db.DevThatch.Key.Find(key) is { } row)
        {
            row.Amount += amount;
            row.UpdatedAt = ctx.Timestamp;
            ctx.Db.DevThatch.Key.Update(row);
        }
        else ctx.Db.DevThatch.Insert(new DevThatch { Key = key, InstanceId = instance, SomniumId = somniumId, Amount = amount, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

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
        foreach (string key in ctx.Db.DevItem.InstanceId.Filter(instance).Select(row => row.Key).ToList()) ctx.Db.DevItem.Key.Delete(key);
    }
}
