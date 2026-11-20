using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Vulps.GrowAGarden.Interaction;
using Vulps.GrowAGarden.Notifications;
using Vulps.GrowAGarden.Ownership;
using Vulps.GrowAGarden.Persistence;

namespace Vulps.GrowAGarden.Warehouse
{
    /// <summary>
    /// What a shelf box holds, as its owner sees it: local scenery made by WarehouseShed, grabbable (a VR hand, or F in
    /// 2D). Grabbing it takes the item out: the database lets it go (take), the master spawns the real one at the hand
    /// (WarehouseCourier), and the hand moves onto it. If the master cannot make one, it goes back on the shelf (store).
    /// </summary>
    public class StoredItem : MonoBehaviour, IHeldObject
    {
        private XRGrabInteractable _grab;
        private IXRSelectInteractor _hand;
        private Vector3 _homePosition;
        private Quaternion _homeRotation;

        public uint Socket { get; private set; }
        public string ItemId { get; private set; }

        /// <summary>On its way out of the warehouse: WarehouseShed leaves it until the hand has the real item.</summary>
        public bool Taking { get; private set; }

        public string HolderId => _hand != null ? PlayerManager.LocalPlayerId : null;

        /// <summary>
        /// size: the box's face; depth: how far it reaches, front to back, past the shelf's own collider, so a 2D look meets it
        /// first. like: the real item's grab, whose physics layer and interaction layers this copies: a VR hand only reaches
        /// for what is on them (a seed is on PhysicalObject, interaction layer 3), where the defaults left it ungrabbable.
        /// </summary>
        public void Init(uint socket, string itemId, float size, float depth, XRGrabInteractable like)
        {
            Socket = socket;
            ItemId = itemId;
            _homePosition = transform.localPosition;
            _homeRotation = transform.localRotation;
            var box = gameObject.AddComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = new Vector3(size, size, depth);
            var body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            if (like != null) gameObject.layer = like.gameObject.layer;
            _grab = gameObject.AddComponent<XRGrabInteractable>();
            if (like != null) _grab.interactionLayers = like.interactionLayers;
            _grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            _grab.throwOnDetach = false;
            _grab.selectEntered.AddListener(OnGrabbed);
            _grab.selectExited.AddListener(OnReleased);
        }

        private void OnDestroy()
        {
            if (_grab == null) return;
            _grab.selectEntered.RemoveListener(OnGrabbed);
            _grab.selectExited.RemoveListener(OnReleased);
        }

        private void OnGrabbed(SelectEnterEventArgs args)
        {
            _hand = args.interactorObject;
            if (Taking) return;
            Taking = true;
            Logger.Info($"OnGrabbed() '{gameObject.name}' — taking '{ItemId}' out of box {Socket}");
            PersistenceBridge.Call("take", (taken, why) =>
            {
                if (this == null) return;
                if (!taken)
                {
                    Logger.Warn($"OnGrabbed() 'StoredItem' — '{ItemId}' not taken out of box {Socket}: {why}");
                    Notifier.Push("Couldn't take that out. Try again");
                    PutBack();
                    return;
                }
                if (!WarehouseCourier.Request(ItemId, transform.position, transform.rotation, OnDelivered)) GiveUp();
            }, Socket);
        }

        private void OnReleased(SelectExitEventArgs args) => _hand = null;

        /// <summary>The master answered: the real item's network id, or 0 if it could not make one.</summary>
        private void OnDelivered(uint networkId)
        {
            if (networkId == 0) { GiveUp(); return; }
            WarehouseCourier.HandOver(networkId, _hand, _grab);
            Destroy(gameObject, 0.5f);
        }

        /// <summary>Nothing came: the item goes back in its box, so it is never lost.</summary>
        private void GiveUp()
        {
            Logger.Warn($"GiveUp() '{gameObject.name}' — '{ItemId}' could not be made; putting it back in box {Socket}");
            Notifier.Push("Couldn't take that out. Try again");
            PersistenceBridge.Call("store", (stored, why) =>
            {
                if (!stored) Logger.Error($"GiveUp() 'StoredItem' — '{ItemId}' could not go back in box {Socket}: {why}; it is lost");
            }, Socket, ItemId);
            if (_hand != null && _grab != null && _grab.interactionManager != null) _grab.interactionManager.SelectExit(_hand, _grab);
            Destroy(gameObject);   // the row comes back, and with it the box shows the item again
        }

        private void PutBack()
        {
            Taking = false;
            if (_hand != null && _grab != null && _grab.interactionManager != null) _grab.interactionManager.SelectExit(_hand, _grab);
            _hand = null;
            transform.SetLocalPositionAndRotation(_homePosition, _homeRotation);
        }
    }
}
