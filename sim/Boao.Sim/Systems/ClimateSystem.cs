using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Regional climate as a persistent random walk (AR(1)) around each region's mean moisture,
/// plus the player's weather forcing. Emits droughts and river floods.
/// <para>M0 placeholder: no seasonality, upstream rivers or long-term climate drift yet.</para>
/// </summary>
public sealed class ClimateSystem : ISimSystem
{
    /// <summary>How much of last season's anomaly carries into this one.</summary>
    public const double Persistence = 0.85;

    /// <summary>Divine forcing per season, in units of the region's stationary deviation.</summary>
    public const double ForcingStrength = 0.6;

    /// <summary>
    /// While forced, the anomaly is held at least this far from the mean (in stationary deviations),
    /// so a power the player spends always takes effect, whatever the weather was doing.
    /// </summary>
    public const double ForcedDepth = 1.6;

    /// <summary>Dry threshold, in stationary deviations below the mean.</summary>
    public const double DryThreshold = -1.4;

    /// <summary>A drought ends when the anomaly recovers above this.</summary>
    public const double RecoveryThreshold = -0.4;

    public const double FloodThreshold = 2.2;
    public const int SeasonsToDrought = 6;
    public const int MinSeasonsBetweenFloods = 20;

    public string Name => "climate";
    public Phase Phase => Phase.Environment;

    public void Update(TickContext ctx)
    {
        var map = ctx.World.Map;
        var c = ctx.World.Climate;

        for (int i = 0; i < map.Regions.Count; i++)
        {
            var region = map.Regions[i];
            double sigma = region.MoistureVariance;
            double stationary = sigma / Math.Sqrt(1 - Persistence * Persistence);
            int forcing = c.ForcingTicksLeft[i] > 0 ? c.Forcing[i] : 0;

            double a = Persistence * c.Anomaly[i] + sigma * ctx.Rng.NextGaussian()
                       + forcing * ForcingStrength * stationary;
            if (forcing < 0) a = Math.Min(a, -ForcedDepth * stationary);
            else if (forcing > 0) a = Math.Max(a, ForcedDepth * stationary);
            c.Anomaly[i] = a;
            c.Moisture[i] = Math.Clamp(region.Moisture + a, 0, 1);

            double z = stationary > 0 ? a / stationary : 0;

            // Drought onset: a sustained dry run.
            if (z < DryThreshold)
            {
                c.DryRun[i]++;
                if (forcing < 0) c.DryRunHadDivine[i] = true;
            }
            else
            {
                c.DryRun[i] = 0;
                c.DryRunHadDivine[i] = false;
            }

            if (!c.InDrought[i] && c.DryRun[i] >= SeasonsToDrought)
            {
                c.InDrought[i] = true;
                c.DroughtStartTick[i] = ctx.Tick;
                ctx.Events.Publish(new DroughtBegan(region.Index, region.Name,
                    c.DryRunHadDivine[i] ? Cause.Divine : Cause.Nature));
            }
            else if (c.InDrought[i] && z > RecoveryThreshold)
            {
                c.InDrought[i] = false;
                ctx.Events.Publish(new DroughtEnded(region.Index, region.Name,
                    (int)(ctx.Tick - c.DroughtStartTick[i]),
                    forcing > 0 ? Cause.Divine : Cause.Nature));
            }

            // River floods: high water on a river, not too often.
            if (region.Water == WaterSource.River && z > FloodThreshold
                && ctx.Tick - c.LastFloodTick[i] >= MinSeasonsBetweenFloods)
            {
                c.LastFloodTick[i] = ctx.Tick;
                ctx.Events.Publish(new RiverFlood(region.Index, region.Name,
                    forcing > 0 ? Cause.Divine : Cause.Nature));
            }

            if (c.ForcingTicksLeft[i] > 0 && --c.ForcingTicksLeft[i] == 0)
                c.Forcing[i] = 0;
        }
    }
}

public sealed record DroughtBegan(int Region, string RegionName, Cause TrueCause) : SimEvent
{
    public override Cause Cause => TrueCause;
    public override string Kind => "drought.began";
    public override string Describe() => $"Drought begins in {RegionName}.";
}

public sealed record DroughtEnded(int Region, string RegionName, int Seasons, Cause TrueCause) : SimEvent
{
    public override Cause Cause => TrueCause;
    public override string Kind => "drought.ended";
    public override string Describe() => $"The drought in {RegionName} breaks after {Seasons} seasons.";
}

public sealed record RiverFlood(int Region, string RegionName, Cause TrueCause) : SimEvent
{
    public override Cause Cause => TrueCause;
    public override string Kind => "river.flood";
    public override string Describe() => $"The river floods its banks in {RegionName}.";
}
