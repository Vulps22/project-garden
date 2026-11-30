using System.Collections.Generic;
using UnityEngine;
using Vulps.GrowAGarden.Ownership;

namespace Vulps.GrowAGarden.Warehouse
{
    /// <summary>
    /// A player inside their warehouse is somewhere nobody else can see (docs/warehouse-interior.md), walking the void behind
    /// the shed. Their client says so; every other client hides that player's whole rig (avatar, name tag, colliders) until
    /// they come out, and puts back exactly what it hid. The player's own client never hides anything of theirs.
    /// </summary>
    public class WarehousePresence : MonoBehaviour
    {
        private const byte INSIDE_ID = 29;   // anyone -> all: somnium id, inside (1) or out (0)

        [Tooltip("SceneManager's messenger. Message id 29 on it; WarehouseCourier has 27-28.")]
        [SerializeField] private NetworkMessenger _bridge;

        private static WarehousePresence _instance;
        private static bool _localInside;

        private class Hidden
        {
            public Transform Root;
            public Transform Avatar;   // the visible avatar, which Somnium keeps apart from the rig
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public readonly List<Collider> Colliders = new List<Collider>();
            public readonly List<Canvas> Canvases = new List<Canvas>();
        }

        private readonly Dictionary<string, Hidden> _hidden = new Dictionary<string, Hidden>();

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
            Logger.Debug($"OnMessageToAll() '{gameObject.name}' — '{player}' says {(inside ? "inside" : "out")}; hidden now: {_hidden.Count}");
            if (string.IsNullOrEmpty(player) || player == PlayerManager.LocalPlayerId) return;
            if (inside) Hide(player);
            else Show(player);
        }

        private void Hide(string id)
        {
            if (!_hidden.TryGetValue(id, out Hidden hidden)) _hidden[id] = hidden = new Hidden();
            hidden.Root = PlayerManager.RemotePlayerRoot(id);
            if (hidden.Root == null) { Logger.Warn($"Hide() '{gameObject.name}' — no rig here for '{id}'; left visible"); return; }
            hidden.Avatar = PlayerManager.RemoteAvatarRoot(id, hidden.Root);
            int before = hidden.Renderers.Count + hidden.Colliders.Count + hidden.Canvases.Count;
            TurnOff(hidden, hidden.Root);
            if (hidden.Avatar != null) TurnOff(hidden, hidden.Avatar);
            else Logger.Warn($"Hide() '{gameObject.name}' — no avatar found for '{id}'; it stays visible");
            Logger.Info($"Hide() '{gameObject.name}' — '{id}' is in their warehouse: hid '{hidden.Root.name}' and '{(hidden.Avatar == null ? "<no avatar>" : hidden.Avatar.name)}' ({hidden.Renderers.Count} renderers, {hidden.Colliders.Count} colliders, {hidden.Canvases.Count} canvases; {before} before)");
            Probe(id, hidden.Root);
        }

        /// <summary>Everything showing or solid under a root (the rig, or the avatar) goes off, and is remembered so only that comes back.</summary>
        private static void TurnOff(Hidden hidden, Transform root)
        {
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                if (r.enabled) { r.enabled = false; hidden.Renderers.Add(r); }
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
                if (c.enabled) { c.enabled = false; hidden.Colliders.Add(c); }
            foreach (Canvas c in root.GetComponentsInChildren<Canvas>(true))
                if (c.enabled) { c.enabled = false; hidden.Canvases.Add(c); }
        }

        // ── Probe (temporary, Vulps's client only): where a remote player's visible parts live ──────────────────────────

        private const float PROBE_RADIUS = 3f;
        private readonly HashSet<string> _probed = new HashSet<string>();   // once per player per session

        /// <summary>
        /// Logs what was hidden under the rig, and every renderer and canvas still showing within 3 m of the player's head
        /// that is not under it: whatever is left in view is what the hide missed, and its path says where it lives.
        /// </summary>
        private void Probe(string id, Transform root)
        {
            if (!DevTools.Developer.Has(PlayerManager.LocalPlayerId) || !_probed.Add(id)) return;
            Transform head = PlayerManager.RemotePlayerHead(id);
            Logger.Debug($"Probe() '{gameObject.name}' — '{id}' rig '{Path(root)}' head '{(head == null ? "<none>" : Path(head))}' at {(head == null ? Vector3.zero : head.position):F2}");
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                Logger.Debug($"Probe() '{gameObject.name}' —   under rig: {r.GetType().Name} '{Path(r.transform)}' layer {r.gameObject.layer} enabled={r.enabled} active={r.gameObject.activeInHierarchy}");
            foreach (Canvas c in root.GetComponentsInChildren<Canvas>(true))
                Logger.Debug($"Probe() '{gameObject.name}' —   under rig: Canvas '{Path(c.transform)}' enabled={c.enabled}");
            if (head == null) return;
            float near = PROBE_RADIUS * PROBE_RADIUS;
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!r.enabled || r.transform.IsChildOf(root) || (r.bounds.center - head.position).sqrMagnitude > near) continue;
                Logger.Debug($"Probe() '{gameObject.name}' —   still showing: {r.GetType().Name} '{Path(r.transform)}' layer {r.gameObject.layer} at {(r.bounds.center - head.position).magnitude:F2} m");
            }
            foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!c.enabled || c.transform.IsChildOf(root) || (c.transform.position - head.position).sqrMagnitude > near) continue;
                Logger.Debug($"Probe() '{gameObject.name}' —   still showing: Canvas '{Path(c.transform)}' layer {c.gameObject.layer} at {(c.transform.position - head.position).magnitude:F2} m");
            }
        }

        private static string Path(Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        private void Show(string id)
        {
            if (!_hidden.TryGetValue(id, out Hidden hidden)) return;
            _hidden.Remove(id);
            foreach (Renderer r in hidden.Renderers) if (r != null) r.enabled = true;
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
