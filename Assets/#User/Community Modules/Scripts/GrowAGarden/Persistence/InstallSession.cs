using System;
using System.Collections.Generic;

namespace Vulps22.Test.GrowAGarden.Persistence
{
    /// <summary>
    /// What this player has put into installs with dev items and practice Thatch: counted for the session, held here
    /// only, never sent to the database (docs/items.md → Item points). Warehouse bays completed with dev parts are
    /// session bays. Forgotten when the player joins another room.
    /// </summary>
    public static class InstallSession
    {
        private static readonly Dictionary<(string install, string requires), long> _dev = new Dictionary<(string, string), long>();
        private static bool _hooked;

        /// <summary>Warehouse bays built this session with dev parts, on top of the saved ones.</summary>
        public static int SessionBays { get; private set; }

        /// <summary>This session's dev parts changed, or the saved progress, keys or bays did.</summary>
        public static event Action Changed;

        /// <summary>Counts a dev part towards an install for this session.</summary>
        public static void AddDev(string installId, string requiresId, long amount)
        {
            Hook();
            _dev.TryGetValue((installId, requiresId), out long held);
            _dev[(installId, requiresId)] = held + amount;
            if (installId == InstallCost.WAREHOUSE_BAY && IsFull(installId)) BuildSessionBay();
            Changed?.Invoke();
        }

        /// <summary>How much of a requirement counts this session: what is saved, plus the dev parts.</summary>
        public static long Has(string installId, string requiresId)
        {
            Hook();
            _dev.TryGetValue((installId, requiresId), out long dev);
            return PersistenceBridge.Installed(installId, requiresId) + dev;
        }

        /// <summary>How much of a requirement the install needs now.</summary>
        public static long Needs(string installId, string requiresId)
        {
            foreach ((string id, long qty) in ItemCatalog.RequirementsOf(installId))
                if (id == requiresId) return InstallCost.Qty(installId, id, qty);
            return 0;
        }

        /// <summary>Whether an install is done this session, saved or not. A warehouse bay never is: it repeats.</summary>
        public static bool IsInstalled(string installId)
        {
            if (installId == InstallCost.WAREHOUSE_BAY) return InstallCost.Bays >= InstallCost.MAX_BAYS;
            return PersistenceBridge.HasKey(installId) || IsFull(installId);
        }

        private static bool IsFull(string installId)
        {
            IReadOnlyList<(string requiresId, long qty)> needs = ItemCatalog.RequirementsOf(installId);
            if (needs.Count == 0) return false;
            foreach ((string requiresId, long qty) in needs)
                if (Has(installId, requiresId) < InstallCost.Qty(installId, requiresId, qty)) return false;
            return true;
        }

        /// <summary>A bay finished with dev parts: one more bay this session, and the next starts from nothing dev.</summary>
        private static void BuildSessionBay()
        {
            SessionBays++;
            foreach ((string install, string requires) key in new List<(string, string)>(_dev.Keys))
                if (key.install == InstallCost.WAREHOUSE_BAY) _dev.Remove(key);
            Logger.Info($"BuildSessionBay() 'InstallSession' — session bay {SessionBays} built with dev parts");
        }

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            PersistenceBridge.InstalledChanged += () => Changed?.Invoke();
            PersistenceBridge.KeysChanged += () => Changed?.Invoke();
            PersistenceBridge.LocalPlayerChanged += () => Changed?.Invoke();
            PersistenceBridge.RoomJoined += () =>
            {
                if (_dev.Count == 0 && SessionBays == 0) return;
                _dev.Clear();
                SessionBays = 0;
                Changed?.Invoke();
            };
        }
    }
}
