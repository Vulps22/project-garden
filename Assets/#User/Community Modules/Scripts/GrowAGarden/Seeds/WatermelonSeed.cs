namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A bearing crop like the pumpkin: a vine that bears one melon on the ground, then withers once it is taken.</summary>
    public class WatermelonSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "watermelon";
        }
    }
}
