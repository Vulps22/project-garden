namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A root crop with a secret: grown, it is dug one potato at a time, each one there the moment the last is pulled. HarvestCount is how many.</summary>
    public class PotatoSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "potato";
            harvestCount = 20;
            fruitPerPlant = 20;
        }
    }
}
