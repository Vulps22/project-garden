using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Authentication;
using UnityEngine;
using WebSocketSharp;

namespace Vulps22.Test.GrowAGarden.Persistence
{
    /// <summary>
    /// The connection to Grow a Garden's SpacetimeDB database, over its JSON WebSocket protocol (v1.json.spacetimedb).
    /// Only PersistenceBridge talks to it. See docs/persistence.md.
    ///
    /// Not the official SDK: Somnium compiles world scripts from source and refuses any DLL off its list, so this
    /// speaks the protocol itself with websocket-sharp and Newtonsoft.Json, both on the list. Rows arrive as JSON
    /// objects in the first snapshot and as arrays after it, so each row is kept as an array of its columns, in the
    /// table's order. websocket-sharp raises its events on its own thread; they are queued and handled in Update.
    /// </summary>
    public class SpaceTimeDbClient : MonoBehaviour
    {
        private const string PROTOCOL = "v1.json.spacetimedb";
        private const string TOKEN_KEY = "spacetimedb_token";

        [Tooltip("The SpacetimeDB host, without a scheme. 127.0.0.1:3000 for a local test database (docs/persistence.md).")]
        [SerializeField] private string _host = "maincloud.spacetimedb.com";

        [Tooltip("The database name, as published from stdb/.")]
        [SerializeField] private string _database = "project-garden-0il6w";

        [Tooltip("Seconds between attempts while the database cannot be reached.")]
        [SerializeField] private float _retrySeconds = 5f;

        [Tooltip("Seconds a connection attempt may take before it counts as failed.")]
        [SerializeField] private float _connectTimeoutSeconds = 15f;

        private enum InboundKind { Opened, Message, Error, Closed, Sent }

        private readonly struct Inbound
        {
            public readonly WebSocket Socket;
            public readonly InboundKind Kind;
            public readonly string Text;

            public Inbound(WebSocket socket, InboundKind kind, string text)
            {
                Socket = socket;
                Kind = kind;
                Text = text;
            }
        }

        [Serializable]
        private class TokenRecord
        {
            public string token;
        }

        private readonly object _inboxLock = new object();
        private readonly Queue<Inbound> _inbox = new Queue<Inbound>();
        private readonly Dictionary<string, Dictionary<string, JArray>> _tables = new Dictionary<string, Dictionary<string, JArray>>();
        private readonly Dictionary<uint, (string reducer, float sentAt, Action<bool, string> done)> _pending = new Dictionary<uint, (string, float, Action<bool, string>)>();
        private readonly List<string> _queries = new List<string>();

        private WebSocket _socket;
        private string _token;
        private uint _nextRequestId = 1;
        private float _retryAt = -1f;
        private float _giveUpAt = -1f;

        /// <summary>The identity is known and the first snapshot of every subscribed table has arrived.</summary>
        public bool IsReady { get; private set; }

        /// <summary>This client's database identity (hex), or null before the database has said.</summary>
        public string Identity { get; private set; }

        public event Action Ready;
        public event Action Lost;
        public event Action<string> TableChanged;
        public event Action<string, uint, string> ReducerFailed;

        private void OnEnable()
        {
            PersistenceBridge.Attach(this);
            _token = StorageBridge.Read<TokenRecord>(TOKEN_KEY, gameObject.name)?.token;
            Connect();
        }

        private void OnDisable()
        {
            PersistenceBridge.Detach(this);
            WebSocket socket = _socket;
            _socket = null;
            _retryAt = -1f;
            _giveUpAt = -1f;
            SetLost(false);
            if (socket != null) socket.CloseAsync();
        }

        private void Update()
        {
            while (true)
            {
                Inbound next;
                lock (_inboxLock)
                {
                    if (_inbox.Count == 0) break;
                    next = _inbox.Dequeue();
                }
                if (next.Socket == _socket) Handle(next);
            }

            if (_giveUpAt >= 0f && Time.unscaledTime >= _giveUpAt)
                Drop("no answer within " + _connectTimeoutSeconds + " s");

            if (_retryAt >= 0f && Time.unscaledTime >= _retryAt)
            {
                _retryAt = -1f;
                Connect();
            }
        }

        /// <summary>Adds SQL subscriptions, sent now if connected and on every reconnect.</summary>
        public void Subscribe(IEnumerable<string> queries)
        {
            bool added = false;
            foreach (string query in queries)
            {
                if (_queries.Contains(query)) continue;
                _queries.Add(query);
                added = true;
            }
            if (added && _socket != null && Identity != null) SendSubscribe();
        }

        /// <summary>Every row of a subscribed table, each an array of its columns in the table's order.</summary>
        public IReadOnlyCollection<JArray> Rows(string table) =>
            _tables.TryGetValue(table, out Dictionary<string, JArray> rows) ? rows.Values : (IReadOnlyCollection<JArray>)Array.Empty<JArray>();

        /// <summary>Calls a reducer by its snake_case name. Returns the request id, or 0 when not connected.</summary>
        public uint Call(string reducer, params object[] args) => Call(reducer, null, args);

        /// <summary>Calls a reducer and reports how it ended: committed, or refused with the database's reason.</summary>
        public uint Call(string reducer, Action<bool, string> done, params object[] args)
        {
            if (!IsReady || _socket == null)
            {
                Logger.Warn($"Call() '{gameObject.name}' — '{reducer}' not sent: not connected");
                done?.Invoke(false, "not connected");
                return 0;
            }

            uint id = _nextRequestId++;
            _pending[id] = (reducer, Time.realtimeSinceStartup, done);
            Send(new JObject
            {
                ["CallReducer"] = new JObject
                {
                    ["reducer"] = reducer,
                    ["args"] = new JArray(args).ToString(Formatting.None),
                    ["request_id"] = id,
                    ["flags"] = 0,
                },
            });
            return id;
        }

        private void Connect()
        {
            string scheme = _host.StartsWith("127.0.0.1") || _host.StartsWith("localhost") ? "ws" : "wss";   // a local test database speaks plain websockets
            string url = $"{scheme}://{_host}/v1/database/{_database}/subscribe?compression=None";
            if (!string.IsNullOrEmpty(_token)) url += "&token=" + Uri.EscapeDataString(_token);

            WebSocket socket = new WebSocket(url, PROTOCOL);
            if (scheme == "wss") socket.SslConfiguration.EnabledSslProtocols = SslProtocols.Tls12;
            socket.OnOpen += (_, __) => Enqueue(socket, InboundKind.Opened, null);
            socket.OnMessage += (_, e) => { if (e.IsText) Enqueue(socket, InboundKind.Message, e.Data); };
            socket.OnError += (_, e) => Enqueue(socket, InboundKind.Error, e.Message);
            socket.OnClose += (_, e) => Enqueue(socket, InboundKind.Closed, $"code {e.Code}, clean {e.WasClean}, '{e.Reason}'");
            _socket = socket;
            _outbox.Clear();
            _sending = false;
            Identity = null;
            _giveUpAt = Time.unscaledTime + _connectTimeoutSeconds;

            Logger.Info($"Connect() '{gameObject.name}' — {_host}/{_database}, {(string.IsNullOrEmpty(_token) ? "no saved token (new identity)" : "saved token")}");
            socket.ConnectAsync();
        }

        private void Drop(string why)
        {
            Logger.Warn($"Drop() '{gameObject.name}' — {why}; trying again in {_retrySeconds} s");
            WebSocket socket = _socket;
            _socket = null;
            _giveUpAt = -1f;
            _retryAt = Time.unscaledTime + _retrySeconds;
            SetLost(true);
            if (socket != null) socket.CloseAsync();
        }

        private void Enqueue(WebSocket socket, InboundKind kind, string text)
        {
            lock (_inboxLock) _inbox.Enqueue(new Inbound(socket, kind, text));
        }

        // One send at a time: websocket-sharp's SendAsync runs each on its own thread, and overlapping sends interleave their frames.
        private readonly Queue<string> _outbox = new Queue<string>();
        private bool _sending;

        private void Send(JObject message)
        {
            _outbox.Enqueue(message.ToString(Formatting.None));
            PumpOutbox();
        }

        private void PumpOutbox()
        {
            if (_sending || _socket == null || _outbox.Count == 0) return;
            _sending = true;
            WebSocket socket = _socket;
            socket.SendAsync(_outbox.Dequeue(), sent => Enqueue(socket, InboundKind.Sent, sent ? null : "a message was not sent"));
        }

        private void SendSubscribe()
        {
            if (_queries.Count == 0)
            {
                MarkReady();
                return;
            }
            Send(new JObject
            {
                ["Subscribe"] = new JObject
                {
                    ["query_strings"] = new JArray(_queries),
                    ["request_id"] = _nextRequestId++,
                },
            });
        }

        private void Handle(Inbound inbound)
        {
            switch (inbound.Kind)
            {
                case InboundKind.Opened:
                    Logger.Info($"Handle() '{gameObject.name}' — socket open; waiting for the identity");
                    break;
                case InboundKind.Error:
                    Logger.Warn($"Handle() '{gameObject.name}' — socket error: {inbound.Text}");
                    break;
                case InboundKind.Sent:
                    _sending = false;
                    if (inbound.Text != null) Logger.Warn($"Handle() '{gameObject.name}' — socket error: {inbound.Text}");
                    PumpOutbox();
                    break;
                case InboundKind.Closed:
                    Drop($"socket closed ({inbound.Text})");
                    break;
                case InboundKind.Message:
                    HandleMessage(inbound.Text);
                    break;
            }
        }

        private void HandleMessage(string text)
        {
            JObject message;
            try
            {
                message = JObject.Parse(text);
            }
            catch (JsonException e)
            {
                Logger.Error($"HandleMessage() '{gameObject.name}' — not JSON ({e.Message}): {Clip(text)}");
                return;
            }

            JProperty kind = message.Properties().FirstOrDefault();
            if (kind == null) return;
            JToken body = kind.Value;

            switch (kind.Name)
            {
                case "IdentityToken":
                    OnIdentityToken(body);
                    break;
                case "InitialSubscription":
                    _tables.Clear();
                    ApplyDatabaseUpdate(body["database_update"]);
                    Logger.Info($"HandleMessage() '{gameObject.name}' — subscribed: {string.Join(", ", _tables.Select(t => $"{t.Key} {t.Value.Count}"))}");
                    MarkReady();
                    break;
                case "TransactionUpdate":
                    OnTransactionUpdate(body);
                    break;
                case "TransactionUpdateLight":
                    ApplyDatabaseUpdate(body["update"]);
                    break;
                case "SubscriptionError":
                    Logger.Error($"HandleMessage() '{gameObject.name}' — subscription error: {body["error"]}");
                    break;
                default:
                    Logger.Info($"HandleMessage() '{gameObject.name}' — unhandled '{kind.Name}': {Clip(text)}");
                    break;
            }
        }

        private void OnIdentityToken(JToken body)
        {
            _giveUpAt = -1f;
            Identity = (string)body["identity"]?["__identity__"];
            string token = (string)body["token"];
            bool kept = token == _token;
            if (!kept)
            {
                _token = token;
                StorageBridge.Write(TOKEN_KEY, new TokenRecord { token = token }, gameObject.name);
            }
            Logger.Info($"OnIdentityToken() '{gameObject.name}' — identity {Identity} ({(kept ? "same token as saved" : "new token saved")})");
            SendSubscribe();
        }

        private void MarkReady()
        {
            if (IsReady) return;
            IsReady = true;
            Ready?.Invoke();
        }

        private void OnTransactionUpdate(JToken body)
        {
            JToken call = body["reducer_call"];
            string reducer = (string)call?["reducer_name"];
            uint requestId = (uint?)call?["request_id"] ?? 0;
            bool ours = _pending.TryGetValue(requestId, out var sent) && sent.reducer == reducer;
            string elapsed = ours ? $"{(Time.realtimeSinceStartup - sent.sentAt) * 1000f:0} ms" : "not ours";
            if (ours) _pending.Remove(requestId);

            JToken status = body["status"];
            if (status?["Committed"] is JToken committed)
            {
                Logger.Info($"OnTransactionUpdate() '{gameObject.name}' — '{reducer}' #{requestId} committed, round trip {elapsed}");
                ApplyDatabaseUpdate(committed);
                if (ours) sent.done?.Invoke(true, null);
                return;
            }

            string error = (string)status?["Failed"] ?? status?.ToString(Formatting.None);
            Logger.Warn($"OnTransactionUpdate() '{gameObject.name}' — '{reducer}' #{requestId} failed after {elapsed}: {error}");
            if (ours) sent.done?.Invoke(false, error);
            ReducerFailed?.Invoke(reducer, requestId, error);
        }

        private void ApplyDatabaseUpdate(JToken update)
        {
            if (update?["tables"] is not JArray tables) return;

            foreach (JToken table in tables)
            {
                string name = (string)table["table_name"];
                if (!_tables.TryGetValue(name, out Dictionary<string, JArray> rows))
                    _tables[name] = rows = new Dictionary<string, JArray>();

                foreach (JToken change in table["updates"] ?? new JArray())
                {
                    foreach (JToken deleted in change["deletes"] ?? new JArray())
                        rows.Remove(Key(ToColumns(deleted)));
                    foreach (JToken inserted in change["inserts"] ?? new JArray())
                    {
                        JArray row = ToColumns(inserted);
                        rows[Key(row)] = row;
                    }
                }
                TableChanged?.Invoke(name);
            }
        }

        /// <summary>A row as an array of its columns; the protocol sends each row as a string of JSON, an object or an array.</summary>
        private static JArray ToColumns(JToken encoded)
        {
            JToken row = JToken.Parse((string)encoded);
            return row is JObject columns ? new JArray(columns.Properties().Select(column => column.Value)) : (JArray)row;
        }

        private static string Key(JArray row) => row.ToString(Formatting.None);

        private void SetLost(bool raise)
        {
            var unanswered = new List<Action<bool, string>>();
            foreach (var call in _pending.Values) if (call.done != null) unanswered.Add(call.done);
            _pending.Clear();
            foreach (Action<bool, string> done in unanswered) done(false, "connection lost");
            if (!IsReady) return;
            IsReady = false;
            if (raise) Lost?.Invoke();
        }

        private static string Clip(string text) => text.Length <= 300 ? text : text.Substring(0, 300) + "…";
    }
}
