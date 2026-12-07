using System.Text.Json;
using System.Text.Json.Serialization;
using Boao.Sim.Core;

namespace Boao.Sim.World;

/// <summary>The hand-authored map: regions and their adjacency.</summary>
public sealed class WorldMap
{
    private readonly Dictionary<string, Region> _byId;

    private readonly ProjectionDto? _projection;

    private WorldMap(IReadOnlyList<Region> regions, float width, float height, ProjectionDto? projection)
    {
        Regions = regions;
        Width = width;
        Height = height;
        _projection = projection;
        _byId = regions.ToDictionary(r => r.Id);
    }

    public IReadOnlyList<Region> Regions { get; }
    public float Width { get; }
    public float Height { get; }

    /// <summary>Converts longitude/latitude to map pixels (x east, y south).</summary>
    public (float X, float Y) Project(double lon, double lat)
    {
        var p = _projection ?? throw new InvalidOperationException("Map data has no projection.");
        return ((float)((lon - p.Lon[0]) * p.LonScale * p.PixelsPerDegree),
                (float)((p.Lat[1] - lat) * p.PixelsPerDegree));
    }

    /// <summary>Converts map pixels back to longitude/latitude.</summary>
    public (double Lon, double Lat) Unproject(float x, float y)
    {
        var p = _projection ?? throw new InvalidOperationException("Map data has no projection.");
        return (p.Lon[0] + x / (p.LonScale * p.PixelsPerDegree), p.Lat[1] - y / p.PixelsPerDegree);
    }

    public Region this[int index] => Regions[index];

    public Region Get(string id) =>
        _byId.TryGetValue(id, out var r) ? r : throw new KeyNotFoundException($"Unknown region '{id}'.");

    public bool TryGet(string id, out Region region) => _byId.TryGetValue(id, out region!);

    /// <summary>Loads the default map embedded from /data/map/regions.json.</summary>
    public static WorldMap LoadDefault() => FromJson(DataFiles.ReadText("map/regions.json"));

    /// <summary>Parses and validates a map. Throws <see cref="InvalidDataException"/> on bad data.</summary>
    public static WorldMap FromJson(string json)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        };
        var file = JsonSerializer.Deserialize<MapFile>(json, options)
                   ?? throw new InvalidDataException("Map file is empty.");
        if (file.Regions is not { Count: > 0 })
            throw new InvalidDataException("Map has no regions.");

        var regions = new List<Region>(file.Regions.Count);
        var indexById = new Dictionary<string, int>();
        foreach (var dto in file.Regions)
        {
            if (string.IsNullOrWhiteSpace(dto.Id)) throw new InvalidDataException("Region without id.");
            if (!indexById.TryAdd(dto.Id, regions.Count))
                throw new InvalidDataException($"Duplicate region id '{dto.Id}'.");
            if (dto.Pos is not { Length: 2 })
                throw new InvalidDataException($"Region '{dto.Id}' needs pos [x, y].");
            regions.Add(new Region
            {
                Index = regions.Count,
                Id = dto.Id,
                Name = dto.Name ?? dto.Id,
                Terrain = dto.Terrain,
                Water = dto.Water,
                Fertility = Check01(dto.Fertility, dto.Id, "fertility"),
                Moisture = Check01(dto.Moisture, dto.Id, "moisture"),
                MoistureVariance = Check01(dto.MoistureVariance, dto.Id, "moistureVariance"),
                X = dto.Pos[0],
                Y = dto.Pos[1],
                Lon = dto.LonLat is { Length: 2 } ? dto.LonLat[0] : 0,
                Lat = dto.LonLat is { Length: 2 } ? dto.LonLat[1] : 0,
                AreaKm2 = dto.AreaKm2,
                FarmCapacity = dto.FarmCapacity,
                HerdCapacity = dto.HerdCapacity,
            });
        }

        // Resolve neighbours and require the graph to be symmetric.
        for (int i = 0; i < regions.Count; i++)
        {
            var names = file.Regions[i].Neighbours ?? new List<string>();
            var idx = new int[names.Count];
            for (int k = 0; k < names.Count; k++)
            {
                if (!indexById.TryGetValue(names[k], out idx[k]))
                    throw new InvalidDataException($"Region '{regions[i].Id}' lists unknown neighbour '{names[k]}'.");
                if (idx[k] == i)
                    throw new InvalidDataException($"Region '{regions[i].Id}' lists itself as a neighbour.");
            }
            regions[i].Neighbours = idx;
        }
        foreach (var r in regions)
            foreach (int n in r.Neighbours)
                if (!regions[n].Neighbours.Contains(r.Index))
                    throw new InvalidDataException($"Neighbour link '{r.Id}' -> '{regions[n].Id}' is not mirrored.");

        if (file.Projection is { } pr && (pr.Lon is not { Length: 2 } || pr.Lat is not { Length: 2 } || pr.PixelsPerDegree <= 0))
            throw new InvalidDataException("Map projection is incomplete.");
        return new WorldMap(regions, file.Canvas?.Width ?? 1000, file.Canvas?.Height ?? 720, file.Projection);
    }

    private static double Check01(double v, string id, string field) =>
        v is >= 0 and <= 1 ? v : throw new InvalidDataException($"Region '{id}': {field} must be in 0..1.");

    private sealed class MapFile
    {
        public int Version { get; set; }
        public CanvasDto? Canvas { get; set; }
        public ProjectionDto? Projection { get; set; }
        public List<RegionDto>? Regions { get; set; }
    }

    private sealed class ProjectionDto
    {
        public double[] Lon { get; set; } = Array.Empty<double>();
        public double[] Lat { get; set; } = Array.Empty<double>();
        public double PixelsPerDegree { get; set; }
        public double LonScale { get; set; } = 1;
    }

    private sealed class CanvasDto
    {
        public float Width { get; set; }
        public float Height { get; set; }
    }

    private sealed class RegionDto
    {
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public Terrain Terrain { get; set; }
        public WaterSource Water { get; set; }
        public double Fertility { get; set; }
        public double Moisture { get; set; }
        public double MoistureVariance { get; set; }
        public float[]? Pos { get; set; }
        public double[]? LonLat { get; set; }
        public double AreaKm2 { get; set; }
        public double FarmCapacity { get; set; }
        public double HerdCapacity { get; set; }
        public List<string>? Neighbours { get; set; }
    }
}
