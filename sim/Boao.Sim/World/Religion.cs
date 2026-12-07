namespace Boao.Sim.World;

/// <summary>What a god is believed to govern. Events are credited to gods by domain.</summary>
[Flags]
public enum Domain
{
    None = 0,
    Sky = 1 << 0,
    Storm = 1 << 1,
    Sun = 1 << 2,
    Moon = 1 << 3,
    River = 1 << 4,
    Sea = 1 << 5,
    Fertility = 1 << 6,
    Herds = 1 << 7,
    War = 1 << 8,
    Death = 1 << 9,
    Wisdom = 1 << 10,
    Justice = 1 << 11,
    Home = 1 << 12,
}

/// <summary>
/// The fixed revelation themes (DESIGN.md §5.4). They double as the axes of doctrine: a
/// belief profile says how strongly a people holds each one.
/// </summary>
public enum Theme
{
    Exclusivity,
    Justice,
    Purity,
    Departure,
    Promise,
    Judgement,
    Repentance,
    Kingship,
    Sanctuary,
    Universality,
    Hope,
    Law,
}

public static class Themes
{
    public const int Count = 12;

    public static readonly Theme[] All = Enum.GetValues<Theme>();

    /// <summary>Short gloss, as in the design's table.</summary>
    public static string Gist(Theme t) => t switch
    {
        Theme.Exclusivity => "turn from other gods",
        Theme.Justice => "care for the poor, the widow, the stranger",
        Theme.Purity => "be set apart; keep clean what is holy",
        Theme.Departure => "leave this place",
        Theme.Promise => "this land is yours",
        Theme.Judgement => "doom is coming on the wicked",
        Theme.Repentance => "return and be spared",
        Theme.Kingship => "the ruler is anointed, or rejected",
        Theme.Sanctuary => "build me a house",
        Theme.Universality => "I am the god of all peoples",
        Theme.Hope => "deliverance will come",
        Theme.Law => "live by these commandments",
        _ => t.ToString(),
    };
}

/// <summary>A god as people conceive of it. Gods exist only in belief; the player is not one of them.</summary>
public sealed class Deity
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public string Epithet { get; init; } = "";
    public Domain Domains { get; internal set; }
    public double Transcendence { get; internal set; }
    public double Personal { get; internal set; }
    public double Morality { get; internal set; }

    /// <summary>Culture the god first belonged to, or -1 for a god first proclaimed by a prophet.</summary>
    public int Culture { get; init; } = -1;

    /// <summary>The prophet who first proclaimed this god, or -1 for the ancient gods.</summary>
    public int Revealer { get; init; } = -1;

    public long FirstTick { get; init; }

    /// <summary>Weight of events people have credited to this god.</summary>
    public double Attributed { get; internal set; }

    /// <summary>Weight of those events that were truly the player's acts.</summary>
    public double AttributedDivine { get; internal set; }

    /// <summary>
    /// How much of this god's reputation rests on the player's acts: devotion to the god feeds
    /// the player's Presence in proportion (DESIGN.md §2.2). A prior keeps it near zero at first.
    /// </summary>
    public double DivineShare => AttributedDivine / (Attributed + 3);

    public bool Has(Domain d) => (Domains & d) != 0;

    public override string ToString() => Name;
}

/// <summary>What a people (or a movement) believes: devotion spread over gods, and doctrine.</summary>
public sealed class BeliefProfile
{
    public BeliefProfile(int deityCount)
    {
        Devotion = new double[deityCount];
        Doctrine = new double[Themes.Count];
    }

    /// <summary>Share of worship given to each god (index = deity id), summing to 1.</summary>
    public double[] Devotion { get; private set; }

    /// <summary>How strongly each theme is held, 0..1 (index = <see cref="Theme"/>).</summary>
    public double[] Doctrine { get; }

    public double this[Theme t]
    {
        get => Doctrine[(int)t];
        set => Doctrine[(int)t] = Math.Clamp(value, 0, 1);
    }

    /// <summary>Makes room for gods proclaimed since this profile was created.</summary>
    public void EnsureDeities(int count)
    {
        if (Devotion.Length >= count) return;
        var d = Devotion;
        Array.Resize(ref d, count);
        Devotion = d;
    }

    public int ChiefDeity()
    {
        int best = 0;
        for (int i = 1; i < Devotion.Length; i++) if (Devotion[i] > Devotion[best]) best = i;
        return best;
    }

    public void Normalise()
    {
        double sum = 0;
        for (int i = 0; i < Devotion.Length; i++)
        {
            if (Devotion[i] < 0.002) Devotion[i] = 0;
            sum += Devotion[i];
        }
        if (sum <= 0) return;
        for (int i = 0; i < Devotion.Length; i++) Devotion[i] /= sum;
    }

    /// <summary>Moves this profile a fraction of the way toward another.</summary>
    public void BlendToward(BeliefProfile other, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        EnsureDeities(other.Devotion.Length);
        other.EnsureDeities(Devotion.Length);
        for (int i = 0; i < Devotion.Length; i++) Devotion[i] += (other.Devotion[i] - Devotion[i]) * amount;
        for (int i = 0; i < Doctrine.Length; i++) Doctrine[i] += (other.Doctrine[i] - Doctrine[i]) * amount;
        Normalise();
    }

    public void AddDevotion(int deity, double amount)
    {
        EnsureDeities(deity + 1);
        Devotion[deity] = Math.Max(0, Devotion[deity] + amount);
        Normalise();
    }

    public BeliefProfile Clone()
    {
        var c = new BeliefProfile(Devotion.Length);
        Array.Copy(Devotion, c.Devotion, Devotion.Length);
        Array.Copy(Doctrine, c.Doctrine, Doctrine.Length);
        return c;
    }

    /// <summary>
    /// 0 (identical) .. 1 (nothing shared). Mostly which gods are worshipped, partly doctrine.
    /// </summary>
    public static double Distance(BeliefProfile a, BeliefProfile b)
    {
        int n = Math.Max(a.Devotion.Length, b.Devotion.Length);
        double dev = 0;
        for (int i = 0; i < n; i++)
        {
            double x = i < a.Devotion.Length ? a.Devotion[i] : 0;
            double y = i < b.Devotion.Length ? b.Devotion[i] : 0;
            dev += Math.Abs(x - y);
        }
        double doc = 0;
        for (int i = 0; i < Themes.Count; i++) doc += Math.Abs(a.Doctrine[i] - b.Doctrine[i]);
        return 0.65 * dev / 2 + 0.35 * doc / Themes.Count;
    }
}

/// <summary>A named cluster of settlements with sufficiently similar belief. Recomputed periodically.</summary>
public sealed class Faith
{
    public required int Id { get; init; }
    public required string Name { get; set; }
    public long FoundedTick { get; init; }
    public BeliefProfile Centre { get; internal set; } = null!;
    public List<int> Settlements { get; } = new();
    public bool Extinct { get; internal set; }
    public long EndTick { get; internal set; } = -1;

    /// <summary>The movement this faith grew from, or -1.</summary>
    public int Movement { get; internal set; } = -1;

    public int ChiefDeity => Centre.ChiefDeity();

    public override string ToString() => Name;
}

public enum ProphetOrigin
{
    /// <summary>Received the player's Voice, or repeated Dreams.</summary>
    True,
    /// <summary>Read a natural event as revelation.</summary>
    Sincere,
    /// <summary>Claims revelation for advantage.</summary>
    Political,
}

public enum ProphetStage { Calling, Proclaiming, Opposed, Imprisoned, Exiled, Triumphant, Obscure, Dead }

/// <summary>A named person who publicly claims revelation.</summary>
public sealed class Prophet
{
    public required int Id { get; init; }
    public required int Person { get; init; }
    public required ProphetOrigin Origin { get; init; }
    public required long CalledTick { get; init; }

    /// <summary>Settlement and region where the calling happened (for sacred places and echoes).</summary>
    public required int CalledAt { get; init; }
    public required int CalledRegion { get; init; }

    /// <summary>Themes as the prophet proclaims them, after distortion, 0..1.</summary>
    public double[] Themes { get; } = new double[World.Themes.Count];

    /// <summary>Themes the player sent, if any (for the Ledger: what was meant vs. what was said).</summary>
    public List<Theme> Sent { get; } = new();

    public int Deity { get; internal set; } = -1;

    /// <summary>Settlement the message is aimed at (Judgement, Kingship, Repentance...), or -1.</summary>
    public int Target { get; internal set; } = -1;

    /// <summary>Concrete shape of a revealed Law in the prophet's culture, if any.</summary>
    public string? LawForm { get; internal set; }

    public ProphetStage Stage { get; internal set; } = ProphetStage.Calling;
    public long StageTick { get; internal set; }
    public int Movement { get; internal set; } = -1;
    public List<int> Disciples { get; } = new();

    /// <summary>Whether the ruler of the target has persecuted the prophet, repented, or done neither.</summary>
    public bool Persecuted { get; internal set; }
    public bool RulerRepented { get; internal set; }

    public double this[Theme t] => Themes[(int)t];

    public Theme MainTheme()
    {
        int best = 0;
        for (int i = 1; i < Themes.Length; i++) if (Themes[i] > Themes[best]) best = i;
        return (Theme)best;
    }

    public bool Active => Stage is ProphetStage.Proclaiming or ProphetStage.Opposed or ProphetStage.Imprisoned or ProphetStage.Exiled;
}

/// <summary>A prophet's following: a belief profile and its share of people in each settlement.</summary>
public sealed class Movement
{
    public required int Id { get; init; }
    public required string Name { get; set; }
    public required int Founder { get; init; }   // prophet id
    public required long FoundedTick { get; init; }
    public required BeliefProfile Profile { get; init; }

    /// <summary>Current leader (a person): the prophet, then a successor.</summary>
    public int Leader { get; internal set; } = -1;

    /// <summary>Movement this one split from, or -1.</summary>
    public int Parent { get; init; } = -1;

    /// <summary>Settlement id -> share of its people who follow, 0..1.</summary>
    public SortedDictionary<int, double> Followers { get; } = new();

    /// <summary>Settlements where the movement became the established belief.</summary>
    public List<int> Adopted { get; } = new();

    public bool Dissolved { get; internal set; }

    /// <summary>
    /// Missionary energy, 0..1: full while the prophet proclaims, fading after. Followers grow
    /// with it and, where the movement was not adopted, drift away without it.
    /// </summary>
    public double Momentum { get; internal set; } = 1;

    /// <summary>Spent, but adopted somewhere: it lives on as the faith of those places.</summary>
    public bool Settled { get; internal set; }

    /// <summary>Still spreading or fading: neither dissolved nor settled.</summary>
    public bool Live => !Dissolved && !Settled;

    public double Share(int settlement) => Followers.TryGetValue(settlement, out var v) ? v : 0;
}

/// <summary>Religious state of the world: gods, faiths, prophets, movements, Presence.</summary>
public sealed class ReligionState
{
    public List<Deity> Deities { get; } = new();
    public List<Faith> Faiths { get; } = new();
    public List<Prophet> Prophets { get; } = new();
    public List<Movement> Movements { get; } = new();

    /// <summary>Settlement id -> faith id, after the last clustering.</summary>
    public Dictionary<int, int> FaithOf { get; } = new();

    /// <summary>The player's Presence in each region (index = region index).</summary>
    public double[] Presence { get; internal set; } = Array.Empty<double>();

    /// <summary>When true, powers cost nothing (sandbox and tests).</summary>
    public bool FreePowers { get; set; }

    public IEnumerable<Prophet> ActiveProphets => Prophets.Where(p => p.Active);
}
