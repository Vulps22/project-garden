using SpacetimeDB;

/// <summary>
/// Items found on islands (docs/items.md → The design): a buy point socket the world seed gives an item instead of a
/// buy point has a row here per instance, made by whichever client loaded the island first. The master spawns its item
/// once; spawned is spawned for good, so a found item never comes back in that instance.
/// </summary>
public static partial class Module
{
    /// <summary>One loot socket in one instance: the item the seed put there, where it is, and the item the master spawned.</summary>
    [Table(Accessor = "Loot")]
    public partial struct Loot
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public string SocketId;
        public string ItemId;
        public uint ItemNetId;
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

    /// <summary>A loot socket the caller's instance has no row for yet: its item, which must be loot, and its pose.</summary>
    [Reducer]
    public static void RegisterLoot(ReducerContext ctx, string socketId, string itemId, double x, double y, double z, double qx, double qy, double qz, double qw)
    {
        string instance = CallerInstance(ctx);
        string key = instance + "|" + socketId;
        if (ctx.Db.Loot.Key.Find(key) is not null) return;
        if (ctx.Db.Lootable.Id.Find(itemId) is null) throw new Exception($"'{itemId}' is not loot");
        ctx.Db.Loot.Insert(new Loot { Key = key, InstanceId = instance, SocketId = socketId, ItemId = itemId, ItemNetId = 0, X = x, Y = y, Z = z, QX = qx, QY = qy, QZ = qz, QW = qw, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    /// <summary>The master spawned a loot socket's item: it is never spawned again in this instance.</summary>
    [Reducer]
    public static void LootSpawned(ReducerContext ctx, string socketId, uint itemNetId)
    {
        string key = CallerInstance(ctx) + "|" + socketId;
        if (ctx.Db.Loot.Key.Find(key) is not { } loot) throw new Exception($"no loot at {socketId}");
        if (loot.ItemNetId != 0) throw new Exception("already spawned");
        loot.ItemNetId = itemNetId;
        loot.UpdatedAt = ctx.Timestamp;
        ctx.Db.Loot.Key.Update(loot);
    }

    /// <summary>The caller's instance's loot sockets.</summary>
    [View(Accessor = "MyLoot", Public = true)]
    public static List<Loot> MyLoot(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<Loot>();
        return ctx.Db.Loot.InstanceId.Filter(InstanceOf(login.Room)).ToList();
    }

    /// <summary>Sets an item's share of the socket roll; 0 takes it out of the loot.</summary>
    [Reducer]
    public static void AdminSetLootable(ReducerContext ctx, string itemId, double spawnWeight)
    {
        string admin = Admin(ctx);
        if (spawnWeight < 0) throw new Exception("negative value");
        if (ctx.Db.Item.Id.Find(itemId) is null) throw new Exception($"no item '{itemId}'");
        if (spawnWeight == 0)
        {
            ctx.Db.Lootable.Id.Delete(itemId);
            Log.Info($"{admin}: {itemId} no longer loot");
            return;
        }
        if (ctx.Db.Lootable.Id.Find(itemId) is { } loot)
        {
            loot.SpawnWeight = spawnWeight;
            loot.UpdatedAt = ctx.Timestamp;
            ctx.Db.Lootable.Id.Update(loot);
        }
        else ctx.Db.Lootable.Insert(new Lootable { Id = itemId, SpawnWeight = spawnWeight, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{admin}: {itemId} is loot at weight {spawnWeight}");
    }

    private static void CloseLoot(ReducerContext ctx, string instance)
    {
        foreach (string key in ctx.Db.Loot.InstanceId.Filter(instance).Select(loot => loot.Key).ToList()) ctx.Db.Loot.Key.Delete(key);
    }
}
