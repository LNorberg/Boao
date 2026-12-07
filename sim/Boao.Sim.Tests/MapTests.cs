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
        Assert.True(map.Regions.Count >= 20);
        Assert.Equal("The Delta", map.Get("delta").Name);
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
