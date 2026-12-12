using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using Vulps22.Test.GrowAGarden.Motion;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Seeds;

namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>
    /// A cloud picked from a rain cloud tree (docs/rain-cloud.md). Let go over a Plot its holder may use (owner or
    /// teammate), a storm cloud forms over the Plot: CloudGenerator's blobs, material, height and fade-in, but standing
    /// still, much denser and darker. Rain falls from it for RainCloudSeed.RainSeconds, buffing the Plot at its crop's
    /// buffMultiplier, then it breaks up as the sky's clouds do and the picked cloud is gone.
    /// Let go anywhere else, it drops like anything else.
    ///
    /// One cloud rains on a Plot at a time. Let a second go over a Plot already being rained on and it is greed: lightning
    /// strikes one of the Plot's slots at random, destroying whatever plant stands there, and the second cloud is gone.
    ///
    /// Whoever lets go decides (the Plot, the start, the slot struck) and tells everyone; each client then does the same
    /// thing from the same facts. Only the master uproots, because only the master despawns plants.
    /// </summary>
    public class RainCloud : Produce
    {
        [Header("Rain")]
        [SerializeField] private Material _rainMaterial;
        [Tooltip("Blobs in the storm cloud. A sky cloud has 10 to 18; this one is much denser.")]
        [SerializeField] private int _blobs = 40;
        [Tooltip("How far below a released cloud a Plot is looked for.")]
        [SerializeField] private float _reach = 20f;

        [Header("Lightning")]
        [SerializeField] private Material _boltMaterial;
        [SerializeField] private Material _smokeMaterial;
        [SerializeField] private Material _scorchMaterial;
        [SerializeField] private AudioClip _thunderSound;

        private const byte DEPLOY = 16, STRIKE = 17;
        private const float GoneDelay = 1.5f;
        private const float RainSpeed = 12f;
        private static readonly Color StormGrey = new Color(0.46f, 0.48f, 0.53f);
        private static readonly int BASE_COLOR = Shader.PropertyToID("_BaseColor");

        // The cloud raining on each Plot, on every client.
        private static readonly Dictionary<PlotStateManager, RainCloud> _raining = new Dictionary<PlotStateManager, RainCloud>();
        private static readonly RaycastHit[] _hits = new RaycastHit[16];

        private PlotStateManager _over;
        private long _start, _end;
        private Vector3 _centre;
        private float _cover;
        private bool _gone;
        private ParticleSystem _rain, _splash;
        private Transform _sky;
        private Transform[] _blobsOf;
        private Vector3[] _settled, _breakTo;
        private float[] _blobScale;
        private Color _white;
        private MaterialPropertyBlock _block;

        private bool Deployed => _over != null;

        protected override bool MayBeGrabbed => !Deployed && !_gone;
        public override bool ShouldBeKinematic => Deployed || _gone || base.ShouldBeKinematic;
        public override bool ShouldUseGravity => !Deployed && !_gone && base.ShouldUseGravity;

        private static long Now => System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        protected override void Awake()
        {
            base.Awake();
            PlayerManager.OtherPlayerJoined += OnJoined;
        }

        protected override void OnDestroy()
        {
            PlayerManager.OtherPlayerJoined -= OnJoined;
            if (_over != null && _raining.TryGetValue(_over, out RainCloud raining) && raining == this) _raining.Remove(_over);
            if (_rain != null) Destroy(_rain.gameObject);
            if (_sky != null) Destroy(_sky.gameObject);
            if (_splash != null) Destroy(_splash.gameObject);
            base.OnDestroy();
        }

        // A late joiner never heard the cloud start raining: whoever simulates it says so again.
        private void OnJoined()
        {
            if (Deployed && HasLocalAuthority && Now < _end) SendDeploy(_over, _start);
        }

        /// <summary>The holder let go. Over a Plot they may use, it rains, or strikes if one already does; otherwise it simply drops.</summary>
        public override void OnGrabDeselected(SelectExitEventArgs args)
        {
            base.OnGrabDeselected(args);
            if (!IsHarvested || Deployed || _gone || networkBridge == null || networkBridge.Object == null) return;
            PlotStateManager plot = PlotBelow(transform.position);
            if (plot == null || !plot.CanBeUsedBy(PlayerManager.LocalPlayerId)) return;

            if (IsRaining(plot))
            {
                int slot = Random.Range(0, plot.SlotCount);
                Logger.Info($"OnGrabDeselected() '{gameObject.name}' — a second cloud over a Plot already raining: lightning on slot {slot}");
                var writer = new BytesWriter(BytesWriter.IntSize * 2 + BytesWriter.FloatSize * 3);
                writer.AddInt((int)plot.NetworkId);
                writer.AddInt(slot);
                writer.AddFloat(transform.position.x);
                writer.AddFloat(transform.position.y);
                writer.AddFloat(transform.position.z);
                networkBridge.SendToAll(STRIKE, writer.Data);
                return;
            }
            Logger.Info($"OnGrabDeselected() '{gameObject.name}' — let go over a Plot: raining");
            SendDeploy(plot, Now);
        }

        private void SendDeploy(PlotStateManager plot, long start)
        {
            var writer = new BytesWriter(BytesWriter.IntSize * 3);
            writer.AddInt((int)plot.NetworkId);
            writer.AddInt((int)(start >> 32));
            writer.AddInt((int)(start & 0xFFFFFFFFL));
            networkBridge.SendToAll(DEPLOY, writer.Data);
        }

        protected override bool OnOtherMessage(byte id, byte[] data)
        {
            var reader = new BytesReader(data);
            switch (id)
            {
                case DEPLOY:
                {
                    var plot = WorldManager.Find<PlotStateManager>((uint)reader.NextInt());
                    long high = reader.NextInt();
                    long low = (uint)reader.NextInt();
                    if (plot != null) Deploy(plot, (high << 32) | low);
                    return true;
                }
                case STRIKE:
                {
                    var plot = WorldManager.Find<PlotStateManager>((uint)reader.NextInt());
                    int slot = reader.NextInt();
                    var from = new Vector3(reader.NextFloat(), reader.NextFloat(), reader.NextFloat());
                    if (plot != null) StrikeAt(plot, slot, from);
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>Is a cloud raining on this Plot right now, as this client knows.</summary>
        public static bool IsRaining(PlotStateManager plot) =>
            plot != null && _raining.TryGetValue(plot, out RainCloud cloud) && cloud != null && !cloud._gone && Now < cloud._end;

        // ── Rain ──────────────────────────────────────────────────────────────────

        private void Deploy(PlotStateManager plot, long start)
        {
            if (Deployed || _gone) return;
            _over = plot;
            _start = start;
            _end = start + (long)RainCloudSeed.RainSeconds;
            Cover(plot, out _centre, out _cover);
            _raining[plot] = this;
            float multiplier = seedDefinition != null && seedDefinition.IsLoaded ? seedDefinition.buffMultiplier : 2f;
            plot.SetBuff(this, multiplier, _start, _end);

            if (TryGetComponent(out HoveringEntity hovering)) hovering.StopHovering();
            foreach (Collider c in GetComponentsInChildren<Collider>()) c.enabled = false;
            if (TryGetComponent(out KinematicController kinematic)) kinematic.Apply();
            foreach (Renderer r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            BuildSky();
            StartRain();
            Logger.Info($"Deploy() '{gameObject.name}' — raining on '{plot.name}' from {_start} to {_end}, {multiplier}x, cover {_cover:F1} m at {_centre}");
        }

        /// <summary>The middle of the Plot's slots, and how wide a cloud must be to cover them.</summary>
        private static void Cover(PlotStateManager plot, out Vector3 centre, out float width)
        {
            var bounds = new Bounds(plot.transform.position, Vector3.zero);
            bool any = false;
            for (int i = 0; i < plot.SlotCount; i++)
            {
                Transform anchor = plot.AnchorFor(i);
                if (anchor == null) continue;
                if (!any) { bounds = new Bounds(anchor.position, Vector3.zero); any = true; }
                else bounds.Encapsulate(anchor.position);
            }
            centre = bounds.center;
            width = Mathf.Max(1.5f, Mathf.Max(bounds.size.x, bounds.size.z) + 0.6f);
        }

        protected override void Update()
        {
            base.Update();
            if (!Deployed) return;
            float age = (float)(System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - _start);   // double first: a float of Unix seconds is 128 s coarse
            float total = _end - _start;
            float grown = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / Mathf.Max(0.01f, CloudGenerator.FadeInSeconds)));
            float breakUp = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - total) / Mathf.Max(0.01f, CloudGenerator.BreakUpSeconds)));
            Sky(grown, breakUp);

            bool raining = grown >= 1f && age < total;
            Emit(_rain, raining ? 900f : 0f);
            Emit(_splash, raining ? 120f : 0f);

            if (age >= total && _raining.TryGetValue(_over, out RainCloud current) && current == this) _raining.Remove(_over);
            if (age >= total + CloudGenerator.BreakUpSeconds && !_gone)
            {
                _gone = true;
                StartCoroutine(Despawn(0f));
            }
        }

        /// <summary>
        /// The storm cloud: laid out as CloudGenerator lays out a sky cloud (blobs round a flattened cluster, scaled from the
        /// cluster's size) at the height it spawns them, the Plot's width across and many more blobs, so it reads as one dense
        /// cloud rather than a few puffs. It stands still; the picked cloud stays hidden where it was let go.
        /// </summary>
        private void BuildSky()
        {
            Vector2 heights = CloudGenerator.HeightRange;
            _sky = new GameObject($"Storm ({gameObject.name})").transform;
            _sky.position = _centre + Vector3.up * ((heights.x + heights.y) * 0.5f);
            float radius = _cover * 0.5f;
            int count = Mathf.Max(3, _blobs);
            Vector2 sizes = CloudGenerator.BlobScaleRange;
            _blobsOf = new Transform[count];
            _settled = new Vector3[count];
            _breakTo = new Vector3[count];
            _blobScale = new float[count];
            Mesh mesh = CloudGenerator.BlobMesh;
            Material material = CloudGenerator.Material;
            for (int b = 0; b < count; b++)
            {
                float angle = b / (float)count * Mathf.PI * 2f * 3f + Random.Range(-0.3f, 0.3f);   // three turns round: dense right through
                float r = radius * Random.Range(0.1f, 1f);
                _settled[b] = new Vector3(Mathf.Cos(angle) * r, Random.Range(-0.15f, 0.15f) * radius, Mathf.Sin(angle) * r);
                _breakTo[b] = _settled[b] + (_settled[b].sqrMagnitude > 0.0001f ? _settled[b].normalized : Random.onUnitSphere) * CloudGenerator.BreakUpSpread;
                _blobScale[b] = Random.Range(sizes.x, sizes.y) * radius;
                var blob = new GameObject($"Blob_{b}");
                blob.transform.SetParent(_sky, false);
                blob.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = blob.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                _blobsOf[b] = blob.transform;
            }
            _white = material != null && material.HasProperty(BASE_COLOR) ? material.GetColor(BASE_COLOR) : Color.white;
            Sky(0f, 0f);
        }

        /// <summary>Grows in as a sky cloud spawns, dark from the start, and breaks up at the end, blobs drifting apart as the sky's do.</summary>
        private void Sky(float grown, float breakUp)
        {
            if (_sky == null) return;
            _sky.localScale = Vector3.one * Mathf.Max(0.001f, grown * (1f - breakUp));
            _block ??= new MaterialPropertyBlock();
            _block.SetColor(BASE_COLOR, Color.Lerp(StormGrey, _white, breakUp));
            for (int b = 0; b < _blobsOf.Length; b++)
            {
                _blobsOf[b].localPosition = Vector3.Lerp(_settled[b], _breakTo[b], breakUp);
                _blobsOf[b].localScale = Vector3.one * _blobScale[b];
                _blobsOf[b].GetComponent<MeshRenderer>().SetPropertyBlock(_block);
            }
        }

        private static void Emit(ParticleSystem ps, float rate)
        {
            if (ps == null) return;
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = rate;
        }

        private void StartRain()
        {
            // From the storm cloud's underside down to the Plot.
            Vector3 from = _sky.position + Vector3.down * (_cover * 0.1f);
            float fall = Mathf.Max(1f, from.y - _centre.y);
            _rain = Particles("Rain", from, Quaternion.Euler(90f, 0f, 0f), new Vector3(_cover * 0.8f, _cover * 0.8f, 0.05f));
            ParticleSystem.MainModule main = _rain.main;
            main.startSpeed = RainSpeed;
            main.startLifetime = fall / RainSpeed;
            main.startSize = 0.03f;
            main.startColor = new Color(0.75f, 0.85f, 1f, 0.6f);
            main.maxParticles = 4000;
            var rainRenderer = _rain.GetComponent<ParticleSystemRenderer>();
            rainRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            rainRenderer.velocityScale = 0.04f;
            rainRenderer.lengthScale = 1f;

            _splash = Particles("Splash", _centre + Vector3.up * 0.03f, Quaternion.Euler(90f, 0f, 0f), new Vector3(_cover * 0.8f, _cover * 0.8f, 0.01f));
            ParticleSystem.MainModule splash = _splash.main;
            splash.startSpeed = 0f;
            splash.startLifetime = 0.35f;
            splash.startSize = 0.04f;
            splash.startColor = new Color(0.8f, 0.88f, 1f, 0.5f);
            ParticleSystem.SizeOverLifetimeModule grow = _splash.sizeOverLifetime;
            grow.enabled = true;
            grow.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(1f, 2.5f)));
            ParticleSystem.ColorOverLifetimeModule colour = _splash.colorOverLifetime;
            colour.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                             new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            colour.color = gradient;
            _splash.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;

        }

        private ParticleSystem Particles(string name, Vector3 at, Quaternion facing, Vector3 box)
        {
            var go = new GameObject($"{name} ({gameObject.name})");
            go.transform.SetPositionAndRotation(at, facing);
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = box;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = _rainMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        // ── Lightning ─────────────────────────────────────────────────────────────

        /// <summary>On every client: the bolt hits the slot, whatever stands there is gone (the master uproots it), and this cloud goes.</summary>
        private void StrikeAt(PlotStateManager plot, int slot, Vector3 from)
        {
            if (_gone) return;
            _gone = true;
            foreach (Renderer r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (Collider c in GetComponentsInChildren<Collider>()) c.enabled = false;

            Transform anchor = plot.AnchorFor(slot);
            Vector3 to = anchor != null ? anchor.position : plot.transform.position;
            Storm.Strike(from, to, _boltMaterial, _smokeMaterial, _scorchMaterial, _thunderSound);

            IPlantSlotOccupant occupant = plot.OccupantOf(slot);
            if (occupant != null || plot.IsTaken(slot))
            {
                Logger.Info($"StrikeAt() '{gameObject.name}' — lightning destroyed what stood in slot {slot}");
                plot.Done(slot);
                if (occupant != null && PlayerManager.IsMaster) occupant.Uproot();
            }
            StartCoroutine(Despawn(GoneDelay));
        }

        // Late enough that every client has heard the strike from this cloud's messenger before the cloud goes.
        private IEnumerator Despawn(float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            WorldManager.DespawnIfStateAuthority(networkBridge == null ? null : networkBridge.Object);
        }

        /// <summary>The Plot whose dirt, or whose slot, is the first fixed thing straight below a point; null if none is.</summary>
        private PlotStateManager PlotBelow(Vector3 from)
        {
            int n = Physics.RaycastNonAlloc(from, Vector3.down, _hits, _reach, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(_hits, 0, n, Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance)));
            for (int i = 0; i < n; i++)
            {
                Collider c = _hits[i].collider;
                if (c == null || c.attachedRigidbody != null) continue;
                if (c.GetComponentInParent<Plant>() != null || c.GetComponentInParent<Produce>() != null) continue;
                PlantSlot own = c.GetComponentInParent<PlantSlot>();
                if (own != null) return own.Plot;
                foreach (Transform child in c.transform)
                    if (child.TryGetComponent(out PlantSlot slot) && slot.Plot != null) return slot.Plot;
                return c.GetComponentInParent<PlotStateManager>();
            }
            return null;
        }

    }
}
