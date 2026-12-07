using SpacetimeDB;

/// <summary>
/// The 2026-12 items reset, step 2 of 3 (docs/items.md → The tables): published after reset_for_items has emptied every
/// other table, it keeps only the tables that still hold rows, so the emptied ones can come back in their new shape in
/// step 3 (stdb/spacetimedb). Never left published: step 3 follows at once.
/// </summary>
public static partial class Module
{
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

    /// <summary>One island type the field may place (docs/persistence.md → Islands).</summary>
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
        public long PublishedAtMs;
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

    /// <summary>Which player a database identity is.</summary>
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

    /// <summary>Runs TrimThatchLog once a day.</summary>
    [Table(Accessor = "ThatchLogTrim", Scheduled = "TrimThatchLog", ScheduledAt = "ScheduledAt")]
    public partial struct ThatchLogTrim
    {
        [PrimaryKey]
        [AutoInc]
        public ulong ScheduledId;
        public ScheduleAt ScheduledAt;
    }

    /// <summary>Deletes a purged island's row.</summary>
    [Reducer]
    public static void PurgeIsland(ReducerContext ctx, IslandPurge purge)
    {
        if (!ctx.SenderAuth.IsInternal) throw new Exception("the scheduler's alone");
        ctx.Db.Island.IslandId.Delete(purge.IslandId);
        Log.Info($"island {purge.IslandId} purged");
    }

    /// <summary>The audit log is gone in this step, so there is nothing to trim.</summary>
    [Reducer]
    public static void TrimThatchLog(ReducerContext ctx, ThatchLogTrim timer)
    {
        if (!ctx.SenderAuth.IsInternal) throw new Exception("the scheduler's alone");
    }
}
