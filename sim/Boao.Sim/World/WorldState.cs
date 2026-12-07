using Boao.Sim.Core;

namespace Boao.Sim.World;

/// <summary>
/// All mutable simulation state. Systems read and write it during a tick; the renderer never
/// touches it directly but reads <see cref="Boao.Sim.WorldSnapshot"/> copies or queries it
/// under the runner's lock.
/// Per-region data is stored as arrays indexed by <see cref="Region.Index"/>.
/// </summary>
public sealed class WorldState
{
    public WorldState(WorldData data)
    {
        Data = data;
        Climate = new ClimateState(data.Map.Regions.Count);
        Religion.Presence = new double[data.Map.Regions.Count];
        for (int i = 0; i < data.Map.Regions.Count; i++)
            Climate.Moisture[i] = data.Map.Regions[i].Moisture;
    }

    public WorldData Data { get; }
    public WorldMap Map => Data.Map;
    public IReadOnlyList<Culture> Cultures => Data.Cultures;

    /// <summary>The tick currently being simulated (or next to be simulated, between steps).</summary>
    public long Tick { get; internal set; }

    public ClimateState Climate { get; }

    public ReligionState Religion { get; } = new();

    public Chronicle Chronicle { get; } = new();

    /// <summary>Every settlement ever founded, including abandoned ones. Index = id.</summary>
    public List<Settlement> Settlements { get; } = new();

    /// <summary>Every named person who ever lived. Index = id.</summary>
    public List<Person> Persons { get; } = new();

    /// <summary>Every house ever founded. Index = id.</summary>
    public List<House> Houses { get; } = new();

    /// <summary>Ids of living, individually simulated persons, ascending.</summary>
    public List<int> Active { get; } = new();

    public IEnumerable<Settlement> ActiveSettlements => Settlements.Where(s => s.IsActive);

    // ------------------------------------------------------------------ creation

    internal Person AddPerson(string name, Sex sex, long birthTick, int culture, int settlement,
                              float[] traits, int father = -1, int mother = -1, int house = -1)
    {
        var p = new Person
        {
            Id = Persons.Count, Name = name, Sex = sex, BirthTick = birthTick, Culture = culture,
            Father = father, Mother = mother, Traits = traits,
        };
        p.House = house;
        p.Settlement = settlement;
        Persons.Add(p);
        Active.Add(p.Id);
        if (father >= 0) Persons[father].Children.Add(p.Id);
        if (mother >= 0) Persons[mother].Children.Add(p.Id);
        return p;
    }

    internal House AddHouse(string name, int founder, int culture, int seat)
    {
        var h = new House { Id = Houses.Count, Name = name, Founder = founder, Culture = culture, FoundedTick = Tick };
        h.Seat = seat;
        h.Head = founder;
        Houses.Add(h);
        return h;
    }

    internal Settlement AddSettlement(string key, string name, int region, int culture, double lon, double lat,
                                      SettlementType type, Livelihood livelihood, int foundedFrom = -1)
    {
        var (x, y) = Map.Project(lon, lat);
        var s = new Settlement
        {
            Id = Settlements.Count, Key = key, Name = name, Region = region, Culture = culture,
            Lon = lon, Lat = lat, X = x, Y = y, Livelihood = livelihood,
            FoundedTick = Tick, FoundedFrom = foundedFrom,
        };
        s.Type = type;
        // A daughter settlement keeps its founders' gods; the starting world is set up separately.
        s.Belief = foundedFrom >= 0 ? Settlements[foundedFrom].Belief.Clone() : new BeliefProfile(Religion.Deities.Count);
        if (foundedFrom >= 0) s.Fervour = Settlements[foundedFrom].Fervour;
        Settlements.Add(s);
        return s;
    }

    internal static float[] RandomTraits(Rng rng)
    {
        var t = new float[Person.TraitCount];
        for (int i = 0; i < t.Length; i++) t[i] = (float)((rng.NextDouble() + rng.NextDouble()) / 2);
        return t;
    }

    internal static float[] InheritTraits(Person? father, Person? mother, Rng rng)
    {
        var t = new float[Person.TraitCount];
        for (int i = 0; i < t.Length; i++)
        {
            if (rng.Chance(0.15) || (father == null && mother == null))
            {
                t[i] = (float)((rng.NextDouble() + rng.NextDouble()) / 2);
                continue;
            }
            double parents = father != null && mother != null
                ? (father.Traits[i] + mother.Traits[i]) / 2
                : (father ?? mother)!.Traits[i];
            t[i] = (float)Math.Clamp(parents + rng.NextGaussian() * 0.12, 0, 1);
        }
        return t;
    }

    // ------------------------------------------------------------------ queries

    public Person? PersonOrNull(int id) => id >= 0 && id < Persons.Count ? Persons[id] : null;

    public IEnumerable<Person> Residents(int settlement) =>
        Active.Select(id => Persons[id]).Where(p => p.IsAlive && p.Settlement == settlement);

    public double AgeYears(Person p) => p.AgeYears(Tick);

    public bool IsAdult(Person p) => AgeYears(p) >= 16;

    public Culture CultureOf(Settlement s) => Cultures[s.Culture];

    /// <summary>Parents, children, siblings, half-siblings, grandparents, aunts/uncles: no marriage.</summary>
    public bool CloseKin(Person a, Person b)
    {
        if (a.Id == b.Id) return true;
        if (a.Father == b.Id || a.Mother == b.Id || b.Father == a.Id || b.Mother == a.Id) return true;
        if (ShareParent(a, b)) return true;
        foreach (var pa in Parents(a))
        {
            if (pa.Father == b.Id || pa.Mother == b.Id) return true;      // grandparent
            if (ShareParent(pa, b)) return true;                          // aunt / uncle
        }
        foreach (var pb in Parents(b))
        {
            if (pb.Father == a.Id || pb.Mother == a.Id) return true;
            if (ShareParent(pb, a)) return true;
        }
        return false;
    }

    private static bool ShareParent(Person a, Person b) =>
        (a.Father >= 0 && a.Father == b.Father) || (a.Mother >= 0 && a.Mother == b.Mother);

    private IEnumerable<Person> Parents(Person p)
    {
        if (p.Father >= 0) yield return Persons[p.Father];
        if (p.Mother >= 0) yield return Persons[p.Mother];
    }

    /// <summary>The title a ruler holds, by settlement size and sex.</summary>
    public string RulerTitle(Settlement s, Person p) => (s.Type, p.Sex) switch
    {
        (SettlementType.Camp, _) => "Chief",
        (SettlementType.Village, _) => "Elder",
        (SettlementType.Town, Sex.Male) => "Lord",
        (SettlementType.Town, Sex.Female) => "Lady",
        (SettlementType.City, Sex.Male) => "King",
        _ => "Queen",
    };

    /// <summary>A short description of a person's standing, e.g. "King of Hetmeru".</summary>
    public string Standing(Person p)
    {
        if (!p.IsAlive) return p.Status == PersonStatus.Faded ? "faded into the common folk" : "dead";
        var s = Settlements[p.Settlement];
        if (s.Ruler == p.Id) return $"{RulerTitle(s, p)} of {s.Name}";
        if (p.House >= 0)
        {
            var h = Houses[p.House];
            if (h.Head == p.Id) return h.Priestly ? $"Priest{(p.Sex == Sex.Female ? "ess" : "")}, head of the {h.Name}" : $"Head of the {h.Name}";
        }
        return $"of {s.Name}";
    }
}

public sealed class ClimateState
{
    public ClimateState(int regionCount)
    {
        Anomaly = new double[regionCount];
        Moisture = new double[regionCount];
        DryRun = new int[regionCount];
        DryRunHadDivine = new bool[regionCount];
        InDrought = new bool[regionCount];
        DroughtStartTick = new long[regionCount];
        LastFloodTick = Enumerable.Repeat(long.MinValue / 2, regionCount).ToArray();
        Forcing = new int[regionCount];
        ForcingTicksLeft = new int[regionCount];
    }

    /// <summary>Persistent deviation from the region's mean moisture (AR(1) process).</summary>
    public double[] Anomaly { get; }

    /// <summary>Current effective moisture, 0..1.</summary>
    public double[] Moisture { get; }

    /// <summary>Consecutive seasons below the dry threshold.</summary>
    public int[] DryRun { get; }

    /// <summary>Whether divine forcing contributed to the current dry run.</summary>
    public bool[] DryRunHadDivine { get; }

    public bool[] InDrought { get; }
    public long[] DroughtStartTick { get; }
    public long[] LastFloodTick { get; }

    /// <summary>Player weather forcing: +1 send rain, -1 withhold rain, 0 none.</summary>
    public int[] Forcing { get; }
    public int[] ForcingTicksLeft { get; }
}
