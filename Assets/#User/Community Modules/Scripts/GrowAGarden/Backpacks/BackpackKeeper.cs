using Fusion;
using Newtonsoft.Json.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Vulps22.Test.GrowAGarden.Crops;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Persistence;
using Vulps22.Test.GrowAGarden.Warehouse;

namespace Vulps22.Test.GrowAGarden.Backpacks
{
    /// <summary>
    /// Every player's backpack (docs/items.md → The backpack). A player whose account has the first bag wears one each
    /// session: their client asks the master, which spawns a WornBackpack for them, names them its owner, and despawns it
    /// when they leave. Each further bag makes the grid one wider and one taller (3 × 3, 4 × 4, 5 × 5). The owner's client
    /// decides where it is and what its bubbles show, and announces it on the backpack's own messenger. An item let go in
    /// a bubble of an open backpack goes in as a row (backpack_put) and leaves the world; every client shows it in its
    /// bubble as scenery shrunk to fit (BubbleItem), as a warehouse box shows its item. Grabbing it takes it out
    /// (backpack_take): the master spawns the real one and the owner's hand moves onto it. A dev item is kept by its
    /// owner's client for the session only.
    /// </summary>
    public class BackpackKeeper : MonoBehaviour
    {
        private const byte WEAR_ID = 30;        // owner -> master: owner id, bags (0: take it away)
        private const byte REQUEST_ID = 31;     // owner -> master: owner id, token, item id, position, rotation, crop scale, dev
        private const byte DELIVERED_ID = 32;   // master -> all: owner id, token, network id

        private const string MY_BACKPACK = "my_backpack";
        private static readonly string[] BAG_KEYS = { "key.backpack", "key.backpack.2", "key.backpack.3" };
        private const float RANGE = 2f;
        private const float BACK_REACH = 0.45f;
        private const float POSE_SECONDS = 0.1f;
        private const float WEAR_RETRY_SECONDS = 5f;
        private const float HAND_OVER_SECONDS = 6f;
        private const float AHEAD = 0.8f;

        [Tooltip("SceneManager's messenger. Message ids 30-32 on it; WarehouseCourier has 27-28, WarehousePresence 29.")]
        [SerializeField] private NetworkMessenger _bridge;

        [Tooltip("The worn backpack the master spawns for each player who has one: prefab_items/WornBackpack.")]
        [SerializeField] private NetworkObject _backpack;

        [Tooltip("The shape of a bubble: Unity's sphere.")]
        [SerializeField] private Mesh _bubbleMesh;

        [Tooltip("GrowAGarden/ItemHologram: a bubble's see-through blue.")]
        [SerializeField] private Shader _bubbleShader;

        private class Pack
        {
            public string owner;
            public bool mine;
            public WornBackpack view;
            public int bags;
            public BackpackMode mode;
            public Vector3 position;
            public Quaternion rotation = Quaternion.identity;
            public readonly Dictionary<int, string> shown = new Dictionary<int, string>();
            public int Side => bags + 2;
        }

        private class Taking
        {
            public int slot;
            public string itemId;
            public float scale;
            public bool dev;
            public BubbleItem shown;
            public uint netId;
            public float deadline;
        }

        private readonly Dictionary<string, Pack> _packs = new Dictionary<string, Pack>();
        private readonly Dictionary<string, WornBackpack> _worn = new Dictionary<string, WornBackpack>();
        private readonly HashSet<string> _spawningFor = new HashSet<string>();
        private readonly Dictionary<int, (string itemId, float scale)> _dev = new Dictionary<int, (string, float)>();
        private readonly Dictionary<int, (string itemId, float scale)> _putting = new Dictionary<int, (string, float)>();
        private readonly HashSet<int> _taken = new HashSet<int>();
        private readonly Dictionary<uint, Taking> _requests = new Dictionary<uint, Taking>();
        private readonly List<Taking> _handOvers = new List<Taking>();
        private uint _nextToken = 1;
        private float _nextPose;
        private float _nextWear;

        private void Awake()
        {
            PersistenceBridge.Subscribe($"SELECT * FROM {MY_BACKPACK}");
            WornBackpack.AnyOwned += OnOwned;
            WornBackpack.AnyState += OnState;
            WornBackpack.AnyPose += OnPose;
            WornBackpack.AnyGone += OnGone;
        }

        private void Start()
        {
            if (_bridge != null) _bridge.MessageToAll += OnMessageToAll;
            else Logger.Error($"Start() '{gameObject.name}' — no messenger; no backpack can be worn");
            PlayerManager.PlayerLeft += OnPlayerLeft;
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
            ItemEntity.LocalReleased += OnItemReleased;
            PersistenceBridge.TableChanged += OnTableChanged;
        }

        private void OnDestroy()
        {
            if (_bridge != null) _bridge.MessageToAll -= OnMessageToAll;
            PlayerManager.PlayerLeft -= OnPlayerLeft;
            PlayerManager.OtherPlayerJoined -= OnOtherPlayerJoined;
            ItemEntity.LocalReleased -= OnItemReleased;
            PersistenceBridge.TableChanged -= OnTableChanged;
            WornBackpack.AnyOwned -= OnOwned;
            WornBackpack.AnyState -= OnState;
            WornBackpack.AnyPose -= OnPose;
            WornBackpack.AnyGone -= OnGone;
        }

        private void OnValidate()
        {
            if (_bridge == null) _bridge = GetComponent<NetworkMessenger>();
        }

        // ── The local player's backpack ───────────────────────────────────────────

        private Pack Mine => PlayerManager.LocalPlayerId != null && _packs.TryGetValue(PlayerManager.LocalPlayerId, out Pack pack) && pack.mine ? pack : null;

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
            HandOver();
        }

        private void UpdateMine()
        {
            string me = PlayerManager.LocalPlayerId;
            if (string.IsNullOrEmpty(me) || !PersistenceBridge.InRoom || !ItemCatalog.IsLoaded) return;
            int bags = LocalBags();
            Pack mine = Mine;
            if (bags == 0)
            {
                if (mine == null || Time.time < _nextWear) return;
                _nextWear = Time.time + WEAR_RETRY_SECONDS;
                Close(mine);
                AskWear(me, 0);
                return;
            }
            if (mine == null)
            {
                if (Time.time < _nextWear) return;
                _nextWear = Time.time + WEAR_RETRY_SECONDS;
                AskWear(me, bags);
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
                mine.view.SendPose();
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
            mine.mode = BackpackMode.Held;
            Show(mine);
            Announce(mine);
        }

        /// <summary>The owner let go: at their back it goes back on; anywhere else it stays and opens.</summary>
        private void OnReleased(Pack mine, Vector3 at)
        {
            if (mine.mode != BackpackMode.Held) return;
            if (WornBackpack.TryBack(mine.owner, out Transform _, out Vector3 back, out Quaternion _) && (at - back).sqrMagnitude <= BACK_REACH * BACK_REACH)
            {
                mine.mode = BackpackMode.Worn;
                Show(mine);
                Announce(mine);
                return;
            }
            Open(mine, at);
        }

        /// <summary>Stands it here, facing the owner, and opens its grid with what it holds.</summary>
        private void Open(Pack mine, Vector3 at)
        {
            mine.mode = BackpackMode.Open;
            mine.position = at;
            mine.rotation = FacingLocalPlayer(at);
            Show(mine);
            Logger.Info($"Open() '{gameObject.name}' — backpack open at {at}");
            Refresh(mine);
            Announce(mine);
        }

        private static Quaternion FacingLocalPlayer(Vector3 at)
        {
            Transform head = PlayerManager.LocalPlayerHead;
            Vector3 towards = head == null ? Vector3.zero : head.position - at;
            towards.y = 0f;
            return towards.sqrMagnitude < 1e-4f ? Quaternion.identity : Quaternion.LookRotation(towards);
        }

        /// <summary>Back on the back: the grid closes. What it holds stays held, by the database (or this client, for dev items).</summary>
        private void Close(Pack mine)
        {
            if (mine.mode == BackpackMode.Worn) return;
            mine.mode = BackpackMode.Worn;
            mine.shown.Clear();
            Show(mine);
            Announce(mine);
        }

        // ── What the bubbles hold ────────────────────────────────────────────────

        /// <summary>What the local player's backpack holds now: the database's rows for this instance, this session's dev items, and items on their way in; less those on their way out.</summary>
        private Dictionary<int, (string itemId, float scale, bool dev)> Contents()
        {
            var contents = new Dictionary<int, (string, float, bool)>();
            var rows = new HashSet<int>();
            foreach (JArray row in PersistenceBridge.Rows(MY_BACKPACK))
            {
                int slot = (int)(long)row[3];
                rows.Add(slot);
                contents[slot] = ((string)row[4], (float)(double)row[5], false);
            }
            foreach (KeyValuePair<int, (string itemId, float scale)> dev in _dev) contents[dev.Key] = (dev.Value.itemId, dev.Value.scale, true);
            foreach (int landed in new List<int>(_putting.Keys))
                if (rows.Contains(landed) && contents[landed].Item1 == _putting[landed].itemId) _putting.Remove(landed);
            foreach (KeyValuePair<int, (string itemId, float scale)> put in _putting) contents[put.Key] = (put.Value.itemId, put.Value.scale, false);
            _taken.RemoveWhere(slot => !rows.Contains(slot));
            foreach (int slot in _taken) contents.Remove(slot);
            foreach (Taking taking in _requests.Values) contents.Remove(taking.slot);
            return contents;
        }

        private void OnTableChanged(string table)
        {
            if (table != MY_BACKPACK) return;
            Pack mine = Mine;
            if (mine != null) Refresh(mine);
        }

        /// <summary>Shows what the open backpack holds and, when that changed, tells everyone. Returns the looks it made.</summary>
        private List<BubbleItem> Refresh(Pack mine)
        {
            if (mine.mode != BackpackMode.Open || mine.view == null) return new List<BubbleItem>();
            var now = new Dictionary<int, string>();
            int bubbles = mine.Side * mine.Side;
            foreach (KeyValuePair<int, (string itemId, float scale, bool dev)> pair in Contents())
                if (pair.Key < bubbles) now[pair.Key] = pair.Value.itemId;
            List<BubbleItem> made = mine.view.ShowContents(now);
            if (!Same(now, mine.shown))
            {
                mine.shown.Clear();
                foreach (KeyValuePair<int, string> pair in now) mine.shown[pair.Key] = pair.Value;
                Announce(mine);
            }
            return made;
        }

        private static bool Same(Dictionary<int, string> a, Dictionary<int, string> b)
        {
            if (a.Count != b.Count) return false;
            foreach (KeyValuePair<int, string> pair in a)
                if (!b.TryGetValue(pair.Key, out string id) || id != pair.Value) return false;
            return true;
        }

        /// <summary>Whether an item may go in a bubble of the local player's open backpack; why not, for the player, or null when there is nothing to say.</summary>
        public bool CanPut(int slot, ItemEntity item, out string why)
        {
            why = null;
            Pack mine = Mine;
            if (mine == null || mine.mode != BackpackMode.Open || item == null || slot < 0 || slot >= mine.Side * mine.Side) return false;
            if (item.IsPending || string.IsNullOrEmpty(item.Id) || item.NetworkId == 0 || Contents().ContainsKey(slot)) return false;
            if (item.TryGetComponent(out Seed seed) && (!seed.IsBought || seed.InShop || seed.IsPlanted || seed.IsDiscarded)) return false;
            if (item.TryGetComponent(out CollectibleEntity collectible) && collectible.InDispenser) return false;
            if (ItemCatalog.IsSingleton(item.Id) || ItemCatalog.IsUpgrade(item.Id)) { why = "Upgrade and one-of-a-kind seeds can't go in a backpack"; return false; }
            if (!ItemCatalog.IsStorable(item.Id)) { why = $"{ItemCatalog.DisplayNameOf(item.Id)} can't go in a backpack"; return false; }
            return true;
        }

        /// <summary>
        /// Puts an item in a bubble: it leaves the world at once and settles into the bubble, shrunk to fit; the database
        /// records it (or this client, for a dev item). Refused, the item comes back where it was.
        /// </summary>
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
            Vector3 from = item.transform.position;
            Quaternion turn = item.transform.rotation;
            LetGo(item);
            item.SetPending(true);
            Logger.Info($"Put() '{gameObject.name}' — '{itemId}' (item {id}) into bubble {slot}");

            if (item.IsDev) _dev[slot] = (itemId, scale);
            else _putting[slot] = (itemId, scale);
            foreach (BubbleItem shown in Refresh(mine))
                if (shown.Slot == slot) shown.SettleFrom(from, turn, 1f / ItemScenery.ScaleOf(shown.gameObject));

            if (item.IsDev)
            {
                StartCoroutine(Despawn(item, $"dev item into bubble {slot}"));
                return;
            }
            PersistenceBridge.Call("backpack_put", (put, refusal) =>
            {
                if (put)
                {
                    if (item != null) StartCoroutine(Despawn(item, $"into bubble {slot}"));
                    if (Mine != null) Refresh(Mine);
                    return;
                }
                _putting.Remove(slot);
                Logger.Warn($"Put() 'BackpackKeeper' — '{itemId}' not put in bubble {slot}: {refusal}");
                vNotifier.Push(Refusal(refusal, itemId));
                if (item != null) item.SetPending(false);
                if (Mine != null) Refresh(Mine);
            }, (uint)slot, itemId, (double)scale, id);
        }

        private static string Refusal(string why, string itemId) => why switch
        {
            "singleton" or "upgrade seed" => "Upgrade and one-of-a-kind seeds can't go in a backpack",
            "not storable" => $"{ItemCatalog.DisplayNameOf(itemId)} can't go in a backpack",
            "bubble taken" => "That bubble is taken",
            _ => "Couldn't put that in. Try again",
        };

        private static void LetGo(ItemEntity item)
        {
            if (item.TryGetComponent(out XRGrabInteractable grab) && grab.isSelected && grab.interactionManager != null)
                grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)grab);
        }

        /// <summary>A VR hand let go of an item inside a bubble of the local player's open backpack.</summary>
        private void OnItemReleased(ItemEntity item)
        {
            Pack mine = Mine;
            if (item == null || mine == null || mine.mode != BackpackMode.Open || mine.view == null) return;
            int slot = mine.view.SlotAt(item.transform.position);
            if (slot >= 0) Put(slot, item);
        }

        /// <summary>
        /// The owner took hold of what a bubble shows: the database lets the item go (or this client, for a dev item), the
        /// master makes the real one at the hand, and the hand moves onto it.
        /// </summary>
        public void TakeOut(BubbleItem shown)
        {
            Pack mine = Mine;
            if (shown == null || mine == null || mine.view == null) return;
            int slot = shown.Slot;
            if (_putting.ContainsKey(slot) || !Contents().TryGetValue(slot, out (string itemId, float scale, bool dev) held))
            {
                shown.PutBack();
                return;
            }
            shown.Taking = true;
            mine.view.Release(shown);
            var taking = new Taking { slot = slot, itemId = held.itemId, scale = held.scale, dev = held.dev, shown = shown };
            Logger.Info($"TakeOut() '{gameObject.name}' — taking '{held.itemId}' out of bubble {slot}");
            if (held.dev)
            {
                _dev.Remove(slot);
                RequestSpawn(mine, taking);
                return;
            }
            _taken.Add(slot);
            Refresh(mine);
            PersistenceBridge.Call("backpack_take", (took, why) =>
            {
                if (!took)
                {
                    _taken.Remove(slot);
                    Logger.Warn($"TakeOut() 'BackpackKeeper' — bubble {slot} not emptied: {why}");
                    vNotifier.Push("Couldn't take that out. Try again");
                    Forget(taking);
                    return;
                }
                if (Mine != null) RequestSpawn(Mine, taking);
            }, (uint)slot);
        }

        /// <summary>Nothing came out: the item goes back in its bubble, so it is never lost.</summary>
        private void GiveUp(Taking taking)
        {
            Logger.Warn($"GiveUp() '{gameObject.name}' — '{taking.itemId}' could not be made; back into bubble {taking.slot}");
            vNotifier.Push("Couldn't take that out. Try again");
            if (taking.dev) _dev[taking.slot] = (taking.itemId, taking.scale);
            else PersistenceBridge.Call("backpack_put", (put, why) =>
            {
                if (!put) Logger.Error($"GiveUp() 'BackpackKeeper' — '{taking.itemId}' could not go back in bubble {taking.slot}: {why}; it is lost");
            }, (uint)taking.slot, taking.itemId, (double)taking.scale, 0u);
            Forget(taking);
        }

        private void Forget(Taking taking)
        {
            if (taking.shown != null)
            {
                taking.shown.Drop();
                Destroy(taking.shown.gameObject);
            }
            if (Mine != null) Refresh(Mine);
        }

        // ── Bringing items out ───────────────────────────────────────────────────

        private void RequestSpawn(Pack mine, Taking taking)
        {
            uint token = _nextToken++;
            _requests[token] = taking;
            taking.deadline = Time.time + HAND_OVER_SECONDS;
            Vector3 at = taking.shown != null ? taking.shown.transform.position : WornBackpack.BubbleAt(mine.position, mine.rotation, mine.Side, taking.slot);
            Quaternion turn = taking.shown != null ? taking.shown.transform.rotation : mine.rotation;
            var writer = new BytesWriter(sizeof(short) * 2 + Encoding.UTF8.GetByteCount(mine.owner) + Encoding.UTF8.GetByteCount(taking.itemId)
                                         + BytesWriter.IntSize + BytesWriter.Vector3Size + BytesWriter.QuaternionSize + BytesWriter.FloatSize + BytesWriter.ByteSize);
            writer.AddAutoString(mine.owner);
            writer.AddInt((int)token);
            writer.AddAutoString(taking.itemId);
            writer.AddVector3(at);
            writer.AddQuaternion(turn);
            writer.AddFloat(taking.scale);
            writer.AddByte(taking.dev ? (byte)1 : (byte)0);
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
            if (spawned == null) Logger.Warn($"OnRequested() '{gameObject.name}' — could not make '{itemId}' for '{owner}'s backpack; it goes back in");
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
            if (owner != PlayerManager.LocalPlayerId || !_requests.TryGetValue(token, out Taking taking)) return;
            _requests.Remove(token);
            if (netId == 0) { GiveUp(taking); return; }
            taking.netId = netId;
            taking.deadline = Time.time + HAND_OVER_SECONDS;
            _handOvers.Add(taking);
        }

        /// <summary>Moves each hand from a bubble's look onto the real item once it is here and its owner's; gives up waiting after a while, leaving the item where it appeared.</summary>
        private void HandOver()
        {
            for (int i = _handOvers.Count - 1; i >= 0; i--)
            {
                Taking taking = _handOvers[i];
                ItemEntity item = WorldManager.Find<ItemEntity>(taking.netId);
                bool ready = item != null
                    && (!item.TryGetComponent(out Seed seed) || seed.IsBought)
                    && (!item.TryGetComponent(out Produce produce) || produce.IsHarvested)
                    && (!item.TryGetComponent(out CollectibleEntity collectible) || collectible.IsTaken);
                if (!ready && Time.time < taking.deadline) continue;
                _handOvers.RemoveAt(i);
                IXRSelectInteractor hand = taking.shown != null ? taking.shown.Hand : null;
                if (taking.shown != null) taking.shown.Drop();
                if (ready && hand is XRBaseInteractor free && free != null && item.TryGetComponent(out XRGrabInteractable grab)
                    && grab.interactionManager != null && !free.hasSelection && grab.interactionManager.IsSelectPossible(hand, grab))
                    grab.interactionManager.SelectEnter(hand, (IXRSelectInteractable)grab);
                if (taking.shown != null) Destroy(taking.shown.gameObject);
            }
        }

        /// <summary>An item leaves every hand and the world. Its authority is taken first: despawning needs it.</summary>
        private IEnumerator Despawn(ItemEntity item, string what)
        {
            LetGo(item);
            NetworkObject obj = item.GetComponent<NetworkObject>();
            bool granted = false;
            yield return WorldManager.TakeAuthority(obj, r => granted = r);
            if (granted) WorldManager.Despawn(obj, $"Despawn() '{gameObject.name}' {what}");
            else Logger.Warn($"Despawn() '{gameObject.name}' — no authority over '{(item == null ? "?" : item.name)}' ({what}); it stays hidden here only");
        }

        // ── Everyone's backpacks ─────────────────────────────────────────────────

        /// <summary>Asks the master for this player's worn backpack, or (no bags) to take it away.</summary>
        private void AskWear(string me, int bags)
        {
            var writer = new BytesWriter(sizeof(short) + Encoding.UTF8.GetByteCount(me) + BytesWriter.ByteSize);
            writer.AddAutoString(me);
            writer.AddByte((byte)bags);
            _bridge.SendToAll(WEAR_ID, writer.Data);
            Logger.Info($"AskWear() '{gameObject.name}' — asked the master for a backpack of {bags} bag(s)");
        }

        /// <summary>Master only: spawns a player's worn backpack and names them its owner, unless they have one; with no bags, despawns it.</summary>
        private void OnWear(byte[] data)
        {
            if (!PlayerManager.IsMaster) return;
            var reader = new BytesReader(data);
            string owner = reader.NextAutoString();
            int bags = reader.NextByte();
            if (string.IsNullOrEmpty(owner)) return;
            _worn.TryGetValue(owner, out WornBackpack worn);
            if (bags == 0)
            {
                if (worn != null) WorldManager.Despawn(worn.GetComponent<NetworkObject>(), $"OnWear() '{gameObject.name}' '{owner}' has no bag");
                return;
            }
            if (worn != null || _spawningFor.Contains(owner)) return;
            if (_backpack == null || !WorldManager.CanSpawn) { Logger.Warn($"OnWear() '{gameObject.name}' — cannot spawn '{owner}'s backpack yet"); return; }
            Transform head = PlayerManager.RemotePlayerHead(owner) ?? PlayerManager.LocalPlayerHead;
            Vector3 at = head == null ? Vector3.zero : head.position;
            _spawningFor.Add(owner);
            NetworkObject spawned = WorldManager.Spawn(_backpack, at, Quaternion.identity, $"OnWear() '{gameObject.name}' {owner}");
            _spawningFor.Remove(owner);
            if (spawned == null || !spawned.TryGetComponent(out WornBackpack backpack)) return;
            backpack.SetOwner(owner);
            Logger.Info($"OnWear() '{gameObject.name}' — spawned '{owner}'s backpack (item {spawned.Id.Raw})");
        }

        /// <summary>A backpack's owner is known here: it joins the backpacks this client shows, and the owner's own starts on their back.</summary>
        private void OnOwned(WornBackpack view)
        {
            if (view == null || string.IsNullOrEmpty(view.Owner)) return;
            if (_worn.TryGetValue(view.Owner, out WornBackpack other) && other != null && other != view)
            {
                if (PlayerManager.IsMaster) WorldManager.Despawn(view.GetComponent<NetworkObject>(), $"OnOwned() '{gameObject.name}' second backpack for '{view.Owner}'");
                return;
            }
            _worn[view.Owner] = view;
            view.Init(this, _bubbleMesh, _bubbleShader);
            if (_packs.ContainsKey(view.Owner)) return;
            var pack = new Pack { owner = view.Owner, mine = view.IsMine, view = view };
            _packs[view.Owner] = pack;
            if (pack.mine)
            {
                view.Grabbed += () => OnGrabbed(pack);
                view.Released += at => OnReleased(pack, at);
                pack.bags = LocalBags();
                pack.mode = BackpackMode.Worn;
                Show(pack);
                Announce(pack);
                Logger.Info($"OnOwned() '{gameObject.name}' — wearing a backpack of {pack.bags} bag(s)");
                return;
            }
            pack.mode = BackpackMode.Worn;
            Show(pack);
            if (view.LastState != null) OnState(view, view.LastState);
        }

        /// <summary>A backpack left this client (despawned): it stops being shown.</summary>
        private void OnGone(WornBackpack view)
        {
            if (view == null || string.IsNullOrEmpty(view.Owner)) return;
            if (_worn.TryGetValue(view.Owner, out WornBackpack worn) && worn == view) _worn.Remove(view.Owner);
            if (_packs.TryGetValue(view.Owner, out Pack pack) && pack.view == view) _packs.Remove(view.Owner);
        }

        private static void Show(Pack pack)
        {
            if (pack.view != null) pack.view.Show(pack.mode, pack.position, pack.rotation, pack.Side);
        }

        /// <summary>The owner says, on the backpack's own messenger, how many bags it has, where it is and, open, what each bubble shows.</summary>
        private static void Announce(Pack mine)
        {
            if (mine.view == null) return;
            int size = BytesWriter.ByteSize * 3 + BytesWriter.Vector3Size + BytesWriter.QuaternionSize;
            foreach (string id in mine.shown.Values) size += BytesWriter.ByteSize + sizeof(short) + Encoding.UTF8.GetByteCount(id);
            var writer = new BytesWriter(size);
            writer.AddByte((byte)mine.bags);
            writer.AddByte((byte)mine.mode);
            writer.AddVector3(mine.position);
            writer.AddQuaternion(mine.rotation);
            writer.AddByte((byte)mine.shown.Count);
            foreach (KeyValuePair<int, string> pair in mine.shown)
            {
                writer.AddByte((byte)pair.Key);
                writer.AddAutoString(pair.Value);
            }
            mine.view.SendState(writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            if (id == WEAR_ID) OnWear(data);
            else if (id == REQUEST_ID) OnRequested(data);
            else if (id == DELIVERED_ID) OnDelivered(data);
        }

        /// <summary>Someone else's backpack, as they announced it.</summary>
        private void OnState(WornBackpack view, byte[] data)
        {
            if (view == null || view.IsMine || !_packs.TryGetValue(view.Owner ?? string.Empty, out Pack pack) || pack.view != view) return;
            var reader = new BytesReader(data);
            pack.bags = reader.NextByte();
            pack.mode = (BackpackMode)reader.NextByte();
            pack.position = reader.NextVector3();
            pack.rotation = reader.NextQuaternion();
            int count = reader.NextByte();
            pack.shown.Clear();
            for (int i = 0; i < count; i++)
            {
                int slot = reader.NextByte();
                pack.shown[slot] = reader.NextAutoString();
            }
            if (pack.mode == BackpackMode.Held) view.Follow(pack.position, pack.rotation);
            Show(pack);
            if (pack.mode == BackpackMode.Open) view.ShowContents(pack.shown);
        }

        private void OnPose(WornBackpack view, Vector3 position, Quaternion rotation)
        {
            if (view == null || view.IsMine || !_packs.TryGetValue(view.Owner ?? string.Empty, out Pack pack) || pack.view != view || pack.mode != BackpackMode.Held) return;
            view.Follow(position, rotation);
        }

        private void OnOtherPlayerJoined()
        {
            Pack mine = Mine;
            if (mine != null) Announce(mine);
        }

        /// <summary>A player left: their backpack comes off their avatar at once, and the master despawns it.</summary>
        private void OnPlayerLeft(string playerId)
        {
            if (string.IsNullOrEmpty(playerId) || playerId == PlayerManager.LocalPlayerId) return;
            if (!_worn.TryGetValue(playerId, out WornBackpack worn) || worn == null) return;
            worn.Dismount();
            if (PlayerManager.IsMaster) WorldManager.Despawn(worn.GetComponent<NetworkObject>(), $"OnPlayerLeft() '{gameObject.name}' '{playerId}' left");
        }
    }
}
