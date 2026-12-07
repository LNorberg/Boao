namespace Boao.Sim.World;

public enum Sex { Male, Female }

public enum PersonStatus
{
    Alive,
    Dead,
    /// <summary>
    /// No longer individually simulated: a junior line that has merged back into the common
    /// population. Kept for genealogy.
    /// </summary>
    Faded,
}

public enum DeathCause { Natural, Infancy, Childbirth, Famine, Executed }

public enum Trait { Piety, Ambition, Charisma, Scepticism, Mysticism, Zeal, Compassion, Cunning, Courage, Literacy }

/// <summary>A named person. Persons are never removed, so genealogies stay complete.</summary>
public sealed class Person
{
    public const int TraitCount = 10;

    public required int Id { get; init; }
    public required string Name { get; init; }
    public required Sex Sex { get; init; }
    public required long BirthTick { get; init; }
    public required int Culture { get; init; }

    public PersonStatus Status { get; internal set; } = PersonStatus.Alive;
    public long EndTick { get; internal set; } = -1;
    public DeathCause? DeathCause { get; internal set; }

    public int Father { get; init; } = -1;
    public int Mother { get; init; } = -1;
    public int Spouse { get; internal set; } = -1;
    public List<int> FormerSpouses { get; } = new();
    public List<int> Children { get; } = new();

    /// <summary>House (lineage) this person belongs to, or -1 for commoners.</summary>
    public int House { get; internal set; } = -1;

    /// <summary>Settlement this person lives in.</summary>
    public int Settlement { get; internal set; }

    /// <summary>Prophet record if this person claims revelation, else -1.</summary>
    public int Prophet { get; internal set; } = -1;

    /// <summary>Movement this person follows as a disciple, else -1.</summary>
    public int Follows { get; internal set; } = -1;

    /// <summary>Dreams the player has sent this person: count and the last theme.</summary>
    public int Dreams { get; internal set; }
    public long LastDreamTick { get; internal set; } = long.MinValue / 2;
    public Theme? DreamTheme { get; internal set; }

    /// <summary>Times this person has fled from a calling.</summary>
    public int CallingsRefused { get; internal set; }

    public float[] Traits { get; init; } = new float[TraitCount];

    public bool IsAlive => Status == PersonStatus.Alive;

    public float this[Trait t] => Traits[(int)t];

    public double AgeYears(long tick) => ((Status == PersonStatus.Dead ? EndTick : tick) - BirthTick) / 4.0;

    public override string ToString() => Name;
}

/// <summary>A lineage with a name, a seat and a head.</summary>
public sealed class House
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required int Founder { get; init; }
    public required int Culture { get; init; }
    public required long FoundedTick { get; init; }

    /// <summary>Settlement the house belongs to.</summary>
    public int Seat { get; internal set; }

    public int Head { get; internal set; } = -1;

    /// <summary>Whether the house holds the settlement's priesthood.</summary>
    public bool Priestly { get; internal set; }

    public bool Extinct { get; internal set; }

    public override string ToString() => Name;
}
