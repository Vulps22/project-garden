using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden.Islands
{
    /// <summary>
    /// One island type, as the database's island row holds it (docs/persistence.md → Islands): its pieces by id with
    /// position, rotation (Euler degrees) and scale, and its buy point sockets by position and rotation, all relative to
    /// the island's centre. Read once when the row arrives, never per placement.
    /// </summary>
    public sealed class IslandDefinition
    {
        public readonly struct Piece
        {
            public readonly string Id;
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly Vector3 Scale;

            public Piece(string id, Vector3 position, Quaternion rotation, Vector3 scale)
            {
                Id = id;
                Position = position;
                Rotation = rotation;
                Scale = scale;
            }
        }

        public readonly struct Socket
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;

            public Socket(Vector3 position, Quaternion rotation)
            {
                Position = position;
                Rotation = rotation;
            }
        }

        public ulong Id { get; }
        public string Name { get; }
        public IslandCategory Category { get; }
        public IReadOnlyList<Piece> Pieces { get; }
        public IReadOnlyList<Socket> Sockets { get; }

        /// <summary>Reported by a player: hidden everywhere, its place left empty (docs/persistence.md → Moderation).</summary>
        public bool Reported { get; }

        private IslandDefinition(ulong id, string name, IslandCategory category, List<Piece> pieces, List<Socket> sockets, bool reported)
        {
            Reported = reported;
            Id = id;
            Name = name;
            Category = category;
            Pieces = pieces;
            Sockets = sockets;
        }

        /// <summary>Reads an island row's definition JSON; null, with a warning, if it cannot be read.</summary>
        public static IslandDefinition Parse(ulong id, string name, string category, string json, bool reported = false)
        {
            if (!System.Enum.TryParse(category, true, out IslandCategory kind))
            {
                Logger.Warn($"Parse() 'IslandDefinition' — island {id} '{name}' has unknown category '{category}'; left out");
                return null;
            }
            try
            {
                JObject root = JObject.Parse(json);
                var pieces = new List<Piece>();
                foreach (JToken p in root["pieces"] ?? new JArray())
                    pieces.Add(new Piece((string)p["id"], Vector(p["p"]), Quaternion.Euler(Vector(p["r"])), Vector(p["s"], Vector3.one)));
                var sockets = new List<Socket>();
                foreach (JToken s in root["sockets"] ?? new JArray())
                    sockets.Add(new Socket(Vector(s["p"]), Quaternion.Euler(Vector(s["r"]))));
                return new IslandDefinition(id, name, kind, pieces, sockets, reported);
            }
            catch (System.Exception e)
            {
                Logger.Warn($"Parse() 'IslandDefinition' — island {id} '{name}' could not be read: {e.Message}; left out");
                return null;
            }
        }

        private static Vector3 Vector(JToken t, Vector3 fallback = default) =>
            t is JArray a && a.Count == 3 ? new Vector3((float)a[0], (float)a[1], (float)a[2]) : fallback;
    }
}
