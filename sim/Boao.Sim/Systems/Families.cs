using Boao.Sim.Core;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>Kinship mechanics shared by world setup and the people system.</summary>
internal static class Families
{
    public static long Years(double years) => (long)Math.Round(years * SimDate.TicksPerYear);

    public static Sex Other(Sex s) => s == Sex.Male ? Sex.Female : Sex.Male;

    /// <summary>The house a child of these parents belongs to, by the culture's lineage rule.</summary>
    public static int ChildHouse(Culture culture, Person? father, Person? mother)
    {
        int fh = father?.House ?? -1, mh = mother?.House ?? -1;
        return culture.Lineage == LineageRule.Patrilineal ? (fh >= 0 ? fh : mh) : (mh >= 0 ? mh : fh);
    }

    /// <summary>
    /// Creates a new notable house in a settlement: a head, usually a spouse and children, and
    /// sometimes a sibling, with the head's (already dead) parents for genealogy.
    /// </summary>
    public static Person RaiseHouse(WorldState w, Rng rng, Settlement s, bool priestly)
    {
        var culture = w.Cultures[s.Culture];
        var names = w.Data.Names;
        long now = w.Tick;

        Sex headSex = culture.Succession == SuccessionRule.Agnatic || rng.Chance(0.7) ? Sex.Male : Sex.Female;
        double headAge = rng.Range(24, 50);
        bool withSibling = rng.Chance(0.45);

        Person? father = null, mother = null;
        if (withSibling)
        {
            // The founding generation: already dead when the story starts.
            father = w.AddPerson(names.PersonName(culture, Sex.Male, rng), Sex.Male, now - Years(headAge + rng.Range(20, 35)),
                                 culture.Index, s.Id, WorldState.RandomTraits(rng));
            mother = w.AddPerson(names.PersonName(culture, Sex.Female, rng), Sex.Female, now - Years(headAge + rng.Range(17, 30)),
                                 culture.Index, s.Id, WorldState.RandomTraits(rng));
            father.Spouse = mother.Id;
            mother.Spouse = father.Id;
            Bury(w, father, now - Years(rng.Range(0.5, 10)));
            Bury(w, mother, now - Years(rng.Range(0.5, 15)));
            w.Active.Remove(father.Id);
            w.Active.Remove(mother.Id);
        }

        var head = w.AddPerson(names.PersonName(culture, headSex, rng), headSex, now - Years(headAge), culture.Index, s.Id,
                               WorldState.InheritTraits(father, mother, rng), father?.Id ?? -1, mother?.Id ?? -1);
        var house = w.AddHouse(names.HouseName(culture, head.Name, rng), father?.Id ?? head.Id, culture.Index, s.Id);
        house.Priestly = priestly;
        house.Head = head.Id;
        head.House = house.Id;
        if (father != null) (culture.Lineage == LineageRule.Patrilineal ? father : mother!).House = house.Id;

        AddFamily(w, rng, s, culture, head, headAge);

        if (withSibling)
        {
            Sex sibSex = rng.Chance(0.5) ? Sex.Male : Sex.Female;
            double sibAge = Math.Max(16, headAge - rng.Range(2, 12));
            var sib = w.AddPerson(names.PersonName(culture, sibSex, rng), sibSex, now - Years(sibAge), culture.Index, s.Id,
                                  WorldState.InheritTraits(father, mother, rng), father!.Id, mother!.Id, house.Id);
            if (sibAge > 20 && rng.Chance(0.6)) AddFamily(w, rng, s, culture, sib, sibAge);
        }
        return head;
    }

    /// <summary>Gives a person a commoner spouse and children of plausible ages.</summary>
    private static void AddFamily(WorldState w, Rng rng, Settlement s, Culture culture, Person p, double age)
    {
        if (!rng.Chance(0.85)) return;
        var names = w.Data.Names;
        long now = w.Tick;
        Sex spouseSex = Other(p.Sex);
        double spouseAge = Math.Clamp(p.Sex == Sex.Male ? age - rng.Range(0, 10) : age + rng.Range(0, 8), 16, 65);
        var spouse = w.AddPerson(names.PersonName(culture, spouseSex, rng), spouseSex, now - Years(spouseAge), culture.Index, s.Id,
                                 WorldState.RandomTraits(rng));
        p.Spouse = spouse.Id;
        spouse.Spouse = p.Id;

        var father = p.Sex == Sex.Male ? p : spouse;
        var mother = p.Sex == Sex.Female ? p : spouse;
        double motherAge = w.AgeYears(mother);
        int count = rng.NextInt(0, 5);
        for (int k = 0; k < count; k++)
        {
            double childAge = rng.Range(0, Math.Min(motherAge - 16, 24));
            if (childAge < 0) break;
            Sex sex = rng.Chance(0.5) ? Sex.Male : Sex.Female;
            w.AddPerson(names.PersonName(culture, sex, rng), sex, now - Years(childAge), culture.Index, s.Id,
                        WorldState.InheritTraits(father, mother, rng), father.Id, mother.Id, ChildHouse(culture, father, mother));
        }
    }

    public static void Bury(WorldState w, Person p, long tick, DeathCause cause = DeathCause.Natural)
    {
        p.Status = PersonStatus.Dead;
        p.EndTick = tick;
        p.DeathCause = cause;
        if (p.Spouse >= 0)
        {
            var spouse = w.Persons[p.Spouse];
            if (spouse.Spouse == p.Id)
            {
                spouse.Spouse = -1;
                spouse.FormerSpouses.Add(p.Id);
            }
            p.FormerSpouses.Add(p.Spouse);
            p.Spouse = -1;
        }
        // The people system compacts Active at the end of its update.
    }

    public static bool IsRuler(WorldState w, Person p) => w.Settlements[p.Settlement].Ruler == p.Id;

    public static void Marry(WorldState w, Person a, Person b)
    {
        a.Spouse = b.Id;
        b.Spouse = a.Id;
        var husband = a.Sex == Sex.Male ? a : b;
        var wife = a.Sex == Sex.Male ? b : a;
        var culture = w.Cultures[w.Settlements[husband.Settlement].Culture];
        if (husband.Settlement != wife.Settlement)
        {
            // A ruler stays where they rule; otherwise custom decides who moves.
            bool wifeMoves = IsRuler(w, husband) || (!IsRuler(w, wife) && culture.Residence == ResidenceRule.Patrilocal);
            if (wifeMoves) wife.Settlement = husband.Settlement;
            else husband.Settlement = wife.Settlement;
        }
    }

    /// <summary>
    /// The heir to a ruler or house head under the culture's succession rule: descendants in
    /// order of birth (each line exhausted before the next), then siblings and their lines,
    /// then any other member of the house. Agnatic rules pass only through and to males.
    /// </summary>
    public static Person? FindHeir(WorldState w, Person old, Culture culture, Func<Person, bool> eligible)
    {
        bool maleOnly = culture.Succession == SuccessionRule.Agnatic;
        bool Ok(Person p) => p.IsAlive && p.Id != old.Id && (!maleOnly || p.Sex == Sex.Male) && eligible(p);

        Person? Line(Person root, int depth)
        {
            if (depth > 4) return null;
            foreach (int cid in root.Children.OrderBy(c => w.Persons[c].BirthTick).ThenBy(c => c))
            {
                var c = w.Persons[cid];
                if (maleOnly && c.Sex != Sex.Male) continue;
                if (Ok(c)) return c;
                var deeper = Line(c, depth + 1);
                if (deeper != null) return deeper;
            }
            return null;
        }

        var heir = Line(old, 0);
        if (heir != null) return heir;

        // Siblings and their lines (through the parent the lineage follows, then the other).
        foreach (int pid in new[] { old.Father, old.Mother })
        {
            if (pid < 0) continue;
            heir = Line(w.Persons[pid], 0);
            if (heir != null) return heir;
        }

        // Anyone else of the house, eldest first.
        if (old.House >= 0)
        {
            heir = w.Active.Select(id => w.Persons[id])
                .Where(p => p.House == old.House && Ok(p) && w.IsAdult(p))
                .OrderBy(p => p.BirthTick).ThenBy(p => p.Id)
                .FirstOrDefault();
        }
        return heir;
    }

    /// <summary>Moves a person with their spouse and dependent children. Returns who moved.</summary>
    public static List<Person> MoveHousehold(WorldState w, Person head, int to)
    {
        int from = head.Settlement;
        var moved = new List<Person> { head };
        if (head.Spouse >= 0 && w.Persons[head.Spouse] is { IsAlive: true } spouse && spouse.Settlement == from && !IsRuler(w, spouse))
            moved.Add(spouse);
        foreach (int cid in head.Children)
        {
            var c = w.Persons[cid];
            if (c.IsAlive && c.Settlement == from && c.Spouse < 0 && w.AgeYears(c) < 16 && !IsRuler(w, c)) moved.Add(c);
        }
        foreach (var p in moved) p.Settlement = to;
        if (head.House >= 0 && w.Houses[head.House].Head == head.Id) w.Houses[head.House].Seat = to;
        return moved;
    }
}
