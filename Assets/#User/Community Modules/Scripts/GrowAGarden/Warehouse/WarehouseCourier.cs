using Fusion;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Warehouse
{
    /// <summary>
    /// Brings an item out of a warehouse into the world (docs/persistence.md → The warehouse table). Only the master spawns,
    /// so the owner's client, once the database has let the item go, asks the master for one of that kind at the hand; the
    /// master spawns it (a seed already the owner's) and says which it is (0 when it could not), and the owner's hand is
    /// moved onto it as it arrives here bought.
    /// </summary>
    public class WarehouseCourier : MonoBehaviour
    {
        private const byte REQUEST_ID = 27;     // owner -> master: owner id, token, item id, position, rotation
        private const byte DELIVERED_ID = 28;   // master -> all: owner id, token, network id

        [Tooltip("SceneManager's messenger. Message ids 27-28 on it; ShopKeeper has 24-26.")]
        [SerializeField] private NetworkMessenger _bridge;

        private static WarehouseCourier _instance;
        private readonly Dictionary<uint, Action<uint>> _waiting = new Dictionary<uint, Action<uint>>();
        private uint _nextToken = 1;

        /// <summary>
        /// The network prefab an item id names ("seed.carrot") among those this scene load registered, or null. Looked up
        /// every time, never kept: the assembly outlives a scene reload, and a prefab remembered from the last load is not
        /// registered on this one (2026-11-19: every take after an instance change failed so).
        /// </summary>
        public static NetworkObject PrefabFor(string itemId)
        {
            SceneNetworking net = SceneNetworking.Instance;
            if (string.IsNullOrEmpty(itemId) || net == null) return null;
            foreach (NetworkObject prefab in net.NetworkPrefabs.Keys)
                if (prefab != null && ItemEntity.Of(prefab) == itemId) return prefab;
            return null;
        }

        /// <summary>Asks the master for an item of this kind here. delivered gets its network id once it exists; false if it could not be asked.</summary>
        public static bool Request(string itemId, Vector3 position, Quaternion rotation, Action<uint> delivered)
        {
            if (_instance == null || _instance._bridge == null || !_instance._bridge.CanSend) return false;
            string me = PlayerManager.LocalPlayerId ?? string.Empty;
            uint token = _instance._nextToken++;
            _instance._waiting[token] = delivered;
            var writer = new BytesWriter(sizeof(short) * 2 + System.Text.Encoding.UTF8.GetByteCount(me) + System.Text.Encoding.UTF8.GetByteCount(itemId)
                                         + BytesWriter.IntSize + BytesWriter.Vector3Size + BytesWriter.QuaternionSize);
            writer.AddAutoString(me);
            writer.AddInt((int)token);
            writer.AddAutoString(itemId);
            writer.AddVector3(position);
            writer.AddQuaternion(rotation);
            _instance._bridge.SendToAll(REQUEST_ID, writer.Data);
            Logger.Info($"Request() 'WarehouseCourier' — asked for '{itemId}' out of the warehouse");
            return true;
        }

        // Hands waiting for their real item, by its network id: handed over when that seed arrives here, already bought.
        private readonly Dictionary<uint, (IXRSelectInteractor hand, IXRSelectInteractable standIn)> _handOvers = new Dictionary<uint, (IXRSelectInteractor, IXRSelectInteractable)>();

        /// <summary>Moves a hand from the shelf's stand-in onto the real item, now if this client has it bought, else as it arrives.</summary>
        public static void HandOver(uint networkId, IXRSelectInteractor hand, IXRSelectInteractable standIn)
        {
            if (_instance == null) return;
            Seed seed = WorldManager.Find<Seed>(networkId);
            if (seed != null && seed.IsBought) { Swap(seed, hand, standIn); return; }
            _instance._handOvers[networkId] = (hand, standIn);
        }

        private void OnAnyPurchased(Seed seed)
        {
            if (seed == null || !_handOvers.TryGetValue(seed.NetworkId, out var waiting)) return;
            _handOvers.Remove(seed.NetworkId);
            Swap(seed, waiting.hand, waiting.standIn);
        }

        private static void Swap(Seed seed, IXRSelectInteractor hand, IXRSelectInteractable standIn)
        {
            XRGrabInteractable grab = seed.GetComponentInChildren<XRGrabInteractable>();
            if (grab == null || grab.interactionManager == null) { Logger.Warn($"Swap() 'WarehouseCourier' — '{seed.name}' has nothing to grab; left where it appeared"); return; }
            var manager = grab.interactionManager;
            if (hand is XRBaseInteractor holding && holding != null && standIn is UnityEngine.Object o && o != null && holding.IsSelecting(standIn))
                manager.SelectExit(hand, standIn);
            if (hand is XRBaseInteractor free && free != null && !free.hasSelection && manager.IsSelectPossible(hand, grab)) manager.SelectEnter(hand, grab);
        }

        private void Awake() => _instance = this;

        private void Start()
        {
            Seed.AnyPurchased += OnAnyPurchased;
            if (_bridge != null) _bridge.MessageToAll += OnMessageToAll;
            else Logger.Error($"Start() '{gameObject.name}' — no messenger; nothing can come out of a warehouse");
        }

        private void OnDestroy()
        {
            Seed.AnyPurchased -= OnAnyPurchased;
            if (_bridge != null) _bridge.MessageToAll -= OnMessageToAll;
            if (_instance == this) _instance = null;
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            if (id == REQUEST_ID) OnRequested(data);
            else if (id == DELIVERED_ID) OnDelivered(data);
        }

        /// <summary>Master only: spawns the item, a seed already the owner's.</summary>
        private void OnRequested(byte[] data)
        {
            if (!PlayerManager.IsMaster) return;
            var reader = new BytesReader(data);
            string owner = reader.NextAutoString();
            uint token = (uint)reader.NextInt();
            string itemId = reader.NextAutoString();
            Vector3 position = reader.NextVector3();
            Quaternion rotation = reader.NextQuaternion();

            NetworkObject prefab = PrefabFor(itemId);
            NetworkObject spawned = prefab == null ? null : WorldManager.Spawn(prefab, position, rotation, $"OnRequested() '{gameObject.name}' {itemId}");
            if (spawned == null) Logger.Warn($"OnRequested() '{gameObject.name}' — could not make '{itemId}' for '{owner}'; it goes back in their warehouse");
            else if (spawned.TryGetComponent(out Seed seed)) seed.Purchase(owner);
            uint made = spawned == null ? 0u : spawned.Id.Raw;

            var writer = new BytesWriter(sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(owner) + BytesWriter.IntSize * 2);
            writer.AddAutoString(owner);
            writer.AddInt((int)token);
            writer.AddInt((int)made);
            _bridge.SendToAll(DELIVERED_ID, writer.Data);
            Logger.Info($"OnRequested() '{gameObject.name}' — '{itemId}' out of '{owner}'s warehouse");
        }

        private void OnDelivered(byte[] data)
        {
            var reader = new BytesReader(data);
            string owner = reader.NextAutoString();
            uint token = (uint)reader.NextInt();
            uint networkId = (uint)reader.NextInt();
            if (owner != PlayerManager.LocalPlayerId || !_waiting.TryGetValue(token, out Action<uint> delivered)) return;
            _waiting.Remove(token);
            delivered?.Invoke(networkId);
        }

        private void OnValidate()
        {
            if (_bridge == null) _bridge = GetComponent<NetworkMessenger>();
        }
    }
}
