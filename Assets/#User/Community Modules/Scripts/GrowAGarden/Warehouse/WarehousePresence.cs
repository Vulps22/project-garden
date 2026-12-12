using System.Collections.Generic;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Warehouse
{
    /// <summary>
    /// A player inside their warehouse is somewhere nobody else can see (docs/warehouse-interior.md), walking the void behind
    /// the shed. Their client says so; every other client hides that player's rig and avatar until they come out. Renderers
    /// are hidden with forceRenderingOff, as Somnium's RemoteAvatarHider does: the client switches renderers on and off itself
    /// (culling far or unseen avatars), so their enabled flag is not ours to hold. The rig and avatar are looked up again every
    /// half second (an avatar switched or an outfit changed while hidden), and what the client turned back on is turned off
    /// again every frame. The player's own client never hides anything of theirs.
    /// </summary>
    public class WarehousePresence : MonoBehaviour
    {
        private const byte INSIDE_ID = 29;   // anyone -> all: somnium id, inside (1) or out (0)
        private const float REFRESH_SECONDS = 0.5f;

        [Tooltip("SceneManager's messenger. Message id 29 on it; WarehouseCourier has 27-28.")]
        [SerializeField] private NetworkMessenger _bridge;

        private static WarehousePresence _instance;
        private static bool _localInside;

        private class Hidden
        {
            public Transform Root { get; set; }
            public Transform Avatar { get; set; }   // the visible avatar, which Somnium keeps apart from the rig
            public bool Warned { get; set; }
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public readonly HashSet<Renderer> SwitchedOff = new HashSet<Renderer>();
            public readonly HashSet<Collider> Colliders = new HashSet<Collider>();
            public readonly HashSet<Canvas> Canvases = new HashSet<Canvas>();
        }

        private readonly Dictionary<string, Hidden> _hidden = new Dictionary<string, Hidden>();
        private readonly List<Renderer> _found = new List<Renderer>();
        private readonly List<Collider> _colliders = new List<Collider>();
        private readonly List<Canvas> _canvases = new List<Canvas>();
        private float _sinceRefresh;

        /// <summary>The local player's body went into their warehouse or came out. Told to everyone once per change.</summary>
        public static void SetLocalInside(bool inside)
        {
            if (inside == _localInside) return;
            _localInside = inside;
            Logger.Debug($"SetLocalInside() 'WarehousePresence' — local player {(inside ? "went in" : "came out")}; announcing: {_instance != null}");
            if (_instance != null) _instance.Announce();
        }

        private void Awake() => _instance = this;

        private void Start()
        {
            if (_bridge != null) _bridge.MessageToAll += OnMessageToAll;
            else Logger.Error($"Start() '{gameObject.name}' — no messenger; players in a warehouse stay visible");
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
            PlayerManager.PlayerLeft += OnPlayerLeft;
        }

        private void OnDestroy()
        {
            if (_bridge != null) _bridge.MessageToAll -= OnMessageToAll;
            PlayerManager.OtherPlayerJoined -= OnOtherPlayerJoined;
            PlayerManager.PlayerLeft -= OnPlayerLeft;
            foreach (string id in new List<string>(_hidden.Keys)) Show(id);
            if (_instance == this) _instance = null;
        }

        // A joiner never heard the last announcement; only one inside needs to say so again.
        private void OnOtherPlayerJoined()
        {
            if (_localInside) Announce();
        }

        private void OnPlayerLeft(string id) => _hidden.Remove(id);

        private void Update()
        {
            if (_hidden.Count == 0) return;
            _sinceRefresh += Time.deltaTime;
            if (_sinceRefresh < REFRESH_SECONDS) return;
            _sinceRefresh = 0f;
            foreach (KeyValuePair<string, Hidden> pair in _hidden) Refresh(pair.Key, pair.Value);
        }

        private void LateUpdate()
        {
            foreach (Hidden hidden in _hidden.Values) SwitchOff(hidden);
        }

        private void Announce()
        {
            if (_bridge == null || !_bridge.CanSend) return;
            string me = PlayerManager.LocalPlayerId ?? string.Empty;
            var writer = new BytesWriter(sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(me) + BytesWriter.ByteSize);
            writer.AddAutoString(me);
            writer.AddByte(_localInside ? (byte)1 : (byte)0);
            _bridge.SendToAll(INSIDE_ID, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            if (id != INSIDE_ID) return;
            var reader = new BytesReader(data);
            string player = reader.NextAutoString();
            bool inside = reader.NextByte() == 1;
            if (string.IsNullOrEmpty(player) || player == PlayerManager.LocalPlayerId) return;
            if (inside) Hide(player);
            else Show(player);
        }

        private void Hide(string id)
        {
            if (!_hidden.TryGetValue(id, out Hidden hidden)) _hidden[id] = hidden = new Hidden();
            Refresh(id, hidden);
            Logger.Info($"Hide() '{gameObject.name}' — '{id}' is in their warehouse: rig '{(hidden.Root == null ? "<not here yet>" : hidden.Root.name)}', avatar '{(hidden.Avatar == null ? "<not found yet>" : hidden.Avatar.name)}' ({hidden.SwitchedOff.Count} renderers, {hidden.Colliders.Count} colliders, {hidden.Canvases.Count} canvases)");
        }

        /// <summary>Finds the rig and avatar again if they are gone, and takes in whatever showing or solid part is new under them.</summary>
        private void Refresh(string id, Hidden hidden)
        {
            if (hidden.Root == null) hidden.Root = PlayerManager.RemotePlayerRoot(id);
            if (hidden.Root == null) return;
            if (hidden.Avatar == null) hidden.Avatar = PlayerManager.RemoteAvatarRoot(hidden.Root);
            if (hidden.Avatar == null && !hidden.Warned)
            {
                hidden.Warned = true;
                Logger.Warn($"Refresh() '{gameObject.name}' — no avatar found yet for '{id}' (rig '{hidden.Root.name}'); looking again every {REFRESH_SECONDS} s");
            }
            hidden.Renderers.Clear();
            Collect(hidden, hidden.Root);
            if (hidden.Avatar != null) Collect(hidden, hidden.Avatar);
            SwitchOff(hidden);
        }

        private void Collect(Hidden hidden, Transform root)
        {
            root.GetComponentsInChildren(true, _found);
            hidden.Renderers.AddRange(_found);
            root.GetComponentsInChildren(true, _colliders);
            foreach (Collider c in _colliders)
                if (c.enabled) { c.enabled = false; hidden.Colliders.Add(c); }
            root.GetComponentsInChildren(true, _canvases);
            foreach (Canvas c in _canvases)
                if (c.enabled) { c.enabled = false; hidden.Canvases.Add(c); }
        }

        /// <summary>Only renderers this turned off are remembered, so showing again leaves alone what the client hid itself.</summary>
        private static void SwitchOff(Hidden hidden)
        {
            foreach (Renderer r in hidden.Renderers)
            {
                if (r == null || r.forceRenderingOff) continue;
                r.forceRenderingOff = true;
                hidden.SwitchedOff.Add(r);
            }
        }

        private void Show(string id)
        {
            if (!_hidden.TryGetValue(id, out Hidden hidden)) return;
            _hidden.Remove(id);
            foreach (Renderer r in hidden.SwitchedOff) if (r != null) r.forceRenderingOff = false;
            foreach (Collider c in hidden.Colliders) if (c != null) c.enabled = true;
            foreach (Canvas c in hidden.Canvases) if (c != null) c.enabled = true;
            Logger.Info($"Show() '{gameObject.name}' — '{id}' came out of their warehouse: rig shown");
        }

        private void OnValidate()
        {
            if (_bridge == null) _bridge = GetComponent<NetworkMessenger>();
        }
    }
}
