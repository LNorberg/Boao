using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Archetype detectors (DESIGN.md §6): watch the event stream for histories that have fallen
/// into a familiar shape, score them, and record an Echo with a scripture-style passage in the
/// Chronicle of the place. Nothing here causes anything; it only recognises.
/// <para>
/// v1 detectors are code: Prophet vs. King, Covenant at the Mountain, Succession Schism and
/// Destroyed City. Making them declarative data is later work.
/// </para>
/// </summary>
public sealed class ArchetypeSystem : ISimSystem
{
    public string Name => "archetypes";
    public Phase Phase => Phase.Chronicle;

    private const int JudgementMemoryYears = 20;

    // Each subject echoes each archetype at most once.
    private readonly HashSet<(string, int)> _seen = new();

    // Settlement -> last tick a prophet pronounced judgement on it.
    private readonly Dictionary<int, long> _judged = new();

    // Settlement -> last tick a household or prophet fled it.
    private readonly Dictionary<int, (long Tick, int Person)> _fled = new();

    public void Update(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var e in ctx.Events.ThisTick.ToList())
        {
            switch (e)
            {
                case ReligionEvent { KindId: "interpret.prophecy" } r:
                    var pr = w.Religion.Prophets[r.Prophet];
                    if (pr[Theme.Judgement] > 0.3 || pr.Target == r.Settlement) _judged[r.Settlement] = ctx.Tick;
                    break;
                case ReligionEvent { KindId: "prophet.arose" } r when w.Religion.Prophets[r.Prophet] is { Target: >= 0 } p && p[Theme.Judgement] > 0.3:
                    _judged[p.Target] = ctx.Tick;
                    break;
                case ReligionEvent { KindId: "prophet.executed" or "prophet.repentance" or "prophet.overthrow" } r:
                    ProphetVsKing(ctx, r);
                    break;
                case ReligionEvent { KindId: "movement.adopted" } r:
                    Covenant(ctx, r);
                    break;
                case ReligionEvent { KindId: "movement.schism" } r:
                    SuccessionSchism(ctx, r);
                    break;
                case ReligionEvent { KindId: "movement.departure" or "prophet.exiled" } r:
                    if (r.From >= 0) _fled[r.From] = (ctx.Tick, r.Person);
                    break;
                case HouseholdMigrated h:
                    _fled[h.From] = (ctx.Tick, h.Head);
                    break;
                case SettlementAbandoned a:
                    DestroyedCity(ctx, a.Settlement, abandoned: true, deathShare: 0);
                    break;
                case FamineEnded f:
                    var s = w.Settlements[f.Settlement];
                    double share = f.Deaths / Math.Max(1, s.Population + f.Deaths + f.Emigrants);
                    if (share >= 0.12) DestroyedCity(ctx, f.Settlement, abandoned: false, deathShare: share);
                    break;
            }
        }
    }

    private bool Once(string archetype, int subject) => _seen.Add((archetype, subject));

    private static void Echo(TickContext ctx, string archetype, string title, double strength, string summary,
                             string passage, Settlement s, int person, int prophet, params (string, string)[] vars)
    {
        var w = ctx.World;
        var g = new Grammar(Annals.Rules).With(vars.Append(("city", s.Name)).Append(("date", Annals.Date(w, s, ctx.Tick))).ToArray());
        string text = g.Expand(passage, ctx.Rng);
        strength = Math.Clamp(strength, 0, 1);
        ctx.Events.Publish(new EchoDetected(archetype, title, strength, summary, text, s.Id, person, prophet));
        w.Chronicle.Add(new ChronicleEntry(ctx.Tick, s.Id, text, Echo: true));
        w.Chronicle.Echoes.Add(new EchoRecord(ctx.Tick, archetype, title, strength, summary, text, s.Id, person, prophet));
    }

    // ------------------------------------------------------------------ detectors

    /// <summary>A prophet publicly condemns a ruler, with persecution or royal repentance.</summary>
    private void ProphetVsKing(TickContext ctx, ReligionEvent r)
    {
        var w = ctx.World;
        var prophet = w.Religion.Prophets[r.Prophet];
        double rebuke = Math.Max(prophet[Theme.Judgement], Math.Max(prophet[Theme.Kingship], prophet[Theme.Repentance]));
        if (rebuke < 0.3 || !Once("prophet_vs_king", prophet.Id)) return;
        var p = w.Persons[prophet.Person];
        var s = w.Settlements[r.Settlement];
        var ruler = r.KindId == "prophet.repentance" ? w.Persons[r.Person] : w.PersonOrNull(s.Ruler);
        string god = w.Religion.Deities[prophet.Deity].Name;
        (string outcome, string ending, double bonus) = r.KindId switch
        {
            "prophet.executed" => ("put the prophet to death", "And #ruler# was wroth, and put #prophet# to death; but #his# words were remembered.", 0.3),
            "prophet.repentance" => ("repented", "And #ruler# heard, and tore #rhis# garments, and repented in dust and ashes.", 0.35),
            _ => ("was cast down", "And #ruler# would not hear; and #deity# cast #rhim# down from the throne.", 0.4),
        };
        double strength = 0.2 + 0.3 * rebuke + bonus + (prophet.Origin == ProphetOrigin.True ? 0.15 : 0);
        Echo(ctx, "prophet_vs_king", "the Prophet and the King", strength,
            $"{p.Name} rebuked {ruler?.Name ?? "the ruler"} of {s.Name}, who {outcome}.",
            "#date#, #prophet# came before #ruler#, and #said#, \"Thus says #deity#: #rebuke#\" " + ending,
            s, p.Id, prophet.Id,
            ("prophet", p.Name), ("ruler", ruler?.Name ?? "the king"), ("deity", god),
            ("his", p.Sex == Sex.Male ? "his" : "her"),
            ("rhis", ruler?.Sex == Sex.Female ? "her" : "his"), ("rhim", ruler?.Sex == Sex.Female ? "her" : "him"),
            ("rebuke", prophet[Theme.Kingship] >= prophet[Theme.Judgement] ? "I have rejected you from ruling over my people." : "You have done evil, and I will bring evil upon your house."));
    }

    /// <summary>A group binds itself to a law credited to a god, revealed at a high or holy place.</summary>
    private void Covenant(TickContext ctx, ReligionEvent r)
    {
        var w = ctx.World;
        var m = w.Religion.Movements[r.Movement];
        var prophet = w.Religion.Prophets[m.Founder];
        if (prophet[Theme.Law] < 0.4 && prophet.LawForm == null) return;
        var site = w.Settlements[prophet.CalledAt];
        var terrain = w.Map[prophet.CalledRegion].Terrain;
        bool high = terrain is Terrain.Mountains or Terrain.Hills or Terrain.Plateau;
        if (!high && site.Sanctity < 1) return;
        if (!Once("covenant", m.Id)) return;

        var p = w.Persons[prophet.Person];
        var s = w.Settlements[r.Settlement];
        string god = w.Religion.Deities[prophet.Deity].Name;
        string law = prophet.LawForm ?? "the commandments";
        double strength = 0.4 + 0.3 * prophet[Theme.Law] + (high ? 0.2 : 0) + (prophet.Origin == ProphetOrigin.True ? 0.1 : 0);
        string where = high ? $"the high places of {w.Map[prophet.CalledRegion].Name}" : site.Name;
        Echo(ctx, "covenant", "the Covenant at the Mountain", strength,
            $"{s.Name} bound itself to {law}, given by {god} to {p.Name} in {where}.",
            "#date#, the people of #city# gathered, and #prophet# set before them #law#, which #deity# had given in #where#. And all the people answered together, \"All that #deity# has spoken we will do.\"",
            s, p.Id, prophet.Id, ("prophet", p.Name), ("deity", god), ("law", law), ("where", where));
    }

    /// <summary>The founder dies; family and companions dispute the succession, and the movement splits.</summary>
    private void SuccessionSchism(TickContext ctx, ReligionEvent r)
    {
        var w = ctx.World;
        var prophet = w.Religion.Prophets[r.Prophet];
        if (!Once("schism", prophet.Id)) return;
        var p = w.Persons[prophet.Person];
        var split = w.Religion.Movements[r.Movement];
        var parent = w.Religion.Movements[split.Parent];
        var s = w.Settlements[r.Settlement];
        double people = split.Followers.Sum(kv => kv.Value * w.Settlements[kv.Key].Population)
                      + parent.Followers.Sum(kv => kv.Value * w.Settlements[kv.Key].Population);
        double strength = 0.55 + (people > 2000 ? 0.2 : 0) + (prophet.Origin == ProphetOrigin.True ? 0.15 : 0);
        Echo(ctx, "succession_schism", "the Succession Schism", strength,
            $"After {p.Name}'s death the faithful split between {w.Persons[parent.Leader].Name}, of the prophet's blood, and {w.Persons[split.Leader].Name}, a companion.",
            "And these are the two houses that came of #prophet#: the house of #family#, who said, \"The blood is the mantle,\" and the house of #companion#, who said, \"The word is the mantle.\" And they are divided to this day.",
            s, p.Id, prophet.Id, ("prophet", p.Name), ("family", w.Persons[parent.Leader].Name), ("companion", w.Persons[split.Leader].Name));
    }

    /// <summary>A place condemned by a prophet is destroyed, and a household that left it is spared.</summary>
    private void DestroyedCity(TickContext ctx, int settlement, bool abandoned, double deathShare)
    {
        var w = ctx.World;
        long since = ctx.Tick - JudgementMemoryYears * SimDate.TicksPerYear;
        bool judged = _judged.TryGetValue(settlement, out long when) && when >= since;
        if (!judged || !Once("destroyed_city", settlement)) return;
        var s = w.Settlements[settlement];
        var survivor = _fled.TryGetValue(settlement, out var f) && f.Tick >= since ? w.Persons[f.Person] : null;
        double strength = 0.4 + 0.25 + (survivor != null ? 0.2 : 0) + (abandoned ? 0.2 : Math.Min(0.2, deathShare));
        string fate = abandoned ? "was left desolate" : $"lost {deathShare:P0} of its people to famine";
        string spared = survivor != null ? $"; {survivor.Name} and {(survivor.Sex == Sex.Male ? "his" : "her")} household had gone out of it" : "";
        var place = abandoned && w.Settlements.FirstOrDefault(x => x.IsActive && x.Region == s.Region) is { } near ? near : s;
        Echo(ctx, "destroyed_city", "the Destroyed City", strength,
            $"{s.Name}, condemned by a prophet, {fate}{spared}.",
            survivor != null
                ? "And the word of judgement against #ruin# was fulfilled, and it #fate#. But #survivor# had gone out of it, and was spared, for #he# had heeded the warning."
                : "And the word of judgement against #ruin# was fulfilled, and it #fate#, as the prophet had said.",
            place, survivor?.Id ?? -1, -1,
            ("ruin", s.Name), ("fate", abandoned ? "was laid waste, and none dwelt there" : "was brought low by famine"),
            ("survivor", survivor?.Name ?? ""), ("he", survivor?.Sex == Sex.Female ? "she" : "he"));
    }
}
