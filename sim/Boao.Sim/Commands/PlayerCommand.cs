using Boao.Sim.Events;
using Boao.Sim.Systems;
using Boao.Sim.World;

namespace Boao.Sim.Commands;

/// <summary>
/// An action by the player (a divine power). Commands are queued from any thread, applied at
/// the start of the next tick and recorded in the <see cref="InputLog"/>, so that a run can be
/// replayed exactly from its seed and input log.
/// <para>Commands must be immutable and must only use the RNG they are given.</para>
/// </summary>
public abstract record PlayerCommand
{
    /// <summary>Applies the command. Returns false if it could not be applied (e.g. bad target).</summary>
    public abstract bool Apply(TickContext ctx);
}

/// <summary>Commands applied so far, with the tick each was applied on.</summary>
public sealed class InputLog
{
    private readonly List<(long Tick, PlayerCommand Command)> _entries = new();

    public IReadOnlyList<(long Tick, PlayerCommand Command)> Entries => _entries;

    internal void Add(long tick, PlayerCommand command) => _entries.Add((tick, command));
}

public enum WeatherIntent { SendRain, WithholdRain }

/// <summary>The Weather power: push a region wetter or drier for a number of seasons.</summary>
public sealed record WeatherCommand(string RegionId, WeatherIntent Intent, int Seasons) : PlayerCommand
{
    public override bool Apply(TickContext ctx)
    {
        if (Seasons <= 0 || !ctx.World.Map.TryGet(RegionId, out var region)) return false;
        if (!Powers.Spend(ctx, region.Index, Powers.WeatherCost * Math.Max(1, Seasons / 8.0))) return false;
        var c = ctx.World.Climate;
        c.Forcing[region.Index] = Intent == WeatherIntent.SendRain ? 1 : -1;
        c.ForcingTicksLeft[region.Index] = Seasons;
        ctx.Events.Publish(new DivineWeather(region.Index, region.Name, Intent, Seasons));
        return true;
    }
}

public sealed record DivineWeather(int Region, string RegionName, WeatherIntent Intent, int Seasons) : SimEvent
{
    public override Cause Cause => Cause.Divine;
    public override string Kind => "divine.weather";
    public override string Describe() => Intent == WeatherIntent.SendRain
        ? $"You send rain on {RegionName} for {Seasons} seasons."
        : $"You withhold rain from {RegionName} for {Seasons} seasons.";
}
