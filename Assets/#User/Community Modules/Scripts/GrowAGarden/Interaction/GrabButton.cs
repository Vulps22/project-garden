using System;
using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Vulps22.Test.GrowAGarden.Interaction
{
    /// <summary>
    /// A button standing in the world, pressed by grabbing it: a grab interactable that never moves, so a hand reaches it
    /// the way it reaches anything else here. Grabbing it presses it and the hand lets go at once. A 2D player presses it
    /// with F (DesktopInteraction).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(XRGrabInteractable))]
    public class GrabButton : MonoBehaviour
    {
        /// <summary>Somebody pressed this.</summary>
        public event Action Pressed;

        [Tooltip("Seconds before the button will register again, so one grab is one press.")]
        [SerializeField] private float _repeatDelay = 0.4f;

        [SerializeField] private XRGrabInteractable _grab;

        private float _nextPressAt;

        private void OnValidate()
        {
            if (_grab == null) _grab = GetComponent<XRGrabInteractable>();
        }

        private void Awake()
        {
            if (_grab == null) _grab = GetComponent<XRGrabInteractable>();
            _grab.trackPosition = false;
            _grab.trackRotation = false;
            _grab.throwOnDetach = false;
            if (TryGetComponent(out Rigidbody body))
            {
                body.isKinematic = true;
                body.useGravity = false;
            }
            _grab.selectEntered.AddListener(OnGrabbed);
        }

        private void OnDestroy()
        {
            if (_grab != null) _grab.selectEntered.RemoveListener(OnGrabbed);
        }

        private void OnGrabbed(SelectEnterEventArgs args)
        {
            Press();
            StartCoroutine(LetGo());
        }

        /// <summary>The hand lets go the frame after the grab: the button is pressed, not held.</summary>
        private IEnumerator LetGo()
        {
            yield return null;
            if (_grab != null && _grab.isSelected && _grab.interactionManager != null)
                _grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)_grab);
        }

        /// <summary>Presses the button: a hand grabbing it, or a 2D player's F.</summary>
        public void Press()
        {
            if (Time.time < _nextPressAt) return;
            _nextPressAt = Time.time + Mathf.Max(0.05f, _repeatDelay);
            Logger.Info($"Press() '{gameObject.name}' — pressed");
            Pressed?.Invoke();
        }
    }
}
