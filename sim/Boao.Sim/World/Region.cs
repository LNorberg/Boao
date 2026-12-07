namespace Boao.Sim.World;

public enum Terrain { Floodplain, Plain, Hills, Mountains, Valley, Plateau, Steppe, Desert, Coast, Marsh }

public enum WaterSource { None, River, Rain, Spring, Oasis }

/// <summary>
/// A static map region: geography and climate parameters, loaded from data.
/// Changing state for a region (moisture, population, Presence) lives in arrays on
/// <see cref="WorldState"/>, indexed by <see cref="Index"/>.
/// </summary>
public sealed class Region
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Terrain Terrain { get; init; }
    public required WaterSource Water { get; init; }

    /// <summary>Soil fertility, 0..1.</summary>
    public required double Fertility { get; init; }

    /// <summary>Mean effective water, 0..1, from rain, river or springs.</summary>
    public required double Moisture { get; init; }

    /// <summary>Per-season climate noise (standard deviation).</summary>
    public required double MoistureVariance { get; init; }

    /// <summary>Label position in map pixels (x east, y south): the region's most interior point.</summary>
    public required float X { get; init; }
    public required float Y { get; init; }

    /// <summary>Longitude and latitude of the label position, in degrees.</summary>
    public double Lon { get; init; }
    public double Lat { get; init; }

    /// <summary>Land area in square kilometres (0 if the map data does not say).</summary>
    public double AreaKm2 { get; init; }

    /// <summary>People the region can feed by farming in a normal year.</summary>
    public double FarmCapacity { get; init; }

    /// <summary>People the region can feed by herding in a normal year.</summary>
    public double HerdCapacity { get; init; }

    public int[] Neighbours { get; internal set; } = Array.Empty<int>();

    public override string ToString() => Name;
}
