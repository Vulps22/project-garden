namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>A crop's durations in seconds, as they were when it was planted (its slot row), or the crop's own where nothing was planted.</summary>
    public readonly struct CropTimes
    {
        public readonly float Growth;
        public readonly float Ripen;
        public readonly float Wither;

        public CropTimes(float growth, float ripen, float wither)
        {
            Growth = growth;
            Ripen = ripen;
            Wither = wither;
        }
    }
}
