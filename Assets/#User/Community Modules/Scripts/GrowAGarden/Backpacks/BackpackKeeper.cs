using Fusion;
using Newtonsoft.Json.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using Vulps.GrowAGarden.Crops;
using Vulps.GrowAGarden.Interaction;
using Vulps.GrowAGarden.Motion;
using Vulps.GrowAGarden.Ownership;
using Vulps.GrowAGarden.Persistence;
using Vulps.GrowAGarden.Warehouse;

namespace Vulps.GrowAGarden.Backpacks
{
    /// <summary>
    /// Every player's backpack (docs/items.md → The backpack). A player whose account has the first bag wears one each
    /// session; each further bag makes the grid one wider and one taller (3 × 3, 4 × 4, 5 × 5). The owner's client decides
    /// where their backpack is and what sits in its bubbles, and announces it; every client shows it from that
    /// (WornBackpack). Taken off and put down, it opens: what the database holds for it is spawned back into its bubbles,
    /// each a real item held still there. Put back on, or left more than 2 m behind, it closes: those items leave the
    /// world. An item goes in as a row (backpack_put) and comes out as the row goes (backpack_take); a dev item is kept
    /// by its owner's client for the session only. Only the master spawns: the owner asks it for each item.
    /// </summary>
    public class BackpackKeeper : MonoBehaviour
    {
        private const byte STATE_ID = 30;       // owner -> all: owner id, bags, mode, position, rotation, then each filled bubble: slot, network id
        private const byte POSE_ID = 31;        // owner -> all: owner id, position, rotation, while it is in their hand
        private const byte REQUEST_ID = 32;     // owner -> master: owner id, token, item id, position, rotation, crop scale, dev
        private const byte DELIVERED_ID = 33;   // master -> all: owner id, token, network id

        private const string MY_BACKPACK = "my_backpack";
        private static readonly string[] BAG_KEYS = { "key.backpack", "key.backpack.2", "key.backpack.3" };
        private const float RANGE = 2f;
        private const float BACK_REACH = 0.45f;
        private const float POSE_SECONDS = 0.1f;
        private const float RESOLVE_SECONDS = 0.5f;
        private const float AHEAD = 0.8f;

        [Tooltip("SceneManager's messenger. Message ids 30-33 on it; WarehouseCourier has 27-28, WarehousePresence 29.")]
        [SerializeField] private NetworkMessenger _bridge;

        [Tooltip("What a backpack looks like: Backpack_Model, as the coatrack shows it.")]
        [SerializeField] private GameObject _model;

        [Tooltip("The shape of a bubble: Unity's sphere.")]
        [SerializeField] private Mesh _bubbleMesh;

        [Tooltip("GrowAGarden/ItemHologram: a bubble's see-through blue.")]
        [SerializeField] private Shader _bubbleShader;

        [Tooltip("The item backpack's grab: the owner's backpack copies its physics layer and interaction layers, so a hand reaches it.")]
        [SerializeField] private XRGrabInteractable _like;

        private class Pack
        {
            public string owner;
            public bool mine;
            public WornBackpack view;
            public int bags;
            public BackpackMode mode;
            public Vector3 position;
            public Quaternion rotation = Quaternion.identity;
            public readonly Dictionary<int, uint> slots = new Dictionary<int, uint>();
            public readonly Dictionary<uint, ItemEntity> pinned = new Dictionary<uint, ItemEntity>();
            public int Side => bags + 2;
        }

        private readonly Dictionary<string, Pack> _packs = new Dictionary<string, Pack>();
        private readonly Dictionary<int, (string itemId, float scale)> _dev = new Dictionary<int, (string, float)>();
        private readonly HashSet<int> _putting = new HashSet<int>();
        private readonly Dictionary<uint, int> _spawning = new Dictionary<uint, int>();
        private readonly HashSet<uint> _strays = new HashSet<uint>();
        private readonly Dictionary<uint, UnityAction<SelectEnterEventArgs>> _takeHooks = new Dictionary<uint, UnityAction<SelectEnterEventArgs>>();
        private uint _nextToken = 1;
        private float _nextPose;
        private float _nextResolve;

        private void Awake()
        {
            PersistenceBridge.Subscribe($"SELECT * FROM {MY_BACKPACK}");
        }

        private void Start()
        {
            if (_bridge != null) _bridge.MessageToAll += OnMessageToAll;
            else Logger.Error($"Start() '{gameObject.name}' — no messenger; no backpack can be worn");
            PlayerManager.PlayerLeft += OnPlayerLeft;
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
            ItemEntity.LocalReleased += OnItemReleased;
        }

        private void OnDestroy()
        {
            if (_bridge != null) _bridge.MessageToAll -= OnMessageToAll;
            PlayerManager.PlayerLeft -= OnPlayerLeft;
            PlayerManager.OtherPlayerJoined -= OnOtherPlayerJoined;
            ItemEntity.LocalReleased -= OnItemReleased;
        }

        private void OnValidate()
        {
            if (_bridge == null) _bridge = GetComponent<NetworkMessenger>();
        }

        // ── The local player's backpack ───────────────────────────────────────────

        private Pack Mine => PlayerManager.LocalPlayerId != null && _packs.TryGetValue(PlayerManager.LocalPlayerId, out Pack pack) ? pack : null;

        /// <summary>How many bags the local player has, for good or this session, counting from the first.</summary>
        private static int LocalBags()
        {
            int bags = 0;
            while (bags < BAG_KEYS.Length && InstallSession.IsInstalled(BAG_KEYS[bags])) bags++;
            return bags;
        }

        private void Update()
        {
            if (_bridge == null || !_bridge.CanSend) return;
            UpdateMine();
            if (Time.time < _nextResolve) return;
            _nextResolve = Time.time + RESOLVE_SECONDS;
            foreach (Pack pack in _packs.Values) Pin(pack);
            DespawnStrays();
        }

        private void UpdateMine()
        {
            string me = PlayerManager.LocalPlayerId;
            if (string.IsNullOrEmpty(me) || !PersistenceBridge.InRoom || !ItemCatalog.IsLoaded) return;
            int bags = LocalBags();
            Pack mine = Mine;
            if (bags == 0)
            {
                if (mine == null) return;
                Close(mine);
                mine.bags = 0;
                Announce(mine);
                Forget(mine);
                return;
            }
            if (mine == null)
            {
                mine = Add(me, true);
                mine.bags = bags;
                Logger.Info($"UpdateMine() '{gameObject.name}' — wearing a backpack of {bags} bag(s)");
                Announce(mine);
                return;
            }
            if (mine.bags != bags)
            {
                Close(mine);
                mine.bags = bags;
                Logger.Info($"UpdateMine() '{gameObject.name}' — the backpack has {bags} bag(s) now");
                Announce(mine);
            }

            if (mine.mode == BackpackMode.Open && TooFar(mine)) { Logger.Info($"UpdateMine() '{gameObject.name}' — left the backpack behind; it goes back on"); Close(mine); }
            if (mine.mode == BackpackMode.Held && Time.time >= _nextPose)
            {
                _nextPose = Time.time + POSE_SECONDS;
                SendPose(mine);
            }
            if (!PlayerManager.LocalIsVR && DesktopControls.BackpackPressed)
            {
                if (mine.mode == BackpackMode.Worn) PutDownAhead(mine);
                else if (mine.mode == BackpackMode.Open) Close(mine);
                else
                {
                    mine.mode = BackpackMode.Worn;
                    mine.view.Drop();
                    Show(mine);
                    Announce(mine);
                }
            }
        }

        private static bool TooFar(Pack pack)
        {
            Vector3 me;
            if (PlayerManager.TryGetLocalBody(out Vector3 centre, out float _, out float _)) me = centre;
            else if (PlayerManager.LocalPlayerHead != null) me = PlayerManager.LocalPlayerHead.position;
            else return false;
            return (me - pack.position).sqrMagnitude > RANGE * RANGE;
        }

        /// <summary>B in 2D: off the back, onto the ground a little ahead, and open.</summary>
        private void PutDownAhead(Pack mine)
        {
            Transform head = PlayerManager.LocalPlayerHead;
            if (head == null) return;
            Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
            Vector3 at = head.position + yaw * Vector3.forward * AHEAD;
            if (PlayerManager.TryGetLocalBody(out Vector3 centre, out float _, out float height)) at.y = centre.y - height * 0.5f;
            Open(mine, at);
        }

        /// <summary>The owner's hand took it: off the back, or up from where it stood, closing it.</summary>
        private void OnGrabbed(Pack mine)
        {
            if (mine.mode == BackpackMode.Open) CloseBubbles(mine);
            mine.mode = BackpackMode.Held;
            Show(mine);
            Announce(mine);
        }

        /// <summary>The owner let go: at their back it goes back on; anywhere else it stays and opens.</summary>
        private void OnReleased(Pack mine, Vector3 at)
        {
            if (mine.mode != BackpackMode.Held) return;
            if (WornBackpack.TryBack(mine.owner, true, out Vector3 back, out Quaternion _) && (at - back).sqrMagnitude <= BACK_REACH * BACK_REACH)
            {
                mine.mode = BackpackMode.Worn;
                Show(mine);
                Announce(mine);
                return;
            }
            Open(mine, at);
        }

        /// <summary>Stands it here, facing the owner, opens its grid and brings back what it holds.</summary>
        private void Open(Pack mine, Vector3 at)
        {
            mine.mode = BackpackMode.Open;
            mine.position = at;
            mine.rotation = FacingLocalPlayer(at);
            Show(mine);
            Announce(mine);
            Logger.Info($"Open() '{gameObject.name}' — backpack open at {at}");
            int bubbles = mine.Side * mine.Side;
            foreach ((int slot, string itemId, float scale, bool dev) in Contents())
            {
                if (slot >= bubbles || mine.slots.ContainsKey(slot) || _spawning.ContainsValue(slot)) continue;
                RequestSpawn(mine, slot, itemId, scale, dev);
            }
        }

        /// <summary>What the backpack holds: the database's rows for this instance, and this session's dev items.</summary>
        private IEnumerable<(int slot, string itemId, float scale, bool dev)> Contents()
        {
            foreach (JArray row in PersistenceBridge.Rows(MY_BACKPACK))
                yield return ((int)(long)row[3], (string)row[4], (float)(double)row[5], false);
            foreach (KeyValuePair<int, (string itemId, float scale)> dev in _dev)
                yield return (dev.Key, dev.Value.itemId, dev.Value.scale, true);
        }

        private static Quaternion FacingLocalPlayer(Vector3 at)
        {
            Transform head = PlayerManager.LocalPlayerHead;
            Vector3 towards = head == null ? Vector3.zero : head.position - at;
            towards.y = 0f;
            return towards.sqrMagnitude < 1e-4f ? Quaternion.identity : Quaternion.LookRotation(towards);
        }

        /// <summary>Back on the back: what is in the bubbles leaves the world, kept by the database (or this client, for dev items).</summary>
        private void Close(Pack mine)
        {
            bool was = mine.mode != BackpackMode.Worn;
            CloseBubbles(mine);
            mine.mode = BackpackMode.Worn;
            Show(mine);
            if (was) Announce(mine);
        }

        private void CloseBubbles(Pack mine)
        {
            _spawning.Clear();
            foreach (KeyValuePair<int, uint> pair in new List<KeyValuePair<int, uint>>(mine.slots))
            {
                int slot = pair.Key;
                uint netId = pair.Value;
                ItemEntity item = mine.pinned.TryGetValue(netId, out ItemEntity pinned) ? pinned : WorldManager.Find<ItemEntity>(netId);
                if (_putting.Contains(slot)) Logger.Warn($"CloseBubbles() '{gameObject.name}' — bubble {slot} closed before the database took its item; it is lost if refused");
                Unpin(mine, netId);
                if (item != null) StartCoroutine(Despawn(item, $"bubble {slot}"));
                else _strays.Add(netId);
            }
            mine.slots.Clear();
        }

        // ── Putting in and taking out ─────────────────────────────────────────────

        /// <summary>Whether an item may go in a bubble of the local player's open backpack; why not, for the player, or null when there is nothing to say.</summary>
        public bool CanPut(int slot, ItemEntity item, out string why)
        {
            why = null;
            Pack mine = Mine;
            if (mine == null || mine.mode != BackpackMode.Open || item == null || slot < 0 || slot >= mine.Side * mine.Side) return false;
            if (mine.slots.ContainsKey(slot) || item.IsPending || string.IsNullOrEmpty(item.Id)) return false;
            uint id = item.NetworkId;
            if (id == 0 || IsInAnyBubble(id)) return false;
            if (item.TryGetComponent(out Seed seed) && (!seed.IsBought || seed.InShop || seed.IsPlanted || seed.IsDiscarded)) return false;
            if (item.TryGetComponent(out CollectibleEntity collectible) && collectible.InDispenser) return false;
            if (ItemCatalog.IsSingleton(item.Id) || ItemCatalog.IsUpgrade(item.Id)) { why = "Upgrade and one-of-a-kind seeds can't go in a backpack"; return false; }
            if (!ItemCatalog.IsStorable(item.Id)) { why = $"{ItemCatalog.DisplayNameOf(item.Id)} can't go in a backpack"; return false; }
            return true;
        }

        private bool IsInAnyBubble(uint netId)
        {
            foreach (Pack pack in _packs.Values)
                if (pack.slots.ContainsValue(netId)) return true;
            return false;
        }

        /// <summary>Puts an item in a bubble: held still there at once, then recorded by the database, or by this client for a dev item.</summary>
        public void Put(int slot, ItemEntity item)
        {
            if (!CanPut(slot, item, out string why))
            {
                if (why != null) vNotifier.Push(why);
                return;
            }
            Pack mine = Mine;
            uint id = item.NetworkId;
            string itemId = item.Id;
            float scale = item.TryGetComponent(out Produce produce) ? produce.CropScale : 1f;
            mine.slots[slot] = id;
            Pin(mine);
            Announce(mine);
            Logger.Info($"Put() '{gameObject.name}' — '{itemId}' (item {id}) into bubble {slot}");
            if (item.IsDev)
            {
                _dev[slot] = (itemId, scale);
                return;
            }
            _putting.Add(slot);
            PersistenceBridge.Call("backpack_put", (put, refusal) =>
            {
                _putting.Remove(slot);
                bool still = mine.slots.TryGetValue(slot, out uint now) && now == id;
                if (put)
                {
                    if (!still) TakeRow(slot, itemId);
                    return;
                }
                Logger.Warn($"Put() 'BackpackKeeper' — '{itemId}' not put in bubble {slot}: {refusal}{(still ? string.Empty : "; it had already left the bubble")}");
                vNotifier.Push(Refusal(refusal, itemId));
                if (!still) return;
                Unpin(mine, id);
                mine.slots.Remove(slot);
                Announce(mine);
            }, (uint)slot, itemId, (double)scale, id);
        }

        private static string Refusal(string why, string itemId) => why switch
        {
            "singleton" or "upgrade seed" => "Upgrade and one-of-a-kind seeds can't go in a backpack",
            "not storable" => $"{ItemCatalog.DisplayNameOf(itemId)} can't go in a backpack",
            "bubble taken" => "That bubble is taken",
            _ => "Couldn't put that in. Try again",
        };

        /// <summary>A VR hand let go of an item inside a bubble of the local player's open backpack.</summary>
        private void OnItemReleased(ItemEntity item)
        {
            Pack mine = Mine;
            if (item == null || mine == null || mine.mode != BackpackMode.Open || mine.view == null) return;
            int slot = mine.view.SlotAt(item.transform.position);
            if (slot >= 0) Put(slot, item);
        }

        /// <summary>The owner took hold of an item in a bubble: it is out, and the database lets it go.</summary>
        private void OnItemTaken(uint netId)
        {
            Pack mine = Mine;
            if (mine == null) return;
            int slot = -1;
            foreach (KeyValuePair<int, uint> pair in mine.slots)
                if (pair.Value == netId) { slot = pair.Key; break; }
            if (slot < 0) return;
            Unpin(mine, netId);
            mine.slots.Remove(slot);
            Announce(mine);
            Logger.Info($"OnItemTaken() '{gameObject.name}' — item {netId} out of bubble {slot}");
            if (_dev.Remove(slot) || _putting.Contains(slot)) return;
            TakeRow(slot, null);
        }

        private static void TakeRow(int slot, string itemId)
        {
            PersistenceBridge.Call("backpack_take", (taken, why) =>
            {
                if (!taken) Logger.Warn($"TakeRow() 'BackpackKeeper' — bubble {slot}{(itemId == null ? string.Empty : $" ('{itemId}')")} not emptied in the database: {why}");
            }, (uint)slot);
        }

        // ── Holding items still in bubbles, on every client ───────────────────────

        /// <summary>Holds every item a backpack's bubbles list still in its bubble, and lets go of any it no longer lists.</summary>
        private void Pin(Pack pack)
        {
            foreach (uint netId in new List<uint>(pack.pinned.Keys))
                if (!pack.slots.ContainsValue(netId) || pack.pinned[netId] == null) Unpin(pack, netId);
            foreach (KeyValuePair<int, uint> pair in pack.slots)
            {
                if (pack.pinned.ContainsKey(pair.Value)) continue;
                Transform bubble = pack.view == null ? null : pack.view.Bubble(pair.Key);
                ItemEntity item = WorldManager.Find<ItemEntity>(pair.Value);
                if (bubble == null || item == null) continue;
                pack.pinned[pair.Value] = item;
                Hold(item, bubble, true, pack.mine);
                if (pack.mine && item.TryGetComponent(out XRGrabInteractable grab))
                {
                    uint netId = pair.Value;
                    UnityAction<SelectEnterEventArgs> hook = _ => OnItemTaken(netId);
                    _takeHooks[netId] = hook;
                    grab.selectEntered.AddListener(hook);
                }
            }
        }

        private void Unpin(Pack pack, uint netId)
        {
            if (!pack.pinned.TryGetValue(netId, out ItemEntity item)) return;
            pack.pinned.Remove(netId);
            if (_takeHooks.TryGetValue(netId, out UnityAction<SelectEnterEventArgs> hook))
            {
                _takeHooks.Remove(netId);
                if (item != null && item.TryGetComponent(out XRGrabInteractable grab)) grab.selectEntered.RemoveListener(hook);
            }
            if (item != null) Hold(item, null, false, pack.mine);
        }

        /// <summary>Holds an item still at a bubble (kinematic, weightless, tidied back if nudged), or lets it go. Only the owner may grab it there.</summary>
        private static void Hold(ItemEntity item, Transform bubble, bool hold, bool mine)
        {
            if (item.TryGetComponent(out KinematicController kinematic)) kinematic.Pin(hold);
            if (item.TryGetComponent(out HoveringEntity hovering) && hold) hovering.StopHovering();
            if (item.TryGetComponent(out ReturnableEntity returnable))
            {
                if (hold)
                {
                    returnable.SetReturnTarget(bubble);
                    returnable.SetAutoRecall(true);
                    returnable.SnapHome();
                }
                else
                {
                    returnable.SetAutoRecall(false);
                    returnable.ClearReturnTarget();
                }
            }
            if (item.TryGetComponent(out AlignableEntity alignable))
            {
                if (hold)
                {
                    alignable.SetAlignTarget(bubble.rotation);
                    alignable.SetAutoRealign(true);
                }
                else
                {
                    alignable.SetAutoRealign(false);
                    alignable.ClearAlignTarget();
                }
            }
            if (!mine && item.TryGetComponent(out XRGrabInteractable grab)) grab.enabled = !hold;
        }

        // ── Bringing items back, and sending them away ───────────────────────────

        private void RequestSpawn(Pack mine, int slot, string itemId, float scale, bool dev)
        {
            uint token = _nextToken++;
            _spawning[token] = slot;
            Vector3 at = WornBackpack.BubbleAt(mine.position, mine.rotation, mine.Side, slot);
            var writer = new BytesWriter(sizeof(short) * 2 + Encoding.UTF8.GetByteCount(mine.owner) + Encoding.UTF8.GetByteCount(itemId)
                                         + BytesWriter.IntSize + BytesWriter.Vector3Size + BytesWriter.QuaternionSize + BytesWriter.FloatSize + BytesWriter.ByteSize);
            writer.AddAutoString(mine.owner);
            writer.AddInt((int)token);
            writer.AddAutoString(itemId);
            writer.AddVector3(at);
            writer.AddQuaternion(mine.rotation);
            writer.AddFloat(scale);
            writer.AddByte(dev ? (byte)1 : (byte)0);
            _bridge.SendToAll(REQUEST_ID, writer.Data);
        }

        /// <summary>Master only: makes an item that comes out of a backpack, already its owner's: a seed bought, a crop picked and as big as it went in, a found item taken.</summary>
        private void OnRequested(byte[] data)
        {
            if (!PlayerManager.IsMaster) return;
            var reader = new BytesReader(data);
            string owner = reader.NextAutoString();
            uint token = (uint)reader.NextInt();
            string itemId = reader.NextAutoString();
            Vector3 position = reader.NextVector3();
            Quaternion rotation = reader.NextQuaternion();
            float scale = reader.NextFloat();
            bool dev = reader.NextByte() == 1;

            NetworkObject prefab = WarehouseCourier.PrefabFor(itemId);
            NetworkObject spawned = prefab == null || !WorldManager.CanSpawn ? null : WorldManager.Spawn(prefab, position, rotation, $"OnRequested() '{gameObject.name}' {itemId}");
            if (spawned == null) Logger.Warn($"OnRequested() '{gameObject.name}' — could not make '{itemId}' for '{owner}'s backpack; it stays in it");
            else if (spawned.TryGetComponent(out Produce produce))
            {
                float ripen = produce.seedDefinition == null ? 0f : produce.seedDefinition.ripenDuration;
                if (dev) produce.InheritDev();
                produce.KeepCropScale(scale);
                produce.Init(null, -1, System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)Mathf.Ceil(ripen) - 1);
                produce.Loosen();
            }
            else
            {
                if (spawned.TryGetComponent(out Seed seed)) seed.Purchase(owner);
                else if (spawned.TryGetComponent(out CollectibleEntity collectible)) collectible.Take(owner);
                if (dev) PersistenceBridge.Call("mark_dev_item", spawned.Id.Raw);
            }
            uint made = spawned == null ? 0u : spawned.Id.Raw;

            var writer = new BytesWriter(sizeof(short) + Encoding.UTF8.GetByteCount(owner) + BytesWriter.IntSize * 2);
            writer.AddAutoString(owner);
            writer.AddInt((int)token);
            writer.AddInt((int)made);
            _bridge.SendToAll(DELIVERED_ID, writer.Data);
            Logger.Info($"OnRequested() '{gameObject.name}' — '{itemId}' out of '{owner}'s backpack (item {made})");
        }

        private void OnDelivered(byte[] data)
        {
            var reader = new BytesReader(data);
            string owner = reader.NextAutoString();
            uint token = (uint)reader.NextInt();
            uint netId = (uint)reader.NextInt();
            Pack mine = Mine;
            if (mine == null || owner != mine.owner) return;
            if (!_spawning.TryGetValue(token, out int slot))
            {
                if (netId != 0) _strays.Add(netId);
                return;
            }
            _spawning.Remove(token);
            if (netId == 0) { vNotifier.Push("Couldn't take something out of the backpack. Try again"); return; }
            if (mine.mode != BackpackMode.Open || mine.slots.ContainsKey(slot)) { _strays.Add(netId); return; }
            mine.slots[slot] = netId;
            Pin(mine);
            Announce(mine);
        }

        /// <summary>Items made for a bubble that closed before they came: they leave as soon as they are here.</summary>
        private void DespawnStrays()
        {
            foreach (uint netId in new List<uint>(_strays))
            {
                ItemEntity item = WorldManager.Find<ItemEntity>(netId);
                if (item == null) continue;
                _strays.Remove(netId);
                StartCoroutine(Despawn(item, "stray"));
            }
        }

        /// <summary>An item leaves every hand and the world. Its authority is taken first: despawning needs it.</summary>
        private IEnumerator Despawn(ItemEntity item, string what)
        {
            if (item.TryGetComponent(out XRGrabInteractable grab) && grab.isSelected && grab.interactionManager != null)
                grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)grab);
            foreach (Renderer r in item.GetComponentsInChildren<Renderer>(true)) if (r != null) r.enabled = false;
            foreach (Collider c in item.GetComponentsInChildren<Collider>(true)) if (c != null) c.enabled = false;
            NetworkObject obj = item.GetComponent<NetworkObject>();
            bool granted = false;
            yield return WorldManager.TakeAuthority(obj, r => granted = r);
            if (granted) WorldManager.Despawn(obj, $"Despawn() '{gameObject.name}' {what}");
            else Logger.Warn($"Despawn() '{gameObject.name}' — no authority over '{item.name}' ({what}); it stays hidden here only");
        }

        // ── Everyone's backpacks ─────────────────────────────────────────────────

        private Pack Add(string owner, bool mine)
        {
            var pack = new Pack { owner = owner, mine = mine };
            pack.view = WornBackpack.Create(this, owner, mine, _model, _bubbleMesh, _bubbleShader, _like);
            if (mine)
            {
                pack.view.Grabbed += () => OnGrabbed(pack);
                pack.view.Released += at => OnReleased(pack, at);
            }
            _packs[owner] = pack;
            return pack;
        }

        private void Forget(Pack pack)
        {
            foreach (uint netId in new List<uint>(pack.pinned.Keys)) Unpin(pack, netId);
            if (pack.view != null) Destroy(pack.view.gameObject);
            _packs.Remove(pack.owner);
        }

        private static void Show(Pack pack)
        {
            if (pack.view != null) pack.view.Show(pack.mode, pack.position, pack.rotation, pack.Side);
        }

        private void Announce(Pack mine)
        {
            if (_bridge == null || !_bridge.CanSend) return;
            var writer = new BytesWriter(sizeof(short) + Encoding.UTF8.GetByteCount(mine.owner) + BytesWriter.ByteSize * 3
                                         + BytesWriter.Vector3Size + BytesWriter.QuaternionSize + mine.slots.Count * (BytesWriter.ByteSize + BytesWriter.IntSize));
            writer.AddAutoString(mine.owner);
            writer.AddByte((byte)mine.bags);
            writer.AddByte((byte)mine.mode);
            writer.AddVector3(mine.position);
            writer.AddQuaternion(mine.rotation);
            writer.AddByte((byte)mine.slots.Count);
            foreach (KeyValuePair<int, uint> pair in mine.slots)
            {
                writer.AddByte((byte)pair.Key);
                writer.AddInt((int)pair.Value);
            }
            _bridge.SendToAll(STATE_ID, writer.Data);
        }

        private void SendPose(Pack mine)
        {
            if (mine.view == null) return;
            Transform at = mine.view.transform;
            var writer = new BytesWriter(sizeof(short) + Encoding.UTF8.GetByteCount(mine.owner) + BytesWriter.Vector3Size + BytesWriter.QuaternionSize);
            writer.AddAutoString(mine.owner);
            writer.AddVector3(at.position);
            writer.AddQuaternion(at.rotation);
            _bridge.SendToAll(POSE_ID, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            if (id == STATE_ID) OnState(data);
            else if (id == POSE_ID) OnPose(data);
            else if (id == REQUEST_ID) OnRequested(data);
            else if (id == DELIVERED_ID) OnDelivered(data);
        }

        /// <summary>Someone else's backpack, as they announced it.</summary>
        private void OnState(byte[] data)
        {
            var reader = new BytesReader(data);
            string owner = reader.NextAutoString();
            if (string.IsNullOrEmpty(owner) || owner == PlayerManager.LocalPlayerId) return;
            int bags = reader.NextByte();
            var mode = (BackpackMode)reader.NextByte();
            Vector3 position = reader.NextVector3();
            Quaternion rotation = reader.NextQuaternion();
            int count = reader.NextByte();
            _packs.TryGetValue(owner, out Pack pack);
            if (bags == 0)
            {
                if (pack != null) Forget(pack);
                return;
            }
            pack ??= Add(owner, false);
            pack.bags = bags;
            pack.mode = mode;
            pack.position = position;
            pack.rotation = rotation;
            pack.slots.Clear();
            for (int i = 0; i < count; i++)
            {
                int slot = reader.NextByte();
                pack.slots[slot] = (uint)reader.NextInt();
            }
            if (mode == BackpackMode.Held) pack.view.Follow(position, rotation);
            Show(pack);
            Pin(pack);
        }

        private void OnPose(byte[] data)
        {
            var reader = new BytesReader(data);
            string owner = reader.NextAutoString();
            if (owner == PlayerManager.LocalPlayerId || !_packs.TryGetValue(owner, out Pack pack) || pack.mode != BackpackMode.Held) return;
            pack.view.Follow(reader.NextVector3(), reader.NextQuaternion());
        }

        private void OnOtherPlayerJoined()
        {
            Pack mine = Mine;
            if (mine != null) Announce(mine);
        }

        /// <summary>A player left: their backpack goes with them; the master sends what stood in its bubbles away, kept by the database.</summary>
        private void OnPlayerLeft(string playerId)
        {
            if (string.IsNullOrEmpty(playerId) || playerId == PlayerManager.LocalPlayerId || !_packs.TryGetValue(playerId, out Pack pack)) return;
            var left = new List<uint>(pack.slots.Values);
            Forget(pack);
            if (!PlayerManager.IsMaster) return;
            foreach (uint netId in left)
            {
                ItemEntity item = WorldManager.Find<ItemEntity>(netId);
                if (item != null) StartCoroutine(Despawn(item, $"'{playerId}' left"));
            }
        }
    }
}
