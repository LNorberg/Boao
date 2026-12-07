using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Food, aggregate demography, famine and migration.
/// <para>
/// Each region feeds its farmers and herders from its capacity, scaled by this season's water.
/// Per-capita yield falls as population approaches capacity, so populations grow until they press
/// on the land and climate shocks then bite (DESIGN.md §4.3–4.4). Stores buffer bad seasons;
/// shortfalls raise deaths and cut births. Lasting hunger drives people to better-fed neighbours.
/// </para>
/// </summary>
public sealed class EconomySystem : ISimSystem
{
    // Yield: per-capita food = YieldScale * water * C / (P + HalfSaturation * C). Equals 1 at P = C.
    public const double YieldScale = 1.3;
    public const double HalfSaturation = 0.3;

    public const double MaxStoreSeasons = 4;
    public const double Spoilage = 0.08;

    public const double BirthRate = 0.0095;      // per person per season
    public const double DeathRate = 0.0085;
    public const double FamineDeathRate = 0.12;  // scaled by shortage squared

    public const double FamineThreshold = 0.2;   // shortage that counts as famine
    public const double MigrationHunger = 0.2;
    public const double MigrationRate = 0.05;    // share of people leaving per season, scaled by hunger
    public const double AbandonBelow = 40;
    public const double TownAt = 60_000;
    public const double CityAt = 200_000;

    public string Name => "economy";
    public Phase Phase => Phase.Economy;

    public void Update(TickContext ctx)
    {
        var w = ctx.World;
        int regions = w.Map.Regions.Count;
        var farmPop = new double[regions];
        var herdPop = new double[regions];
        foreach (var s in w.ActiveSettlements)
            (s.Livelihood == Livelihood.Farming ? farmPop : herdPop)[s.Region] += s.Population;

        var farmYield = new double[regions];
        var herdYield = new double[regions];
        for (int r = 0; r < regions; r++)
        {
            var region = w.Map.Regions[r];
            double m = w.Climate.Moisture[r];
            farmYield[r] = Yield(region.FarmCapacity, farmPop[r], Water(region, m, Livelihood.Farming));
            herdYield[r] = Yield(region.HerdCapacity, herdPop[r], Water(region, m, Livelihood.Herding));
        }

        // Iterate a copy: migration may found new settlements.
        foreach (var s in w.ActiveSettlements.ToList())
        {
            double perCapita = (s.Livelihood == Livelihood.Farming ? farmYield : herdYield)[s.Region];
            Feed(s, perCapita);
            double deaths = Demography(s, ctx.Rng);
            TrackFamine(ctx, s, deaths);
            if (s.Hunger > MigrationHunger && s.Population > 100)
                Migrate(ctx, s, perCapita, farmYield, herdYield);
            Grow(ctx, s);
            if (s.Population < AbandonBelow) Abandon(ctx, s);
        }
    }

    /// <summary>Per-capita yield for a region: 1.0 = exactly enough.</summary>
    public static double Yield(double capacity, double population, double water)
    {
        if (capacity <= 0) return 0;
        return YieldScale * water * capacity / (Math.Max(population, 0) + HalfSaturation * capacity);
    }

    /// <summary>How this season's moisture scales yields: rivers and rain-fed fields respond differently.</summary>
    public static double Water(Region r, double moisture, Livelihood livelihood)
    {
        double usual = Math.Max(r.Moisture, 0.05);
        double relative = (moisture - usual) / usual;
        double sensitivity = livelihood == Livelihood.Herding ? 1.2 : r.Water switch
        {
            WaterSource.River => 2.0,
            WaterSource.Rain => 1.2,
            WaterSource.Spring => 0.9,
            WaterSource.Oasis => 0.7,
            _ => 1.0,
        };
        return Math.Clamp(1 + sensitivity * relative, 0.1, 1.35);
    }

    private static void Feed(Settlement s, double perCapita)
    {
        double need = s.Population;
        double food = s.Food + s.Population * perCapita - need;
        double shortage = 0;
        if (food < 0)
        {
            shortage = need > 0 ? Math.Min(1, -food / need) : 0;
            food = 0;
        }
        s.Food = Math.Min(food * (1 - Spoilage), s.Population * MaxStoreSeasons);
        s.Shortage = shortage;
        s.Hunger = 0.7 * s.Hunger + 0.3 * shortage;
    }

    /// <summary>Aggregate births and deaths. Returns the deaths caused by hunger.</summary>
    private static double Demography(Settlement s, Rng rng)
    {
        double p = s.Population;
        double births = p * BirthRate * (1 - 0.7 * s.Shortage);
        double famineDeaths = p * FamineDeathRate * s.Shortage * s.Shortage;
        double deaths = p * DeathRate + famineDeaths;
        // Small random variation, so settlements do not move in lockstep.
        double noise = 1 + 0.03 * rng.NextGaussian();
        s.Population = Math.Max(0, p + (births - deaths) * noise);
        return famineDeaths;
    }

    /// <summary>Hardship in camps and villages is routine; in towns and cities it is history.</summary>
    private static Significance Level(Settlement s) =>
        s.Type is SettlementType.Town or SettlementType.City ? Significance.Normal : Significance.Minor;

    private static void TrackFamine(TickContext ctx, Settlement s, double famineDeaths)
    {
        var w = ctx.World;
        if (!s.InFamine && s.Shortage > FamineThreshold && s.Hunger > FamineThreshold)
        {
            s.InFamine = true;
            s.FamineStartTick = ctx.Tick;
            s.FamineDeaths = 0;
            s.FamineEmigrants = 0;
            s.FamineMigrationTarget = -1;
            s.FamineHouseholdLeft = false;
            ctx.Events.Publish(new FamineBegan(s.Id, s.Region, Level(s), $"Famine strikes {s.Name} in {w.Map[s.Region].Name}."));
        }
        if (!s.InFamine) return;

        s.FamineDeaths += famineDeaths;
        if (s.Hunger < 0.06 || s.Abandoned)
        {
            s.InFamine = false;
            int seasons = (int)(ctx.Tick - s.FamineStartTick);
            string text = $"The famine in {s.Name} ends after {seasons} seasons; about {Round(s.FamineDeaths):N0} died";
            if (s.FamineEmigrants >= 50 && s.FamineMigrationTarget >= 0)
                text += $" and {Round(s.FamineEmigrants):N0} left for {w.Settlements[s.FamineMigrationTarget].Name}";
            ctx.Events.Publish(new FamineEnded(s.Id, seasons, (int)Round(s.FamineDeaths), (int)Round(s.FamineEmigrants), Level(s), text + "."));
        }
    }

    private static void Migrate(TickContext ctx, Settlement s, double hereYield, double[] farmYield, double[] herdYield)
    {
        var w = ctx.World;
        var yields = s.Livelihood == Livelihood.Farming ? farmYield : herdYield;

        // Farmers look one region away; herders, who move with their flocks, two.
        var candidates = new List<int>(w.Map[s.Region].Neighbours);
        if (s.Livelihood == Livelihood.Herding)
            foreach (int n in w.Map[s.Region].Neighbours)
                foreach (int nn in w.Map[n].Neighbours)
                    if (nn != s.Region && !candidates.Contains(nn)) candidates.Add(nn);

        int best = -1;
        double bestYield = Math.Max(1.05, hereYield + 0.2);
        foreach (int r in candidates)
            if (yields[r] > bestYield) (best, bestYield) = (r, yields[r]);
        if (best < 0) return;

        double movers = Math.Round(s.Population * MigrationRate * s.Hunger);
        if (movers < 10) return;

        // Join the largest settlement of the same way of life there, or found a new one.
        var target = w.ActiveSettlements
            .Where(t => t.Region == best && t.Livelihood == s.Livelihood)
            .OrderByDescending(t => t.Population).ThenBy(t => t.Id)
            .FirstOrDefault();
        int inRegion = w.ActiveSettlements.Count(t => t.Region == best);
        if (target == null || (movers >= 300 && inRegion < 5 && s.FamineMigrationTarget < 0 && ctx.Rng.Chance(0.2)))
            target = Found(ctx, s, best);
        if (target == null) return;

        s.Population -= movers;
        target.Population += movers;
        s.FamineEmigrants += movers;

        if (s.FamineMigrationTarget != target.Id && (s.FamineMigrationTarget < 0 || movers >= 200))
        {
            s.FamineMigrationTarget = target.Id;
            ctx.Events.Publish(new MigrationBegan(s.Id, target.Id, best, Level(s),
                $"Hunger drives people from {s.Name} to {target.Name} in {w.Map[best].Name}."));
        }

        // Sometimes a named household goes with them.
        if (!s.FamineHouseholdLeft && movers >= 100 && ctx.Rng.Chance(0.35))
        {
            var head = w.Residents(s.Id)
                .Where(p => s.Ruler != p.Id && p.House >= 0 && w.Houses[p.House].Head == p.Id)
                .OrderBy(p => p.Id)
                .ToList();
            if (head.Count > 0)
            {
                var leader = ctx.Rng.Pick(head);
                Families.MoveHousehold(w, leader, target.Id);
                s.FamineHouseholdLeft = true;
                string pronoun = leader.Sex == Sex.Male ? "his" : "her";
                ctx.Events.Publish(new HouseholdMigrated(leader.Id, s.Id, target.Id,
                    $"Driven by famine, {leader.Name} of the {w.Houses[leader.House].Name} leads {pronoun} household from {s.Name} to {target.Name} in {w.Map[best].Name}."));
            }
        }
    }

    private static Settlement? Found(TickContext ctx, Settlement from, int region)
    {
        var w = ctx.World;
        var r = w.Map[region];
        var culture = w.Cultures[from.Culture];

        // Somewhere near the heart of the region, not on top of another settlement.
        double spread = Math.Min(0.6, Math.Sqrt(Math.Max(r.AreaKm2, 100)) / 111.0 / 3);
        double lon = r.Lon, lat = r.Lat;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            lon = r.Lon + ctx.Rng.Range(-spread, spread);
            lat = r.Lat + ctx.Rng.Range(-spread, spread);
            double lo = lon, la = lat;
            if (!w.Settlements.Any(t => Math.Abs(t.Lon - lo) < 0.15 && Math.Abs(t.Lat - la) < 0.15)) break;
        }

        string name;
        int tries = 0;
        do name = w.Data.Names.PersonName(culture, Sex.Male, ctx.Rng);
        while (w.Settlements.Any(t => t.Name == name) && ++tries < 20);

        var type = from.Livelihood == Livelihood.Herding ? SettlementType.Camp : SettlementType.Village;
        var s = w.AddSettlement($"founded_{w.Settlements.Count}", name, region, from.Culture, lon, lat, type, from.Livelihood, from.Id);
        var ruler = Families.RaiseHouse(w, ctx.Rng, s, priestly: false);
        s.Ruler = ruler.Id;
        ctx.Events.Publish(new SettlementFounded(s.Id, region, from.Id,
            $"Settlers from {from.Name} found {(type == SettlementType.Camp ? "the camp" : "the village")} of {s.Name} in {r.Name}, led by {ruler.Name}."));
        return s;
    }

    private static void Grow(TickContext ctx, Settlement s)
    {
        if (s.Livelihood != Livelihood.Farming) return;
        var next = s.Type switch
        {
            SettlementType.Village when s.Population >= TownAt => SettlementType.Town,
            SettlementType.Town when s.Population >= CityAt => SettlementType.City,
            _ => s.Type,
        };
        if (next == s.Type) return;
        s.Type = next;
        ctx.Events.Publish(new SettlementGrew(s.Id, $"{s.Name} has grown into a {next.ToString().ToLowerInvariant()}."));
    }

    private static void Abandon(TickContext ctx, Settlement s)
    {
        var w = ctx.World;
        var into = w.ActiveSettlements
            .Where(t => t.Id != s.Id && (t.Region == s.Region || w.Map[s.Region].Neighbours.Contains(t.Region)))
            .OrderByDescending(t => t.Region == s.Region).ThenByDescending(t => t.Population).ThenBy(t => t.Id)
            .FirstOrDefault()
            ?? w.ActiveSettlements.Where(t => t.Id != s.Id)
                .OrderBy(t => (t.Lon - s.Lon) * (t.Lon - s.Lon) + (t.Lat - s.Lat) * (t.Lat - s.Lat)).ThenBy(t => t.Id)
                .FirstOrDefault();
        s.Abandoned = true;
        if (into != null)
        {
            into.Population += s.Population;
            foreach (var p in w.Residents(s.Id).ToList()) p.Settlement = into.Id;
            foreach (var h in w.Houses.Where(h => h.Seat == s.Id)) h.Seat = into.Id;
        }
        s.Population = 0;
        s.Ruler = -1;
        ctx.Events.Publish(new SettlementAbandoned(s.Id, into?.Id ?? -1,
            into != null ? $"{s.Name} is abandoned; its last people go to {into.Name}." : $"{s.Name} is abandoned."));
    }

    private static double Round(double v) => Math.Round(v / 10) * 10;
}
