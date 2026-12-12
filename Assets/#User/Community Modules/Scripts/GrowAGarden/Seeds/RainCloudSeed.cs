namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>
    /// A buffing seed (docs/rain-cloud.md): the tree bears 5 clouds, bears them again once after they are picked, and
    /// withers. A picked cloud let go over its holder's Plot rains on it for RainSeconds at the crop's buffMultiplier.
    /// </summary>
    public class RainCloudSeed : SeedDefinition
    {
        /// <summary>How long one cloud rains.</summary>
        public const float RainSeconds = 30f;

        protected override void Init()
        {
            seedId = "rain_cloud";
            harvestCount = 2;
            fruitPerPlant = 10;
        }
    }
}
