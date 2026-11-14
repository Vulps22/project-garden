using UnityEngine;
using Vulps.GrowAGarden.Notifications;

namespace Vulps.GrowAGarden.Persistence
{
    /// <summary>
    /// Tells the player when the database cannot be reached: a notice for 50 s of every minute while it is down,
    /// replaced by "Connected!" when it is back. See docs/persistence.md.
    /// </summary>
    public class PersistenceStatus : MonoBehaviour
    {
        private const string UNREACHABLE = "Database unreachable. Ping vulps22 on Discord for support";
        private const string CONNECTED = "Connected!";

        [Tooltip("Seconds after load before a database that has not answered counts as unreachable.")]
        [SerializeField] private float _graceSeconds = 15f;

        [Tooltip("Seconds between unreachable notices.")]
        [SerializeField] private float _repeatSeconds = 60f;

        [Tooltip("How long each unreachable notice stays up.")]
        [SerializeField] private float _noticeSeconds = 50f;

        private float _nextNotice;
        private bool _warned;

        private void OnEnable()
        {
            _nextNotice = Time.unscaledTime + _graceSeconds;
            _warned = false;
            PersistenceBridge.PersistenceConnected += OnPersistenceConnected;
            PersistenceBridge.PersistenceLost += OnPersistenceLost;
        }

        private void OnDisable()
        {
            PersistenceBridge.PersistenceConnected -= OnPersistenceConnected;
            PersistenceBridge.PersistenceLost -= OnPersistenceLost;
        }

        private void Update()
        {
            if (PersistenceBridge.IsConnected || Time.unscaledTime < _nextNotice) return;
            _nextNotice = Time.unscaledTime + _repeatSeconds;
            _warned = true;
            Logger.Warn($"Update() '{gameObject.name}' — database unreachable; telling the player");
            Notifier.Push(UNREACHABLE, _noticeSeconds);
        }

        private void OnPersistenceLost() => _nextNotice = Time.unscaledTime;

        private void OnPersistenceConnected()
        {
            if (!_warned) return;
            _warned = false;
            Notifier.Withdraw(UNREACHABLE);
            Notifier.Push(CONNECTED);
        }
    }
}
