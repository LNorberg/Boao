using Boao.Sim.Commands;
using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.Systems;

namespace Boao.Sim.Tests;

public class SimulationTests
{
    [Fact]
    public void SameSeedGivesSameHistory()
    {
        var a = new Simulation(123);
        var b = new Simulation(123);
        a.RunYears(500);
        b.RunYears(500);
        Assert.True(a.Ledger.Count > 10);
        Assert.Equal(a.Ledger.ComputeHash(), b.Ledger.ComputeHash());
    }

    [Fact]
    public void DifferentSeedsGiveDifferentHistories()
    {
        var a = new Simulation(1);
        var b = new Simulation(2);
        a.RunYears(200);
        b.RunYears(200);
        Assert.NotEqual(a.Ledger.ComputeHash(), b.Ledger.ComputeHash());
    }

    [Fact]
    public void ReplayFromInputLogReproducesHistory()
    {
        var original = new Simulation(55);
        original.RunYears(20);
        original.Submit(new WeatherCommand("delta", WeatherIntent.WithholdRain, 8));
        original.RunYears(20);
        original.Submit(new WeatherCommand("hill_country", WeatherIntent.SendRain, 4));
        original.RunYears(60);

        var replay = new Simulation(55);
        replay.ScheduleReplay(original.InputLog);
        replay.RunYears(100);

        Assert.Equal(2, original.InputLog.Entries.Count);
        Assert.Equal(original.Ledger.ComputeHash(), replay.Ledger.ComputeHash());
    }

    [Fact]
    public void InvalidCommandIsNotLogged()
    {
        var sim = new Simulation(1);
        sim.Submit(new WeatherCommand("atlantis", WeatherIntent.SendRain, 4));
        sim.Step();
        Assert.Empty(sim.InputLog.Entries);
        Assert.DoesNotContain(sim.Ledger.Entries, e => e is DivineWeather);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void WithholdingRainCausesADivineDrought(ulong seed)
    {
        // Eight seasons is what the game's Withhold button uses; it must work regardless of seed.
        var sim = new Simulation(seed);
        sim.RunYears(5);
        sim.Submit(new WeatherCommand("hill_country", WeatherIntent.WithholdRain, 8));
        sim.RunYears(3);

        int region = sim.World.Map.Get("hill_country").Index;
        bool alreadyInDrought = sim.Ledger.Entries
            .Where(e => e.Tick < SimDate.TicksForYears(5))
            .LastOrDefault(e => e is DroughtBegan d && d.Region == region || e is DroughtEnded x && x.Region == region)
            is DroughtBegan;
        var drought = sim.Ledger.Entries.OfType<DroughtBegan>()
            .FirstOrDefault(d => d.Region == region && d.Tick >= SimDate.TicksForYears(5));

        if (alreadyInDrought)
        {
            // Withholding rain prolongs a natural drought rather than starting a new one.
            Assert.Null(drought);
            Assert.DoesNotContain(sim.Ledger.Entries.OfType<DroughtEnded>(),
                d => d.Region == region && d.Tick < SimDate.TicksForYears(5) + 8);
        }
        else
        {
            Assert.NotNull(drought);
            Assert.Equal(Cause.Divine, drought!.Cause);
        }
    }

    [Fact]
    public void EventsAreStampedWithTheirTick()
    {
        var sim = new Simulation(4);
        sim.RunYears(100);
        long previous = -1;
        foreach (var e in sim.Ledger.Entries)
        {
            Assert.True(e.Tick >= previous);
            previous = e.Tick;
        }
        Assert.IsType<WorldCreated>(sim.Ledger.Entries[0]);
    }

    [Fact]
    public void SystemsRunInPhaseOrder()
    {
        var order = new List<string>();
        var sim = new Simulation(1, systems: new ISimSystem[]
        {
            new Probe("belief", Phase.Belief, order),
            new Probe("climate-a", Phase.Environment, order),
            new Probe("climate-b", Phase.Environment, order),
        });
        sim.Step();
        Assert.Equal(new[] { "climate-a", "climate-b", "belief" }, order);
    }

    [Fact]
    public void SubscribersReceiveEventsByType()
    {
        var sim = new Simulation(2);
        int count = 0;
        sim.Events.Subscribe<SimEvent>(_ => count++);
        sim.RunYears(50);
        Assert.Equal(sim.Ledger.Count, count);
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 30).Select(i => new object[] { (ulong)i });

    private sealed class Probe(string name, Phase phase, List<string> order) : ISimSystem
    {
        public string Name => name;
        public Phase Phase => phase;
        public void Update(TickContext ctx) => order.Add(name);
    }
}
