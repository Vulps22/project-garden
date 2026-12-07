using SpacetimeDB;

public static partial class Module
{
    /// <summary>
    /// One use, Vulps only (docs/items.md, 2026-12): empties every table but islands, logins, config and the trim
    /// schedule, and puts every player back to the starting balance with no bays, so the item tables start clean.
    /// </summary>
    [Reducer]
    public static void ResetForItems(ReducerContext ctx)
    {
        Vulps(ctx);
        int rows = 0;
        foreach (var row in ctx.Db.Crop.Iter().ToList()) { ctx.Db.Crop.Delete(row); rows++; }
        foreach (var row in ctx.Db.Keys.Iter().ToList()) { ctx.Db.Keys.Delete(row); rows++; }
        foreach (var row in ctx.Db.Warehouse.Iter().ToList()) { ctx.Db.Warehouse.Delete(row); rows++; }
        foreach (var row in ctx.Db.AlmanacEntry.Iter().ToList()) { ctx.Db.AlmanacEntry.Delete(row); rows++; }
        foreach (var row in ctx.Db.ThatchLog.Iter().ToList()) { ctx.Db.ThatchLog.Delete(row); rows++; }
        foreach (var row in ctx.Db.RestockTimer.Iter().ToList()) { ctx.Db.RestockTimer.Delete(row); rows++; }
        foreach (var row in ctx.Db.Instance.Iter().ToList()) { ctx.Db.Instance.Delete(row); rows++; }
        foreach (var row in ctx.Db.BuyPoint.Iter().ToList()) { ctx.Db.BuyPoint.Delete(row); rows++; }
        foreach (var row in ctx.Db.PlotRelease.Iter().ToList()) { ctx.Db.PlotRelease.Delete(row); rows++; }
        foreach (var row in ctx.Db.PlantSlot.Iter().ToList()) { ctx.Db.PlantSlot.Delete(row); rows++; }
        foreach (var row in ctx.Db.PlotAccess.Iter().ToList()) { ctx.Db.PlotAccess.Delete(row); rows++; }
        foreach (var row in ctx.Db.Plot.Iter().ToList()) { ctx.Db.Plot.Delete(row); rows++; }
        foreach (var row in ctx.Db.DevThatch.Iter().ToList()) { ctx.Db.DevThatch.Delete(row); rows++; }
        foreach (var row in ctx.Db.DevSeed.Iter().ToList()) { ctx.Db.DevSeed.Delete(row); rows++; }
        long start = ConfigLong(ctx, STARTING_BALANCE, 10);
        int players = 0;
        foreach (Player player in ctx.Db.Player.Iter().ToList())
        {
            Player reset = player;
            reset.Thatch = start;
            reset.Bays = 0;
            reset.UpdatedAt = ctx.Timestamp;
            ctx.Db.Player.SomniumId.Update(reset);
            players++;
        }
        Log.Info($"reset for items: {rows} rows deleted, {players} players back to {start} Thatch and no bays");
    }
}
