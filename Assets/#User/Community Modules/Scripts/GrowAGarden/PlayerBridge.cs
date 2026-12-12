using System;
using System.Collections.Generic;
using Fusion;
using SomniumSpace.Bridge.Components;
using SomniumSpace.Bridge.Player;
using UnityEngine;
using UnityEngine.XR;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// Somnium's player list, avatar rig and locomotion, behind this game's own vocabulary. This
    /// is the only file allowed to name ISomniumPlayer, SomniumPlayersContainer, or
    /// SceneNetworking's master-client flag.
    ///
    /// Managers call this. Components and orchestrators call PlayerManager, which calls this — see
    /// Layers in CLAUDE.md. Nothing here decides anything or remembers anything: it answers
    /// questions and forwards instructions, and the grace clock, the pending table and the
    /// departure events all live one layer up in PlayerManager.
    ///
    /// **A MonoBehaviour, where WorldBridge is a static class.** Somnium publishes its player list
    /// as UnityEvents, and something has to be alive to add and remove listeners. The accessors
    /// are static regardless, because there is one of these in the scene and anything wanting a
    /// player wants it from wherever it happens to be.
    ///
    /// The events below are plain C# statics, so a subscriber may attach in its own Awake without
    /// caring whether this component has woken up yet.
    /// </summary>
    public class PlayerBridge : MonoBehaviour
    {
        [SerializeField] private SomniumPlayersContainer _players;

        /// <summary>Somnium admitted a player. Every client.</summary>
        public static event Action<PlayerIdentity> PlayerAdded;

        /// <summary>Somnium dropped a player. Every client, immediately.</summary>
        public static event Action<PlayerIdentity> PlayerRemoved;

        /// <summary>Somnium admitted the local player.</summary>
        public static event Action<PlayerIdentity> LocalPlayerAdded;

        /// <summary>A remote peer entered the room and can now receive RPCs. Push it state.</summary>
        public static event Action OtherPlayerJoined;

        /// <summary>A remote peer left the room; carries its peer id. Every client.</summary>
        public static event Action<int> PeerLeft;

        /// <summary>The local player is now the one who decides things for the world.</summary>
        public static event Action BecameWorldMaster
        {
            add { SceneNetworking.OnBecomeWorldMaster += value; }
            remove { SceneNetworking.OnBecomeWorldMaster -= value; }
        }

        /// <summary>
        /// Whether there is a player list behind this at all — false if the component is missing
        /// from the scene or its container was never wired. Nothing is reported to anyone when
        /// this is false, so PlayerManager says so loudly rather than running silently blind.
        /// </summary>
        public static bool IsPresent => _container != null;

        /// <summary>How many players Somnium has in the world, this one included; 0 without a player list.</summary>
        public static int PlayerCount => _container == null ? 0 : _container.PlayersCount;

        /// <summary>
        /// Whether the local player is the one who decides things for the world.
        ///
        /// Scene-wide ownership, not per-object Fusion state authority — the two are not the same
        /// question and conflating them is what this project's authority model warns about.
        /// </summary>
        public static bool IsMaster => SceneNetworking.IsMasterClient;

        /// <summary>The player with this id, or <see cref="PlayerIdentity.None"/> if nobody in the
        /// session has it — including a player this client has simply not been told about yet.</summary>
        public static PlayerIdentity GetPlayer(string somniumId)
        {
            if (_container == null || string.IsNullOrEmpty(somniumId)) return PlayerIdentity.None;
            return Identify(_container.GetPlayerByID(somniumId));
        }

        /// <summary>
        /// The top of a remote player's own hierarchy (avatar, name tag, body capsule, head trigger), or null for the local
        /// player or one this client does not have. Climbed from their body only as far as no other player shares it, so a
        /// container holding every player is never taken for one.
        /// </summary>
        public static Transform RemotePlayerRoot(string somniumId)
        {
            if (_container == null || string.IsNullOrEmpty(somniumId) || _container.AllPlayers == null) return null;
            ISomniumPlayer player = _container.GetPlayerByID(somniumId);
            if (player == null || player.Properties == null || player.Properties.IsLocal) return null;
            Transform root = player.References?.Body?.Root;
            if (root == null) return null;

            var others = new List<Transform>();
            foreach (ISomniumPlayer other in _container.AllPlayers)
            {
                if (other == null || other == player) continue;
                Transform body = other.References?.Body?.Root;
                if (body != null) others.Add(body);
            }
            while (root.parent != null && !others.Exists(o => o.IsChildOf(root.parent))) root = root.parent;
            return root;
        }

        private const string AVATAR_PREFIX = "Avatar for Player ";

        /// <summary>
        /// A remote player's visible avatar, or null. Somnium keeps it apart from the player's rig, at the top of a scene,
        /// named "Avatar for Player [nickname] [id]" where the rig is "Simulator Player: [nickname] [id] [Player:n]" (warehouse
        /// probe, 2026-11-20; Somnium's RemoteAvatarHider finds it the same way until the SDK has a call for it). The
        /// "[nickname] [id]" part is taken from the rig's own name, since the id there is not Properties.PhotonId. Searched
        /// among the top objects of every loaded scene and the rig's own.
        /// </summary>
        public static Transform RemoteAvatarRoot(Transform rig)
        {
            if (rig == null) return null;
            string key = AvatarKey(rig.name);
            if (key == null) return null;
            string wanted = AVATAR_PREFIX + key;
            int count = UnityEngine.SceneManagement.SceneManager.sceneCount;
            for (int i = 0; i <= count; i++)
            {
                UnityEngine.SceneManagement.Scene scene = i < count ? UnityEngine.SceneManagement.SceneManager.GetSceneAt(i) : rig.gameObject.scene;
                if (!scene.IsValid() || !scene.isLoaded) continue;
                scene.GetRootGameObjects(_sceneRoots);
                foreach (GameObject top in _sceneRoots)
                    if (top != null && top.name.StartsWith(wanted, System.StringComparison.Ordinal)) return top.transform;
            }
            return null;
        }

        private static readonly List<GameObject> _sceneRoots = new List<GameObject>();

        /// <summary>
        /// A player's visible avatar, local or remote, or null while it is not built. The local one is found as a remote
        /// one is, by its name ("Avatar for Player [nickname] ..."), among the top objects of every loaded scene.
        /// </summary>
        public static Transform AvatarOf(string somniumId)
        {
            if (_container == null || string.IsNullOrEmpty(somniumId)) return null;
            ISomniumPlayer player = _container.GetPlayerByID(somniumId);
            if (player == null || player.Properties == null) return null;
            if (!player.Properties.IsLocal) return RemoteAvatarRoot(RemotePlayerRoot(somniumId));
            string nick = player.Properties.NickName;
            if (string.IsNullOrEmpty(nick)) return null;
            string wanted = AVATAR_PREFIX + "[" + nick + "]";
            int count = UnityEngine.SceneManagement.SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                UnityEngine.SceneManagement.Scene scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                scene.GetRootGameObjects(_sceneRoots);
                foreach (GameObject top in _sceneRoots)
                    if (top != null && top.name.StartsWith(wanted, System.StringComparison.Ordinal)) return top.transform;
            }
            return null;
        }

        /// <summary>
        /// Whether a transform belongs to the local player's own avatar ("Avatar for Player [nickname] ..."), wearables
        /// included. Somnium keeps it at the top of a scene, apart from the rig, as it does a remote player's.
        /// </summary>
        public static bool IsLocalAvatarPart(Transform t)
        {
            if (t == null) return false;
            string nick = LocalSdkPlayer()?.Properties?.NickName;
            if (string.IsNullOrEmpty(nick)) return false;
            string top = t.root.name;
            return top.StartsWith(AVATAR_PREFIX, System.StringComparison.Ordinal)
                && top.IndexOf("[" + nick + "]", AVATAR_PREFIX.Length, System.StringComparison.Ordinal) == AVATAR_PREFIX.Length;
        }

        /// <summary>"[nickname] [id]" from a rig named "Simulator Player: [nickname] [id] [Player:n]", or null.</summary>
        private static string AvatarKey(string rigName)
        {
            int open = rigName.IndexOf('[');
            int player = rigName.LastIndexOf(" [Player:", System.StringComparison.Ordinal);
            return open < 0 || player <= open ? null : rigName.Substring(open, player - open);
        }

        /// <summary>A remote player's head, or null for the local player or one not here.</summary>
        public static Transform RemotePlayerHead(string somniumId)
        {
            if (_container == null || string.IsNullOrEmpty(somniumId)) return null;
            ISomniumPlayer player = _container.GetPlayerByID(somniumId);
            return player == null || player.Properties == null || player.Properties.IsLocal ? null : player.References?.Body?.Head;
        }

        /// <summary>Where every other player's head is now, into <paramref name="into"/> (cleared first).</summary>
        public static void OtherPlayerHeads(List<Vector3> into)
        {
            into.Clear();
            if (_container == null || _container.AllPlayers == null) return;
            foreach (ISomniumPlayer player in _container.AllPlayers)
            {
                if (player == null || player.Properties == null || player.Properties.IsLocal || player.References == null) continue;
                var body = player.References.Body;
                Transform head = body != null ? body.Head : null;
                if (head != null) into.Add(head.position);
            }
        }

        /// <summary>Whether a collider entering a trigger is the local player's own trigger (it sits at their head).</summary>
        public static bool IsLocalPlayer(Collider other) =>
            other != null && other.TryGetComponent(out ISomniumPlayerTrigger trigger) && trigger.Player != null
            && trigger.Player.Properties != null && trigger.Player.Properties.IsLocal;

        /// <summary>The local player, or <see cref="PlayerIdentity.None"/> until they have spawned.</summary>
        public static PlayerIdentity LocalPlayer =>
            _container == null ? PlayerIdentity.None : Identify(_container.LocalPlayer);

        /// <summary>
        /// The local player's avatar transforms. Check <see cref="PlayerRig.IsUsable"/> — the rig
        /// is built in pieces after the player joins, so this is empty for a while and then is not.
        /// </summary>
        public static PlayerRig LocalRig
        {
            get
            {
                var body = LocalSdkPlayer()?.References?.Body;
                if (body == null) return default;
                return new PlayerRig(body.Root, body.Head, body.LeftHand, body.RightHand, IsVR);
            }
        }

        /// <summary>
        /// Whether the local player is in VR rather than 2D. Read once: XR is started with the client,
        /// before any world loads. Not the hands, which a VR rig also lacks while it is being built.
        /// </summary>
        public static bool IsVR
        {
            get
            {
                if (_isVR.HasValue) return _isVR.Value;
                _isVR = XRSettings.enabled;
                Logger.Info($"IsVR — {(_isVR.Value ? "VR" : "2D")} (XRSettings.enabled={XRSettings.enabled}, device active={XRSettings.isDeviceActive}, body='{LocalSdkPlayer()?.References?.Body?.Root?.name ?? "<none yet>"}')");
                return _isVR.Value;
            }
        }

        /// <summary>
        /// The local player's body capsule, in world space: its centre, radius and height. False with
        /// no body. Root is the play-space origin, not where the player stands; this is.
        /// </summary>
        public static bool TryGetLocalBody(out Vector3 centre, out float radius, out float height)
        {
            centre = default;
            radius = height = 0f;
            Transform root = LocalRig.Root;
            if (root == null || !root.TryGetComponent(out CharacterController body)) return false;

            centre = root.TransformPoint(body.center);
            radius = body.radius * Mathf.Max(root.lossyScale.x, root.lossyScale.z);
            height = body.height * root.lossyScale.y;
            return true;
        }

        /// <summary>
        /// The local player's headset transform, or null until they've spawned.
        ///
        /// **Resolved on demand, not captured once.** Taking this at the moment Somnium adds the
        /// local player yields null whenever the avatar rig is not built yet — which it frequently
        /// is not — and a captured null is never retried, so every reader gets null for the rest of
        /// the session with nothing logged.
        ///
        /// The cached transform going Unity-null when the rig is torn down is wanted here rather
        /// than the hazard it usually is: a destroyed head reads as null, so the next read resolves
        /// the new one.
        /// </summary>
        public static Transform LocalHead
        {
            get
            {
                if (_localHead != null) return _localHead;
                _localHead = LocalSdkPlayer()?.References?.Body?.Head;
                return _localHead;
            }
        }

        /// <summary>Whether Somnium will accept locomotion instructions for the local player.</summary>
        public static bool HasLocalMotion => LocalSdkPlayer()?.Features?.Motion != null;

        /// <summary>
        /// Turns off Somnium's own flight and glide for the local player, so something of ours can
        /// drive them instead. Returns false if Somnium exposes no motion to take.
        /// </summary>
        public static bool SuppressSomniumLocomotion()
        {
            var motion = LocalSdkPlayer()?.Features?.Motion;
            if (motion == null) return false;

            motion.SetFlyModeDisableState(true);
            motion.SetGlideDisableState(true);
            return true;
        }

        /// <summary>Allows or forbids Somnium's own fly mode (its sidebar toggle) for the local player; glide is untouched. False if there is no motion.</summary>
        public static bool SetNativeFlyMode(bool allowed)
        {
            var motion = LocalSdkPlayer()?.Features?.Motion;
            if (motion == null) return false;
            motion.SetFlyModeDisableState(!allowed);
            return true;
        }

        /// <summary>
        /// Scales the gravity Somnium applies to the local player: 1 for normal, 0 to hold them up.
        /// Returns false if there is no motion to set.
        /// </summary>
        public static bool SetLocalGravityScale(float scale)
        {
            var motion = LocalSdkPlayer()?.Features?.Motion;
            if (motion == null) return false;

            motion.SetGravity(scale, scale);
            return true;
        }

        /// <summary>
        /// Scales Somnium's own locomotion speed for the local player: 1 for normal, 0 to take
        /// their walking away. Returns false if there is no motion to set.
        /// </summary>
        public static bool SetLocalMovementScale(float scale)
        {
            var motion = LocalSdkPlayer()?.Features?.Motion;
            if (motion == null) return false;

            motion.SetMovementSpeed(scale, scale, scale);
            return true;
        }

        /// <summary>
        /// Switches the local player's body capsule on or off. Off lets them pass through ledges
        /// while something of ours moves them; it must always be switched back on. Returns false
        /// if there is no body to switch.
        /// </summary>
        public static bool SetLocalBodyCollision(bool enabled)
        {
            Transform root = LocalRig.Root;
            if (root == null || !root.TryGetComponent(out CharacterController body)) return false;

            body.enabled = enabled;
            return true;
        }

        /// <summary>
        /// Puts the local player's body at <paramref name="rootPosition"/> this frame: the transform, and its
        /// Rigidbody, which in PC mode puts the transform back each frame when only that is written. False with no body.
        /// </summary>
        public static bool PlaceLocalBody(Vector3 rootPosition)
        {
            Transform root = LocalRig.Root;
            if (root == null) return false;

            root.position = rootPosition;
            if (root.TryGetComponent(out Rigidbody body)) body.position = rootPosition;
            if (!_bodyDescribed) DescribeBody(root, body);
            return true;
        }

        private static bool _bodyDescribed;

        /// <summary>Logs once what drives the body: its parents, its components and its Rigidbody, for when placing it does not hold.</summary>
        private static void DescribeBody(Transform root, Rigidbody body)
        {
            _bodyDescribed = true;
            var parents = new System.Text.StringBuilder();
            for (Transform t = root.parent; t != null; t = t.parent) parents.Append($" < '{t.name}'");
            var parts = new System.Text.StringBuilder();
            foreach (Component c in root.GetComponents<Component>()) parts.Append($" {c.GetType().Name}");
            string rb = body == null ? "none" : $"kinematic={body.isKinematic} interpolation={body.interpolation}";
            Logger.Info($"PlaceLocalBody() — '{root.name}'{parents} | components:{parts} | rigidbody: {rb}");
        }

        /// <summary>
        /// Moves the local player. Asynchronous — <paramref name="arrived"/> is the moment they are
        /// actually there, which is what anything following a teleport should wait for. Returns
        /// false, without calling back, if there is no motion to drive.
        /// </summary>
        public static bool TeleportLocalPlayer(Vector3 position, Vector3 eulerAngles, Action arrived)
        {
            var motion = LocalSdkPlayer()?.Features?.Motion;
            if (motion == null) return false;

            motion.DoTeleportToPoint(position, eulerAngles, arrived);
            return true;
        }

        private static ISomniumPlayer LocalSdkPlayer() => _container == null ? null : _container.LocalPlayer;

        private static PlayerIdentity Identify(ISomniumPlayer player)
        {
            string id = player?.Properties?.Id;
            if (string.IsNullOrEmpty(id)) return PlayerIdentity.None;
            return new PlayerIdentity(id, player.Properties.NickName);
        }

        /// <summary>
        /// Static, because the accessors are: one of these in the scene, and everything that wants
        /// a player wants it from anywhere.
        /// </summary>
        private static SomniumPlayersContainer _container;

        private static Transform _localHead;

        private static bool? _isVR;

        private void Awake()
        {
            SceneNetworking.OnOtherPlayerJoined += OnOtherPlayerJoined;
            SceneNetworking.OnOtherPlayerLeft += OnOtherPlayerLeft;

            if (_players == null)
            {
                Logger.Error($"Awake() '{gameObject.name}' — no SomniumPlayersContainer; no player will ever be seen to arrive or leave");
                return;
            }

            _container = _players;
            _players.PlayerAdded.AddListener(OnSdkPlayerAdded);
            _players.PlayerRemoved.AddListener(OnSdkPlayerRemoved);
            _players.LocalPlayerAdded.AddListener(OnSdkLocalPlayerAdded);
        }

        private void OnDestroy()
        {
            SceneNetworking.OnOtherPlayerJoined -= OnOtherPlayerJoined;
            SceneNetworking.OnOtherPlayerLeft -= OnOtherPlayerLeft;
            _container = null;

            // Statics outlive a scene when domain reload is off, and a head from the last session
            // is worse than none: it is a live-looking transform belonging to a world that is gone.
            _localHead = null;
            _isVR = null;
            _bodyDescribed = false;

            if (_players == null) return;
            _players.PlayerAdded.RemoveListener(OnSdkPlayerAdded);
            _players.PlayerRemoved.RemoveListener(OnSdkPlayerRemoved);
            _players.LocalPlayerAdded.RemoveListener(OnSdkLocalPlayerAdded);
        }

        private void OnSdkPlayerAdded(ISomniumPlayer player)
        {
            PlayerIdentity who = Identify(player);
            if (!who.Exists) return;

            // Temporary: ordering probe against OtherPlayerJoined. Delete once read in-world.
            Logger.Info($"OnSdkPlayerAdded() '{gameObject.name}' — '{who.Id}' t={Time.realtimeSinceStartup:F3} frame={Time.frameCount}");
            PlayerAdded?.Invoke(who);
        }

        /// <summary>A remote peer joined the Fusion room.</summary>
        private void OnOtherPlayerJoined(PlayerRef player)
        {
            // Temporary: ordering probe against OnSdkPlayerAdded. Delete once read in-world.
            Logger.Info($"OnOtherPlayerJoined() '{gameObject.name}' — peer={player.PlayerId} t={Time.realtimeSinceStartup:F3} frame={Time.frameCount}");
            OtherPlayerJoined?.Invoke();
        }

        /// <summary>A remote peer left the Fusion room.</summary>
        private void OnOtherPlayerLeft(PlayerRef player) => PeerLeft?.Invoke(player.PlayerId);

        private void OnSdkPlayerRemoved(ISomniumPlayer player)
        {
            PlayerIdentity who = Identify(player);
            if (who.Exists) PlayerRemoved?.Invoke(who);
        }

        private void OnSdkLocalPlayerAdded(ISomniumPlayer player)
        {
            PlayerIdentity who = Identify(player);
            if (!who.Exists) return;

            // Seeded, not depended on. LocalHead re-resolves for itself when the rig was not ready
            // at this moment, which is the whole reason it is not a plain field.
            _localHead = player.References?.Body?.Head;

            LocalPlayerAdded?.Invoke(who);
        }

        private void OnValidate()
        {
            if (_players == null) _players = GetComponent<SomniumPlayersContainer>();
        }
    }
}
