namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A root crop: grows, then sits in the ground as an onion until somebody pulls it.</summary>
    public class OnionSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "onion";
        }
    }
}
