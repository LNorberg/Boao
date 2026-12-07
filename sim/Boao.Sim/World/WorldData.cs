using System.Text.Json;
using System.Text.Json.Serialization;
using Boao.Sim.Core;

namespace Boao.Sim.World;

/// <summary>A starting settlement as authored in data/world/settlements.json.</summary>
public sealed record SettlementDef(
    string Id, string Name, int Region, int Culture, double Lon, double Lat,
    SettlementType Type, Livelihood Livelihood);

/// <summary>A god of the starting world as authored in data/world/deities.json.</summary>
public sealed record DeityDef(
    string Id, string Name, string Epithet, Domain Domains, double[] Worship,
    double Transcendence, double Personal, double Morality, int Culture);

/// <summary>
/// The static, hand-authored world: map, cultures and starting settlements. The same for every
/// seed; seeds vary climate, demography and people.
/// </summary>
public sealed class WorldData
{
    private WorldData(WorldMap map, IReadOnlyList<Culture> cultures, IReadOnlyList<SettlementDef> settlements, NameGenerator names,
                      IReadOnlyList<DeityDef> deities, IReadOnlyList<string[]> lawForms)
    {
        Deities = deities;
        LawForms = lawForms;
        Map = map;
        Cultures = cultures;
        Settlements = settlements;
        Names = names;
    }

    public WorldMap Map { get; }
    public IReadOnlyList<Culture> Cultures { get; }
    public IReadOnlyList<SettlementDef> Settlements { get; }
    public NameGenerator Names { get; }
    public IReadOnlyList<DeityDef> Deities { get; }

    /// <summary>Per culture index: the concrete forms a revealed Law takes.</summary>
    public IReadOnlyList<string[]> LawForms { get; }

    private static readonly Lazy<WorldData> Default = new(() => FromJson(
        DataFiles.ReadText("map/regions.json"),
        DataFiles.ReadText("world/cultures.json"),
        DataFiles.ReadText("world/settlements.json"),
        DataFiles.ReadText("world/deities.json")));

    /// <summary>The embedded default world, loaded once (it is immutable).</summary>
    public static WorldData LoadDefault() => Default.Value;

    public static WorldData FromJson(string mapJson, string culturesJson, string settlementsJson, string deitiesJson)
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

        var df = JsonSerializer.Deserialize<DeitiesFile>(deitiesJson, options)
                 ?? throw new InvalidDataException("Deities file is empty.");
        var names = new NameGenerator(cf.ReservedNames ?? new List<string>());
        var deities = new List<DeityDef>();
        foreach (var d in df.Deities)
        {
            if (deities.Any(x => x.Id == d.Id)) throw new InvalidDataException($"Duplicate deity '{d.Id}'.");
            if (names.IsReserved(d.Name)) throw new InvalidDataException($"Deity '{d.Id}' has a reserved name.");
            var domains = Domain.None;
            foreach (var name in d.Domains)
            {
                if (!Enum.TryParse<Domain>(name, ignoreCase: true, out var dom) || dom == Domain.None)
                    throw new InvalidDataException($"Deity '{d.Id}' has unknown domain '{name}'.");
                domains |= dom;
            }
            var worship = new double[cultures.Count];
            foreach (var (cid, w) in d.Worship)
            {
                int ci = cultures.FindIndex(c => c.Id == cid);
                if (ci < 0) throw new InvalidDataException($"Deity '{d.Id}' is worshipped by unknown culture '{cid}'.");
                worship[ci] = w;
            }
            int home = Array.IndexOf(worship, worship.Max());
            deities.Add(new DeityDef(d.Id, d.Name, d.Epithet ?? "", domains, worship, d.Transcendence, d.Personal, d.Morality, home));
        }
        foreach (var c in cultures)
            if (deities.All(d => d.Worship[c.Index] <= 0))
                throw new InvalidDataException($"Culture '{c.Id}' worships no god.");

        var lawForms = cultures.Select(c => df.LawForms.TryGetValue(c.Id, out var f) && f.Length > 0 ? f : new[] { "a code of commandments" }).ToList();
        return new WorldData(map, cultures, settlements, names, deities, lawForms);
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

    private sealed class DeitiesFile
    {
        public List<DeityDto> Deities { get; set; } = new();
        public Dictionary<string, string[]> LawForms { get; set; } = new();
    }

    private sealed class DeityDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Epithet { get; set; }
        public string[] Domains { get; set; } = Array.Empty<string>();
        public Dictionary<string, double> Worship { get; set; } = new();
        public double Transcendence { get; set; }
        public double Personal { get; set; }
        public double Morality { get; set; }
    }
}
