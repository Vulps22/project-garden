namespace Vulps22.Test.GrowAGarden.Seeds
{
    /// <summary>
    /// The god seed, a buff (docs/yggdrasil.md): a sapling that builds the world tree behind its Plot, which multiplies
    /// what the Plot grows for 30 minutes, then falls. Developer Market only for now.
    /// </summary>
    public class YggdrasilSeed : SeedDefinition
    {
        /// <summary>From the tree being formed to its fall (Vulps: 30 minutes).</summary>
        public const float LifeSeconds = 1800f;

        /// <summary>One at a time, worldwide: no buy point stocks it while a Yggdrasil stands.</summary>
        public override bool MayBeStocked => !WorldTree.YggdrasilPlant.AnyStanding;

        protected override void Init()
        {
            seedId = "yggdrasil";
        }
    }
}
