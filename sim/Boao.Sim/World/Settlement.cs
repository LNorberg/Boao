namespace Boao.Sim.World;

public enum SettlementType { Camp, Village, Town, City }

public enum Livelihood { Farming, Herding }

/// <summary>
/// A settlement and its hinterland. Population is aggregate; notable people are simulated
/// individually as <see cref="Person"/>s.
/// </summary>
public sealed class Settlement
{
    public required int Id { get; init; }
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required int Region { get; init; }
    public required int Culture { get; init; }
    public required double Lon { get; init; }
    public required double Lat { get; init; }

    /// <summary>Position in map pixels.</summary>
    public required float X { get; init; }
    public required float Y { get; init; }

    public required Livelihood Livelihood { get; init; }
    public SettlementType Type { get; internal set; }

    public long FoundedTick { get; init; }

    /// <summary>Settlement whose people founded this one, or -1.</summary>
    public int FoundedFrom { get; init; } = -1;

    public bool Abandoned { get; internal set; }

    /// <summary>People in the settlement and its hinterland.</summary>
    public double Population { get; internal set; }

    /// <summary>Stored food, in person-seasons.</summary>
    public double Food { get; internal set; }

    /// <summary>Unmet share of food needs last season, 0..1.</summary>
    public double Shortage { get; internal set; }

    /// <summary>Smoothed recent shortage, 0..1. Drives famine and migration.</summary>
    public double Hunger { get; internal set; }

    /// <summary>The ruling person, or -1.</summary>
    public int Ruler { get; internal set; } = -1;

    /// <summary>Tick the current ruler came to power (for regnal years).</summary>
    public long RulerSince { get; internal set; }

    /// <summary>What most people here believe.</summary>
    public BeliefProfile Belief { get; internal set; } = null!;

    /// <summary>How intensely they worship, 0..1. Feeds Presence.</summary>
    public double Fervour { get => _fervour; internal set => _fervour = Math.Clamp(value, 0, 1); }
    private double _fervour = 0.4;

    /// <summary>Holiness of the place, from theophanies, signs, prophets and their graves.</summary>
    public double Sanctity { get => _sanctity; internal set => _sanctity = Math.Clamp(value, 0, 5); }
    private double _sanctity;

    // The god whose priests last promised to turn away a disaster, and when (for disillusion).
    internal int PromisedBy = -1;
    internal long PromisedTick;

    // Famine episode bookkeeping.
    public bool InFamine { get; internal set; }
    internal long FamineStartTick;
    internal double FamineDeaths;
    internal double FamineEmigrants;
    internal int FamineMigrationTarget = -1;
    internal bool FamineHouseholdLeft;

    public bool IsActive => !Abandoned;

    public override string ToString() => Name;
}
