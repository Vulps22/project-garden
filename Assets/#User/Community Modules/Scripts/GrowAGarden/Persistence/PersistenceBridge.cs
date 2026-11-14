using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using Vulps.GrowAGarden.Ownership;

namespace Vulps.GrowAGarden.Persistence
{
    /// <summary>
    /// The world's one door to the database: nothing outside this folder names SpaceTimeDbClient or SpacetimeDB.
    /// See docs/persistence.md.
    /// </summary>
    public static class PersistenceBridge
    {
        private const string MY_PLAYER = "my_player";
        private const string CONFIG = "config";

        private static readonly List<string> _queries = new List<string> { $"SELECT * FROM {MY_PLAYER}", $"SELECT * FROM {CONFIG}" };

        private static SpaceTimeDbClient _client;
        private static string _joinedAs;

        /// <summary>This player's row: who they are, their Thatch and their warehouse. Not Exists until it has arrived.</summary>
        public static PersistedPlayer LocalPlayer { get; private set; }

        /// <summary>This player's row arrived or changed.</summary>
        public static event Action LocalPlayerChanged;

        /// <summary>Connected, with the identity known and every subscribed table's first rows in.</summary>
        public static bool IsConnected => _client != null && _client.IsReady;

        /// <summary>Raised each time the database becomes reachable: first connect and every reconnect.</summary>
        public static event Action PersistenceConnected;

        /// <summary>Raised when a connection that was up drops. Retries follow on their own.</summary>
        public static event Action PersistenceLost;

        /// <summary>A subscribed table's rows changed; the argument is the table name.</summary>
        public static event Action<string> TableChanged;

        /// <summary>A reducer this client called was refused: reducer, request id, the database's reason.</summary>
        public static event Action<string, uint, string> ReducerFailed;

        /// <summary>Adds SQL subscriptions, kept across reconnects and scene loads; may be called before the client exists.</summary>
        public static void Subscribe(params string[] queries)
        {
            foreach (string query in queries)
                if (!_queries.Contains(query)) _queries.Add(query);
            _client?.Subscribe(queries);
        }

        /// <summary>Every row of a subscribed table, each an array of its columns in the table's order.</summary>
        public static IReadOnlyCollection<JArray> Rows(string table) =>
            _client == null ? Array.Empty<JArray>() : _client.Rows(table);

        /// <summary>Asks the database to run a reducer. Returns the request id, or 0 when not connected.</summary>
        public static uint Call(string reducer, params object[] args) => _client == null ? 0 : _client.Call(reducer, args);

        /// <summary>A world setting as text, or the fallback when the database has not got it.</summary>
        public static string Config(string key, string fallback)
        {
            JArray row = Rows(CONFIG).FirstOrDefault(r => (string)r[0] == key);
            return row == null ? fallback : (string)row[1];
        }

        /// <summary>A world setting as a whole number, or the fallback when it is missing or not a number.</summary>
        public static long ConfigLong(string key, long fallback) =>
            long.TryParse(Config(key, null), out long value) ? value : fallback;

        internal static void Attach(SpaceTimeDbClient client)
        {
            if (_client == client) return;
            if (_client != null) Detach(_client);
            _client = client;
            client.Subscribe(_queries);
            PlayerManager.LocalPlayerJoined -= OnLocalPlayerJoined;
            PlayerManager.LocalPlayerJoined += OnLocalPlayerJoined;
            client.Ready += OnReady;
            client.Lost += OnLost;
            client.TableChanged += OnTableChanged;
            client.ReducerFailed += OnReducerFailed;
        }

        internal static void Detach(SpaceTimeDbClient client)
        {
            if (_client != client) return;
            client.Ready -= OnReady;
            client.Lost -= OnLost;
            client.TableChanged -= OnTableChanged;
            client.ReducerFailed -= OnReducerFailed;
            PlayerManager.LocalPlayerJoined -= OnLocalPlayerJoined;
            _client = null;
            _joinedAs = null;
        }

        private static void OnReady()
        {
            _joinedAs = null;
            Join();
            ReadLocalPlayer();
            PersistenceConnected?.Invoke();
        }

        private static void OnLost()
        {
            _joinedAs = null;
            PersistenceLost?.Invoke();
        }

        private static void OnLocalPlayerJoined(string id, string name) => Join();

        /// <summary>Tells the database which Somnium player this connection is, once both are known.</summary>
        private static void Join()
        {
            PlayerIdentity player = PlayerManager.GetLocalPlayer();
            if (!IsConnected || !player.Exists || _joinedAs == player.Id) return;
            if (Call("join", player.Id, player.Name) == 0) return;
            _joinedAs = player.Id;
            Logger.Info($"Join() 'PersistenceBridge' — joining as '{player.Name}' ({player.Id})");
        }

        private static void OnTableChanged(string table)
        {
            if (table == MY_PLAYER) ReadLocalPlayer();
            TableChanged?.Invoke(table);
        }

        private static void ReadLocalPlayer()
        {
            JArray row = Rows(MY_PLAYER).FirstOrDefault();
            PersistedPlayer now = row == null
                ? PersistedPlayer.None
                : new PersistedPlayer((string)row[0], (string)row[1], (long)row[2], (int)(uint)row[3], (bool)row[4]);
            if (now.Equals(LocalPlayer)) return;
            LocalPlayer = now;
            if (now.Exists) Logger.Info($"ReadLocalPlayer() 'PersistenceBridge' — '{now.Name}' ({now.SomniumId}): {now.Thatch} Thatch, {now.WarehouseSlots} warehouse slots{(now.WarehouseUnlocked ? ", warehouse open" : "")}");
            LocalPlayerChanged?.Invoke();
        }
        private static void OnReducerFailed(string reducer, uint id, string error) => ReducerFailed?.Invoke(reducer, id, error);
    }
}
