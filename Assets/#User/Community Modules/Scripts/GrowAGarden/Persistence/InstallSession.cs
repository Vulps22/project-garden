using System;
using System.Collections.Generic;

namespace Vulps.GrowAGarden.Persistence
{
    /// <summary>
    /// What this player has put into installs with dev items and practice Thatch: counted for the session, held here
    /// only, never sent to the database (docs/items.md → Item points). Forgotten when the player joins another room.
    /// </summary>
    public static class InstallSession
    {
        private static readonly Dictionary<(string install, string requires), long> _dev = new Dictionary<(string, string), long>();
        private static bool _hooked;

        /// <summary>This session's dev parts changed, or the saved progress did.</summary>
        public static event Action Changed;

        /// <summary>Counts a dev part towards an install for this session.</summary>
        public static void AddDev(string installId, string requiresId, long amount)
        {
            Hook();
            _dev.TryGetValue((installId, requiresId), out long held);
            _dev[(installId, requiresId)] = held + amount;
            Changed?.Invoke();
        }

        /// <summary>How much of a requirement counts this session: what is saved, plus the dev parts.</summary>
        public static long Has(string installId, string requiresId)
        {
            Hook();
            _dev.TryGetValue((installId, requiresId), out long dev);
            return PersistenceBridge.Installed(installId, requiresId) + dev;
        }

        /// <summary>Whether every requirement of an install is full this session, saved or not.</summary>
        public static bool IsInstalled(string installId)
        {
            if (PersistenceBridge.HasKey(installId)) return true;
            IReadOnlyList<(string requiresId, long qty)> needs = ItemCatalog.RequirementsOf(installId);
            if (needs.Count == 0) return false;
            foreach ((string requiresId, long qty) in needs)
                if (Has(installId, requiresId) < qty) return false;
            return true;
        }

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            PersistenceBridge.InstalledChanged += () => Changed?.Invoke();
            PersistenceBridge.KeysChanged += () => Changed?.Invoke();
            PersistenceBridge.RoomJoined += () =>
            {
                if (_dev.Count == 0) return;
                _dev.Clear();
                Changed?.Invoke();
            };
        }
    }
}
