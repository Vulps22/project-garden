namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A root crop, the quickest there is: grows, then sits in the ground until somebody pulls it.</summary>
    public class RadishSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "radish";
        }
    }
}
