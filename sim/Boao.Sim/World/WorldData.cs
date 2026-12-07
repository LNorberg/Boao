using System.Text.Json;
using System.Text.Json.Serialization;
using Boao.Sim.Core;

namespace Boao.Sim.World;

/// <summary>A starting settlement as authored in data/world/settlements.json.</summary>
public sealed record SettlementDef(
    string Id, string Name, int Region, int Culture, double Lon, double Lat,
    SettlementType Type, Livelihood Livelihood);

/// <summary>
/// The static, hand-authored world: map, cultures and starting settlements. The same for every
/// seed; seeds vary climate, demography and people.
/// </summary>
public sealed class WorldData
{
    private WorldData(WorldMap map, IReadOnlyList<Culture> cultures, IReadOnlyList<SettlementDef> settlements, NameGenerator names)
    {
        Map = map;
        Cultures = cultures;
        Settlements = settlements;
        Names = names;
    }

    public WorldMap Map { get; }
    public IReadOnlyList<Culture> Cultures { get; }
    public IReadOnlyList<SettlementDef> Settlements { get; }
    public NameGenerator Names { get; }

    private static readonly Lazy<WorldData> Default = new(() => FromJson(
        DataFiles.ReadText("map/regions.json"),
        DataFiles.ReadText("world/cultures.json"),
        DataFiles.ReadText("world/settlements.json")));

    /// <summary>The embedded default world, loaded once (it is immutable).</summary>
    public static WorldData LoadDefault() => Default.Value;

    public static WorldData FromJson(string mapJson, string culturesJson, string settlementsJson)
    {
        var map = WorldMap.FromJson(mapJson);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        };

        var cf = JsonSerializer.Deserialize<CulturesFile>(culturesJson, options)
                 ?? throw new InvalidDataException("Cultures file is empty.");
        var cultures = new List<Culture>();
        foreach (var c in cf.Cultures)
        {
            if (cultures.Any(x => x.Id == c.Id)) throw new InvalidDataException($"Duplicate culture '{c.Id}'.");
            var n = c.Names ?? throw new InvalidDataException($"Culture '{c.Id}' has no names.");
            if (n.Onsets.Length == 0 || n.Middles.Length == 0 || n.Male.Length == 0 || n.Female.Length == 0 || n.Houses.Length == 0)
                throw new InvalidDataException($"Culture '{c.Id}' has an empty name list.");
            cultures.Add(new Culture
            {
                Index = cultures.Count, Id = c.Id, Name = c.Name ?? c.Id,
                Succession = c.Succession, Lineage = c.Lineage, Residence = c.Residence, Names = n,
            });
        }

        var sf = JsonSerializer.Deserialize<SettlementsFile>(settlementsJson, options)
                 ?? throw new InvalidDataException("Settlements file is empty.");
        var settlements = new List<SettlementDef>();
        foreach (var s in sf.Settlements)
        {
            if (settlements.Any(x => x.Id == s.Id)) throw new InvalidDataException($"Duplicate settlement '{s.Id}'.");
            if (!map.TryGet(s.Region, out var region))
                throw new InvalidDataException($"Settlement '{s.Id}' is in unknown region '{s.Region}'.");
            int culture = cultures.FindIndex(c => c.Id == s.Culture);
            if (culture < 0) throw new InvalidDataException($"Settlement '{s.Id}' has unknown culture '{s.Culture}'.");
            if (s.LonLat is not { Length: 2 }) throw new InvalidDataException($"Settlement '{s.Id}' needs lonLat.");
            settlements.Add(new SettlementDef(s.Id, s.Name ?? s.Id, region.Index, culture,
                s.LonLat[0], s.LonLat[1], s.Type, s.Livelihood));
        }

        return new WorldData(map, cultures, settlements, new NameGenerator(cf.ReservedNames ?? new List<string>()));
    }

    private sealed class CulturesFile
    {
        public List<CultureDto> Cultures { get; set; } = new();
        public List<string>? ReservedNames { get; set; }
    }

    private sealed class CultureDto
    {
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public SuccessionRule Succession { get; set; }
        public LineageRule Lineage { get; set; }
        public ResidenceRule Residence { get; set; }
        public NameStyle? Names { get; set; }
    }

    private sealed class SettlementsFile
    {
        public List<SettlementDto> Settlements { get; set; } = new();
    }

    private sealed class SettlementDto
    {
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public string Region { get; set; } = "";
        public double[]? LonLat { get; set; }
        public SettlementType Type { get; set; }
        public Livelihood Livelihood { get; set; }
        public string Culture { get; set; } = "";
    }
}
