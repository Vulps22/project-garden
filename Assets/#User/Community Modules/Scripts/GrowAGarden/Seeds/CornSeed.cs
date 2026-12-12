namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A single-harvest bearing crop: a stalk with three cobs, withering once they are picked.</summary>
    public class CornSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "corn";
            fruitPerPlant = 3;
        }
    }
}
