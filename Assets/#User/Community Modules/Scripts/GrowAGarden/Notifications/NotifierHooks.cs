using UnityEngine;
using Vulps.GrowAGarden.Ownership;
using Vulps.GrowAGarden.Settings;

namespace Vulps.GrowAGarden.Notifications
{
    /// <summary>
    /// Wires vNotifier to Grow a Garden: off when World Settings → Show Notifications is off, a screen HUD for 2D players.
    /// See docs/notifier.md.
    /// </summary>
    public class NotifierHooks : MonoBehaviour
    {
        private void Awake()
        {
            vNotifier.IsEnabled = ShowNotifications;
            vNotifier.UseScreenHud = IsDesktop;
        }

        private void OnDestroy()
        {
            vNotifier.IsEnabled = null;
            vNotifier.UseScreenHud = null;
        }

        private static bool ShowNotifications()
        {
            GameSettings settings = GameSettings.GetInstance();
            return settings == null || settings.ShowNotifications;
        }

        private static bool IsDesktop() => !PlayerManager.LocalIsVR;
    }
}
