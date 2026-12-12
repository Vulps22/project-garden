using System.Collections.Generic;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Notifications
{
    /// <summary>
    /// The toasts the world raises on its own: a player joins, something is ready to harvest, developer access is given.
    /// See docs/notifier.md.
    /// </summary>
    public class GameNotices : MonoBehaviour
    {
        private const float HARVEST_REPEAT_SECONDS = 10f;
        private const float SETTLE_SECONDS = 10f;

        private float _settledAt = float.PositiveInfinity;
        private readonly Dictionary<PlotLeaseManager, float> _lastHarvestNotice = new Dictionary<PlotLeaseManager, float>();
        private bool _wasDeveloper;

        private void Awake()
        {
            PlayerManager.LocalPlayerJoined += OnLocalPlayerJoined;
            PlayerManager.PlayerJoined += OnPlayerJoined;
            Crops.Produce.AnyRipened += OnProduceRipened;
            DevTools.DeveloperAccess.Changed += OnDeveloperAccessChanged;
        }

        private void OnDestroy()
        {
            PlayerManager.LocalPlayerJoined -= OnLocalPlayerJoined;
            PlayerManager.PlayerJoined -= OnPlayerJoined;
            Crops.Produce.AnyRipened -= OnProduceRipened;
            DevTools.DeveloperAccess.Changed -= OnDeveloperAccessChanged;
        }

        private void OnLocalPlayerJoined(string id, string name)
        {
            _settledAt = Time.time + SETTLE_SECONDS;
            _wasDeveloper = DevTools.Developer.IsLocal;
        }

        private void OnPlayerJoined(string id, string name)
        {
            if (id == PlayerManager.LocalPlayerId || Time.time < _settledAt) return;
            vNotifier.Push(string.IsNullOrEmpty(name) ? "A new player has joined the world" : $"{name} has joined the world");
        }

        private void OnProduceRipened(Crops.Produce produce)
        {
            string me = PlayerManager.LocalPlayerId;
            if (produce == null || string.IsNullOrEmpty(me)) return;
            PlotLeaseManager plot = PlotAt(produce.transform.position);
            if (plot == null || !(plot.OwnerId == me || Contains(plot.TeammateIds, me))) return;
            if (_lastHarvestNotice.TryGetValue(plot, out float last) && Time.time - last < HARVEST_REPEAT_SECONDS) return;
            _lastHarvestNotice[plot] = Time.time;
            vNotifier.Push("Something is ready to harvest");
        }

        private void OnDeveloperAccessChanged()
        {
            bool now = DevTools.Developer.IsLocal;
            if (now && !_wasDeveloper && !DevTools.Developer.IsLocalOwner) vNotifier.Push("You have been given Developer Access");
            _wasDeveloper = now;
        }

        private static PlotLeaseManager PlotAt(Vector3 point)
        {
            Islands.Garden garden = Islands.Garden.Nearest(point);
            if (garden == null) return null;
            PlotLeaseManager best = null;
            float bestSqr = 15f * 15f;
            foreach (PlotLeaseManager plot in garden.Plots)
            {
                if (plot == null) continue;
                float sqr = Islands.Garden.FlatSqr(plot.transform.position, point);
                if (sqr < bestSqr) { bestSqr = sqr; best = plot; }
            }
            return best;
        }

        private static bool Contains(IReadOnlyList<string> ids, string id)
        {
            foreach (string each in ids) if (each == id) return true;
            return false;
        }
    }
}
