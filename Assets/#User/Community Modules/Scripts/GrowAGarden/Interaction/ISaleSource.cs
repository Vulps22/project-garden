namespace Vulps22.Test.GrowAGarden.Interaction
{
    /// <summary>
    /// What only the item itself knows about selling it: whether it is ready (produce once ripe) and what the world makes
    /// it worth (a crop's buffs and upgrades). An item without one is always ready and priced by the database alone.
    /// </summary>
    public interface ISaleSource
    {
        int SellValue { get; }

        bool ReadyToSell { get; }
    }
}
