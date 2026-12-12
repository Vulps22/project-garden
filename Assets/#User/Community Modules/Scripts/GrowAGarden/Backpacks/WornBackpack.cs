using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Vulps.GrowAGarden.Interaction;
using Vulps.GrowAGarden.Ownership;

namespace Vulps.GrowAGarden.Backpacks
{
    /// <summary>Where a backpack is: on its owner's back, in its owner's hand, or put down and open.</summary>
    public enum BackpackMode : byte
    {
        Worn = 0,
        Held = 1,
        Open = 2,
    }

    /// <summary>
    /// One player's backpack as this client sees it (docs/items.md → The backpack): local scenery made by BackpackKeeper
    /// from what the owner announces. Worn, every client places it on the owner's back from their head; held, the owner's
    /// hand moves it and everyone else follows the poses the owner sends; open, it stands where it was put with its grid
    /// of bubbles above it. Only the owner's copy can be grabbed, and only the owner's bubbles take items.
    /// </summary>
    public class WornBackpack : MonoBehaviour, IHeldObject
    {
        public const float SPACING = 0.24f;
        public const float LIFT = 0.45f;
        public const float BUBBLE = 0.2f;

        private const float FOLLOW = 12f;
        private static readonly Vector3 ON_BACK = new Vector3(0f, -0.45f, -0.22f);
        private static readonly Vector3 GRAB_SIZE = new Vector3(0.36f, 0.45f, 0.22f);
        private static readonly Color BUBBLE_TINT = new Color(0.6f, 0.85f, 1f, 0.25f);

        private readonly List<Transform> _bubbles = new List<Transform>();
        private BackpackKeeper _keeper;
        private string _owner;
        private bool _mine;
        private XRGrabInteractable _grab;
        private IXRSelectInteractor _hand;
        private Transform _grid;
        private Mesh _bubbleMesh;
        private Material _bubbleMaterial;
        private BackpackMode _mode;
        private Vector3 _position;
        private Quaternion _rotation = Quaternion.identity;
        private int _side;

        /// <summary>The owner's hand took hold of it. Owner's copy only.</summary>
        public event Action Grabbed;

        /// <summary>The owner's hand let go of it, here. Owner's copy only.</summary>
        public event Action<Vector3> Released;

        public string HolderId => _hand != null ? _owner : null;

        public bool IsHeld => _hand != null;

        public BackpackMode Mode => _mode;

        public static WornBackpack Create(BackpackKeeper keeper, string owner, bool mine, GameObject model, Mesh bubbleMesh, Shader bubbleShader, XRGrabInteractable like)
        {
            var root = new GameObject($"Backpack ({owner})");
            root.transform.SetParent(keeper.transform, false);
            WornBackpack view = root.AddComponent<WornBackpack>();
            view.Build(keeper, owner, mine, model, bubbleMesh, bubbleShader, like);
            return view;
        }

        private void Build(BackpackKeeper keeper, string owner, bool mine, GameObject model, Mesh bubbleMesh, Shader bubbleShader, XRGrabInteractable like)
        {
            _keeper = keeper;
            _owner = owner;
            _mine = mine;
            _bubbleMesh = bubbleMesh;
            if (bubbleShader != null)
            {
                _bubbleMaterial = new Material(bubbleShader) { name = "Backpack bubble" };
                _bubbleMaterial.SetColor("_Tint", BUBBLE_TINT);
            }
            if (model != null)
            {
                GameObject shown = Instantiate(model, transform, false);
                foreach (Collider c in shown.GetComponentsInChildren<Collider>(true)) Destroy(c);
            }
            if (!mine) return;

            if (like != null) gameObject.layer = like.gameObject.layer;
            var box = gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, GRAB_SIZE.y * 0.5f, 0f);
            box.size = GRAB_SIZE;
            var body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            _grab = gameObject.AddComponent<XRGrabInteractable>();
            if (like != null) _grab.interactionLayers = like.interactionLayers;
            _grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            _grab.throwOnDetach = false;
            _grab.selectEntered.AddListener(OnGrabbed);
            _grab.selectExited.AddListener(OnReleased);
        }

        private void OnDestroy()
        {
            if (_grab != null)
            {
                _grab.selectEntered.RemoveListener(OnGrabbed);
                _grab.selectExited.RemoveListener(OnReleased);
            }
            if (_bubbleMaterial != null) Destroy(_bubbleMaterial);
        }

        private void OnGrabbed(SelectEnterEventArgs args)
        {
            _hand = args.interactorObject;
            Grabbed?.Invoke();
        }

        private void OnReleased(SelectExitEventArgs args)
        {
            _hand = null;
            Released?.Invoke(transform.position);
        }

        /// <summary>Lets go of it in the owner's hand, as when it goes back on by B.</summary>
        public void Drop()
        {
            if (_hand != null && _grab != null && _grab.interactionManager != null) _grab.interactionManager.SelectExit(_hand, (IXRSelectInteractable)_grab);
            _hand = null;
        }

        /// <summary>Shows it as the owner said: where it is, and the grid of a side × side bubbles when open.</summary>
        public void Show(BackpackMode mode, Vector3 position, Quaternion rotation, int side)
        {
            _mode = mode;
            _position = position;
            _rotation = rotation;
            if (mode == BackpackMode.Open)
            {
                if (_hand == null) transform.SetPositionAndRotation(position, rotation);
                BuildGrid(side);
            }
            else ClearGrid();
        }

        /// <summary>Someone else's backpack in their hand: where it is now.</summary>
        public void Follow(Vector3 position, Quaternion rotation)
        {
            _position = position;
            _rotation = rotation;
        }

        /// <summary>The bubble for a slot, or null when the grid is closed or has no such slot.</summary>
        public Transform Bubble(int slot) => slot >= 0 && slot < _bubbles.Count ? _bubbles[slot] : null;

        /// <summary>The slot of the bubble a point is in, or -1.</summary>
        public int SlotAt(Vector3 point)
        {
            float reach = BUBBLE * 0.75f;
            int best = -1;
            float bestDistance = reach * reach;
            for (int i = 0; i < _bubbles.Count; i++)
            {
                float d = (_bubbles[i].position - point).sqrMagnitude;
                if (d > bestDistance) continue;
                bestDistance = d;
                best = i;
            }
            return best;
        }

        /// <summary>Where a slot's bubble sits for a backpack standing at a pose.</summary>
        public static Vector3 BubbleAt(Vector3 position, Quaternion rotation, int side, int slot) =>
            position + rotation * new Vector3((slot % side - (side - 1) * 0.5f) * SPACING, LIFT + slot / side * SPACING, 0f);

        /// <summary>Where a player's backpack sits when worn: behind their head and below it, turned with it. False when their head is not known here.</summary>
        public static bool TryBack(string owner, bool mine, out Vector3 position, out Quaternion rotation)
        {
            Transform head = mine ? PlayerManager.LocalPlayerHead : PlayerManager.RemotePlayerHead(owner);
            position = default;
            rotation = Quaternion.identity;
            if (head == null) return false;
            rotation = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
            position = head.position + rotation * ON_BACK;
            return true;
        }

        private void BuildGrid(int side)
        {
            if (_grid != null && _side == side) return;
            ClearGrid();
            _side = side;
            _grid = new GameObject("Bubbles").transform;
            _grid.SetParent(transform, false);
            for (int slot = 0; slot < side * side; slot++)
            {
                var bubble = new GameObject($"Bubble {slot}");
                bubble.transform.SetParent(_grid, false);
                bubble.transform.localPosition = BubbleAt(Vector3.zero, Quaternion.identity, side, slot);
                bubble.transform.localScale = Vector3.one * BUBBLE;
                if (_bubbleMesh != null && _bubbleMaterial != null)
                {
                    bubble.AddComponent<MeshFilter>().sharedMesh = _bubbleMesh;
                    var shown = bubble.AddComponent<MeshRenderer>();
                    shown.sharedMaterial = _bubbleMaterial;
                    shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                if (_mine)
                {
                    var zone = bubble.AddComponent<SphereCollider>();
                    zone.isTrigger = true;
                    zone.radius = 0.5f;
                    bubble.AddComponent<BackpackBubble>().Init(_keeper, slot);
                }
                _bubbles.Add(bubble.transform);
            }
        }

        private void ClearGrid()
        {
            _bubbles.Clear();
            if (_grid != null) Destroy(_grid.gameObject);
            _grid = null;
            _side = 0;
        }

        private void LateUpdate()
        {
            if (_mine && _hand != null) return;
            switch (_mode)
            {
                case BackpackMode.Worn:
                    if (TryBack(_owner, _mine, out Vector3 back, out Quaternion turn)) transform.SetPositionAndRotation(back, turn);
                    break;
                case BackpackMode.Held:
                    if (_mine) break;
                    float t = 1f - Mathf.Exp(-FOLLOW * Time.deltaTime);
                    transform.SetPositionAndRotation(Vector3.Lerp(transform.position, _position, t), Quaternion.Slerp(transform.rotation, _rotation, t));
                    break;
            }
        }
    }
}
