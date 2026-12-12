namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A root crop: grows, then sits in the ground as a beetroot until somebody pulls it.</summary>
    public class BeetrootSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "beetroot";
        }
    }
}
