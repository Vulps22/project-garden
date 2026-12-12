using UnityEngine;
using Vulps22.Test.GrowAGarden.Economy;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Orchestration
{
    /// <summary>
    /// Runs the response to a player leaving for good: clears their plots and seeds when they do not come back.
    /// Balances are the database's and need nothing here.
    ///
    /// Managers are called from here rather than subscribing, so the order between them is stated.
    /// Components still subscribe to PlayerManager directly.
    /// </summary>
    public class PlayerLifecycle : MonoBehaviour
    {
        private PlotCleanup _lease;

        private void Awake()
        {
            _lease = FindFirstObjectByType<PlotCleanup>(FindObjectsInactive.Include);
            if (_lease == null)
                Logger.Error($"Awake() '{gameObject.name}' — no PlotCleanup in the scene; a departed player's plots and seeds will never be cleared");
        }

        private void OnEnable()
        {
            PlayerManager.PlayerDestroyed += OnPlayerDestroyed;
            EconomyManager.TableApplied += HoldThoseGone;
        }

        private void OnDisable()
        {
            PlayerManager.PlayerDestroyed -= OnPlayerDestroyed;
            EconomyManager.TableApplied -= HoldThoseGone;
        }

        /// <summary>
        /// A master that joined after someone left never saw them go, so would never clear up after them: anyone in the
        /// room's balances who is not here starts a grace period on this master. The database lists only connected
        /// players, so one who left before this master arrived is missed until the Gardens step (docs/persistence.md).
        /// </summary>
        private void HoldThoseGone()
        {
            if (!PlayerManager.IsMaster || EconomyManager.Instance == null) return;
            foreach (string id in new System.Collections.Generic.List<string>(EconomyManager.Instance.PlayerIds))
                PlayerManager.HoldDeparted(id);
        }

        /// <summary>Frees the player's plots and seeds.</summary>
        private void OnPlayerDestroyed(string playerId)
        {
            if (!PlayerManager.IsMaster) return;
            if (_lease != null) _lease.ReleaseFor(playerId);
        }
    }
}
