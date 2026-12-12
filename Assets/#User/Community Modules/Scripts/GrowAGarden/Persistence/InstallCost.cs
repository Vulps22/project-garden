using System;

namespace Vulps22.Test.GrowAGarden.Persistence
{
    /// <summary>
    /// How much of a requirement an install needs right now. A warehouse bay costs more each time, by the same formula
    /// as the database's (docs/items.md → The warehouse); everything else needs what its installable row says.
    /// </summary>
    public static class InstallCost
    {
        public const string WAREHOUSE_BAY = "warehouse.bay";
        public const int MAX_BAYS = 110;

        /// <summary>The bays the local player has this session: saved, plus any built with dev parts.</summary>
        public static int Bays => PersistenceBridge.LocalPlayer.Bays + InstallSession.SessionBays;

        public static long Qty(string installId, string requiresId, long baseQty) =>
            installId == WAREHOUSE_BAY ? BayCost(requiresId, baseQty, Bays + 1) : baseQty;

        /// <summary>Bay n: items doubled n − 1 times; a currency × 10 for each two bays before it, × 5 more on an even bay.</summary>
        public static long BayCost(string requiresId, long baseQty, long bay)
        {
            double cost = ItemCatalog.IsCurrency(requiresId)
                ? baseQty * Math.Pow(10, (bay - 1) / 2) * (bay % 2 == 0 ? 5 : 1)
                : baseQty * Math.Pow(2, bay - 1);
            return cost >= long.MaxValue ? long.MaxValue : (long)cost;
        }
    }
}
