namespace Vulps22.Test.GrowAGarden
{
    /// <summary>The number of the next upload from this branch. BuildNumberBump (Editor) raises it and commits only this file after each upload; .gitattributes merges it with merge=ours, so every branch counts its own uploads.</summary>
    public static class BuildNumber
    {
        public const int Value = 74;
    }
}
