namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>One stalk that grows in segments with no limit, each a third slower than the last (SugarCanePlant). Each segment broken off is a cane.</summary>
    public class SugarCaneSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "sugar_cane";
            fruitPerPlant = 10;
        }
    }
}
