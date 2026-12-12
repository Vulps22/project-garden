using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.Economy
{
    /// <summary>
    /// Everyone's Thatch in this room, as the database has it: a read-only view. The database moves Thatch (buy and sell
    /// reducers, docs/persistence.md); this mirrors the room_players view and drives the scoreboard and
    /// PlayerBalanceChanged.
    /// </summary>
    public class EconomyManager : MonoBehaviour
    {
        public static EconomyManager Instance;
        public static event Action<int, int> PlayerBalanceChanged;

        /// <summary>Raised on every client when the room's balances have been read again.</summary>
        public static event Action TableApplied;

        [SerializeField] private BalanceDisplayManager _balanceDisplayManager;

        private readonly Dictionary<string, PlayerBalance> _balances = new Dictionary<string, PlayerBalance>();
        private int _localBalance = int.MinValue;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void OnEnable()
        {
            PersistenceBridge.RoomPlayersChanged += Refresh;
            PersistenceBridge.LocalPlayerChanged += Refresh;
            PlayerBridge.BecameWorldMaster += Refresh;
            Refresh();
        }

        private void OnDisable()
        {
            PersistenceBridge.RoomPlayersChanged -= Refresh;
            PersistenceBridge.LocalPlayerChanged -= Refresh;
            PlayerBridge.BecameWorldMaster -= Refresh;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Reads the room's balances again, says if the local player's moved, and redraws the scoreboard.</summary>
        private void Refresh()
        {
            _balances.Clear();
            foreach ((string somniumId, string name, long thatch) in PersistenceBridge.RoomPlayers)
                _balances[somniumId] = new PlayerBalance(somniumId, name, (int)thatch);

            PersistedPlayer local = PersistenceBridge.LocalPlayer;
            if (local.Exists) _balances[local.SomniumId] = new PlayerBalance(local.SomniumId, local.Name, (int)local.Thatch);

            UpdateDisplay();
            TableApplied?.Invoke();

            if (!local.Exists) return;
            int now = (int)local.Thatch;
            int before = _localBalance;
            _localBalance = now;
            if (before != int.MinValue && before != now) PlayerBalanceChanged?.Invoke(now, before);
        }

        private void UpdateDisplay()
        {
            if (_balanceDisplayManager == null) return;
            PlayerBalance[] sorted = _balances.Values.OrderByDescending(b => b.GetBalance()).ToArray();
            _balanceDisplayManager.Set(sorted.Select(b => b.GetPlayerName()).ToArray(), sorted.Select(b => b.GetBalance()).ToArray());
        }

        /// <summary>The local player's balance, or null before the database has said.</summary>
        public PlayerBalance GetLocalPlayer()
        {
            PersistedPlayer local = PersistenceBridge.LocalPlayer;
            return local.Exists ? GetPlayer(local.SomniumId) : null;
        }

        /// <summary>Everyone in this room with a balance.</summary>
        public IEnumerable<string> PlayerIds => _balances.Keys;

        /// <summary>Returns the balance for <paramref name="id"/>, or null if unknown.</summary>
        public PlayerBalance GetPlayer(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            _balances.TryGetValue(id, out PlayerBalance player);
            return player;
        }
    }
}
