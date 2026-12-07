using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Populates the hand-authored starting world (c. 2000 BCE): settlements from data, aggregate
/// populations from region capacity, and the notable houses of each settlement.
/// </summary>
internal static class WorldSetup
{
    /// <summary>Starting population as a share of regional capacity.</summary>
    public const double StartingShare = 0.55;

    public static void Populate(WorldState w, EventBus events, Rng rng)
    {
        foreach (var d in w.Data.Settlements)
            w.AddSettlement(d.Id, d.Name, d.Region, d.Culture, d.Lon, d.Lat, d.Type, d.Livelihood);

        // Share each region's capacity among its settlements: cities hold more than villages.
        foreach (var region in w.Map.Regions)
        {
            var here = w.Settlements.Where(s => s.Region == region.Index).ToList();
            Distribute(here.Where(s => s.Livelihood == Livelihood.Farming).ToList(), region.FarmCapacity, rng);
            Distribute(here.Where(s => s.Livelihood == Livelihood.Herding).ToList(), region.HerdCapacity, rng);
        }

        foreach (var s in w.Settlements)
        {
            var ruler = Families.RaiseHouse(w, rng, s, priestly: false);
            s.Ruler = ruler.Id;
            s.RulerSince = -Families.Years(rng.Range(0, Math.Max(0, w.AgeYears(ruler) - 18)));
            int others = s.Livelihood == Livelihood.Herding ? 1 : 1 + Math.Min(3, (int)(s.Population / 60000));
            for (int k = 0; k < others; k++)
                Families.RaiseHouse(w, rng, s, priestly: k == 0 && s.Type != SettlementType.Camp);
        }

        BeliefSystem.Setup(w, rng);

        long people = (long)w.Settlements.Sum(s => s.Population);
        events.Publish(new WorldPopulated(w.Settlements.Count, people, w.Active.Count,
            $"{w.Settlements.Count} settlements, about {people:N0} people; {w.Active.Count} of them notable enough to be named."));
    }

    private static void Distribute(List<Settlement> settlements, double capacity, Rng rng)
    {
        if (settlements.Count == 0) return;
        double total = Math.Max(capacity * StartingShare * rng.Range(0.85, 1.15), 300 * settlements.Count);
        double weights = settlements.Sum(Weight);
        foreach (var s in settlements)
        {
            s.Population = Math.Round(total * Weight(s) / weights);
            s.Food = s.Population * 2;
        }
    }

    private static double Weight(Settlement s) => s.Type switch
    {
        SettlementType.City => 10,
        SettlementType.Town => 3,
        _ => 1,
    };
}
