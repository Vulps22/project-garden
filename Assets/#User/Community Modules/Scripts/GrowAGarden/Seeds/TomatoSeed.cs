namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A regrowing crop: 4 fruit on the plant, each socket bearing 3 times before the plant withers.</summary>
    public class TomatoSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "tomato";
            harvestCount = 3;
            fruitPerPlant = 12;
        }
    }
}
