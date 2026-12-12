using System;

namespace Vulps22.Test.GrowAGarden.Persistence
{
    /// <summary>A player's row in the database: what they keep between sessions. See docs/persistence.md.</summary>
    public readonly struct PersistedPlayer : IEquatable<PersistedPlayer>
    {
        public static readonly PersistedPlayer None = default;

        public string SomniumId { get; }
        public string Name { get; }
        public long Thatch { get; }
        public int Bays { get; }

        public bool Exists => !string.IsNullOrEmpty(SomniumId);

        public PersistedPlayer(string somniumId, string name, long thatch, int bays)
        {
            SomniumId = somniumId;
            Name = name;
            Thatch = thatch;
            Bays = bays;
        }

        public bool Equals(PersistedPlayer other) =>
            SomniumId == other.SomniumId && Name == other.Name && Thatch == other.Thatch && Bays == other.Bays;

        public override bool Equals(object obj) => obj is PersistedPlayer other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(SomniumId, Name, Thatch, Bays);
    }
}
