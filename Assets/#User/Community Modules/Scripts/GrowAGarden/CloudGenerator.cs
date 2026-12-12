using System.Collections.Generic;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Show;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// Low-poly cloud puffs that spawn, drift on a wind vector, and break apart. Purely decorative
    /// — nothing here is a fact anyone needs to agree on, so unlike everything else in this project
    /// it is deliberately not networked. Every client rolls its own random clouds on its own timer,
    /// and nobody will ever notice theirs don't match.
    ///
    /// Each cloud is a cluster of small icosahedra (12 verts, 20 tris each) built once in code and
    /// shared as one Mesh across every blob in every cloud — the variety comes from per-instance
    /// scale, position and cluster arrangement, not from unique geometry, so there is nothing left
    /// to generate at spawn time. Cloud roots and their blob children are pre-built into a fixed
    /// pool sized by _maxClouds; spawning only toggles objects active and re-randomizes their local
    /// transforms. Nothing is ever Instantiated or Destroyed after OnEnable.
    ///
    /// [ExecuteAlways] plus an Editor-only companion (scripts/Editor/CloudGeneratorEditorPreview.cs)
    /// means this also runs outside Play mode, so the wind and timing can be tuned by watching the
    /// Scene view rather than guessing and hitting Play. Update() drives it in Play mode as normal;
    /// both paths funnel into the same Tick() so there is only one place the animation is defined.
    ///
    /// This class itself must never reference UnityEditor — Somnium's server-side compile scans
    /// the built assembly, not the guarded source, so an #if UNITY_EDITOR block in a script that
    /// otherwise ships to the world still gets flagged as "editor-only code detected." The fix
    /// used elsewhere in this project for the same reason (see CLAUDE.md's Community Modules
    /// vendoring notes) is to physically separate editor-only code into its own script under an
    /// Editor/ folder, which Unity excludes from every build at the assembly level rather than a
    /// preprocessor level. EditorPreviewTick() and PreviewInEditor are this class's public seam
    /// for that companion to drive it from outside — everything UnityEditor-specific (the
    /// EditorApplication.update hook, the wall-clock delta, SceneView.RepaintAll) lives there,
    /// not here.
    ///
    /// Clouds spawn anywhere within a disc around <see cref="Anchor"/> — the local player's head,
    /// not this object's own position — right overhead included, so density holds up wherever the
    /// player has wandered in an unbounded world rather than only near wherever this GameObject
    /// happens to sit. An early pass gave that disc an inner exclusion radius so clouds would not
    /// spawn "in your face"; in practice that just carved a permanent hole in the sky centred on
    /// wherever the player actually is, which is the one place they are guaranteed to be looking.
    /// </summary>
    [ExecuteAlways]
    public class CloudGenerator : MonoBehaviour
    {
        [Tooltip("Which way clouds drift. Length doesn't matter — only the direction is used.")]
        [SerializeField] private Vector3 _windDirection = Vector3.right;

        [Tooltip("Drift speed in metres/second.")]
        [SerializeField] private float _windSpeed = 1.5f;

        [Tooltip("Clouds spawn anywhere from directly overhead out to this distance from the " +
                 "anchor (see below), in every direction — no inner limit. A minimum spawn " +
                 "distance is a hole in the sky right where the player is looking most often.")]
        [SerializeField] private float _spawnRadius = 160f;

        [Tooltip("Height range above the anchor that clouds spawn at.")]
        [SerializeField] private Vector2 _spawnHeightRange = new Vector2(10f, 30f);

        [Tooltip("Average seconds between spawns, while under the cloud cap. The real density " +
                 "lever is Max Clouds below — this only controls how fast the pool fills and " +
                 "refills, not how many can be alive at once.")]
        [SerializeField] private float _spawnIntervalSeconds = 0.35f;

        [Tooltip("Hard cap on clouds alive at once. Also the pool size — this many cloud roots " +
                 "are built once and reused forever, never Instantiated per spawn. This is the " +
                 "actual density knob; each cloud costs almost nothing, so there is little reason " +
                 "to keep this low.")]
        [SerializeField] private int _maxClouds = 90;

        [Tooltip("How many blob slots each pooled cloud has. A spawn uses a random count between " +
                 "the two Blobs Per Cloud fields below and leaves the rest inactive.")]
        [SerializeField] private int _maxBlobsPerCloud = 10;

        [Tooltip("Range of blobs actually used per spawn, out of Max Blobs Per Cloud.")]
        [SerializeField] private Vector2Int _blobsPerCloudRange = new Vector2Int(6, 10);

        [Tooltip("Overall size (metres) a cloud's cluster spreads across, rolled per spawn.")]
        [SerializeField] private Vector2 _cloudSizeRange = new Vector2(3f, 7f);

        [Tooltip("Per-blob scale relative to the cloud size, rolled per blob.")]
        [SerializeField] private Vector2 _blobScaleRange = new Vector2(0.35f, 0.6f);

        [Tooltip("Seconds to grow from nothing to full size after spawning.")]
        [SerializeField] private float _fadeInSeconds = 2f;

        [Tooltip("A cloud's lifetime is rolled once, in this range, at spawn.")]
        [SerializeField] private Vector2 _lifetimeRange = new Vector2(5f, 10f);

        [Tooltip("How long the break-up takes, at the end of a cloud's life. Blobs drift apart " +
                 "and the whole cluster shrinks to nothing over this window.")]
        [SerializeField] private float _breakUpSeconds = 1.5f;

        [Tooltip("How far blobs separate from the cluster centre by the end of break-up.")]
        [SerializeField] private float _breakUpSpread = 1.5f;

        [Tooltip("Shared material for every blob. Needs to be an actual Material asset, not " +
                 "created with Shader.Find at runtime — a runtime-only shader reference is not " +
                 "guaranteed to survive Somnium's asset bundle export.")]
        [SerializeField] private Material _cloudMaterial;

        [Tooltip("Run the drift/spawn/break-up simulation in the Editor outside Play mode, so " +
                 "wind and timing can be tuned by watching the Scene view.")]
        [SerializeField] private bool _previewInEditor = true;

        [Tooltip("Clouds lit from inside on each kick of the Garden's music, while the player is in earshot (docs/light-show.md).")]
        [SerializeField] private int _cloudsPerKick = 2;

        [Tooltip("Seconds for a lit cloud to fade.")]
        [SerializeField] private float _flashSeconds = 0.6f;

        [Tooltip("How bright a lit cloud glows, as an emission multiplier.")]
        [SerializeField] private float _flashGlow = 2.5f;

        private class CloudSlot
        {
            public Transform Root;
            public Transform[] Blobs;
            public MeshRenderer[] Renderers;
        }

        private class ActiveCloud
        {
            public CloudSlot Slot;
            public int BlobsUsed;
            public Vector3[] SettledLocalPosition;
            public Vector3[] BreakDirection;
            public float SpawnedAtClock;
            public float Lifetime;
            public float BaseScale;
            public float Flash;
            public Color FlashColour;
        }

        private Mesh _blobMesh;
        private readonly Queue<CloudSlot> _pooled = new Queue<CloudSlot>();
        private readonly List<ActiveCloud> _active = new List<ActiveCloud>();
        private float _clock;
        private float _nextSpawnAt;
        private MaterialPropertyBlock _glow;
        private static readonly int EMISSION = Shader.PropertyToID("_EmissionColor");

        /// <summary>Set by OnValidate whenever a field changes while previewing; consumed by the
        /// next Tick() rather than acted on immediately, so dragging a slider rebuilds the pool
        /// once on release-ish cadence rather than once per frame of the drag.</summary>
        private bool _needsRebuild;

        /// <summary>Read by the Editor-only companion to decide whether to drive this instance's
        /// Tick() outside Play mode. See the class note on why that logic lives there.</summary>
        public bool PreviewInEditor => _previewInEditor;

        private void OnEnable()
        {
            RebuildPoolAndClock();
            if (Application.isPlaying) ShowManager.Kick += OnKick;
            if (Application.isPlaying) _current = this;
        }

        private void OnDisable()
        {
            ShowManager.Kick -= OnKick;
            DestroyPool();
        }

        /// <summary>A kick of the Garden's music lights a couple of clouds from inside, in a colour, if the player can hear it.</summary>
        private void OnKick()
        {
            if (_active.Count == 0 || !ShowManager.InEarshot(Anchor())) return;
            for (int k = 0; k < _cloudsPerKick; k++)
            {
                ActiveCloud cloud = _active[Random.Range(0, _active.Count)];
                cloud.Flash = 1f;
                cloud.FlashColour = Color.HSVToRGB(Random.value, 0.65f, 1f);
            }
        }

        private void SetGlow(CloudSlot slot, Color colour)
        {
            if (slot.Renderers == null) return;
            if (_glow == null) _glow = new MaterialPropertyBlock();
            _glow.SetColor(EMISSION, colour);
            foreach (MeshRenderer r in slot.Renderers) if (r != null) r.SetPropertyBlock(_glow);
        }

        private void RebuildPoolAndClock()
        {
            if (_blobMesh == null) _blobMesh = BuildIcosahedron();
            BuildPool();
            _clock = 0f;
            _nextSpawnAt = _spawnIntervalSeconds;
        }

        /// <summary>
        /// Makes every field change visible immediately rather than only on the next natural
        /// spawn, while previewing outside Play mode.
        ///
        /// Turning preview off tears the whole pool down rather than just pausing it — a frozen
        /// cluster of clouds left sitting in the Scene view when you meant to stop looking at this
        /// is clutter, not a paused preview. Turning it back on rebuilds from scratch, same as
        /// enabling the component fresh. Nothing here touches UnityEditor — OnValidate is itself
        /// a plain UnityEngine callback that Unity simply never invokes outside the Editor.
        /// </summary>
        private void OnValidate()
        {
            if (!isActiveAndEnabled || Application.isPlaying) return;

            if (_previewInEditor) _needsRebuild = true;
            else DestroyPool();
        }

        /// <summary>The Editor-only companion's entry point for driving this outside Play mode —
        /// see the class note. Never called from anywhere in this file.</summary>
        public void EditorPreviewTick(float dt) => Tick(dt);

        private void Update()
        {
            // Edit-mode ticking is the Editor-only companion's job, via EditorPreviewTick(),
            // driven off EditorApplication.update rather than Update() — Unity only calls
            // Update() in edit mode on a redraw, not a steady clock, which reads as stuttery
            // rather than drifting.
            if (!Application.isPlaying) return;
            Tick(Time.deltaTime);
        }

        private void Tick(float dt)
        {
            if (_needsRebuild)
            {
                _needsRebuild = false;
                RebuildPoolAndClock();
                return;   // just rebuilt; animate it starting next tick rather than mid-rebuild
            }

            _clock += dt;

            if (_active.Count < _maxClouds && _clock >= _nextSpawnAt)
            {
                Spawn();
                _nextSpawnAt = _clock + _spawnIntervalSeconds * Random.Range(0.6f, 1.4f);
            }

            for (int i = _active.Count - 1; i >= 0; i--)
            {
                ActiveCloud cloud = _active[i];
                float age = _clock - cloud.SpawnedAtClock;

                if (age >= cloud.Lifetime)
                {
                    Despawn(cloud);
                    continue;
                }

                cloud.Slot.Root.position += WindVelocity() * dt;

                if (cloud.Flash > 0f)
                {
                    cloud.Flash = Mathf.Max(0f, cloud.Flash - dt / Mathf.Max(0.01f, _flashSeconds));
                    SetGlow(cloud.Slot, cloud.FlashColour * (cloud.Flash * cloud.Flash * _flashGlow));
                }

                float spawnT = Smoothstep01(Mathf.Clamp01(age / _fadeInSeconds));
                float breakStart = Mathf.Max(cloud.Lifetime - _breakUpSeconds, _fadeInSeconds);
                float breakT = age <= breakStart
                    ? 0f
                    : Smoothstep01(Mathf.Clamp01((age - breakStart) / (cloud.Lifetime - breakStart)));

                cloud.Slot.Root.localScale = Vector3.one * (cloud.BaseScale * spawnT * (1f - breakT));

                for (int b = 0; b < cloud.BlobsUsed; b++)
                {
                    cloud.Slot.Blobs[b].localPosition = Vector3.Lerp(
                        cloud.SettledLocalPosition[b],
                        cloud.SettledLocalPosition[b] + cloud.BreakDirection[b] * _breakUpSpread,
                        breakT);
                }
            }
        }

        private Vector3 WindVelocity()
        {
            Vector3 dir = _windDirection.sqrMagnitude > 0.0001f ? _windDirection.normalized : Vector3.right;
            return dir * _windSpeed;
        }

        /// <summary>
        /// Where clouds spawn around. The local player's head when there is one, so density holds
        /// up "as far as the player can see" no matter where they've wandered in an unbounded
        /// world — a fixed point (this object's own transform) would only ever populate the sky
        /// near world origin. Falls back to this object's position when there is no local player
        /// yet, which is also what makes the edit-mode / no-Play-mode preview work at all.
        /// </summary>
        private Vector3 Anchor()
        {
            Transform head = PlayerManager.LocalPlayerHead;
            return head != null ? head.position : transform.position;
        }

        private void Spawn()
        {
            if (_pooled.Count == 0) return; // at _maxClouds already; the count check above prevents this
            CloudSlot slot = _pooled.Dequeue();

            Vector3 spawnDir = Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up) * Vector3.forward;
            float distance = Random.Range(0f, _spawnRadius);
            float height = Random.Range(_spawnHeightRange.x, _spawnHeightRange.y);
            slot.Root.position = Anchor() + spawnDir * distance + Vector3.up * height;
            slot.Root.localScale = Vector3.zero;
            slot.Root.gameObject.SetActive(true);

            int blobsUsed = Random.Range(_blobsPerCloudRange.x, _blobsPerCloudRange.y + 1);
            blobsUsed = Mathf.Clamp(blobsUsed, 1, slot.Blobs.Length);
            float clusterRadius = Random.Range(_cloudSizeRange.x, _cloudSizeRange.y) * 0.5f;

            var settled = new Vector3[blobsUsed];
            var breakDir = new Vector3[blobsUsed];

            for (int b = 0; b < slot.Blobs.Length; b++)
            {
                bool used = b < blobsUsed;
                slot.Blobs[b].gameObject.SetActive(used);
                if (!used) continue;

                float angle = (b / (float)blobsUsed) * Mathf.PI * 2f + Random.Range(-0.3f, 0.3f);
                float radius = clusterRadius * Random.Range(0.35f, 1f);
                Vector3 local = new Vector3(
                    Mathf.Cos(angle) * radius,
                    Random.Range(-0.15f, 0.15f) * clusterRadius,
                    Mathf.Sin(angle) * radius * 0.6f);

                settled[b] = local;
                breakDir[b] = local.sqrMagnitude > 0.0001f ? local.normalized : Random.onUnitSphere;

                slot.Blobs[b].localPosition = local;
                slot.Blobs[b].localScale = Vector3.one * Random.Range(_blobScaleRange.x, _blobScaleRange.y) * clusterRadius;
            }

            _active.Add(new ActiveCloud
            {
                Slot = slot,
                BlobsUsed = blobsUsed,
                SettledLocalPosition = settled,
                BreakDirection = breakDir,
                SpawnedAtClock = _clock,
                Lifetime = Random.Range(_lifetimeRange.x, _lifetimeRange.y),
                BaseScale = 1f,
            });
        }

        private void Despawn(ActiveCloud cloud)
        {
            if (cloud.Flash > 0f) SetGlow(cloud.Slot, Color.black);
            cloud.Slot.Root.gameObject.SetActive(false);
            _pooled.Enqueue(cloud.Slot);
            _active.Remove(cloud);
        }

        private static float Smoothstep01(float t) => t * t * (3f - 2f * t);

        private static CloudGenerator _current;

        /// <summary>The sky's own settings, for a cloud built the same way somewhere else (a rain cloud over a Plot).</summary>
        public static Material Material => _current != null ? _current._cloudMaterial : null;
        public static Vector2 HeightRange => _current != null ? _current._spawnHeightRange : new Vector2(10f, 30f);
        public static Vector2 BlobScaleRange => _current != null ? _current._blobScaleRange : new Vector2(0.35f, 0.6f);
        public static float FadeInSeconds => _current != null ? _current._fadeInSeconds : 2f;
        public static float BreakUpSeconds => _current != null ? _current._breakUpSeconds : 10f;
        public static float BreakUpSpread => _current != null ? _current._breakUpSpread : 1.5f;

        private static Mesh _sharedBlob;

        /// <summary>The sky's blob, for anything else built of the same clouds (a rain cloud over a Plot). Built once.</summary>
        public static Mesh BlobMesh => _sharedBlob != null ? _sharedBlob : _sharedBlob = BuildIcosahedron();

        // A named container, not a bare list of children. An Editor domain reload (any recompile
        // while this component sits enabled in the scene) resets every plain field back to its
        // default — including _pooled/_active — but does NOT destroy DontSave GameObjects, which
        // are native engine objects rather than managed C# state. Tracking the pool only in fields
        // meant BuildPool() forgot the old batch existed and built a second one on top of it, every
        // single recompile. Finding it by name instead of remembering it sidesteps that entirely —
        // same shape of fix as Socket checking real geometry instead of trusting OnTriggerExit.
        private const string PoolContainerName = "CloudPool";

        private void BuildPool()
        {
            DestroyPool();

            var container = new GameObject(PoolContainerName);
            container.hideFlags = HideFlags.DontSave;
            container.transform.SetParent(transform, false);

            for (int i = 0; i < _maxClouds; i++)
            {
                var root = new GameObject($"Cloud_{i}");
                root.hideFlags = HideFlags.DontSave; // procedural — never belongs in the saved scene
                root.transform.SetParent(container.transform, false);
                root.SetActive(false);

                var blobs = new Transform[_maxBlobsPerCloud];
                var renderers = new MeshRenderer[_maxBlobsPerCloud];
                for (int b = 0; b < _maxBlobsPerCloud; b++)
                {
                    var blob = new GameObject($"Blob_{b}");
                    blob.hideFlags = HideFlags.DontSave;
                    blob.transform.SetParent(root.transform, false);
                    blob.AddComponent<MeshFilter>().sharedMesh = _blobMesh;
                    var renderer = blob.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = _cloudMaterial;
                    // On, deliberately — a cloud drifting over the island without a shadow moving
                    // under it reads as a bug, not as a saved draw call. Blob count is small enough
                    // that shadow casting costs nothing worth trading that away for.
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    blob.SetActive(false);
                    blobs[b] = blob.transform;
                    renderers[b] = renderer;
                }

                _pooled.Enqueue(new CloudSlot { Root = root.transform, Blobs = blobs, Renderers = renderers });
            }
        }

        private void DestroyPool()
        {
            // Destroys everything under the container regardless of which generation created it —
            // including a batch orphaned by a prior domain reload that _pooled/_active never knew
            // about this time around.
            Transform existing = transform.Find(PoolContainerName);
            if (existing != null) DestroyImmediateOrRuntime(existing.gameObject);
            _pooled.Clear();
            _active.Clear();
        }

        private static void DestroyImmediateOrRuntime(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        /// <summary>A 12-vertex, 20-face icosahedron — the low-poly blob every cloud is built from.</summary>
        private static Mesh BuildIcosahedron()
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;

            Vector3[] vertices =
            {
                new Vector3(-1,  t,  0), new Vector3( 1,  t,  0), new Vector3(-1, -t,  0), new Vector3( 1, -t,  0),
                new Vector3( 0, -1,  t), new Vector3( 0,  1,  t), new Vector3( 0, -1, -t), new Vector3( 0,  1, -t),
                new Vector3( t,  0, -1), new Vector3( t,  0,  1), new Vector3(-t,  0, -1), new Vector3(-t,  0,  1),
            };
            for (int i = 0; i < vertices.Length; i++) vertices[i] = vertices[i].normalized * 0.5f;

            int[] triangles =
            {
                0,11,5,  0,5,1,  0,1,7,  0,7,10,  0,10,11,
                1,5,9,   5,11,4, 11,10,2, 10,7,6,  7,1,8,
                3,9,4,   3,4,2,  3,2,6,  3,6,8,   3,8,9,
                4,9,5,   2,4,11, 6,2,10, 8,6,7,   9,8,1,
            };

            var mesh = new Mesh { name = "CloudBlob_Icosahedron", hideFlags = HideFlags.DontSave };
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
