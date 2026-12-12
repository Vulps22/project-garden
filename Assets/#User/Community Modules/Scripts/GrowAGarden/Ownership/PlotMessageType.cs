namespace Vulps22.Test.GrowAGarden.Ownership
{
    /// <summary>
    /// Every message id sent on a Plot's single shared NetworkMessenger, across every manager that
    /// subscribes to it (PlotLeaseManager, PlotStateManager, anything added later).
    ///
    /// One list because the bridge has one MessageToAll event, not one per subscriber — two
    /// managers each independently starting their own enum at 0 collide silently, since the
    /// receiver never throws, it just misreads the payload as whatever its own enum says byte 0
    /// means. Append new values, never renumber or reuse — these are wire ids.
    /// </summary>
    internal enum PlotMessageType : byte
    {
        OwnerChanged = 0,          // retired 2026-11-14: owners are the database's (my_plots); never reuse
        SlotOccupancyChanged = 1,  // retired 2026-11-15: slots are the database's (my_plant_slots); never reuse
        PlantRequest = 2,          // retired 2026-11-15: the planter's client calls plant; never reuse
        Planted = 3,               // retired 2026-11-15: the slot row appearing is the yes; never reuse
        FullStateSync = 4,         // retired 2026-11-15: a late joiner gets the slot rows; never reuse
        TeammatesChanged = 5,      // retired 2026-11-14: teammates are the database's (my_plot_access); never reuse
        TeammateRemoveRequest = 6, // retired 2026-11-14: the owner's client calls remove_teammate; never reuse
    }
}
