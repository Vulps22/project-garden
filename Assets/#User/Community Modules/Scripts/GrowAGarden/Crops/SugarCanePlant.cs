using System.Collections.Generic;
using Fusion;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>
    /// One stalk that grows from the ground up in segments, with no limit: the first takes the crop's growth time, each
    /// after it a third longer. Breaking a segment drops it and everything above it as canes (Minecraft's sugar cane);
    /// what stands below keeps growing, on the same clock, because a segment's time counts every segment ever grown,
    /// not the ones standing. Breaking the bottom segment harvests the whole plant and frees its slot.
    ///
    /// Growth is derived from the planted time on every client, like any plant. The one other fact is how many grown
    /// segments have been broken off, carried in the plant's state. Whoever breaks a segment rolls its double drops
    /// (every second segment, a third of the time, drops two canes) and tells everyone; the master spawns the canes,
    /// because only the master spawns.
    /// </summary>
    public class SugarCanePlant : Plant
    {
        [Tooltip("A harvested cane, one per segment broken off (two on a double drop). Must also be listed on SceneNetworking.")]
        [SerializeField] private NetworkObject _canePrefab;

        [Tooltip("One standing segment, inactive in the prefab: copied for every segment the stalk grows. Pivot at its base.")]
        [SerializeField] private CaneSegment _segmentTemplate;

        [Tooltip("The leafy top, which rides on the highest segment.")]
        [SerializeField] private Transform _top;

        [SerializeField] private float _segmentHeight = 0.5f;

        [Tooltip("How much longer each segment takes than the one below it: 1.33 is a third longer.")]
        [SerializeField] private float _slowdown = 1.33f;

        [Tooltip("The chance an even-numbered segment drops two canes rather than one.")]
        [SerializeField] private float _doubleChance = 0.33f;

        private const byte CUT = 1;

        // Grown segments that have been broken off. Everything else about the stalk comes from the clock.
        private int _removed;

        private readonly List<CaneSegment> _segments = new List<CaneSegment>();

        protected override void Awake()
        {
            base.Awake();
            networkBridge.MessageToAll += OnMessageToAll;
            if (_segmentTemplate != null) _segmentTemplate.gameObject.SetActive(false);
        }

        protected override void OnDestroy()
        {
            if (networkBridge != null) networkBridge.MessageToAll -= OnMessageToAll;
            base.OnDestroy();
        }

        /// <summary>Segments grown since planting, and how far through the next one it is.</summary>
        private void Grown(out int whole, out float next)
        {
            whole = 0;
            next = 0f;
            if (_plantedTimestamp == 0 || !TryGetTimes(out CropTimes times)) return;
            double t = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - _plantedTimestamp;
            if (t <= 0) return;
            double first = Mathf.Max(0.01f, times.Growth);
            double r = Mathf.Max(1.0001f, _slowdown);
            whole = (int)System.Math.Floor(System.Math.Log(1 + (r - 1) * t / first) / System.Math.Log(r));
            double start = first * (System.Math.Pow(r, whole) - 1) / (r - 1);
            next = Mathf.Clamp01((float)((t - start) / (first * System.Math.Pow(r, whole))));
        }

        private int Standing()
        {
            Grown(out int whole, out _);
            return Mathf.Max(0, whole - _removed);
        }

        /// <summary>Lays the stalk out from the clock: the standing segments, the one growing on top, and the leaves above. Every client, every frame.</summary>
        protected override void ApplyBodyScale()
        {
            if (_segmentTemplate == null) return;
            Grown(out int whole, out float next);
            int standing = Mathf.Max(0, whole - _removed);

            while (_segments.Count <= standing)
            {
                CaneSegment segment = Instantiate(_segmentTemplate, _segmentTemplate.transform.parent);
                segment.Bind(this, _segments.Count);
                _segments.Add(segment);
            }

            for (int i = 0; i < _segments.Count; i++)
            {
                CaneSegment segment = _segments[i];
                bool shown = i < standing || (i == standing && next > 0f);
                if (segment.gameObject.activeSelf != shown) segment.gameObject.SetActive(shown);
                if (!shown) continue;
                Transform t = segment.transform;
                t.localPosition = Vector3.up * (i * _segmentHeight);
                t.localRotation = Quaternion.Euler(0f, (_removed + i) * 137f, 0f);
                t.localScale = i < standing ? Vector3.one : new Vector3(1f, Mathf.Max(0.001f, next), 1f);
                segment.SetBreakable(i < standing);
            }

            if (_top != null)
            {
                _top.localPosition = Vector3.up * ((standing + next) * _segmentHeight);
                _top.localScale = Vector3.one * Mathf.Max(0.001f, Mathf.Clamp01((whole + next) / 2f));
            }
        }

        /// <summary>Grown is nothing special: the stalk simply keeps going.</summary>
        protected override void OnFullyGrown() { }

        /// <summary>Whether the local player may break this stalk: anyone with access to its Plot.</summary>
        public bool MayBeBrokenByLocalPlayer => _plot == null || _plot.CanBeUsedBy(PlayerManager.LocalPlayerId);

        /// <summary>
        /// The local player broke the segment at <paramref name="index"/> (0 at the soil): it and everything above it drop.
        /// This client rolls each falling segment's double drop and tells everyone what fell.
        /// </summary>
        public void Break(int index)
        {
            if (!MayBeBrokenByLocalPlayer)
            {
                vNotifier.Push("That's not your Plot");
                return;
            }
            Grown(out int whole, out _);
            int standing = Mathf.Max(0, whole - _removed);
            if (index < 0 || index >= standing) return;

            int lost = Mathf.Min(standing - index, 255);
            var writer = new BytesWriter(BytesWriter.IntSize * 2 + BytesWriter.ByteSize * (1 + lost));
            writer.AddInt(whole - index);
            writer.AddInt(index);
            writer.AddByte((byte)lost);
            for (int j = 0; j < lost; j++)
            {
                int number = _removed + index + j + 1;   // its place in every segment the stalk has grown, from 1
                writer.AddByte(number % 2 == 0 && Random.value < _doubleChance ? (byte)2 : (byte)1);
            }
            Logger.Info($"Break() '{gameObject.name}' — segment {index} of {standing} broken; {lost} fall");
            networkBridge.SendToAll(CUT, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            if (id != CUT) return;
            BytesReader reader = new BytesReader(data);
            int removed = reader.NextInt();
            int from = reader.NextInt();
            int lost = reader.NextByte();
            if (removed <= _removed) return;   // already applied, or overtaken by a later break
            var counts = new int[lost];
            for (int j = 0; j < lost; j++) counts[j] = reader.NextByte();

            _removed = removed;
            ApplyBodyScale();
            bool all = from == 0;
            if (all && _plot != null) _plot.Done(_slotIndex);

            if (!PlayerManager.IsMaster || !HasLocalAuthority) return;
            DropCanes(from, counts);
            broadcastState();
            if (all) End();
        }

        /// <summary>The master spawns the canes where their segments stood, already picked, so they fall loose.</summary>
        private void DropCanes(int from, int[] counts)
        {
            long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            for (int j = 0; j < counts.Length; j++)
            {
                for (int c = 0; c < counts[j]; c++)
                {
                    Vector3 at = transform.TransformPoint(new Vector3(c * 0.08f, (from + j + 0.5f) * _segmentHeight, 0f));
                    Quaternion facing = transform.rotation * Quaternion.Euler(0f, (_removed + j) * 137f, 0f);
                    Produce cane = SpawnProduce(_canePrefab, at, facing);
                    if (cane == null) continue;
                    cane.Init(null, -1, now - 2, _plot, _plantedTimestamp, 1f);
                    cane.Loosen();
                }
            }
        }

        protected override int GetExtraBroadcastStateSize() => BytesWriter.IntSize;
        protected override void OnWriteBroadcastState(BytesWriter writer) => writer.AddInt(_removed);
        protected override void OnReadBroadcastState(BytesReader reader) => _removed = Mathf.Max(_removed, reader.NextInt());
    }
}
