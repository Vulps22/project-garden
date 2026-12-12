namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A regrowing crop: 4 peppers on the bush, each socket bearing 3 times before the plant withers.</summary>
    public class BellPepperSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "bell_pepper";
            harvestCount = 3;
            fruitPerPlant = 12;
        }
    }
}
