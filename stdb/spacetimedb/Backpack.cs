using SpacetimeDB;

/// <summary>
/// The backpack (docs/items.md → The backpack): a small warehouse worn on the back for one session. One row per item in a
/// bubble, per player and instance; written as an item goes in, removed as it comes out, and cleared with the player's
/// Plot. One bag is a 3 × 3 grid; each further bag, installed at the coatrack, makes it one wider and one taller.
/// </summary>
public static partial class Module
{
    private static readonly string[] BAG_KEYS = { "key.backpack", "key.backpack.2", "key.backpack.3" };

    /// <summary>One item in one bubble of a player's backpack in one instance: the bubble by its slot (row × side + column).</summary>
    [Table(Accessor = "Backpack")]
    public partial struct Backpack
    {
        [PrimaryKey]
        public string Key;
        [SpacetimeDB.Index.BTree]
        public string SomniumId;
        [SpacetimeDB.Index.BTree]
        public string InstanceId;
        public uint Slot;
        public string ItemId;
        public double Scale;
        public Timestamp CreatedAt;
        public Timestamp UpdatedAt;
    }

    /// <summary>The caller puts an item in a free bubble of their own backpack, in the instance they are in.</summary>
    [Reducer]
    public static void BackpackPut(ReducerContext ctx, uint slot, string itemId, double scale, uint netId)
    {
        Player player = CallerOf(ctx);
        string instance = CallerInstance(ctx);
        uint bags = Bags(ctx, player.SomniumId);
        if (bags == 0) throw new Exception("no backpack");
        uint side = bags + 2;
        if (slot >= side * side) throw new Exception("no such bubble");
        if (IsDevItem(ctx, instance, netId)) throw new Exception("dev item");
        if (!IsStorable(ctx, itemId)) throw new Exception("not storable");
        if (ctx.Db.Seed.Id.Find(itemId) is { Singleton: true }) throw new Exception("singleton");
        if (PlantOf(ctx, itemId) is { UpgradeBonus: > 0 }) throw new Exception("upgrade seed");
        if (scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale)) throw new Exception("bad scale");
        string key = BackpackKey(player.SomniumId, instance, slot);
        if (ctx.Db.Backpack.Key.Find(key) is not null) throw new Exception("bubble taken");
        ctx.Db.Backpack.Insert(new Backpack { Key = key, SomniumId = player.SomniumId, InstanceId = instance, Slot = slot, ItemId = itemId, Scale = scale, CreatedAt = ctx.Timestamp, UpdatedAt = ctx.Timestamp });
    }

    /// <summary>The caller takes an item out of a bubble of their own backpack, in the instance they are in.</summary>
    [Reducer]
    public static void BackpackTake(ReducerContext ctx, uint slot)
    {
        Player player = CallerOf(ctx);
        string key = BackpackKey(player.SomniumId, CallerInstance(ctx), slot);
        if (ctx.Db.Backpack.Key.Find(key) is null) throw new Exception("bubble empty");
        ctx.Db.Backpack.Key.Delete(key);
    }

    /// <summary>The caller's own backpack in the instance they are in, and nobody else's.</summary>
    [View(Accessor = "MyBackpack", Public = true)]
    public static List<Backpack> MyBackpack(ViewContext ctx)
    {
        if (ctx.Db.Login.Identity.Find(ctx.Sender) is not { } login || login.Room.Length == 0) return new List<Backpack>();
        string instance = InstanceOf(login.Room);
        return ctx.Db.Backpack.SomniumId.Filter(login.SomniumId).Where(row => row.InstanceId == instance).ToList();
    }

    private static string BackpackKey(string somniumId, string instance, uint slot) => somniumId + "|" + instance + "|" + slot;

    /// <summary>How many bags a player has installed, counting from the first: a later bag is never installed without the one before.</summary>
    private static uint Bags(ReducerContext ctx, string somniumId)
    {
        HashSet<string> keys = new HashSet<string>(ctx.Db.Keys.SomniumId.Filter(somniumId).Select(row => row.Key));
        uint bags = 0;
        while (bags < BAG_KEYS.Length && keys.Contains(BAG_KEYS[bags])) bags++;
        return bags;
    }

    /// <summary>Whether an install may be worked on yet: a further bag only once the bag before it is installed.</summary>
    private static bool IsOpenTo(ReducerContext ctx, Player player, string installId)
    {
        int bag = Array.IndexOf(BAG_KEYS, installId);
        return bag <= 0 || Bags(ctx, player.SomniumId) >= bag;
    }

    /// <summary>Clears a departed player's backpack in one instance, with their Plot.</summary>
    private static void ClearBackpack(ReducerContext ctx, string somniumId, string instance)
    {
        foreach (string key in ctx.Db.Backpack.SomniumId.Filter(somniumId).Where(row => row.InstanceId == instance).Select(row => row.Key).ToList())
            ctx.Db.Backpack.Key.Delete(key);
    }
}
