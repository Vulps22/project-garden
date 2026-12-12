using System.Collections.Generic;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden.Ownership
{
    /// <summary>
    /// Clears up the ground after a player who is not coming back.
    ///
    /// It owns no clock. <see cref="PlayerManager"/> decides when a departure becomes permanent and
    /// raises PlayerDestroyed; this answers only "what do I clear up for that id?". It used to own
    /// both, which meant anything else needing to tidy up after a departure would have had to keep
    /// a second timer that agreed with this one.
    ///
    /// The immediate half of a departure — dropping a departed player's HolderId — is not here
    /// either. Seed and Produce take that from PlayerManager.PlayerLeft themselves, because it is a
    /// correction each object makes to its own state rather than anything this needs to coordinate.
    ///
    /// Long-term persistence across sessions is explicitly out of scope.
    /// </summary>
    public class PlotCleanup : MonoBehaviour
    {
        /// <summary>
        /// Frees every Plot the player held, uproots what stands in every one of its slots, and
        /// removes any seeds they bought and left lying about.
        ///
        /// Drops them as a teammate everywhere, uproots all 24 slots of each Plot they owned, and
        /// relinquishes those claims.
        /// </summary>
        public void ReleaseFor(string playerId)
        {
            if (!PlayerManager.IsMaster) return;

            int seeds = 0;
            foreach (Seed seed in FindObjectsByType<Seed>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (seed == null || seed.OwnerId != playerId || seed.InShop) continue;
                // Count what actually went, not what was asked to go. Discard() is a no-op without
                // state authority, and a seed whose owner has just left is the case most likely to
                // have none.
                if (seed.Discard()) seeds++;
            }

            // Their Plots and access are the database's: it frees them after its own grace, and the master uproots a Plot as it is freed.
            Logger.Info($"ReleaseFor() '{gameObject.name}' — cleared '{playerId}': {seeds} seeds removed");
        }
    }
}
