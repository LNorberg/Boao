using System.Text;
using Boao.Sim.Core;

namespace Boao.Sim.World;

/// <summary>A line of the in-world record: what the people of a place remember, in their words.</summary>
public sealed record ChronicleEntry(long Tick, int Settlement, string Text, bool Echo = false)
{
    public SimDate Date => new(Tick);
}

/// <summary>An echo as kept for reading: which story, how strongly, where, and the passage.</summary>
public sealed record EchoRecord(long Tick, string Archetype, string Title, double Strength, string Summary, string Passage,
                                int Settlement, int Person, int Prophet);

/// <summary>
/// The Chronicle (DESIGN.md §7): what people record, with their interpretations and none of
/// the true causes. Each settlement keeps its own annals; echoes are also listed apart.
/// </summary>
public sealed class Chronicle
{
    private readonly Dictionary<int, List<ChronicleEntry>> _bySettlement = new();

    public List<ChronicleEntry> All { get; } = new();

    /// <summary>Echoes recognised so far, in order.</summary>
    public List<EchoRecord> Echoes { get; } = new();

    public IReadOnlyList<ChronicleEntry> Of(int settlement) =>
        _bySettlement.TryGetValue(settlement, out var list) ? list : Array.Empty<ChronicleEntry>();

    internal void Add(ChronicleEntry e)
    {
        All.Add(e);
        if (!_bySettlement.TryGetValue(e.Settlement, out var list)) _bySettlement[e.Settlement] = list = new();
        list.Add(e);
    }
}

/// <summary>
/// A tiny Tracery-style grammar: <c>#symbol#</c> expands to a random alternative of that rule,
/// recursively. Variables are rules with one alternative.
/// </summary>
public sealed class Grammar
{
    private readonly Dictionary<string, string[]> _rules;

    public Grammar(Dictionary<string, string[]> rules) => _rules = rules;

    public Grammar With(params (string Key, string Value)[] vars)
    {
        var copy = new Dictionary<string, string[]>(_rules);
        foreach (var (k, v) in vars) copy[k] = new[] { v };
        return new Grammar(copy);
    }

    public string Expand(string text, Rng rng, int depth = 0)
    {
        if (depth > 8 || !text.Contains('#')) return text;
        var sb = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            int a = text.IndexOf('#', i);
            if (a < 0) { sb.Append(text, i, text.Length - i); break; }
            int b = text.IndexOf('#', a + 1);
            if (b < 0) { sb.Append(text, i, text.Length - i); break; }
            sb.Append(text, i, a - i);
            string key = text[(a + 1)..b];
            sb.Append(_rules.TryGetValue(key, out var alts) && alts.Length > 0
                ? Expand(alts.Length == 1 ? alts[0] : alts[rng.NextInt(alts.Length)], rng, depth + 1)
                : key);
            i = b + 1;
        }
        return sb.ToString();
    }
}

/// <summary>Archaic dating and phrasing shared by everything that writes the Chronicle.</summary>
public static class Annals
{
    private static readonly string[] Ordinals =
    {
        "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth",
        "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth",
        "nineteenth", "twentieth",
    };

    private static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
    private static readonly string[] TensOrdinal = { "", "", "twentieth", "thirtieth", "fortieth", "fiftieth", "sixtieth", "seventieth", "eightieth", "ninetieth" };

    public static string Ordinal(int n)
    {
        if (n >= 1 && n <= Ordinals.Length) return Ordinals[n - 1];
        if (n > 20 && n < 100) return n % 10 == 0 ? TensOrdinal[n / 10] : $"{Tens[n / 10]}-{Ordinals[n % 10 - 1]}";
        return $"{n}th";
    }

    /// <summary>"In the third year of Hinatim, lord of Kesalon" (or of the elders, where there is no ruler).</summary>
    public static string Date(WorldState w, Settlement s, long tick)
    {
        var ruler = w.PersonOrNull(s.Ruler);
        if (ruler == null) return "In those days";
        int year = (int)((tick - s.RulerSince) / SimDate.TicksPerYear) + 1;
        string title = w.RulerTitle(s, ruler).ToLowerInvariant();
        return $"In the {Ordinal(Math.Max(1, year))} year of {ruler.Name}, {title} of {s.Name}";
    }

    public static readonly Dictionary<string, string[]> Rules = new()
    {
        ["and"] = new[] { "And", "Then", "And in those days" },
        ["people"] = new[] { "the people", "all the people", "the people of the land" },
        ["said"] = new[] { "said", "cried out", "declared" },
        ["angry"] = new[] { "his anger was kindled", "he was wroth", "he turned his face away" },
        ["offer"] = new[] { "brought fat offerings to the altar", "filled the house of the god with gifts", "offered the firstlings of the flock" },
        ["sign"] = new[] { "a light that was not of the sun", "a pillar of smoke by day", "a bird that spoke", "a fire upon the high place that did not consume", "the moon turned to blood" },
    };
}
