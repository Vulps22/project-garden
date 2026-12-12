using System;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>Names one buy point the same way on every client, with nothing sent: where it is in the world, and which of that place's sockets it is.</summary>
    public readonly struct BuyPointId : IEquatable<BuyPointId>
    {
        /// <summary>Bytes a BuyPointId takes on the wire.</summary>
        public const int Size = BytesWriter.ByteSize * 2 + BytesWriter.IntSize * 2;

        /// <summary>What X and Z count: where a Garden stands (whole metres), or an island's grid cell.</summary>
        public enum Place : byte { Garden = 0, Island = 1 }

        public readonly Place Kind;
        public readonly int X;
        public readonly int Z;
        public readonly byte Index;

        public BuyPointId(Place kind, int x, int z, byte index)
        {
            Kind = kind;
            X = x;
            Z = z;
            Index = index;
        }

        /// <summary>A buy point on the Garden standing at a place, in whole metres.</summary>
        public static BuyPointId Garden(Vector2Int place, byte index) => new BuyPointId(Place.Garden, place.x, place.y, index);

        /// <summary>A buy point on the island in a grid cell.</summary>
        public static BuyPointId Island(Vector2Int cell, byte index) => new BuyPointId(Place.Island, cell.x, cell.y, index);

        public void Write(BytesWriter writer)
        {
            writer.AddByte((byte)Kind);
            writer.AddInt(X);
            writer.AddInt(Z);
            writer.AddByte(Index);
        }

        public static BuyPointId Read(BytesReader reader)
        {
            var kind = (Place)reader.NextByte();
            int x = reader.NextInt();
            int z = reader.NextInt();
            return new BuyPointId(kind, x, z, reader.NextByte());
        }

        public bool Equals(BuyPointId other) => Kind == other.Kind && X == other.X && Z == other.Z && Index == other.Index;
        public override bool Equals(object obj) => obj is BuyPointId other && Equals(other);
        public override int GetHashCode() => HashCode.Combine((byte)Kind, X, Z, Index);
        public override string ToString() => $"{Kind} {X},{Z} #{Index}";

        /// <summary>Reads ToString's form back ("Garden 2,7 #0").</summary>
        public static bool TryParse(string text, out BuyPointId id)
        {
            id = default;
            if (string.IsNullOrEmpty(text)) return false;
            string[] words = text.Split(' ');
            if (words.Length != 3 || !Enum.TryParse(words[0], out Place kind) || !words[2].StartsWith("#")) return false;
            string[] xz = words[1].Split(',');
            if (xz.Length != 2 || !int.TryParse(xz[0], out int x) || !int.TryParse(xz[1], out int z)) return false;
            if (!byte.TryParse(words[2].Substring(1), out byte index)) return false;
            id = new BuyPointId(kind, x, z, index);
            return true;
        }
    }
}
