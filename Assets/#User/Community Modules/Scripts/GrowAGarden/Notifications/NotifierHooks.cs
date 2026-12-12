using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Settings;

namespace Vulps22.Test.GrowAGarden.Notifications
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
