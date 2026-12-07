using SpacetimeDB;

/// <summary>What the admin panel (stdb/admin) may change. Each reducer is for the owner's CLI identity, or Vulps in the world.</summary>
public static partial class Module
{
    private static readonly Identity OWNER = Identity.FromHexString("c200f3d0caefabc4adb6fc7c15f89f7d9b1c58fea1d9bb72650789c76cc4ef57");

    [Reducer]
    public static void AdminGrantKey(ReducerContext ctx, string somniumId, string key)
    {
        string admin = Admin(ctx);
        AdminPlayer(ctx, somniumId);
        if (string.IsNullOrWhiteSpace(key)) throw new Exception("no key");
        if (ctx.Db.Keys.SomniumId.Filter(somniumId).Any(row => row.Key == key)) return;
        ctx.Db.Keys.Insert(new Keys { SomniumId = somniumId, Key = key, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{admin}: gave {somniumId} the {key} key");
    }

    [Reducer]
    public static void AdminRevokeKey(ReducerContext ctx, string somniumId, string key)
    {
        string admin = Admin(ctx);
        foreach (Keys row in ctx.Db.Keys.SomniumId.Filter(somniumId).Where(row => row.Key == key).ToList())
            ctx.Db.Keys.Delete(row);
        Log.Info($"{admin}: took the {key} key from {somniumId}");
    }

    [Reducer]
    public static void AdminSetBays(ReducerContext ctx, string somniumId, uint bays)
    {
        string admin = Admin(ctx);
        Player player = AdminPlayer(ctx, somniumId);
        player.Bays = bays;
        player.UpdatedAt = ctx.Timestamp;
        ctx.Db.Player.SomniumId.Update(player);
        Log.Info($"{admin}: {somniumId} has {bays} bays");
    }

    [Reducer]
    public static void AdminSetCanCreate(ReducerContext ctx, string somniumId, bool canCreate)
    {
        string admin = Admin(ctx);
        Player player = AdminPlayer(ctx, somniumId);
        player.CanCreate = canCreate;
        player.UpdatedAt = ctx.Timestamp;
        ctx.Db.Player.SomniumId.Update(player);
        Log.Info($"{admin}: {somniumId} {(canCreate ? "may" : "may not")} create islands");
    }

    /// <summary>Gives (or, negative, takes) Thatch, logged in the audit as "admin" with the note in the room column.</summary>
    [Reducer]
    public static void AdminAdjustThatch(ReducerContext ctx, string somniumId, long amount, string note)
    {
        string admin = Admin(ctx);
        Player player = AdminPlayer(ctx, somniumId);
        if (amount == 0) return;
        if (player.Thatch + amount < 0) throw new Exception($"{player.Name} has only {player.Thatch} Thatch");
        Change(ctx, player, amount, "admin", "", note);
        Log.Info($"{admin}: {amount:+#;-#} Thatch to {somniumId} ({note})");
    }

    [Reducer]
    public static void AdminSetConfig(ReducerContext ctx, string key, string value)
    {
        string admin = Admin(ctx);
        if (string.IsNullOrWhiteSpace(key)) throw new Exception("no key");
        if (ctx.Db.Config.Key.Find(key) is { } row)
        {
            row.Value = value;
            row.UpdatedAt = ctx.Timestamp;
            ctx.Db.Config.Key.Update(row);
        }
        else ctx.Db.Config.Insert(new Config { Key = key, Value = value, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{admin}: config {key} = {value}");
    }

    [Reducer]
    public static void AdminDeleteConfig(ReducerContext ctx, string key)
    {
        string admin = Admin(ctx);
        if (ctx.Db.Config.Key.Delete(key)) Log.Info($"{admin}: config {key} removed");
    }

    /// <summary>A seed's price, spawn weight and visibility; a singleton made available again comes home from the instance it was sent to.</summary>
    [Reducer]
    public static void AdminSetSeed(ReducerContext ctx, string seedId, long buyPrice, double spawnWeight, bool isPublic, bool available)
    {
        string admin = Admin(ctx);
        SeedRow seed = ctx.Db.Seed.Id.Find(seedId) ?? throw new Exception($"no seed '{seedId}'");
        Buyable buyable = ctx.Db.Buyable.Id.Find(seedId) ?? throw new Exception($"'{seedId}' is not buyable");
        if (buyPrice < 0 || spawnWeight < 0) throw new Exception("negative value");
        buyable.Price = buyPrice;
        buyable.SpawnWeight = spawnWeight;
        buyable.IsPublic = isPublic;
        buyable.UpdatedAt = ctx.Timestamp;
        ctx.Db.Buyable.Id.Update(buyable);
        if (available && !seed.Available) seed.SentTo = "";
        seed.Available = available;
        seed.UpdatedAt = ctx.Timestamp;
        ctx.Db.Seed.Id.Update(seed);
        Log.Info($"{admin}: seed {seedId} buy {buyPrice}, weight {spawnWeight}, {(isPublic ? "public" : "hidden")}, {(available ? "available" : "out")}");
    }

    /// <summary>What a sell point pays for an item; 0 makes it unsellable.</summary>
    [Reducer]
    public static void AdminSetSellable(ReducerContext ctx, string itemId, long price)
    {
        string admin = Admin(ctx);
        if (price < 0) throw new Exception("negative value");
        if (price == 0)
        {
            ctx.Db.Sellable.Id.Delete(itemId);
            Log.Info($"{admin}: {itemId} no longer sellable");
            return;
        }
        if (ctx.Db.Sellable.Id.Find(itemId) is { } sale)
        {
            sale.Price = price;
            sale.UpdatedAt = ctx.Timestamp;
            ctx.Db.Sellable.Id.Update(sale);
        }
        else ctx.Db.Sellable.Insert(new Sellable { Id = itemId, Price = price, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
        Log.Info($"{admin}: {itemId} sells for {price}");
    }

    /// <summary>An item's share of the island socket roll; 0 takes it out of the loot.</summary>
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

    [Reducer]
    public static void AdminSetReported(ReducerContext ctx, ulong islandId, bool reported)
    {
        string admin = Admin(ctx);
        Island island = ctx.Db.Island.IslandId.Find(islandId) ?? throw new Exception($"no island {islandId}");
        island.Reported = reported;
        island.UpdatedAt = ctx.Timestamp;
        ctx.Db.Island.IslandId.Update(island);
        Log.Info($"{admin}: island {islandId} '{island.Name}' {(reported ? "reported" : "cleared")}");
    }

    /// <summary>Deletes an island as its uploader would: seeds from the next midnight leave it out, and the row goes 48 hours later.</summary>
    [Reducer]
    public static void AdminDeleteIsland(ReducerContext ctx, ulong islandId)
    {
        string admin = Admin(ctx);
        Island island = ctx.Db.Island.IslandId.Find(islandId) ?? throw new Exception($"no island {islandId}");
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
        Log.Info($"{admin}: deleted island {islandId} '{island.Name}'");
    }

    /// <summary>Who is acting, for the log: the owner's CLI, or Vulps in the world. Refuses anyone else.</summary>
    private static string Admin(ReducerContext ctx)
    {
        if (ctx.Sender == OWNER) return "admin panel";
        return Vulps(ctx).Name;
    }

    private static Player AdminPlayer(ReducerContext ctx, string somniumId) =>
        ctx.Db.Player.SomniumId.Find(somniumId) ?? throw new Exception($"no player {somniumId}");
}
