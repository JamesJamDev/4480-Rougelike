using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace SealedGod.Wfc
{
    /// <summary>Configuration boundary only; the solver consumes immutable logical definitions.</summary>
    public static class TileSetLoader
    {
        public static TileRegistry LoadProposed()
        {
            var assembly = typeof(TileSetLoader).Assembly;
            string resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("tiles.proposed.json", StringComparison.Ordinal));
            using (var stream = assembly.GetManifestResourceStream(resource)!) return Load(stream);
        }

        public static TileRegistry Load(Stream json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            var document = (TileSetDocument?)new DataContractJsonSerializer(typeof(TileSetDocument)).ReadObject(json);
            if (document == null || document.Status != "proposed" || document.Matching != "openings")
                throw new ArgumentException("Expected status='proposed' and matching='openings'.");
            if (document.Tiles == null) throw new ArgumentException("Missing tiles array.");
            return new TileRegistry(document.Tiles.Select(ToDefinition));
        }

        private static TileDefinition ToDefinition(TileDocument tile)
        {
            if (tile == null) throw new ArgumentException("Null tile in JSON.");
            if (!Enum.TryParse(tile.Role, false, out TileRole role) || !Enum.IsDefined(typeof(TileRole), role))
                throw new ArgumentException($"Invalid role on '{tile.Id}'.");
            if (tile.Openings == null) throw new ArgumentException($"Missing openings on '{tile.Id}'.");
            Openings openings = Openings.None;
            foreach (char code in tile.Openings)
            {
                Openings flag;
                switch (code)
                {
                    case 'N': flag = Openings.North; break;
                    case 'E': flag = Openings.East; break;
                    case 'S': flag = Openings.South; break;
                    case 'W': flag = Openings.West; break;
                    default: throw new ArgumentException($"Invalid opening '{code}' on '{tile.Id}'.");
                }
                if ((openings & flag) != 0) throw new ArgumentException($"Repeated opening on '{tile.Id}'.");
                openings |= flag;
            }
            if (tile.Symbol == null || tile.Symbol.Length != 1) throw new ArgumentException("Expected one ASCII symbol.");
            return new TileDefinition(tile.Id!, tile.Name!, tile.Walkable, tile.Weight, openings,
                tile.Symbol[0], role, tile.Hazard, tile.Visual);
        }

        [DataContract]
        private sealed class TileSetDocument
        {
            [DataMember(Name = "status", IsRequired = true)] public string? Status { get; set; }
            [DataMember(Name = "matching", IsRequired = true)] public string? Matching { get; set; }
            [DataMember(Name = "tiles", IsRequired = true)] public TileDocument[]? Tiles { get; set; }
        }
        [DataContract]
        private sealed class TileDocument
        {
            [DataMember(Name = "id", IsRequired = true)] public string? Id { get; set; }
            [DataMember(Name = "name", IsRequired = true)] public string? Name { get; set; }
            [DataMember(Name = "walkable", IsRequired = true)] public bool Walkable { get; set; }
            [DataMember(Name = "weight", IsRequired = true)] public double Weight { get; set; }
            [DataMember(Name = "openings", IsRequired = true)] public string? Openings { get; set; }
            [DataMember(Name = "symbol", IsRequired = true)] public string? Symbol { get; set; }
            [DataMember(Name = "role", IsRequired = true)] public string? Role { get; set; }
            [DataMember(Name = "hazard", IsRequired = true)] public bool Hazard { get; set; }
            [DataMember(Name = "visual")] public string? Visual { get; set; }
        }
    }
}
