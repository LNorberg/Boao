using Boao.Sim.Core;

namespace Boao.Sim.Events;

/// <summary>
/// The true cause of an event. Recorded in the Ledger; never visible to people in the world,
/// who must interpret events for themselves.
/// </summary>
public enum Cause
{
    /// <summary>Climate, disease, chance.</summary>
    Nature,
    /// <summary>The player, directly or by tipping a natural process.</summary>
    Divine,
    /// <summary>Decisions of people in the world.</summary>
    Human,
    /// <summary>Bookkeeping: run start, era labels and so on.</summary>
    System,
}

/// <summary>How much an event matters to the story. The UI hides Minor events by default.</summary>
public enum Significance
{
    /// <summary>Routine family life of minor persons: births, marriages, deaths.</summary>
    Minor,
    /// <summary>Normal history: weather, famines, migrations, notable marriages.</summary>
    Normal,
    /// <summary>Turning points: successions, foundings, abandonments, households leaving.</summary>
    Major,
}

/// <summary>
/// Base for everything that happens in the world. Events are immutable facts.
/// The event bus stamps <see cref="Tick"/> when the event is published; publish each instance once.
/// </summary>
public abstract record SimEvent
{
    public long Tick { get; internal set; }

    public abstract Cause Cause { get; }

    /// <summary>Short stable identifier for filtering and stats, e.g. "drought.began".</summary>
    public abstract string Kind { get; }

    /// <summary>Plain factual description for the Ledger (not the in-world Chronicle voice).</summary>
    public abstract string Describe();

    public virtual Significance Significance => Significance.Normal;

    public SimDate Date => new(Tick);
}
