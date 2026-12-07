using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Pipeline phases, in tick order (see DESIGN.md §10.3). Player commands are applied
/// before any phase runs. Systems in the same phase run in registration order.
/// </summary>
public enum Phase
{
    Environment = 100,
    Economy = 200,
    People = 300,
    Politics = 400,
    Interpretation = 500,
    Belief = 600,
    Chronicle = 700,
}

/// <summary>A simulation subsystem, updated once per tick.</summary>
public interface ISimSystem
{
    /// <summary>Stable name. It also names the system's RNG stream, so renaming changes histories.</summary>
    string Name { get; }

    Phase Phase { get; }

    void Update(TickContext ctx);
}

/// <summary>What a system or command sees during a tick.</summary>
public readonly record struct TickContext(WorldState World, EventBus Events, Rng Rng)
{
    public long Tick => World.Tick;
    public SimDate Date => new(World.Tick);
}
