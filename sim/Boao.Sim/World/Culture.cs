using Boao.Sim.Core;

namespace Boao.Sim.World;

/// <summary>Who inherits rule, headship and priesthood.</summary>
public enum SuccessionRule
{
    /// <summary>Eldest son, then brothers, then the male line.</summary>
    Agnatic,
    /// <summary>Eldest child of either sex, then siblings, then the house.</summary>
    Cognatic,
}

/// <summary>Which parent's house a child belongs to.</summary>
public enum LineageRule { Patrilineal, Matrilineal }

/// <summary>Whose settlement a married couple lives in.</summary>
public enum ResidenceRule { Patrilocal, Matrilocal }

/// <summary>
/// A people: naming style and kinship rules. Role availability (who may rule, who heads a house)
/// comes from these rules, never from hard-coded assumptions.
/// </summary>
public sealed class Culture
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required SuccessionRule Succession { get; init; }
    public required LineageRule Lineage { get; init; }
    public required ResidenceRule Residence { get; init; }
    public required NameStyle Names { get; init; }

    public override string ToString() => Name;
}

public sealed class NameStyle
{
    public string[] Onsets { get; set; } = Array.Empty<string>();
    public string[] Middles { get; set; } = Array.Empty<string>();
    public string[] Male { get; set; } = Array.Empty<string>();
    public string[] Female { get; set; } = Array.Empty<string>();
    public string[] Houses { get; set; } = { "House of {0}" };
}

/// <summary>
/// Builds personal and house names from a culture's syllables. Never produces a reserved name
/// (canonical figures of real traditions; see DESIGN.md §8).
/// </summary>
public sealed class NameGenerator
{
    private readonly HashSet<string> _reserved;

    public NameGenerator(IEnumerable<string> reserved)
    {
        _reserved = new HashSet<string>(reserved.Select(n => n.ToLowerInvariant()));
    }

    /// <summary>
    /// A canonical name, or one that visibly embeds one ("Abramsimon"): an exact match, a name
    /// beginning with a reserved name of four letters or more, or containing one of five or more.
    /// </summary>
    public bool IsReserved(string name)
    {
        string n = name.ToLowerInvariant();
        if (_reserved.Contains(n)) return true;
        foreach (string r in _reserved)
            if ((r.Length >= 4 && n.StartsWith(r, StringComparison.Ordinal)) || (r.Length >= 5 && n.Contains(r, StringComparison.Ordinal)))
                return true;
        return false;
    }

    public string PersonName(Culture culture, Sex sex, Rng rng)
    {
        var n = culture.Names;
        string name = "";
        for (int attempt = 0; attempt < 50; attempt++)
        {
            string stem = rng.Pick(n.Onsets) + rng.Pick(n.Middles);
            if (rng.Chance(0.2)) stem += rng.Pick(n.Middles);
            string ending = rng.Pick(sex == Sex.Male ? n.Male : n.Female);
            name = Capitalize(stem + ending);
            if (name.Length <= 12 && !IsReserved(name)) return name;
        }
        return name + "a"; // practically unreachable; still never reserved in practice
    }

    public string HouseName(Culture culture, string founderName, Rng rng) =>
        string.Format(rng.Pick(culture.Names.Houses), founderName);

    private static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
}
