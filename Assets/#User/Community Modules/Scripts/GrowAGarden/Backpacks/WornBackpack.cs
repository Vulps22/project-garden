using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Vulps22.Test.GrowAGarden.Interaction;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Backpacks
{
    /// <summary>Where a backpack is: on its owner's back, in its owner's hand, or put down and open.</summary>
    public enum BackpackMode : byte
    {
        Worn = 0,
        Held = 1,
        Open = 2,
    }

    /// <summary>
    /// One player's worn backpack (docs/items.md → The backpack): a networked object the master spawns for them and names
    /// them the owner of. Worn, it is a child of the owner's avatar, on its chest bone at the back, on every client, so
    /// the avatar carries it. Held, the owner's hand moves it and everyone else follows the poses the owner sends; open,
    /// it stands where it was put with its grid of bubbles above it. Only the owner's copy can be grabbed. What it holds
    /// and where it is are the owner's to say (BackpackKeeper); this carries the messages.
    /// </summary>
    public class WornBackpack : MonoBehaviour, IHeldObject
    {
        public const float SPACING = 0.24f;
        public const float LIFT = 0.45f;
        public const float BUBBLE = 0.2f;

        private const float FOLLOW = 12f;
        private const float BEHIND = 0.16f;
        private const float MOUNT_RETRY_SECONDS = 1f;
        private static readonly Color BUBBLE_TINT = new Color(0.6f, 0.85f, 1f, 0.25f);

        [SerializeField] private NetworkMessenger _bridge;
        [SerializeField] private XRGrabInteractable _grab;

        private readonly List<Transform> _bubbles = new List<Transform>();
        private BackpackKeeper _keeper;
        private IXRSelectInteractor _hand;
        private Transform _grid;
        private Mesh _bubbleMesh;
        private Material _bubbleMaterial;
        private BackpackMode _mode;
        private Vector3 _position;
        private Quaternion _rotation = Quaternion.identity;
        private int _side;
        private Transform _mount;
        private float _nextMount;
        private bool _left;

        /// <summary>Whose it is, decided by the master; null until this client has been told.</summary>
        public string Owner { get; private set; }

        public bool IsMine => !string.IsNullOrEmpty(Owner) && Owner == PlayerManager.LocalPlayerId;

        /// <summary>The last state its owner announced, kept for whoever reads it once the owner is known.</summary>
        public byte[] LastState { get; private set; }

        /// <summary>A backpack's owner became known on this client.</summary>
        public static event Action<WornBackpack> AnyOwned;

        /// <summary>A backpack's owner announced its state: bags, mode, pose, bubbles.</summary>
        public static event Action<WornBackpack, byte[]> AnyState;

        /// <summary>A backpack's owner sent where it is in their hand.</summary>
        public static event Action<WornBackpack, Vector3, Quaternion> AnyPose;

        /// <summary>A backpack left this client.</summary>
        public static event Action<WornBackpack> AnyGone;

        /// <summary>The owner's hand took hold of it. Owner's copy only.</summary>
        public event Action Grabbed;

        /// <summary>The owner's hand let go of it, here. Owner's copy only.</summary>
        public event Action<Vector3> Released;

        public string HolderId => _hand != null ? Owner : null;

        public bool IsHeld => _hand != null;

        public uint NetworkId => _bridge != null && _bridge.Object != null ? _bridge.Object.Id.Raw : 0u;

        private void Awake()
        {
            if (_grab != null)
            {
                _grab.enabled = false;
                _grab.selectEntered.AddListener(OnGrabbed);
                _grab.selectExited.AddListener(OnReleased);
            }
            if (_bridge != null)
            {
                _bridge.MessageToAll += OnMessageToAll;
                _bridge.OnStateAuthorityChanged += OnStateAuthorityChanged;
            }
            PlayerManager.OtherPlayerJoined += OnOtherPlayerJoined;
        }

        private void OnDestroy()
        {
            if (_grab != null)
            {
                _grab.selectEntered.RemoveListener(OnGrabbed);
                _grab.selectExited.RemoveListener(OnReleased);
            }
            if (_bridge != null)
            {
                _bridge.MessageToAll -= OnMessageToAll;
                _bridge.OnStateAuthorityChanged -= OnStateAuthorityChanged;
            }
            PlayerManager.OtherPlayerJoined -= OnOtherPlayerJoined;
            if (_bubbleMaterial != null) Destroy(_bubbleMaterial);
            AnyGone?.Invoke(this);
        }

        private void OnValidate()
        {
            if (_bridge == null) _bridge = GetComponent<NetworkMessenger>();
            if (_grab == null) _grab = GetComponent<XRGrabInteractable>();
        }

        // ── Messages ──────────────────────────────────────────────────────────────

        /// <summary>Master only, just after spawning it: whose it is, said to everyone.</summary>
        public void SetOwner(string owner)
        {
            Owner = owner;
            SendOwner();
        }

        private void SendOwner()
        {
            if (_bridge == null || !_bridge.CanSend || string.IsNullOrEmpty(Owner)) return;
            var writer = new BytesWriter(sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(Owner));
            writer.AddAutoString(Owner);
            _bridge.SendToAll((byte)BackpackMessageType.owner, writer.Data);
        }

        // The master holds it and says whose it is again to a joiner, and after taking over from a master who left.
        private void OnOtherPlayerJoined()
        {
            if (_bridge != null && _bridge.Object != null && _bridge.Object.HasStateAuthority) SendOwner();
        }

        private void OnStateAuthorityChanged(bool hasAuthority)
        {
            if (hasAuthority) SendOwner();
        }

        /// <summary>The owner says what it is now (BackpackKeeper writes the payload).</summary>
        public void SendState(byte[] data)
        {
            if (_bridge != null && _bridge.CanSend) _bridge.SendToAll((byte)BackpackMessageType.state, data);
        }

        /// <summary>The owner says where it is in their hand.</summary>
        public void SendPose()
        {
            if (_bridge == null || !_bridge.CanSend) return;
            var writer = new BytesWriter(BytesWriter.Vector3Size + BytesWriter.QuaternionSize);
            writer.AddVector3(transform.position);
            writer.AddQuaternion(transform.rotation);
            _bridge.SendToAll((byte)BackpackMessageType.pose, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            switch ((BackpackMessageType)id)
            {
                case BackpackMessageType.owner:
                    string owner = new BytesReader(data).NextAutoString();
                    if (owner == Owner && _keeper != null) return;
                    Owner = owner;
                    if (_grab != null) _grab.enabled = IsMine;
                    AnyOwned?.Invoke(this);
                    break;
                case BackpackMessageType.state:
                    LastState = data;
                    if (!string.IsNullOrEmpty(Owner)) AnyState?.Invoke(this, data);
                    break;
                case BackpackMessageType.pose:
                    var reader = new BytesReader(data);
                    AnyPose?.Invoke(this, reader.NextVector3(), reader.NextQuaternion());
                    break;
            }
        }

        // ── Grab ─────────────────────────────────────────────────────────────────

        private void OnGrabbed(SelectEnterEventArgs args)
        {
            _hand = args.interactorObject;
            Unmount();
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

        // ── Showing it ───────────────────────────────────────────────────────────

        /// <summary>Set once by BackpackKeeper when the owner is known: what a bubble looks like, and who hears the bubbles.</summary>
        public void Init(BackpackKeeper keeper, Mesh bubbleMesh, Shader bubbleShader)
        {
            _keeper = keeper;
            _bubbleMesh = bubbleMesh;
            if (bubbleShader == null || _bubbleMaterial != null) return;
            _bubbleMaterial = new Material(bubbleShader) { name = "Backpack bubble" };
            _bubbleMaterial.SetColor("_Tint", BUBBLE_TINT);
        }

        public BackpackMode Mode => _mode;

        /// <summary>Shows it as the owner said: on the back, or where it is with the grid of side × side bubbles when open.</summary>
        public void Show(BackpackMode mode, Vector3 position, Quaternion rotation, int side)
        {
            _mode = mode;
            _position = position;
            _rotation = rotation;
            if (mode == BackpackMode.Worn)
            {
                ClearGrid();
                Mount();
                return;
            }
            Unmount();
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

        /// <summary>Where a player's backpack sits on their avatar: behind its chest, facing the way it faces. False while the avatar is not built.</summary>
        public static bool TryBack(string owner, out Transform bone, out Vector3 position, out Quaternion rotation)
        {
            bone = null;
            position = default;
            rotation = Quaternion.identity;
            Transform avatar = PlayerManager.AvatarOf(owner);
            if (avatar == null) return false;
            Animator body = avatar.GetComponentInChildren<Animator>();
            if (body != null && body.isHuman)
            {
                bone = body.GetBoneTransform(HumanBodyBones.Chest);
                if (bone == null) bone = body.GetBoneTransform(HumanBodyBones.Spine);
            }
            Vector3 forward = Vector3.ProjectOnPlane(body != null ? body.transform.forward : avatar.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            rotation = Quaternion.LookRotation(forward);
            if (bone == null) bone = avatar;
            position = bone.position - forward.normalized * BEHIND;
            return true;
        }

        /// <summary>Puts it on the owner's avatar as a child of its chest, so wherever the avatar goes it goes.</summary>
        private void Mount()
        {
            if (_hand != null || _left || string.IsNullOrEmpty(Owner)) return;
            if (_mount != null && transform.parent == _mount) return;
            if (Time.time < _nextMount) return;
            _nextMount = Time.time + MOUNT_RETRY_SECONDS;
            if (!TryBack(Owner, out Transform bone, out Vector3 position, out Quaternion rotation)) return;
            transform.SetParent(null, true);
            transform.SetPositionAndRotation(position, rotation);
            transform.SetParent(bone, true);
            _mount = bone;
            Logger.Info($"Mount() '{gameObject.name}' — on '{Owner}'s back, under '{bone.name}'");
        }

        /// <summary>Its owner left: off their avatar for good, so it is not destroyed with it before the master despawns it.</summary>
        public void Dismount()
        {
            _left = true;
            Unmount();
        }

        private void Unmount()
        {
            _mount = null;
            if (transform.parent != null) transform.SetParent(null, true);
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
                if (IsMine)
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
            if (_hand != null) return;
            switch (_mode)
            {
                case BackpackMode.Worn:
                    Mount();
                    break;
                case BackpackMode.Held:
                    if (IsMine) break;
                    float t = 1f - Mathf.Exp(-FOLLOW * Time.deltaTime);
                    transform.SetPositionAndRotation(Vector3.Lerp(transform.position, _position, t), Quaternion.Slerp(transform.rotation, _rotation, t));
                    break;
            }
        }

        /// <summary>Wire ids on this backpack's own messenger. Append new values, never insert.</summary>
        private enum BackpackMessageType : byte
        {
            owner = 0,
            state = 1,
            pose = 2,
        }
    }
}
