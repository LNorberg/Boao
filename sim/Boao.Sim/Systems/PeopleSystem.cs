using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// The lives of named people: death, succession, marriage, birth, house headship and the
/// fading of junior lines back into the common population (which keeps the number of
/// individually simulated people bounded while genealogies stay complete).
/// </summary>
public sealed class PeopleSystem : ISimSystem
{
    public const double MarriageChance = 0.10;     // per season, per single adult
    public const double CommonerMatchChance = 0.3; // if no named partner is found
    public const double ConceptionChance = 0.065;  // per season, per fertile married woman
    public const double ChildbirthDeath = 0.012;

    public string Name => "people";
    public Phase Phase => Phase.People;

    public void Update(TickContext ctx)
    {
        var w = ctx.World;
        Mortality(ctx);
        Marriages(ctx);
        Births(ctx);
        // After every death of the season, childbirth included.
        foreach (var s in w.ActiveSettlements.ToList()) EnsureRuler(ctx, s);
        if (ctx.Tick % SimDate.TicksPerYear == SimDate.TicksPerYear - 1)
        {
            UpdateHouses(ctx);
            Fade(ctx);
            RaiseHouses(ctx);
        }
        w.Active.RemoveAll(id => !w.Persons[id].IsAlive);
    }

    // ------------------------------------------------------------------ death

    public static double SeasonalMortality(double age) =>
        age < 1 ? 0.045 :
        age < 5 ? 0.012 :
        age < 15 ? 0.004 :
        0.0025 + 0.00012 * Math.Exp((age - 15) / 9);

    private static void Mortality(TickContext ctx)
    {
        var w = ctx.World;
        foreach (int id in w.Active.ToArray())
        {
            var p = w.Persons[id];
            if (!p.IsAlive) continue;
            var s = w.Settlements[p.Settlement];
            double age = w.AgeYears(p);
            double natural = SeasonalMortality(age);
            double hunger = s.Shortage * 0.03; // the named are better fed than most
            if (!ctx.Rng.Chance(natural + hunger)) continue;

            var cause = age < 5 ? DeathCause.Infancy
                : ctx.Rng.NextDouble() * (natural + hunger) < hunger ? DeathCause.Famine
                : DeathCause.Natural;
            Die(ctx, p, cause);
        }
    }

    private static void Die(TickContext ctx, Person p, DeathCause cause)
    {
        var w = ctx.World;
        var s = w.Settlements[p.Settlement];
        string standing = w.Standing(p);
        bool isRuler = s.Ruler == p.Id;
        int age = (int)w.AgeYears(p);
        Families.Bury(w, p, ctx.Tick, cause);

        string how = cause switch
        {
            DeathCause.Famine => " in the famine",
            DeathCause.Childbirth => " in childbirth",
            _ => "",
        };
        string text = cause == DeathCause.Infancy
            ? $"{p.Name}, child of {ParentNames(w, p)}, dies in {s.Name}."
            : $"{p.Name}, {standing}, dies{how} at {age}.";
        // The succession that follows is the turning point; the death itself is ordinary history.
        var level = isRuler && IsMajorPlace(s) ? Significance.Normal : Significance.Minor;
        ctx.Events.Publish(new PersonDied(p.Id, s.Id, cause, level, text));
    }

    /// <summary>Towns and cities make history; the politics of villages and camps is family life.</summary>
    private static bool IsMajorPlace(Settlement s) => s.Type >= SettlementType.Town;

    // ------------------------------------------------------------------ succession

    private static bool RulesElsewhere(WorldState w, Person p, Settlement here) =>
        w.Settlements[p.Settlement].Ruler == p.Id && p.Settlement != here.Id;

    private static void EnsureRuler(TickContext ctx, Settlement s)
    {
        var w = ctx.World;
        var current = w.PersonOrNull(s.Ruler);
        if (current is { IsAlive: true } && current.Settlement == s.Id) return;

        var culture = w.CultureOf(s);
        var heir = current != null ? Families.FindHeir(w, current, culture, p => !RulesElsewhere(w, p, s)) : null;
        bool newDynasty = false;
        if (heir == null)
        {
            // The strongest other house takes over; failing that, a new family rises.
            heir = w.Residents(s.Id)
                .Where(p => p.House >= 0 && w.Houses[p.House].Head == p.Id && w.IsAdult(p) && !RulesElsewhere(w, p, s))
                .OrderByDescending(p => p[Trait.Ambition] + p[Trait.Charisma]).ThenBy(p => p.Id)
                .FirstOrDefault()
                ?? Families.RaiseHouse(w, ctx.Rng, s, priestly: false);
            newDynasty = true;
        }
        if (heir.Settlement != s.Id) Families.MoveHousehold(w, heir, s.Id);
        s.Ruler = heir.Id;
        s.RulerSince = ctx.Tick;
        if (current != null && heir.House != current.House) newDynasty = true;

        string title = w.RulerTitle(s, heir);
        string heirHouse = heir.House >= 0 ? $" of the {w.Houses[heir.House].Name}" : "";
        int age = (int)w.AgeYears(heir);
        string child = age < 16 ? $", a child of {age}," : "";
        string text = current == null
            ? $"{heir.Name}{heirHouse} takes rule of {s.Name} as {title}."
            : newDynasty
                ? $"{current.Name}'s line fails in {s.Name}: {heir.Name}{heirHouse}{child} becomes {title}."
                : $"{heir.Name}{child} succeeds {current.Name} as {title} of {s.Name}.";
        var level = IsMajorPlace(s) ? Significance.Major : newDynasty ? Significance.Normal : Significance.Minor;
        ctx.Events.Publish(new RulerSucceeded(s.Id, heir.Id, current?.Id ?? -1, newDynasty, level, text));
    }

    // ------------------------------------------------------------------ marriage

    private static bool Marriageable(WorldState w, Person p)
    {
        if (!p.IsAlive || p.Spouse >= 0) return false;
        double age = w.AgeYears(p);
        return p.Sex == Sex.Male ? age is >= 18 and <= 55 : age is >= 15 and <= 40;
    }

    private static bool IsRulersChild(HashSet<int> rulers, Person p) =>
        (p.Father >= 0 && rulers.Contains(p.Father)) || (p.Mother >= 0 && rulers.Contains(p.Mother));

    private static void Marriages(TickContext ctx)
    {
        var w = ctx.World;
        var rulers = w.ActiveSettlements.Select(s => s.Ruler).Where(r => r >= 0).ToHashSet();
        var byRegion = new Dictionary<int, List<Person>>();
        foreach (int id in w.Active)
        {
            var p = w.Persons[id];
            if (!Marriageable(w, p)) continue;
            int r = w.Settlements[p.Settlement].Region;
            if (!byRegion.TryGetValue(r, out var list)) byRegion[r] = list = new List<Person>();
            list.Add(p);
        }

        foreach (int id in w.Active.ToArray())
        {
            var p = w.Persons[id];
            if (!Marriageable(w, p) || !ctx.Rng.Chance(MarriageChance)) continue;
            var home = w.Settlements[p.Settlement];
            bool pRoyal = IsRulersChild(rulers, p);

            var options = new List<(Person Who, double Weight)>();
            var regions = new List<int> { home.Region };
            regions.AddRange(w.Map[home.Region].Neighbours);
            foreach (int r in regions)
            {
                if (!byRegion.TryGetValue(r, out var list)) continue;
                foreach (var c in list)
                {
                    if (c.Sex == p.Sex || !Marriageable(w, c) || w.CloseKin(p, c)) continue;
                    if (rulers.Contains(p.Id) && rulers.Contains(c.Id)) continue; // no ruler leaves their seat
                    double weight = c.Settlement == p.Settlement ? 4 : r == home.Region ? 1.5 : 0.4;
                    bool cRoyal = IsRulersChild(rulers, c);
                    if (pRoyal && cRoyal && c.Settlement != p.Settlement) weight = 6;   // alliance
                    if (c.Culture != p.Culture) weight *= 0.3;
                    var husband = p.Sex == Sex.Male ? p : c;
                    var wife = p.Sex == Sex.Male ? c : p;
                    double gap = w.AgeYears(husband) - w.AgeYears(wife) - 4;
                    weight /= 1 + Math.Abs(gap) / 6;
                    options.Add((c, weight));
                }
            }

            Person? partner = null;
            if (options.Count > 0)
            {
                double total = options.Sum(o => o.Weight), roll = ctx.Rng.NextDouble() * total;
                foreach (var (who, weight) in options)
                {
                    if ((roll -= weight) <= 0) { partner = who; break; }
                }
                partner ??= options[^1].Who;
            }
            else if (ctx.Rng.Chance(CommonerMatchChance))
            {
                partner = Commoner(ctx, p, home);
            }
            if (partner == null) continue;

            Wed(ctx, rulers, p, partner);
        }
    }

    private static Person Commoner(TickContext ctx, Person p, Settlement home)
    {
        var w = ctx.World;
        var culture = w.CultureOf(home);
        Sex sex = Families.Other(p.Sex);
        double age = w.AgeYears(p) + (sex == Sex.Male ? ctx.Rng.Range(0, 8) : -ctx.Rng.Range(0, 8));
        age = sex == Sex.Male ? Math.Clamp(age, 18, 55) : Math.Clamp(age, 15, 38);
        return w.AddPerson(w.Data.Names.PersonName(culture, sex, ctx.Rng), sex, ctx.Tick - Families.Years(age),
                           culture.Index, home.Id, WorldState.RandomTraits(ctx.Rng));
    }

    private static void Wed(TickContext ctx, HashSet<int> rulers, Person a, Person b)
    {
        var w = ctx.World;
        var homeA = w.Settlements[a.Settlement];
        var homeB = w.Settlements[b.Settlement];
        bool alliance = homeA.Id != homeB.Id && IsRulersChild(rulers, a) && IsRulersChild(rulers, b);
        bool royal = homeA.Ruler == a.Id || homeB.Ruler == b.Id;
        Families.Marry(w, a, b);

        string text = alliance
            ? $"Marriage alliance: {a.Name} of {homeA.Name} weds {b.Name} of {homeB.Name}."
            : $"{a.Name} weds {b.Name} in {w.Settlements[a.Settlement].Name}.";
        bool major = IsMajorPlace(homeA) || IsMajorPlace(homeB);
        var level = (alliance || royal) && major ? Significance.Normal : Significance.Minor;
        ctx.Events.Publish(new Married(a.Id, b.Id, a.Settlement, level, text));
    }

    // ------------------------------------------------------------------ birth

    private static double Fecundity(double age) =>
        age < 15 ? 0 : age < 20 ? 0.8 : age < 30 ? 1 : age < 35 ? 0.85 : age < 40 ? 0.6 : age < 45 ? 0.3 : 0;

    private static void Births(TickContext ctx)
    {
        var w = ctx.World;
        foreach (int id in w.Active.ToArray())
        {
            var mother = w.Persons[id];
            if (mother.Sex != Sex.Female || !mother.IsAlive || mother.Spouse < 0) continue;
            var father = w.Persons[mother.Spouse];
            if (!father.IsAlive || father.Settlement != mother.Settlement) continue;
            var s = w.Settlements[mother.Settlement];
            int living = mother.Children.Count(c => w.Persons[c].IsAlive);
            double chance = ConceptionChance * Fecundity(w.AgeYears(mother)) * (1 - 0.8 * s.Shortage) * (living >= 8 ? 0.3 : 1);
            if (!ctx.Rng.Chance(chance)) continue;

            var culture = w.Cultures[mother.Culture];
            Sex sex = ctx.Rng.Chance(0.5) ? Sex.Male : Sex.Female;
            var child = w.AddPerson(ChildName(w, ctx.Rng, culture, sex, father, mother), sex, ctx.Tick, culture.Index, s.Id,
                                    WorldState.InheritTraits(father, mother, ctx.Rng), father.Id, mother.Id,
                                    Families.ChildHouse(culture, father, mother));
            bool royal = s.Ruler == father.Id || s.Ruler == mother.Id;
            string kind = sex == Sex.Male ? "A son" : "A daughter";
            string text = royal
                ? $"{kind}, {child.Name}, is born to {w.RulerTitle(s, w.Persons[s.Ruler])} {w.Persons[s.Ruler].Name} of {s.Name}."
                : $"{kind}, {child.Name}, is born to {father.Name} and {mother.Name} in {s.Name}.";
            // Heirs matter when they inherit; a birth, even a royal one, is family life.
            ctx.Events.Publish(new PersonBorn(child.Id, father.Id, mother.Id, s.Id, Significance.Minor, text));

            if (ctx.Rng.Chance(ChildbirthDeath)) Die(ctx, mother, DeathCause.Childbirth);
        }
    }

    /// <summary>A name not already borne by a parent or a sibling, so a family's lines stay legible.</summary>
    private static string ChildName(WorldState w, Rng rng, Culture culture, Sex sex, Person father, Person mother)
    {
        var taken = new HashSet<string> { father.Name, mother.Name };
        foreach (int c in mother.Children) taken.Add(w.Persons[c].Name);
        foreach (int c in father.Children) taken.Add(w.Persons[c].Name);
        string name = w.Data.Names.PersonName(culture, sex, rng);
        for (int i = 0; i < 8 && taken.Contains(name); i++) name = w.Data.Names.PersonName(culture, sex, rng);
        return name;
    }

    // ------------------------------------------------------------------ houses

    private static void UpdateHouses(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var h in w.Houses)
        {
            if (h.Extinct) continue;
            var head = w.PersonOrNull(h.Head);
            if (head is { IsAlive: true }) continue;

            var culture = w.Cultures[h.Culture];
            var next = head != null ? Families.FindHeir(w, head, culture, p => p.House == h.Id) : null;
            next ??= w.Active.Select(i => w.Persons[i]).Where(p => p.IsAlive && p.House == h.Id)
                .OrderBy(p => p.BirthTick).ThenBy(p => p.Id).FirstOrDefault();
            if (next != null)
            {
                h.Head = next.Id;
                h.Seat = next.Settlement;
                continue;
            }
            h.Extinct = true;
            h.Head = -1;
            ctx.Events.Publish(new HouseExtinct(h.Id, h.Seat, $"The last of the {h.Name} is gone; the line has died out."));
        }
    }

    /// <summary>
    /// Keeps each settlement's named population near a cap that grows with its size, by letting
    /// junior lines fade back into the common folk. Rulers, house heads and their close family stay.
    /// </summary>
    public static int NamedCap(Settlement s) => (int)Math.Min(40, 8 + s.Population / 2500);

    private static void Fade(TickContext ctx)
    {
        var w = ctx.World;
        var bySettlement = new Dictionary<int, List<Person>>();
        foreach (int id in w.Active)
        {
            var p = w.Persons[id];
            if (!p.IsAlive) continue;
            if (!bySettlement.TryGetValue(p.Settlement, out var list)) bySettlement[p.Settlement] = list = new List<Person>();
            list.Add(p);
        }

        foreach (var s in w.ActiveSettlements)
        {
            if (!bySettlement.TryGetValue(s.Id, out var residents)) continue;
            int excess = residents.Count - NamedCap(s);
            if (excess <= 0) continue;

            var juniors = residents.Where(p => w.IsAdult(p) && Importance(w, s, p) < 50)
                .OrderBy(p => Importance(w, s, p)).ThenByDescending(p => p.BirthTick).ThenBy(p => p.Id)
                .ToList();
            foreach (var p in juniors)
            {
                if (excess <= 0) break;
                if (!p.IsAlive) continue;
                var unit = new List<Person> { p };
                if (p.Spouse >= 0 && w.Persons[p.Spouse] is { IsAlive: true } sp)
                {
                    // A couple fades together or not at all.
                    if (sp.Settlement != s.Id || Importance(w, s, sp) >= 50) continue;
                    unit.Add(sp);
                }
                foreach (int cid in p.Children)
                {
                    var c = w.Persons[cid];
                    if (c.IsAlive && c.Settlement == s.Id && !w.IsAdult(c) && Importance(w, s, c) < 50) unit.Add(c);
                }
                foreach (var u in unit)
                {
                    u.Status = PersonStatus.Faded;
                    u.EndTick = ctx.Tick;
                    excess--;
                }
            }
        }
    }

    private static int Importance(WorldState w, Settlement s, Person p)
    {
        if (s.Ruler == p.Id) return 100;
        if (p.Prophet >= 0) return 85;
        if (p.Follows >= 0 && w.Religion.Movements[p.Follows].Leader == p.Id) return 85;
        var ruler = w.PersonOrNull(s.Ruler);
        if (ruler != null)
        {
            if (ruler.Spouse == p.Id) return 95;
            if (p.Father == ruler.Id || p.Mother == ruler.Id) return 90;
            foreach (int parent in new[] { p.Father, p.Mother })
                if (parent >= 0 && (w.Persons[parent].Father == ruler.Id || w.Persons[parent].Mother == ruler.Id)) return 70;
        }
        if (p.House >= 0)
        {
            var head = w.PersonOrNull(w.Houses[p.House].Head);
            if (head?.Id == p.Id) return 80;
            if (head != null && head.Spouse == p.Id) return 75;
            if (head != null && (p.Father == head.Id || p.Mother == head.Id)) return w.IsAdult(p) ? 40 : 60;
            return 20;
        }
        return 10;
    }

    /// <summary>Settlements of any size keep at least two notable houses, one of them priestly.</summary>
    private static void RaiseHouses(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var s in w.ActiveSettlements.ToList())
        {
            var houses = w.Houses.Where(h => !h.Extinct && h.Seat == s.Id).ToList();
            bool needPriest = s.Type != SettlementType.Camp && !houses.Any(h => h.Priestly);
            if (houses.Count >= 2 && !needPriest) continue;
            if (s.Population < 500) continue;

            var head = Families.RaiseHouse(w, ctx.Rng, s, priestly: needPriest);
            var house = w.Houses[head.House];
            ctx.Events.Publish(new HouseRose(house.Id, s.Id,
                $"The {house.Name} rises to prominence in {s.Name}{(needPriest ? " and keeps its shrine" : "")}."));
        }
    }

    private static string ParentNames(WorldState w, Person p)
    {
        var names = new[] { p.Father, p.Mother }.Where(i => i >= 0).Select(i => w.Persons[i].Name).ToList();
        return names.Count > 0 ? string.Join(" and ", names) : "unknown parents";
    }
}
