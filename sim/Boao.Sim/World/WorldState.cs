namespace Boao.Sim.World;

/// <summary>
/// All mutable simulation state. Systems read and write it during a tick; the renderer never
/// touches it directly. It reads <see cref="Boao.Sim.WorldSnapshot"/> copies instead.
/// Per-region data is stored as arrays indexed by <see cref="Region.Index"/> (data-oriented,
/// cheap to copy into snapshots and saves).
/// </summary>
public sealed class WorldState
{
    public WorldState(WorldMap map)
    {
        Map = map;
        Climate = new ClimateState(map.Regions.Count);
        for (int i = 0; i < map.Regions.Count; i++)
            Climate.Moisture[i] = map.Regions[i].Moisture;
    }

    public WorldMap Map { get; }

    /// <summary>The tick currently being simulated (or next to be simulated, between steps).</summary>
    public long Tick { get; internal set; }

    public ClimateState Climate { get; }
}

public sealed class ClimateState
{
    public ClimateState(int regionCount)
    {
        Anomaly = new double[regionCount];
        Moisture = new double[regionCount];
        DryRun = new int[regionCount];
        DryRunHadDivine = new bool[regionCount];
        InDrought = new bool[regionCount];
        DroughtStartTick = new long[regionCount];
        LastFloodTick = Enumerable.Repeat(long.MinValue / 2, regionCount).ToArray();
        Forcing = new int[regionCount];
        ForcingTicksLeft = new int[regionCount];
    }

    /// <summary>Persistent deviation from the region's mean moisture (AR(1) process).</summary>
    public double[] Anomaly { get; }

    /// <summary>Current effective moisture, 0..1.</summary>
    public double[] Moisture { get; }

    /// <summary>Consecutive seasons below the dry threshold.</summary>
    public int[] DryRun { get; }

    /// <summary>Whether divine forcing contributed to the current dry run.</summary>
    public bool[] DryRunHadDivine { get; }

    public bool[] InDrought { get; }
    public long[] DroughtStartTick { get; }
    public long[] LastFloodTick { get; }

    /// <summary>Player weather forcing: +1 send rain, -1 withhold rain, 0 none.</summary>
    public int[] Forcing { get; }
    public int[] ForcingTicksLeft { get; }
}
