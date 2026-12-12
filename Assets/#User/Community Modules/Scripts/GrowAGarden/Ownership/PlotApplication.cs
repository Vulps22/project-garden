using Fusion;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden.Ownership
{
    /// <summary>
    /// Turns a plain CollectibleEntity ("blank_scroll") into a Plot application: which Plot it was
    /// dropped on, and the accept decision when the owner carries it back into the hut.
    ///
    /// A sibling component, not a subclass — CollectibleEntity's Awake is private, so a derived
    /// class's own Awake would not override it (a fragile, non-obvious trap), and this codebase's
    /// own convention is small components reading a host's small public API rather than
    /// subclassing MonoBehaviours. This shares CollectibleEntity's own NetworkMessenger (each
    /// dispensed scroll is its own NetworkObject) and adds message ids 5-7, appended to
    /// CollectibleMessageType rather than a second enum — see that enum's own note.
    ///
    /// The accept decision lives here, not in an external manager, because there is no fixed
    /// external owner to pre-subscribe to: unlike a Deed (always PlotLeaseManager's _currentDeed)
    /// or dispenser stock (always DispensingEntity's _currentItem), a loose application scroll's
    /// target Plot is only known once it has actually been dropped somewhere. Same shape as
    /// PlotCleanup.OnPlayerDestroyed: resolve the manager dynamically, master-gate, call a public
    /// mutator directly.
    /// </summary>
    public class PlotApplication : MonoBehaviour
    {
        [SerializeField] private CollectibleEntity _collectible;
        [SerializeField] private NetworkMessenger _networkBridge;

        /// <summary>Which Plot this scroll was last dropped on. 0 = not yet dropped anywhere.</summary>
        public uint AssociatedPlotId { get; private set; }

        private void Awake()
        {
            _networkBridge.MessageToAll += OnMessageToAll;
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
        }

        private void OnDestroy()
        {
            if (_networkBridge != null) _networkBridge.MessageToAll -= OnMessageToAll;
            PlayerManager.OtherPlayerJoined -= OnOtherPlayerJoined;
        }

        /// <summary>Fusion does not replay the announcement: a joiner, and so a later master, hears the scroll's Plot again.</summary>
        private void OnOtherPlayerJoined()
        {
            if (PlayerManager.IsMaster && AssociatedPlotId != 0 && _networkBridge.CanSend) Associate(AssociatedPlotId);
        }

        /// <summary>The holder walked this scroll onto a Plot — see PlotApplicationZone. Every
        /// client hears this; only the master commits it, same as every other fact here.</summary>
        public void RequestAssociatePlot(uint plotId)
        {
            var writer = new BytesWriter(BytesWriter.IntSize);
            writer.AddInt((int)plotId);
            _networkBridge.SendToAll((byte)CollectibleMessageType.associateRequest, writer.Data);
        }

        /// <summary>The holder walked this scroll into the hut's accept zone — see
        /// ApplicationAcceptZone. No payload: the master reads the target Plot and the current
        /// holder off state everyone already has.</summary>
        public void RequestAccept()
        {
            // The holder's own client: only the Plot's owner may accept, and the database checks it.
            PlotLeaseManager plot = ResolvePlot();
            string applicant = _collectible.TakenBy;
            if (plot != null && !string.IsNullOrEmpty(applicant) && plot.OwnerId == PlayerManager.LocalPlayerId)
            {
                plot.AddTeammate(applicant);
                Logger.Info($"RequestAccept() '{gameObject.name}' — accepting '{applicant}' onto {plot.PlotId}");
            }
            else
            {
                Logger.Warn($"RequestAccept() '{gameObject.name}' — not the owner of Plot {AssociatedPlotId}; not accepted");
            }
            _networkBridge.SendToAll((byte)CollectibleMessageType.acceptRequest, new byte[0]);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            switch ((CollectibleMessageType)id)
            {
                case CollectibleMessageType.associateRequest:
                    if (!PlayerManager.IsMaster) return;
                    var reader = new BytesReader(data);
                    if (!reader.IsValid) return;
                    Associate((uint)reader.NextInt());
                    break;

                case CollectibleMessageType.associated:
                    var aReader = new BytesReader(data);
                    if (!aReader.IsValid) return;
                    AssociatedPlotId = (uint)aReader.NextInt();
                    break;

                case CollectibleMessageType.acceptRequest:
                    if (!PlayerManager.IsMaster) return;
                    OnAcceptRequested();
                    break;
            }
        }

        /// <summary>Master only. Announces which Plot this scroll now sits on.</summary>
        private void Associate(uint plotId)
        {
            var writer = new BytesWriter(BytesWriter.IntSize);
            writer.AddInt((int)plotId);
            _networkBridge.SendToAll((byte)CollectibleMessageType.associated, writer.Data);
        }

        /// <summary>
        /// Master only. Discards the scroll whatever the outcome (the owner's own client has already asked the database to
        /// add the applicant): once taken, its auto-recall is off for good, so a scroll left lying about is litter.
        /// </summary>
        private void OnAcceptRequested() => _collectible.Discard();

        private PlotLeaseManager ResolvePlot()
        {
            if (AssociatedPlotId == 0) return null;

            return WorldManager.Find<PlotLeaseManager>(AssociatedPlotId);
        }

        private void OnValidate()
        {
            if (_collectible == null) _collectible = GetComponent<CollectibleEntity>();
            if (_networkBridge == null) _networkBridge = GetComponent<NetworkMessenger>();
        }
    }
}
