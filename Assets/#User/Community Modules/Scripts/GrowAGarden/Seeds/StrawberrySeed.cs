namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A regrowing crop: 5 berries on the plant, each socket bearing 3 times before the plant withers.</summary>
    public class StrawberrySeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "strawberry";
            harvestCount = 3;
            fruitPerPlant = 15;
        }
    }
}
