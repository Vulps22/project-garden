namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>
    /// An ARS seed (docs/moonflower.md): grows, then stands for the session as part of the Garden's light show. Nothing
    /// to harvest or sell.
    /// </summary>
    public class MoonflowerSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "moonflower";
        }
    }
}
