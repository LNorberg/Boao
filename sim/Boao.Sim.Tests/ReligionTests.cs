using Boao.Sim.Commands;
using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.Systems;
using Boao.Sim.World;

namespace Boao.Sim.Tests;

/// <summary>Gods and belief (M2): cults, interpretation, Presence, prophets, faiths, echoes.</summary>
public class ReligionTests
{
    private static Simulation Run(ulong seed, int years, bool free = false)
    {
        var sim = new Simulation(seed);
        sim.World.Religion.FreePowers = free;
        sim.RunYears(years);
        return sim;
    }

    /// <summary>The adult in a settlement most likely to accept a calling.</summary>
    private static Person Candidate(WorldState w, Settlement s) =>
        w.Residents(s.Id).Where(p => w.IsAdult(p) && s.Ruler != p.Id && p.Prophet < 0)
            .OrderByDescending(p => p[Trait.Courage] + p[Trait.Piety] - p[Trait.Scepticism]).First();

    private static Settlement BiggestTown(WorldState w) =>
        w.ActiveSettlements.Where(s => s.Type == SettlementType.Town).OrderByDescending(s => s.Population).First();

    [Fact]
    public void GodsLoadForEveryCulture()
    {
        var data = WorldData.LoadDefault();
        Assert.True(data.Deities.Count >= 15);
        Assert.All(data.Cultures, c => Assert.Contains(data.Deities, d => d.Worship[c.Index] > 0));
        Assert.All(data.Deities, d => Assert.False(data.Names.IsReserved(d.Name)));
        Assert.All(data.LawForms, f => Assert.NotEmpty(f));
    }

    [Fact]
    public void EmbeddedCanonicalNamesAreReserved()
    {
        var names = WorldData.LoadDefault().Names;
        Assert.True(names.IsReserved("Abramsimon"));
        Assert.True(names.IsReserved("Mosesu"));
        Assert.False(names.IsReserved("Kesalon"));
    }

    [Fact]
    public void EverySettlementStartsWithACultAndAFaith()
    {
        var w = Run(1, 1).World;
        Assert.True(w.Religion.Faiths.Count(f => !f.Extinct) >= 5);
        foreach (var s in w.ActiveSettlements)
        {
            Assert.Equal(1, s.Belief.Devotion.Sum(), 6);
            Assert.True(w.Religion.FaithOf.ContainsKey(s.Id), $"{s.Name} has no faith");
        }
        Assert.All(w.Religion.Presence, p => Assert.InRange(p, BeliefSystem.PresenceFloor * 0.9, BeliefSystem.PresenceCap));
    }

    [Fact]
    public void PowersCostPresenceAndFailWithoutIt()
    {
        var sim = Run(2, 1);
        var w = sim.World;
        var s = BiggestTown(w);
        double before = w.Religion.Presence[s.Region];
        sim.Schedule(sim.Tick, new SignCommand(s.Id));
        sim.Step();
        Assert.True(w.Religion.Presence[s.Region] < before);
        Assert.Contains(sim.Ledger.Entries, e => e is DivineSign);

        w.Religion.Presence[s.Region] = 0;
        int logged = sim.InputLog.Entries.Count;
        sim.Schedule(sim.Tick, new VoiceCommand(Candidate(w, s).Id, Theme.Law));
        sim.Step();
        Assert.Equal(logged, sim.InputLog.Entries.Count);
        Assert.DoesNotContain(sim.Ledger.Entries, e => e is DivineVoice);
    }

    [Fact]
    public void VoiceMakesAProphetWithAMovement()
    {
        var sim = Run(3, 2, free: true);
        var w = sim.World;
        var s = BiggestTown(w);
        var p = Candidate(w, s);
        for (int i = 0; i < 12 && p.Prophet < 0; i++)
        {
            sim.Schedule(sim.Tick, new VoiceCommand(p.Id, Theme.Exclusivity, Theme.Law));
            sim.Step();
        }
        Assert.True(p.Prophet >= 0, $"{p.Name} never accepted the calling");
        var prophet = w.Religion.Prophets[p.Prophet];
        Assert.Equal(ProphetOrigin.True, prophet.Origin);
        Assert.Equal(new[] { Theme.Exclusivity, Theme.Law }, prophet.Sent);
        Assert.True(prophet.Movement >= 0);
        Assert.True(w.Religion.Movements[prophet.Movement].Share(s.Id) > 0);
        Assert.Contains(sim.Ledger.Entries, e => e is ReligionEvent { KindId: "prophet.arose" } r && r.Person == p.Id);
        Assert.True(w.Religion.Deities[prophet.Deity].AttributedDivine > 0);
    }

    [Fact]
    public void SignsAreInterpretedAndCredited()
    {
        var sim = Run(4, 1, free: true);
        var w = sim.World;
        var s = BiggestTown(w);
        for (int i = 0; i < 8; i++)
        {
            sim.Schedule(sim.Tick, new SignCommand(s.Id));
            sim.Step();
        }
        Assert.Contains(sim.Ledger.Entries, e => e is ReligionEvent r && r.KindId.StartsWith("interpret.") && r.Settlement == s.Id);
        Assert.Contains(w.Religion.Deities, d => d.AttributedDivine > 0);
        Assert.NotEmpty(w.Chronicle.Of(s.Id));
    }

    [Fact]
    public void ReplayWithPowersIsExact()
    {
        var original = Run(5, 2, free: true);
        var w = original.World;
        var s = BiggestTown(w);
        original.Schedule(original.Tick, new VoiceCommand(Candidate(w, s).Id, Theme.Judgement, Theme.Repentance));
        original.Schedule(original.Tick + 4, new SignCommand(s.Id));
        original.Schedule(original.Tick + 8, new DreamCommand(w.Settlements[s.Id].Ruler, Theme.Kingship));
        original.RunYears(60);

        var replay = new Simulation(5);
        replay.World.Religion.FreePowers = true;
        replay.ScheduleReplay(original.InputLog);
        replay.StepUntil(original.Tick);
        Assert.Equal(original.Ledger.ComputeHash(), replay.Ledger.ComputeHash());
    }

    [Fact]
    public void TheChronicleNeverRecordsTrueCauses()
    {
        var sim = Run(6, 1, free: true);
        var s = BiggestTown(sim.World);
        for (int i = 0; i < 4; i++)
        {
            sim.Schedule(sim.Tick, new SignCommand(s.Id));
            sim.Schedule(sim.Tick, new WeatherCommand(sim.World.Map.Regions[s.Region].Id, WeatherIntent.WithholdRain, 8));
            sim.RunYears(3);
        }
        sim.RunYears(100);
        Assert.NotEmpty(sim.World.Chronicle.All);
        var bad = sim.World.Chronicle.All.FirstOrDefault(e => e.Text.Contains("player") || e.Text.Contains("Presence") || e.Text.Contains('#'));
        Assert.True(bad == null, bad?.Text);
    }

    [Fact]
    public void MovementSharesStayBounded()
    {
        var w = Run(7, 500).World;
        var held = new Dictionary<int, double>();
        foreach (var m in w.Religion.Movements.Where(m => m.Live))
            foreach (var (sid, share) in m.Followers)
                held[sid] = held.GetValueOrDefault(sid) + share;
        Assert.All(held.Values, v => Assert.InRange(v, 0, 0.9701));
    }

    [Fact]
    public void FaithsArePersistentNotFlickering()
    {
        var sim = Run(8, 600);
        int emerged = sim.Ledger.Entries.Count(e => e.Kind == "faith.emerged");
        Assert.InRange(emerged, 0, 6 * 6); // at most about six a century
        Assert.InRange(sim.World.Religion.Faiths.Count(f => !f.Extinct), 3, 40);
    }

    [Fact]
    public void ProphetsAriseWithoutThePlayerButRarely()
    {
        var sim = Run(9, 600);
        int prophets = sim.World.Religion.Prophets.Count;
        Assert.InRange(prophets, 3, 60);
        Assert.All(sim.World.Religion.Prophets, p => Assert.NotEqual(ProphetOrigin.True, p.Origin));
    }

    [Fact]
    public void HistoryFallsIntoFamiliarShapes()
    {
        var sim = Run(10, 900);
        var echoes = sim.Ledger.Entries.OfType<EchoDetected>().ToList();
        Assert.NotEmpty(echoes);
        Assert.All(echoes, e => Assert.InRange(e.Strength, 0, 1));
        Assert.All(echoes, e => Assert.Contains(sim.World.Chronicle.Of(e.Settlement), c => c.Echo && c.Text == e.Passage));
    }
}
