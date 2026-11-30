namespace Vulps.GrowAGarden.Seeds
{
    /// <summary>
    /// An ARS seed (docs/tulip.md): grows, then stands for the session as part of the Garden's light show. Nothing
    /// to harvest or sell.
    /// </summary>
    public class TulipSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "spotlight_tulip";
        }
    }
}
