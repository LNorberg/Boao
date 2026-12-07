using Boao.Sim.Commands;
using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Tests;

/// <summary>The living world (M1): settlements, economy, named people and their families.</summary>
public class WorldTests
{
    private static Simulation Run(ulong seed, int years)
    {
        var sim = new Simulation(seed);
        sim.RunYears(years);
        return sim;
    }

    [Fact]
    public void DefaultWorldDataLoads()
    {
        var data = WorldData.LoadDefault();
        Assert.True(data.Cultures.Count >= 8);
        Assert.True(data.Settlements.Count >= 80);
        Assert.Equal(data.Settlements.Count, data.Settlements.Select(s => s.Id).Distinct().Count());
        foreach (var s in data.Settlements)
        {
            Assert.InRange(s.Region, 0, data.Map.Regions.Count - 1);
            Assert.InRange(s.Culture, 0, data.Cultures.Count - 1);
        }
    }

    [Fact]
    public void WorldIsPopulatedAtTheStart()
    {
        var sim = Run(1, 1);
        var w = sim.World;
        Assert.Equal(WorldData.LoadDefault().Settlements.Count, w.Settlements.Count(s => s.FoundedTick == 0));
        Assert.All(w.ActiveSettlements, s => Assert.True(s.Population > 0));
        Assert.True(w.Active.Count > 500);
        Assert.Contains(sim.Ledger.Entries, e => e.Kind == "world.populated");
    }

    [Theory]
    [InlineData(3UL)]
    [InlineData(11UL)]
    public void PopulationAndNamedPeopleStayBounded(ulong seed)
    {
        var sim = new Simulation(seed);
        double start = 0;
        for (int century = 0; century < 8; century++)
        {
            sim.RunYears(100);
            var w = sim.World;
            double pop = w.ActiveSettlements.Sum(s => s.Population);
            if (century == 0) start = pop;
            Assert.InRange(pop, start * 0.5, start * 2);
            Assert.InRange(w.Active.Count, 500, 4000);
            Assert.InRange(w.ActiveSettlements.Count(), 40, 400);
        }
    }

    [Fact]
    public void EveryActiveSettlementHasALivingResidentRuler()
    {
        var sim = new Simulation(5);
        for (int i = 0; i < 6; i++)
        {
            sim.RunYears(50);
            var w = sim.World;
            foreach (var s in w.ActiveSettlements)
            {
                var ruler = w.PersonOrNull(s.Ruler);
                Assert.NotNull(ruler);
                Assert.True(ruler!.IsAlive, $"{s.Name}'s ruler {ruler.Name} is not alive");
                Assert.Equal(s.Id, ruler.Settlement);
            }
        }
    }

    [Fact]
    public void FamilyRecordsAreConsistent()
    {
        var w = Run(9, 300).World;
        foreach (var p in w.Persons)
        {
            foreach (int cid in p.Children)
            {
                var c = w.Persons[cid];
                Assert.True(c.Father == p.Id || c.Mother == p.Id);
                Assert.True(c.BirthTick >= p.BirthTick + 12 * SimDate.TicksPerYear, $"{p.Name} was too young to be {c.Name}'s parent");
            }
            foreach (int parent in new[] { p.Father, p.Mother })
                if (parent >= 0) Assert.Contains(p.Id, w.Persons[parent].Children);

            if (p.Mother >= 0 && w.Persons[p.Mother].Status == PersonStatus.Dead)
                Assert.True(w.Persons[p.Mother].EndTick >= p.BirthTick, $"{p.Name} was born after their mother died");

            if (p.IsAlive && p.Spouse >= 0)
            {
                var spouse = w.Persons[p.Spouse];
                Assert.True(spouse.IsAlive, $"{p.Name} is married to {spouse.Name}, who is {spouse.Status}");
                Assert.Equal(p.Id, spouse.Spouse);
                Assert.NotEqual(p.Sex, spouse.Sex);
                Assert.False(w.CloseKin(p, spouse), $"{p.Name} married close kin {spouse.Name}");
            }
            if (!p.IsAlive) Assert.True(p.EndTick >= p.BirthTick);
        }

        // Active holds exactly the living, in ascending order.
        Assert.Equal(w.Persons.Where(p => p.IsAlive).Select(p => p.Id), w.Active);
    }

    [Fact]
    public void ReservedNamesAreNeverGiven()
    {
        var w = Run(13, 400).World;
        var names = w.Data.Names;
        Assert.DoesNotContain(w.Persons, p => names.IsReserved(p.Name));
        Assert.True(names.IsReserved("Moses"));
    }

    [Fact]
    public void RulersSucceedAndHousesRiseAndFall()
    {
        var sim = Run(21, 300);
        var kinds = sim.Ledger.Entries.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count());
        Assert.True(kinds.GetValueOrDefault("ruler.succeeded") > 50);
        Assert.True(kinds.GetValueOrDefault("person.married") > 100);
        Assert.True(kinds.GetValueOrDefault("person.born") > 100);
        Assert.True(kinds.GetValueOrDefault("house.extinct") > 0);
        Assert.True(kinds.GetValueOrDefault("house.rose") > 0);
    }

    [Fact]
    public void WithheldRainBringsFamineAndFlight()
    {
        var sim = new Simulation(17);
        sim.World.Religion.FreePowers = true;
        sim.RunYears(20);
        var w = sim.World;
        // The farming region with the most people.
        var region = w.ActiveSettlements.Where(s => s.Livelihood == Livelihood.Farming)
            .GroupBy(s => s.Region).OrderByDescending(g => g.Sum(s => s.Population)).First().Key;
        var mapRegion = w.Map.Regions[region];
        var inRegion = w.ActiveSettlements.Where(s => s.Region == region).Select(s => s.Id).ToHashSet();

        int from = sim.Ledger.Count;
        for (int year = 0; year < 12; year++)
        {
            sim.Schedule(sim.Tick, new WeatherCommand(mapRegion.Id, WeatherIntent.WithholdRain, 4));
            sim.RunYears(1);
        }

        var after = sim.Ledger.Entries.Skip(from).ToList();
        Assert.Contains(after, e => e is FamineBegan f && inRegion.Contains(f.Settlement));
        Assert.Contains(after, e => e is MigrationBegan m && inRegion.Contains(m.From));
    }

    [Fact]
    public void SnapshotListsSettlements()
    {
        var sim = Run(2, 50);
        var snap = sim.CreateSnapshot();
        Assert.Equal(sim.World.Settlements.Count, snap.Settlements.Length);
        Assert.All(snap.Settlements.Where(s => !s.Abandoned), s => Assert.False(string.IsNullOrEmpty(s.RulerName)));
        Assert.Equal(sim.World.Active.Count, snap.LivingNamed);
    }
}
