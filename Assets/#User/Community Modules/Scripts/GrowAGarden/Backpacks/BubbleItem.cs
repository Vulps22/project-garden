using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Backpacks
{
    /// <summary>
    /// What a backpack's bubble holds, as scenery (ItemScenery), shrunk to fit the bubble, as a warehouse box shows its item
    /// (StoredItem). It settles into the bubble from where the item was let go. In the owner's open backpack it can be
    /// grabbed (a VR hand, or F in 2D): BackpackKeeper takes the item out and moves the hand onto the real one.
    /// </summary>
    public class BubbleItem : MonoBehaviour, IHeldObject
    {
        private const float SETTLE_SECONDS = 0.3f;

        private BackpackKeeper _keeper;
        private XRGrabInteractable _grab;
        private IXRSelectInteractor _hand;
        private Vector3 _fromPosition;
        private Quaternion _fromRotation;
        private Vector3 _fromScale = Vector3.one;
        private float _settled = 1f;

        public int Slot { get; private set; }
        public string ItemId { get; private set; }

        /// <summary>On its way out of the bubble: left alone until the hand has the real item.</summary>
        public bool Taking { get; set; }

        public string HolderId => _hand != null ? PlayerManager.LocalPlayerId : null;

        public IXRSelectInteractor Hand => _hand;

        public IXRSelectInteractable Grab => _grab;

        /// <summary>
        /// keeper: set for the owner's own bubbles only, which makes it grabbable; like: the real item's grab, whose physics
        /// and interaction layers it copies so a hand reaches it.
        /// </summary>
        public void Init(int slot, string itemId, float size, BackpackKeeper keeper, XRGrabInteractable like)
        {
            Slot = slot;
            ItemId = itemId;
            _keeper = keeper;
            if (keeper == null) return;
            var zone = gameObject.AddComponent<SphereCollider>();
            zone.radius = size * 0.5f;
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

        /// <summary>Starts it where the real item was, at the real item's size, and lets it settle into the bubble.</summary>
        public void SettleFrom(Vector3 position, Quaternion rotation, float realScale)
        {
            _fromPosition = transform.parent == null ? position : transform.parent.InverseTransformPoint(position);
            _fromRotation = transform.parent == null ? rotation : Quaternion.Inverse(transform.parent.rotation) * rotation;
            _fromScale = Vector3.one * realScale;
            _settled = 0f;
            Apply();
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
            _settled = 1f;
            if (!Taking && _keeper != null) _keeper.TakeOut(this);
        }

        private void OnReleased(SelectExitEventArgs args) => _hand = null;

        /// <summary>Lets go of it in whatever hand has it.</summary>
        public void Drop()
        {
            if (_hand != null && _grab != null && _grab.interactionManager != null) _grab.interactionManager.SelectExit(_hand, (IXRSelectInteractable)_grab);
            _hand = null;
        }

        /// <summary>Nothing came out: it goes back into its bubble.</summary>
        public void PutBack()
        {
            Taking = false;
            Drop();
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
        }

        private void Update()
        {
            if (_settled >= 1f || _hand != null) return;
            _settled = Mathf.Min(1f, _settled + Time.deltaTime / SETTLE_SECONDS);
            Apply();
        }

        private void Apply()
        {
            float t = Mathf.SmoothStep(0f, 1f, _settled);
            transform.localPosition = Vector3.Lerp(_fromPosition, Vector3.zero, t);
            transform.localRotation = Quaternion.Slerp(_fromRotation, Quaternion.identity, t);
            transform.localScale = Vector3.Lerp(_fromScale, Vector3.one, t);
        }
    }
}
