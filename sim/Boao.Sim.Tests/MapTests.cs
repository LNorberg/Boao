using Boao.Sim.Core;
using Boao.Sim.World;

namespace Boao.Sim.Tests;

public class MapTests
{
    [Fact]
    public void DefaultMapIsEmbeddedAndLoads()
    {
        Assert.Contains("map/regions.json", DataFiles.List());
        var map = WorldMap.LoadDefault();
        Assert.True(map.Regions.Count >= 30);
        Assert.Equal("The Delta", map.Get("delta").Name);
    }

    [Fact]
    public void RegionsSitWhereTheyShould()
    {
        // Generated from real geography: spot-check a few label positions and areas.
        var map = WorldMap.LoadDefault();
        var delta = map.Get("delta");
        Assert.InRange(delta.Lon, 29.5, 32.5);
        Assert.InRange(delta.Lat, 30.0, 31.6);
        var babylon = map.Get("middle_rivers");
        Assert.InRange(babylon.Lon, 42.5, 46.0);
        Assert.InRange(babylon.Lat, 31.5, 34.5);
        Assert.All(map.Regions, r => Assert.True(r.AreaKm2 > 1000, $"{r.Id} has area {r.AreaKm2}"));
        Assert.True(map.Get("rift").AreaKm2 < map.Get("empty_interior").AreaKm2);
    }

    [Fact]
    public void ExpectedNeighboursAreLinked()
    {
        var map = WorldMap.LoadDefault();
        bool Linked(string a, string b) => map.Get(a).Neighbours.Contains(map.Get(b).Index);
        Assert.True(Linked("delta", "upper_river"));
        Assert.True(Linked("hill_country", "rift"));
        Assert.True(Linked("middle_rivers", "southern_marshes"));
        Assert.True(Linked("copper_isle", "cedar_coast"));   // sea link
        Assert.False(Linked("delta", "middle_rivers"));
    }

    [Fact]
    public void DefaultMapIsConnected()
    {
        var map = WorldMap.LoadDefault();
        var seen = new HashSet<int> { 0 };
        var queue = new Queue<int>(seen);
        while (queue.Count > 0)
            foreach (int n in map[queue.Dequeue()].Neighbours)
                if (seen.Add(n)) queue.Enqueue(n);
        Assert.Equal(map.Regions.Count, seen.Count);
    }

    [Fact]
    public void AsymmetricNeighboursAreRejected()
    {
        const string json = """
        { "regions": [
          { "id": "a", "terrain": "plain", "water": "rain", "fertility": 0.5, "moisture": 0.5, "moistureVariance": 0.1, "pos": [0, 0], "neighbours": ["b"] },
          { "id": "b", "terrain": "plain", "water": "rain", "fertility": 0.5, "moisture": 0.5, "moistureVariance": 0.1, "pos": [1, 1], "neighbours": [] }
        ] }
        """;
        var ex = Assert.Throws<InvalidDataException>(() => WorldMap.FromJson(json));
        Assert.Contains("not mirrored", ex.Message);
    }

    [Fact]
    public void UnknownNeighbourIsRejected()
    {
        const string json = """
        { "regions": [
          { "id": "a", "terrain": "plain", "water": "rain", "fertility": 0.5, "moisture": 0.5, "moistureVariance": 0.1, "pos": [0, 0], "neighbours": ["zz"] }
        ] }
        """;
        Assert.Throws<InvalidDataException>(() => WorldMap.FromJson(json));
    }
}
