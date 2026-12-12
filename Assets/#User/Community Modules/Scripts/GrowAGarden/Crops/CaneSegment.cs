using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>
    /// One standing segment of a sugar cane stalk. Grabbing it breaks it, and everything above it drops
    /// (SugarCanePlant.Break). A VR hand selects it; a 2D player presses F at it (DesktopInteraction). Local, never
    /// networked: the stalk lays its segments out from the clock on every client.
    /// </summary>
    [RequireComponent(typeof(XRSimpleInteractable))]
    public class CaneSegment : MonoBehaviour
    {
        [SerializeField] private XRSimpleInteractable _interactable;
        [SerializeField] private Collider _collider;

        private SugarCanePlant _plant;
        private int _index;

        /// <summary>Fully grown and standing, so it can be broken. The one still growing on top cannot.</summary>
        public bool IsBreakable { get; private set; }

        public bool MayBeBrokenByLocalPlayer => _plant != null && _plant.MayBeBrokenByLocalPlayer;

        public void Bind(SugarCanePlant plant, int index)
        {
            _plant = plant;
            _index = index;
        }

        private void Awake()
        {
            if (_interactable == null) _interactable = GetComponent<XRSimpleInteractable>();
            if (_collider == null) _collider = GetComponent<Collider>();
            _interactable.selectEntered.AddListener(OnSelected);
        }

        private void OnDestroy()
        {
            if (_interactable != null) _interactable.selectEntered.RemoveListener(OnSelected);
        }

        private void OnSelected(SelectEnterEventArgs args) => Break();

        public void Break()
        {
            if (IsBreakable && _plant != null) _plant.Break(_index);
        }

        public void SetBreakable(bool breakable)
        {
            if (IsBreakable == breakable) return;
            IsBreakable = breakable;
            if (_interactable != null) _interactable.enabled = breakable;
            if (_collider != null) _collider.enabled = breakable;
        }

        private void OnValidate()
        {
            if (_interactable == null) _interactable = GetComponent<XRSimpleInteractable>();
            if (_collider == null) _collider = GetComponent<Collider>();
        }
    }
}
