namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A regrowing crop: 6 pods up its cane, each socket bearing 3 times before the plant withers.</summary>
    public class PeaSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "pea";
            harvestCount = 3;
            fruitPerPlant = 18;
        }
    }
}
