using Boao.Sim.Core;

namespace Boao.Sim.Tests;

public class RngTests
{
    [Fact]
    public void SameSeedGivesSameSequence()
    {
        var a = new Rng(42);
        var b = new Rng(42);
        for (int i = 0; i < 1000; i++) Assert.Equal(a.NextULong(), b.NextULong());
    }

    [Fact]
    public void NamedStreamsAreIndependent()
    {
        var a = Rng.ForStream(42, "climate");
        var b = Rng.ForStream(42, "people");
        Assert.NotEqual(a.NextULong(), b.NextULong());
    }

    [Fact]
    public void StableHashNeverChanges()
    {
        // Changing this hash would silently change every seeded history. If this fails,
        // the change was deliberate only if all saved seeds/replays are allowed to break.
        Assert.Equal(0xcbf29ce484222325UL, Rng.StableHash(""));
        Assert.Equal(Rng.StableHash("climate"), Rng.StableHash("climate"));
        Assert.NotEqual(Rng.StableHash("climate"), Rng.StableHash("climatf"));
    }

    [Fact]
    public void NextIntStaysInRangeAndCoversIt()
    {
        var rng = new Rng(1);
        var seen = new bool[7];
        for (int i = 0; i < 10_000; i++)
        {
            int v = rng.NextInt(7);
            Assert.InRange(v, 0, 6);
            seen[v] = true;
        }
        Assert.All(seen, Assert.True);
    }

    [Fact]
    public void NextDoubleIsInUnitInterval()
    {
        var rng = new Rng(3);
        for (int i = 0; i < 10_000; i++) Assert.InRange(rng.NextDouble(), 0.0, 0.9999999999999999);
    }

    [Fact]
    public void StateRoundTrips()
    {
        var rng = new Rng(9);
        rng.NextULong();
        var copy = Rng.FromState(rng.State);
        Assert.Equal(rng.NextULong(), copy.NextULong());
    }
}

public class SimDateTests
{
    [Fact]
    public void RunStartsIn2000Bce() => Assert.Equal("2000 BCE, Spring", new SimDate(0).ToString());

    [Fact]
    public void TicksBeforeTheStartAreEarlierYears()
    {
        Assert.Equal("2001 BCE, Winter", new SimDate(-1).ToString());
        Assert.Equal("2001 BCE, Spring", new SimDate(-4).ToString());
        Assert.Equal("2002 BCE, Winter", new SimDate(-5).ToString());
    }

    [Fact]
    public void SeasonsAdvanceWithinAYear()
    {
        Assert.Equal("2000 BCE, Winter", new SimDate(3).ToString());
        Assert.Equal("1999 BCE, Spring", new SimDate(4).ToString());
    }

    [Fact]
    public void ThereIsNoYearZero()
    {
        Assert.Equal("1 BCE, Spring", SimDate.FromYear(1, bce: true).ToString());
        long oneCe = SimDate.FromYear(1, bce: false).Tick;
        Assert.Equal(SimDate.FromYear(1, bce: true).Tick + SimDate.TicksPerYear, oneCe);
    }

    [Fact]
    public void EndTickIsAfter700Ce()
    {
        Assert.Equal("701 CE, Spring", new SimDate(SimDate.EndTick).ToString());
        Assert.Equal("700 CE, Winter", new SimDate(SimDate.EndTick - 1).ToString());
    }
}
