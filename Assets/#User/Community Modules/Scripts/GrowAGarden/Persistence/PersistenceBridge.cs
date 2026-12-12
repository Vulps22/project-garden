using Fusion;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Persistence
{
    /// <summary>
    /// The world's one door to the database: nothing outside this folder names SpaceTimeDbClient or SpacetimeDB.
    /// See docs/persistence.md.
    /// </summary>
    public static class PersistenceBridge
    {
        private const string MY_PLAYER = "my_player";
        private const string CONFIG = "config";
        private const string ROOM_PLAYERS = "room_players";
        private const string MY_KEYS = "my_keys";
        private const string MY_DEV_ITEMS = "my_dev_items";
        private const string MY_INSTALLED = "my_installed";

        private static readonly List<string> _queries = new List<string> { $"SELECT * FROM {MY_PLAYER}", $"SELECT * FROM {CONFIG}", $"SELECT * FROM {ROOM_PLAYERS}", $"SELECT * FROM {MY_KEYS}", $"SELECT * FROM {MY_DEV_ITEMS}", $"SELECT * FROM {MY_INSTALLED}" };
        private static readonly List<(string somniumId, string name, long thatch)> _roomPlayers = new List<(string, string, long)>();

        private static SpaceTimeDbClient _client;
        private static string _joinedAs;

        /// <summary>This player's row: who they are, their Thatch and their warehouse bays. Not Exists until it has arrived.</summary>
        public static PersistedPlayer LocalPlayer { get; private set; }

        /// <summary>Whether this player holds a key ("key.warehouse"): a row in the keys table.</summary>
        public static bool HasKey(string key) => Rows(MY_KEYS).Any(row => (string)row[1] == key);

        /// <summary>Whether an item in this room is a dev item (Developer Market, bought with practice Thatch, or grown from either).</summary>
        public static bool IsDevItem(uint netId) => netId != 0 && Rows(MY_DEV_ITEMS).Any(row => (uint)(long)row[2] == netId);

        /// <summary>This player was given a key or lost one.</summary>
        public static event Action KeysChanged;

        /// <summary>How much of one requirement of an install this player has put in, saved between sessions.</summary>
        public static long Installed(string installId, string requiresId)
        {
            JArray row = Rows(MY_INSTALLED).FirstOrDefault(r => (string)r[2] == installId && (string)r[3] == requiresId);
            return row == null ? 0 : (long)row[4];
        }

        /// <summary>This player's saved install progress changed.</summary>
        public static event Action InstalledChanged;

        /// <summary>This player's row arrived or changed.</summary>
        public static event Action LocalPlayerChanged;

        /// <summary>Everyone connected in this room, this player included: Somnium id, name, Thatch.</summary>
        public static IReadOnlyList<(string somniumId, string name, long thatch)> RoomPlayers => _roomPlayers;

        /// <summary>Someone in this room joined, left, or their Thatch changed.</summary>
        public static event Action RoomPlayersChanged;

        /// <summary>The Photon room this client is in, or empty before Fusion has one.</summary>
        public static string Room
        {
            get
            {
                SessionInfo session = SceneNetworking.NetworkRunnerRef == null ? null : SceneNetworking.NetworkRunnerRef.SessionInfo;
                return session != null && session.IsValid ? session.Name : string.Empty;
            }
        }

        /// <summary>Pays for the seed in a buy point. done: whether it was paid, and the database's reason if not ("wrong seed", "cannot afford").</summary>
        public static void Buy(string buyPointId, uint itemNetId, string itemId, Action<bool, string> done)
        {
            if (_client == null) { done?.Invoke(false, "not connected"); return; }
            _client.Call("buy", done, buyPointId, itemNetId, itemId, Room);
        }

        /// <summary>The join naming this room has committed: views filtered by room now show this instance.</summary>
        public static bool InRoom { get; private set; }

        /// <summary>Raised when InRoom becomes true.</summary>
        public static event Action RoomJoined;

        /// <summary>
        /// Asks the database to buy an item: it refuses anything it does not mark sellable, prices it, and pays real
        /// Thatch, or practice Thatch for a dev item. done: whether it was paid, and the database's reason if not.
        /// </summary>
        public static void SellItem(string itemId, uint netId, int value, Action<bool, string> done)
        {
            if (_client == null) { done?.Invoke(false, "not connected"); return; }
            _client.Call("sell_item", done, itemId, netId, (long)value, Room);
        }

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

        /// <summary>Asks the database to run a reducer and reports how it ended: committed, or refused with the database's reason.</summary>
        public static uint Call(string reducer, Action<bool, string> done, params object[] args)
        {
            if (_client == null) { done?.Invoke(false, "not connected"); return 0; }
            return _client.Call(reducer, done, args);
        }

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
            WorldBridge.NetworkReady -= Join;
            WorldBridge.NetworkReady += Join;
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
            WorldBridge.NetworkReady -= Join;
            _client = null;
            _joinedAs = null;
            InRoom = false;
        }

        private static void OnReady()
        {
            _joinedAs = null;
            InRoom = false;
            Join();
            ReadLocalPlayer();
            ReadRoomPlayers();
            PersistenceConnected?.Invoke();
        }

        private static void OnLost()
        {
            _joinedAs = null;
            InRoom = false;
            PersistenceLost?.Invoke();
        }

        private static void OnLocalPlayerJoined(string id, string name) => Join();

        /// <summary>Tells the database which Somnium player this connection is and which room it is in; again when the room becomes known.</summary>
        private static void Join()
        {
            PlayerIdentity player = PlayerManager.GetLocalPlayer();
            string room = Room;
            string joinedAs = player.Id + "|" + room;
            if (!IsConnected || !player.Exists || _joinedAs == joinedAs) return;
            uint sent = Call("join", (joined, why) =>
            {
                if (!joined || room.Length == 0 || _joinedAs != joinedAs) return;
                InRoom = true;
                RoomJoined?.Invoke();
            }, player.Id, player.Name, room);
            if (sent == 0) return;
            _joinedAs = joinedAs;
            Logger.Info($"Join() 'PersistenceBridge' — joining as '{player.Name}' ({player.Id}), room '{room}'");
        }

        private static void OnTableChanged(string table)
        {
            if (table == MY_PLAYER) ReadLocalPlayer();
            else if (table == ROOM_PLAYERS) ReadRoomPlayers();
            else if (table == MY_KEYS) KeysChanged?.Invoke();
            else if (table == MY_INSTALLED) InstalledChanged?.Invoke();
            TableChanged?.Invoke(table);
        }

        private static void ReadRoomPlayers()
        {
            _roomPlayers.Clear();
            foreach (JArray row in Rows(ROOM_PLAYERS)) _roomPlayers.Add(((string)row[0], (string)row[1], (long)row[2]));
            RoomPlayersChanged?.Invoke();
        }

        private static void ReadLocalPlayer()
        {
            JArray row = Rows(MY_PLAYER).FirstOrDefault();
            PersistedPlayer now = row == null
                ? PersistedPlayer.None
                : new PersistedPlayer((string)row[0], (string)row[1], (long)row[2], (int)(uint)row[3]);
            if (now.Equals(LocalPlayer)) return;
            LocalPlayer = now;
            if (now.Exists) Logger.Info($"ReadLocalPlayer() 'PersistenceBridge' — '{now.Name}' ({now.SomniumId}): {now.Thatch} Thatch, {now.Bays} bays");
            LocalPlayerChanged?.Invoke();
        }
        private static void OnReducerFailed(string reducer, uint id, string error) => ReducerFailed?.Invoke(reducer, id, error);
    }
}
