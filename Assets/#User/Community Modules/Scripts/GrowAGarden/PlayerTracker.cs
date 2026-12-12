using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// The one place the local player's position is read. Neither Somnium nor Unity raises an event when the player moves,
    /// so this samples it once a frame and turns it into events: each watcher names a grid (a key from a position) and
    /// hears only when the player's key in it changes. Nothing else measures its own distance to the player.
    /// See docs/principles.md → Games are event driven.
    /// </summary>
    public class PlayerTracker : MonoBehaviour
    {
        private class Watcher
        {
            public Func<Vector3, Vector2Int> Key;
            public Action<Vector3> Changed;
            public Vector2Int Last;
            public string Name;
            public bool Camera;   // keyed on where the camera is, not the head: a 2D camera stands behind the player
            public bool Known;
        }

        private const double SLOW_MS = 5.0;

        private static readonly List<Watcher> _watchers = new List<Watcher>();
        private static bool _hasPosition;

        /// <summary>Where the local player's head is, once known.</summary>
        public static Vector3 Position { get; private set; }

        /// <summary>Whether the player's position is known yet.</summary>
        public static bool HasPosition => _hasPosition;

        /// <summary>Calls <paramref name="changed"/> whenever the player's key changes, and at once if the position is known.</summary>
        public static void Watch(string name, Func<Vector3, Vector2Int> key, Action<Vector3> changed)
        {
            var w = new Watcher { Name = name, Key = key, Changed = changed };
            _watchers.Add(w);
            if (_hasPosition) { w.Last = key(Position); w.Known = true; changed(Position); }
        }

        /// <summary>As Watch, keyed on the main camera's position rather than the head's.</summary>
        public static void WatchCamera(string name, Func<Vector3, Vector2Int> key, Action<Vector3> changed)
        {
            var w = new Watcher { Name = name, Key = key, Changed = changed, Camera = true };
            _watchers.Add(w);
            if (_hasCamera) { w.Last = key(CameraPosition); w.Known = true; changed(CameraPosition); }
        }

        /// <summary>Where the main camera is, once known.</summary>
        public static Vector3 CameraPosition { get; private set; }
        private static bool _hasCamera;

        /// <summary>Whether the camera's position is known yet.</summary>
        public static bool HasCamera => _hasCamera;

        /// <summary>Asks one watcher's key again now, as if the player had moved: for a watcher whose grid itself changed.</summary>
        public static void Recheck(Action<Vector3> changed)
        {
            foreach (Watcher w in _watchers)
            {
                if (w.Changed != changed) continue;
                if (w.Camera ? !_hasCamera : !_hasPosition) continue;
                Vector3 at = w.Camera ? CameraPosition : Position;
                w.Last = w.Key(at);
                w.Known = true;
                w.Changed(at);
            }
        }

        /// <summary>A square grid of this many metres, centred on the world origin.</summary>
        public static Func<Vector3, Vector2Int> Grid(float metres) =>
            p => new Vector2Int(Mathf.FloorToInt(p.x / metres), Mathf.FloorToInt(p.z / metres));

        public static void Unwatch(Action<Vector3> changed) => _watchers.RemoveAll(w => w.Changed == changed);

        // Not cleared in Awake: a watcher's OnEnable can run before this one wakes. Statics outlive the scene, so here.
        private void OnDestroy()
        {
            _watchers.Clear();
            _hasPosition = false;
            _hasCamera = false;
        }

        private void Update()
        {
            Transform head = PlayerBridge.LocalHead;
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (head == null) return;
            Position = head.position;
            _hasPosition = true;
            Camera view = UnityEngine.Camera.main;
            if (view != null) { CameraPosition = view.transform.position; _hasCamera = true; }

            for (int i = 0; i < _watchers.Count; i++)
            {
                Watcher w = _watchers[i];
                if (w.Camera && !_hasCamera) continue;
                Vector3 at = w.Camera ? CameraPosition : Position;
                Vector2Int key = w.Key(at);
                if (w.Known && key == w.Last) continue;
                Vector2Int was = w.Last;
                w.Last = key;
                w.Known = true;
                double started = Time.realtimeSinceStartupAsDouble;
                w.Changed(at);
                // Performance tracing: a watcher that costs a frame says which, where, and what it crossed.
                double ms = (Time.realtimeSinceStartupAsDouble - started) * 1000.0;
                if (ms >= SLOW_MS)
                    Logger.Warn($"Update() '{gameObject.name}' — SLOW {w.Name} took {ms:F1} ms at {Position:F1}, key {was.x},{was.y} → {key.x},{key.y}");
            }
        }
    }
}
