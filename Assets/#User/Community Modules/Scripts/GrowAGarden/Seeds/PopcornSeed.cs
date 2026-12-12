namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>
    /// The video seed: a popcorn kernel that grows, spraying popcorn, and once grown switches on the Garden's
    /// screen for the session. Nothing to harvest or sell.
    /// </summary>
    public class PopcornSeed : SeedDefinition
    {
        protected override void Init()
        {
            seedId = "popcorn";
        }
    }
}
