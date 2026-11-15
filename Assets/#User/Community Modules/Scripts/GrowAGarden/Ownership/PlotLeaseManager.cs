using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using UnityEngine;
using Vulps.GrowAGarden.Interaction;
using Vulps.GrowAGarden.Islands;
using Vulps.GrowAGarden.Notifications;
using Vulps.GrowAGarden.Persistence;

namespace Vulps.GrowAGarden.Ownership
{
    /// <summary>
    /// A Plot's claim, and the deed that represents it while it is unclaimed. Who owns it and who else may use it are the
    /// database's rows for this instance (my_plots, my_plot_access; docs/plot-ownership.md), mirrored here on every client;
    /// the client that acts calls the reducer. The deed is part of the Garden, not spawned: shown while the Plot is free,
    /// hidden while it is claimed, on every client from the mirrored owner.
    /// </summary>
    public class PlotLeaseManager : MonoBehaviour
    {
        private const string PLOTS = "my_plots";
        private const string ACCESS = "my_plot_access";

        [SerializeField] private NetworkMessenger _networkBridge;

        [Tooltip("Where the deed sits, roughly a metre above the plot centre.")]
        [SerializeField] private Socket _deedSocket;

        [Tooltip("This Plot's own deed, placed beside it in the BorderedPlot prefab: shown while the Plot is free, hidden " +
                 "while it is claimed. Never spawned or despawned.")]
        [SerializeField] private CollectibleEntity _deed;

        /// <summary>Whose Plot this is, or null when free.</summary>
        public string OwnerId { get; private set; }
        public bool IsClaimed => !string.IsNullOrEmpty(OwnerId);

        /// <summary>Fires on every client after OwnerId changes, claimed or freed. Read OwnerId/IsClaimed from the sender.</summary>
        public event System.Action<PlotLeaseManager> OwnerChanged;

        /// <summary>This Plot's NetworkId, which a PlotApplication stamps on the scroll dropped on it.</summary>
        public uint NetworkId => _networkBridge?.Object == null ? 0u : _networkBridge.Object.Id.Raw;

        /// <summary>This Plot's name within an instance: where its Garden stands, to the metre, and its place among the Garden's Plots. The database keys it by instance too.</summary>
        public string PlotId => _plotId ??= NameOf();
        private string _plotId;

        private string NameOf()
        {
            Garden garden = GetComponentInParent<Garden>();
            int index = garden == null ? -1 : System.Array.IndexOf(garden.Plots, this);
            if (index < 0) return null;
            Vector3 at = garden.transform.position;
            return $"Plot {Mathf.RoundToInt(at.x)},{Mathf.RoundToInt(at.z)} #{index}";
        }

        private readonly List<string> _teammateIds = new List<string>();

        /// <summary>Who else may plant and harvest here. Four at most.</summary>
        public IReadOnlyList<string> TeammateIds => _teammateIds;

        /// <summary>Fires on every client after the teammate list changes. Read TeammateIds from the sender.</summary>
        public event System.Action<PlotLeaseManager> TeammatesChanged;

        private void Awake() => PersistenceBridge.Subscribe($"SELECT * FROM {PLOTS}", $"SELECT * FROM {ACCESS}");

        private void Start()
        {
            if (PlotId == null) { Logger.Error($"Start() '{gameObject.name}' — not one of a Garden's Plots; it can never be claimed"); return; }

            PersistenceBridge.TableChanged += OnTableChanged;
            PersistenceBridge.RoomJoined += ApplyRows;
            if (_deed == null) Logger.Error($"Start() '{gameObject.name}' — no deed wired; this Plot can never be claimed");
            else _deed.TakeRequested += OnDeedTakeRequested;
            ApplyRows();
            ShowDeed();
        }

        private void OnDestroy()
        {
            if (_deed != null) _deed.TakeRequested -= OnDeedTakeRequested;
            PersistenceBridge.TableChanged -= OnTableChanged;
            PersistenceBridge.RoomJoined -= ApplyRows;
        }

        private void OnTableChanged(string table)
        {
            if (table == PLOTS || table == ACCESS) ApplyRows();
        }

        /// <summary>Takes this Plot's owner and teammates from this instance's rows; the master uproots a Plot that has just been freed.</summary>
        private void ApplyRows()
        {
            if (PlotId == null || !PersistenceBridge.IsConnected || !PersistenceBridge.InRoom) return;

            string owner = null;
            foreach (JArray row in PersistenceBridge.Rows(PLOTS))
                if ((string)row[2] == PlotId) owner = (string)row[3];

            var teammates = new List<string>();
            foreach (JArray row in PersistenceBridge.Rows(ACCESS))
            {
                string player = (string)row[4];
                if ((string)row[3] == PlotId && player != owner && !teammates.Contains(player)) teammates.Add(player);
            }
            teammates.Sort(System.StringComparer.Ordinal);

            if (owner != OwnerId)
            {
                bool freed = IsClaimed && string.IsNullOrEmpty(owner);
                OwnerId = string.IsNullOrEmpty(owner) ? null : owner;
                Logger.Info($"ApplyRows() '{gameObject.name}' — {PlotId} {(IsClaimed ? $"owned by '{OwnerId}'" : "free")}");
                if (freed && PlayerManager.IsMaster && TryGetComponent(out PlotStateManager state)) state.UprootAll();
                ShowDeed();
                OwnerChanged?.Invoke(this);
            }

            if (!SameList(teammates, _teammateIds))
            {
                _teammateIds.Clear();
                _teammateIds.AddRange(teammates);
                TeammatesChanged?.Invoke(this);
            }
        }

        private static bool SameList(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>The deed is shown exactly while the Plot is free, on every client. Hidden it is out of play: nothing moves it from wherever the hand let go. Shown it is held in its socket and called back if away.</summary>
        private void ShowDeed()
        {
            if (_deed == null) return;
            _deed.SetHidden(IsClaimed);
            if (_deedSocket == null) return;
            if (IsClaimed) { _deedSocket.Release(); return; }
            _deedSocket.Hold(_deed.gameObject);
            if (!_deed.IsHeld && _deedSocket.HasLeft(_deed.gameObject)) _deedSocket.RecallHere();
        }

        // ── Claiming ──────────────────────────────────────────────────────────────

        /// <summary>The holder carried the deed into the shed (DeedClaimZone). Only the holder's client claims: it is the one whose hand is on it.</summary>
        private void OnDeedTakeRequested(CollectibleEntity deed)
        {
            if (deed != _deed || IsClaimed || !deed.IsHeld || PlotId == null) return;
            Logger.Info($"OnDeedTakeRequested() '{gameObject.name}' — claiming {PlotId}");
            PersistenceBridge.Call("claim_plot", (claimed, why) =>
            {
                if (claimed) return;
                Logger.Warn($"OnDeedTakeRequested() '{gameObject.name}' — {PlotId} not claimed: {why}");
                Notifier.Push(why == "already claimed" ? "Someone has already claimed this Plot" : "Couldn't claim this Plot. Try again");
            }, PlotId);
        }

        /// <summary>The owner's client gives the Plot up.</summary>
        public void Relinquish()
        {
            if (PlotId == null || OwnerId != PlayerManager.LocalPlayerId) return;
            PersistenceBridge.Call("relinquish_plot", PlotId);
        }

        // ── Teammates ─────────────────────────────────────────────────────────────

        /// <summary>The owner's client lets a player use this Plot (an accepted application).</summary>
        public void AddTeammate(string playerId)
        {
            if (PlotId == null || string.IsNullOrEmpty(playerId) || OwnerId != PlayerManager.LocalPlayerId) return;
            PersistenceBridge.Call("add_teammate", (added, why) =>
            {
                if (added) return;
                Logger.Warn($"AddTeammate() '{gameObject.name}' — '{playerId}' not added to {PlotId}: {why}");
                if (why == "already four teammates") Notifier.Push("This Plot already has four teammates");
            }, PlotId, playerId);
        }

        /// <summary>The owner's client takes a teammate's access away (the roster's revoke gesture).</summary>
        public void RequestRemoveTeammate(string playerId) => RemoveTeammate(playerId);

        /// <summary>The owner's client takes a teammate's access away.</summary>
        public void RemoveTeammate(string playerId)
        {
            if (PlotId == null || string.IsNullOrEmpty(playerId) || OwnerId != PlayerManager.LocalPlayerId) return;
            PersistenceBridge.Call("remove_teammate", PlotId, playerId);
        }

        private void OnValidate()
        {
            if (_networkBridge == null) _networkBridge = GetComponent<NetworkMessenger>();
            if (_deedSocket == null) _deedSocket = GetComponentInChildren<Socket>(true);
        }
    }
}
