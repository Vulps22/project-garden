namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>A berry bush: 10 berries, borne forever (its plant prefab says so), keeping its slot until its Garden is cleared.</summary>
    public class BlueberrySeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "blueberry";
            fruitPerPlant = 100;
        }
    }
}
