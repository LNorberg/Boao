using System.Collections.Concurrent;
using Boao.Sim.Commands;
using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.Systems;
using Boao.Sim.World;

namespace Boao.Sim;

/// <summary>
/// Owns the world and runs the tick pipeline. Deterministic: the same seed, map and input log
/// always produce the same Ledger.
/// <para>
/// Threading: <see cref="Step"/> and everything that reads <see cref="World"/> must run on one
/// thread (the sim thread). <see cref="Submit"/> may be called from any thread.
/// </para>
/// </summary>
public sealed class Simulation
{
    private readonly (ISimSystem System, Rng Rng)[] _pipeline;
    private readonly Rng _commandRng;
    private readonly ConcurrentQueue<PlayerCommand> _submitted = new();
    private readonly SortedDictionary<long, List<PlayerCommand>> _scheduled = new();
    private readonly bool _populate;

    public Simulation(ulong seed, WorldData? data = null, IEnumerable<ISimSystem>? systems = null, bool populate = true)
    {
        Seed = seed;
        World = new WorldState(data ?? WorldData.LoadDefault());
        Ledger = new Ledger();
        Events = new EventBus(Ledger);
        _populate = populate;
        _commandRng = Rng.ForStream(seed, "commands");

        var list = (systems ?? DefaultSystems()).ToList();
        var dupe = list.GroupBy(s => s.Name).FirstOrDefault(g => g.Count() > 1);
        if (dupe != null) throw new ArgumentException($"Duplicate system name '{dupe.Key}'.");

        // Stable sort by phase keeps registration order within a phase.
        _pipeline = list.Select((s, i) => (s, i))
                        .OrderBy(x => (int)x.s.Phase).ThenBy(x => x.i)
                        .Select(x => (x.s, Rng.ForStream(seed, "system:" + x.s.Name)))
                        .ToArray();
    }

    public static IEnumerable<ISimSystem> DefaultSystems() => new ISimSystem[]
    {
        new ClimateSystem(),
        new EconomySystem(),
        new PeopleSystem(),
        new InterpretationSystem(),
        new ProphetSystem(),
        new BeliefSystem(),
        new ChronicleSystem(),
        new ArchetypeSystem(),
    };

    public ulong Seed { get; }
    public WorldState World { get; }
    public Ledger Ledger { get; }
    public EventBus Events { get; }
    public InputLog InputLog { get; } = new();

    public long Tick => World.Tick;
    public SimDate Date => new(World.Tick);
    public IEnumerable<ISimSystem> Systems => _pipeline.Select(p => p.System);

    /// <summary>Queues a command for the next tick. Thread-safe.</summary>
    public void Submit(PlayerCommand command) => _submitted.Enqueue(command);

    /// <summary>
    /// Schedules a command for a specific future tick. Used for replays and scripted runs;
    /// call on the sim thread.
    /// </summary>
    public void Schedule(long tick, PlayerCommand command)
    {
        if (tick < Tick) throw new ArgumentException("Cannot schedule a command in the past.");
        if (!_scheduled.TryGetValue(tick, out var list)) _scheduled[tick] = list = new();
        list.Add(command);
    }

    /// <summary>Schedules every command from a recorded input log, for exact replay.</summary>
    public void ScheduleReplay(InputLog log)
    {
        foreach (var (tick, cmd) in log.Entries) Schedule(tick, cmd);
    }

    /// <summary>Simulates one tick (one season).</summary>
    public void Step()
    {
        long tick = World.Tick;
        Events.BeginTick(tick);

        if (tick == 0)
        {
            Events.Publish(new WorldCreated(Seed, World.Map.Regions.Count));
            if (_populate) WorldSetup.Populate(World, Events, Rng.ForStream(Seed, "worldgen"));
        }

        // 1. Divine actions: replayed first, then newly submitted, in a fixed order.
        var cmdCtx = new TickContext(World, Events, _commandRng);
        if (_scheduled.Remove(tick, out var replay))
            foreach (var cmd in replay) ApplyCommand(cmdCtx, tick, cmd);
        while (_submitted.TryDequeue(out var cmd)) ApplyCommand(cmdCtx, tick, cmd);

        // 2. Systems, in phase order.
        foreach (var (system, rng) in _pipeline)
            system.Update(new TickContext(World, Events, rng));

        World.Tick = tick + 1;
    }

    public void StepUntil(long tickExclusive)
    {
        while (World.Tick < tickExclusive) Step();
    }

    public void RunYears(int years) => StepUntil(World.Tick + SimDate.TicksForYears(years));

    /// <summary>Immutable copy of the state the UI needs. Call on the sim thread.</summary>
    public WorldSnapshot CreateSnapshot() => new(
        Tick: World.Tick,
        Moisture: (double[])World.Climate.Moisture.Clone(),
        InDrought: (bool[])World.Climate.InDrought.Clone(),
        LedgerCount: Ledger.Count,
        Settlements: World.Settlements.Select(s => new SettlementView(
            s.Id, s.Name, s.Region, s.X, s.Y, s.Type, s.Livelihood, (int)s.Population,
            s.Food, s.Hunger, !s.IsActive, s.InFamine, s.Ruler,
            World.PersonOrNull(s.Ruler) is { } r && s.IsActive ? $"{World.RulerTitle(s, r)} {r.Name}" : "",
            World.Religion.FaithOf.TryGetValue(s.Id, out int f) ? f : -1,
            World.Religion.Prophets.Any(p => p.Active && World.Persons[p.Person].Settlement == s.Id))).ToArray(),
        Presence: (double[])World.Religion.Presence.Clone(),
        Faiths: World.Religion.Faiths.Select(f => new FaithView(f.Id, f.Name, f.Extinct)).ToArray(),
        Echoes: CountEchoes(),
        LivingNamed: World.Active.Count,
        TotalPopulation: World.ActiveSettlements.Sum(s => (long)s.Population));

    private int _echoScan, _echoes;

    private int CountEchoes()
    {
        for (; _echoScan < Ledger.Count; _echoScan++)
            if (Ledger.Entries[_echoScan] is EchoDetected) _echoes++;
        return _echoes;
    }

    private void ApplyCommand(TickContext ctx, long tick, PlayerCommand cmd)
    {
        if (cmd.Apply(ctx)) InputLog.Add(tick, cmd);
    }
}

/// <summary>A read-only view of the world at the end of a tick, safe to hand to another thread.</summary>
public sealed record WorldSnapshot(long Tick, double[] Moisture, bool[] InDrought, int LedgerCount,
                                   SettlementView[] Settlements, int LivingNamed, long TotalPopulation,
                                   double[] Presence, FaithView[] Faiths, int Echoes)
{
    public SimDate Date => new(Tick);
}

public sealed record WorldCreated(ulong Seed, int RegionCount) : SimEvent
{
    public override Cause Cause => Cause.System;
    public override string Kind => "world.created";
    public override string Describe() => $"The world begins (seed {Seed}, {RegionCount} regions).";
}

public sealed record SettlementView(int Id, string Name, int Region, double X, double Y, SettlementType Type,
                                    Livelihood Livelihood, int Population, double Food, double Hunger,
                                    bool Abandoned, bool InFamine, int Ruler, string RulerName,
                                    int Faith, bool HasProphet);

public sealed record FaithView(int Id, string Name, bool Extinct);
