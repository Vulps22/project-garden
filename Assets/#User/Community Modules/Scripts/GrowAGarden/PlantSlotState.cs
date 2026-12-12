using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// One PlantSlot's runtime state, held by PlotStateManager. Mirrors BearingPlant.ProduceSlot
    /// exactly, for the same reason: not [Serializable], not a MonoBehaviour, built in code at
    /// Awake from a plain Transform array — arrays of custom [Serializable] classes arrive empty
    /// from Somnium's asset-bundle export.
    /// </summary>
    internal class PlantSlotState
    {
        public readonly Transform Anchor;
        public IPlantSlotOccupant Occupant;

        // The database's row for this slot, if any: when it was planted, the seed it came from and its durations.
        public bool HasRow;
        public long PlantedAt;
        public uint SeedNetId;
        public Crops.CropTimes Times;
        public long ClearAsked;   // the planting the owner has already asked to clear
        public bool Dev;          // grown from a dev seed

        public PlantSlotState(Transform anchor) => Anchor = anchor;
    }
}
