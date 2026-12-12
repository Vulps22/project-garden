namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A regrowing crop: 3 fruit on the plant, each socket bearing 3 times before the plant withers.</summary>
    public class EggplantSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "eggplant";
            harvestCount = 3;
            fruitPerPlant = 9;
        }
    }
}
