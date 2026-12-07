using Boao.Sim.Commands;
using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// The Interpretation System (DESIGN.md §5.3). Each notable happening is read by the people it
/// touches: was it divine, which god, why, and what should be done. Priests, the ruler, any
/// prophet present and the common folk each offer a reading; the most persuasive wins, and its
/// consequences change belief. Gods are credited with what they are believed to have done, and
/// that credit is how the player's acts turn into Presence.
/// <para>True causes never leak in: a drought the player caused looks like any drought.</para>
/// </summary>
public sealed class InterpretationSystem : ISimSystem
{
    public string Name => "interpretation";
    public Phase Phase => Phase.Interpretation;

    private enum Valence { Bad, Good, Strange }

    private sealed record Happening(
        string What, string Chronicled, Valence Valence, Domain Domains, double Strangeness, Cause TrueCause,
        IReadOnlyList<Settlement> Affected, double Weight);

    private sealed class Reading
    {
        public required string Kind;
        public required double Score;
        public required int Deity;
        public required string Text;
        public required string Chronicle;
        public required Action Apply;
        public int Speaker = -1;
        public int Prophet = -1;
        public int Movement = -1;
        public Grammar? Grammar;
    }

    public void Update(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var e in ctx.Events.ThisTick.ToList())
        {
            if (e is FamineBegan f) Disillusion(ctx, w.Settlements[f.Settlement]);
            var h = Describe(w, e);
            if (h == null) continue;
            foreach (var s in h.Affected)
                if (s.IsActive) Interpret(ctx, h, s);
        }
        if (ctx.Tick % SimDate.TicksPerYear == 2) Plenty(ctx);
    }

    private static List<Settlement> InRegion(WorldState w, int region) =>
        w.ActiveSettlements.Where(s => s.Region == region).ToList();

    private static Happening? Describe(WorldState w, SimEvent e)
    {
        switch (e)
        {
            case DroughtBegan d:
            {
                var dom = Domain.Storm | Domain.Sky | Domain.Fertility;
                if (w.Map[d.Region].Water == WaterSource.River) dom |= Domain.River;
                return new Happening("drought", "the heavens were shut and no rain fell", Valence.Bad, dom, 0.35, d.TrueCause, InRegion(w, d.Region), 1);
            }
            case DroughtEnded d:
                return new Happening("return of the rains", "the rains returned upon the land", Valence.Good,
                    Domain.Storm | Domain.Sky | Domain.Fertility, 0.25, d.TrueCause, InRegion(w, d.Region), 0.8);
            case RiverFlood f:
                return new Happening("flood", "the river rose and covered the fields", Valence.Bad,
                    Domain.River | Domain.Storm | Domain.Sea, 0.4, f.TrueCause, InRegion(w, f.Region), 0.8);
            case FamineBegan f:
                return new Happening("famine", "there was famine in the land", Valence.Bad, Domain.Fertility | Domain.Herds,
                    0.25, Cause.Nature, new[] { w.Settlements[f.Settlement] }, 1);
            case DivineSign sign:
                var at = w.Settlements[sign.Settlement];
                return new Happening("sign", $"there was seen {SignSeen(sign.What)} the city", Valence.Strange,
                    Domain.Sky | Domain.Sun | Domain.Moon | Domain.Storm, 0.95, Cause.Divine, new[] { at }, 5);
            case SettlementAbandoned a:
                var ruin = w.Settlements[a.Settlement];
                var near = InRegion(w, ruin.Region).Where(s => s.Id != ruin.Id).ToList();
                return new Happening($"ruin of {ruin.Name}", $"{ruin.Name} was laid waste and left empty", Valence.Bad,
                    Domain.Justice | Domain.Death | Domain.War, 0.45, Cause.Human, near, 0.6);
            default:
                return null;
        }
    }

    /// <summary>"a light ... hangs over" becomes "a light ... hanging over", for the Chronicle.</summary>
    private static string SignSeen(string what) => what
        .Replace(" hangs ", " hanging ").Replace(" stands ", " standing ").Replace("fire falls", "fire falling")
        .Replace(" turns ", " turning ").Replace(" circles ", " circling ").Replace(" runs ", " running ");

    // ------------------------------------------------------------------ temperament

    /// <summary>Mysticism and scepticism of a settlement's notable people (0.5 where there are none).</summary>
    internal static (double Mysticism, double Scepticism) Temperament(WorldState w, Settlement s)
    {
        double m = 0, k = 0;
        int n = 0;
        foreach (var p in w.Residents(s.Id))
        {
            if (!w.IsAdult(p)) continue;
            m += p[Trait.Mysticism];
            k += p[Trait.Scepticism];
            n++;
        }
        return n == 0 ? (0.5, 0.5) : (m / n, k / n);
    }

    /// <summary>The god a happening with these domains is credited to here.</summary>
    internal static int DeityFor(WorldState w, Settlement s, Domain domains)
    {
        var dev = s.Belief.Devotion;
        var deities = w.Religion.Deities;
        int best = s.Belief.ChiefDeity();
        double bestScore = -1;
        for (int d = 0; d < dev.Length && d < deities.Count; d++)
        {
            if (dev[d] <= 0) continue;
            double score = dev[d] * (deities[d].Has(domains) ? 1 : 0.15);
            if (score > bestScore) { bestScore = score; best = d; }
        }
        return best;
    }

    // ------------------------------------------------------------------ reading

    private static void Interpret(TickContext ctx, Happening h, Settlement s)
    {
        var w = ctx.World;
        var rel = w.Religion;
        var (myst, scep) = Temperament(w, s);
        double divine = 0.1 + 0.7 * h.Strangeness + 0.6 * (myst - 0.5) - 0.6 * (scep - 0.5) + 0.3 * (s.Fervour - 0.4);
        if (!ctx.Rng.Chance(Math.Clamp(divine, 0.02, 0.98))) return;

        var readings = new List<Reading>();
        int deity = DeityFor(w, s, h.Domains);
        var grammar = new Grammar(Annals.Rules).With(
            ("date", Annals.Date(w, s, ctx.Tick)), ("happening", h.Chronicled), ("city", s.Name),
            ("deity", rel.Deities[deity].Name));

        Folk(readings, w, h, s, deity, ctx.Rng, grammar);
        Priest(readings, w, h, s, deity, grammar);
        Ruler(readings, w, h, s, grammar);
        foreach (var prophet in rel.ActiveProphets.ToList())
            ProphetReading(readings, w, h, s, prophet, grammar);

        foreach (var r in readings) r.Score += 0.12 * ctx.Rng.NextGaussian();
        var win = readings.OrderByDescending(r => r.Score).First();
        win.Apply();

        // Credit: the god is believed to have done this.
        double weight = h.Weight * (0.3 + Math.Min(1.5, s.Population / 40000));
        var god = rel.Deities[win.Deity];
        god.Attributed += weight;
        // The player's act is credited to whichever god wins the reading. A true prophet's word is
        // itself the player's act, so a prophet credited with any event carries that credit too.
        bool playerAct = h.TrueCause == Cause.Divine || (win.Prophet >= 0 && rel.Prophets[win.Prophet].Origin == ProphetOrigin.True);
        if (playerAct) god.AttributedDivine += weight;

        bool big = s.Type >= SettlementType.Town;
        var level = big || win.Prophet >= 0 || h.Valence == Valence.Strange ? Significance.Normal : Significance.Minor;
        ctx.Events.Publish(new ReligionEvent(win.Kind, Cause.Human, level, win.Text,
            Settlement: s.Id, Person: win.Speaker, Prophet: win.Prophet, Movement: win.Movement, Deity: win.Deity));
        w.Chronicle.Add(new ChronicleEntry(ctx.Tick, s.Id, (win.Grammar ?? grammar).Expand(win.Chronicle, ctx.Rng)));
    }

    private static void Folk(List<Reading> readings, WorldState w, Happening h, Settlement s, int deity, Rng rng, Grammar g)
    {
        string god = w.Religion.Deities[deity].Name;
        readings.Add(h.Valence switch
        {
            Valence.Bad => new Reading
            {
                Kind = "interpret.anger", Score = 0.35 + 0.4 * s.Hunger, Deity = deity,
                Text = $"In {s.Name}, the people say the {h.What} is {god}'s anger.",
                Chronicle = "#date#, #happening#. And #people# #said#, \"Surely #deity# is angry with us.\"",
                Apply = () => { s.Belief.AddDevotion(deity, 0.03); s.Fervour += 0.05; },
            },
            Valence.Good => new Reading
            {
                Kind = "interpret.thanks", Score = 0.35, Deity = deity,
                Text = $"In {s.Name}, the people give thanks to {god} for the {h.What}.",
                Chronicle = "#date#, #happening#; and #people# gave thanks to #deity#.",
                Apply = () => { s.Belief.AddDevotion(deity, 0.03); s.Fervour += 0.03; },
            },
            _ => new Reading
            {
                Kind = "interpret.theophany", Score = 0.5 + 0.3 * s.Fervour, Deity = deity,
                Text = $"In {s.Name}, the people say {god} has shown the god's face.",
                Chronicle = "#date#, #happening#. And #people# trembled, and #said#, \"#deity# has shown us the god's face.\"",
                Apply = () => { s.Belief.AddDevotion(deity, 0.05); s.Fervour += 0.12; s.Sanctity += 0.08; },
            },
        });
    }

    private static Person? PriestOf(WorldState w, Settlement s)
    {
        var house = w.Houses.FirstOrDefault(h => h.Priestly && !h.Extinct && h.Seat == s.Id);
        return house != null && w.PersonOrNull(house.Head) is { IsAlive: true } p && p.Settlement == s.Id ? p : null;
    }

    private static void Priest(List<Reading> readings, WorldState w, Happening h, Settlement s, int deity, Grammar g)
    {
        var priest = PriestOf(w, s);
        if (priest == null) return;
        string god = w.Religion.Deities[deity].Name;
        double score = 0.3 + 0.5 * priest[Trait.Charisma] + 0.4 * s.Belief.Devotion[deity];
        readings.Add(h.Valence switch
        {
            Valence.Bad => new Reading
            {
                Kind = "interpret.offerings", Score = score, Deity = deity, Speaker = priest.Id,
                Text = $"In {s.Name}, {priest.Name}, priest of {god}, declares the {h.What} the god's anger at meagre offerings; the people bring more.",
                Chronicle = "#date#, #happening#. And the priests of #deity# #said#, \"#deity# is angry, for the altars are bare.\" And #people# #offer#.",
                Apply = () =>
                {
                    s.Belief.AddDevotion(deity, 0.06);
                    s.Fervour += 0.12;
                    s.Belief[Theme.Sanctuary] += 0.03;
                    s.PromisedBy = deity;
                    s.PromisedTick = w.Tick;
                },
            },
            Valence.Good => new Reading
            {
                Kind = "interpret.accepted", Score = score, Deity = deity, Speaker = priest.Id,
                Text = $"In {s.Name}, the priests of {god} say the {h.What} shows the god has accepted their offerings.",
                Chronicle = "#date#, #happening#; for #deity# had accepted the offerings of #city#.",
                Apply = () => { s.Belief.AddDevotion(deity, 0.05); s.Belief[Theme.Sanctuary] += 0.02; },
            },
            _ => new Reading
            {
                Kind = "interpret.temple", Score = score + 0.1, Deity = deity, Speaker = priest.Id,
                Text = $"In {s.Name}, the priests of {god} say the {h.What} means the god asks for a greater house.",
                Chronicle = "#date#, #happening#. And the priests #said#, \"#deity# asks for a greater house.\" And they built it higher.",
                Apply = () => { s.Belief.AddDevotion(deity, 0.04); s.Belief[Theme.Sanctuary] += 0.06; s.Sanctity += 0.1; },
            },
        });
    }

    private static void Ruler(List<Reading> readings, WorldState w, Happening h, Settlement s, Grammar g)
    {
        if (w.PersonOrNull(s.Ruler) is not { IsAlive: true } ruler) return;
        int deity = s.Belief.ChiefDeity();
        string god = w.Religion.Deities[deity].Name;
        string title = w.RulerTitle(s, ruler);
        double score = 0.3 + 0.5 * ruler[Trait.Charisma] + 0.15 * ruler[Trait.Cunning] + 0.25 * s.Belief[Theme.Kingship];
        var grammar = g.With(("ruler", ruler.Name));
        readings.Add(h.Valence switch
        {
            Valence.Bad => new Reading
            {
                Kind = "interpret.curse", Grammar = grammar, Score = score - 0.25, Deity = deity, Speaker = ruler.Id,
                Text = $"{title} {ruler.Name} of {s.Name} declares the {h.What} the work of enemies' curses, not the anger of {god}.",
                Chronicle = "#date#, #happening#. And #ruler# #said#, \"This is the work of our enemies' curses.\"",
                Apply = () => { s.Belief[Theme.Kingship] += 0.02; s.Fervour -= 0.02; },
            },
            Valence.Good => new Reading
            {
                Kind = "interpret.blessing", Grammar = grammar, Score = score, Deity = deity, Speaker = ruler.Id,
                Text = $"{title} {ruler.Name} proclaims the {h.What} {god}'s blessing on the reign.",
                Chronicle = "#date#, #happening#, and all knew that #deity# loved #ruler#.",
                Apply = () => { s.Belief[Theme.Kingship] += 0.05; s.Belief.AddDevotion(deity, 0.02); },
            },
            _ => new Reading
            {
                Kind = "interpret.favour", Grammar = grammar, Score = score, Deity = deity, Speaker = ruler.Id,
                Text = $"{title} {ruler.Name} proclaims the {h.What} a mark of {god}'s favour on the throne of {s.Name}.",
                Chronicle = "#date#, #happening#. And #ruler# #said#, \"#deity# has set a mark upon my house.\"",
                Apply = () => { s.Belief[Theme.Kingship] += 0.06; s.Sanctity += 0.05; },
            },
        });
    }

    private static readonly Dictionary<Theme, string> Oracles = new()
    {
        [Theme.Judgement] = "Thus says #deity#: because of your wickedness I have done this.",
        [Theme.Exclusivity] = "Thus says #deity#: you went after other gods, therefore I have done this.",
        [Theme.Justice] = "Thus says #deity#: you ground the faces of the poor, therefore I have done this.",
        [Theme.Kingship] = "Thus says #deity#: because of the sins of #ruler# I have done this.",
        [Theme.Repentance] = "Return to #deity#, and you will be spared.",
        [Theme.Hope] = "Do not fear; #deity# will deliver you.",
        [Theme.Purity] = "You have defiled what is holy; be clean, and #deity# will relent.",
        [Theme.Law] = "Keep the commandments of #deity#, and this will pass from you.",
        [Theme.Departure] = "Rise up and leave this place, as #deity# has said.",
    };

    private static void ProphetReading(List<Reading> readings, WorldState w, Happening h, Settlement s, Prophet prophet, Grammar g)
    {
        var p = w.Persons[prophet.Person];
        bool here = p.Settlement == s.Id;
        bool aimed = prophet.Target == s.Id;
        if (!p.IsAlive || prophet.Movement < 0 || (!here && !aimed && w.Religion.Movements[prophet.Movement].Share(s.Id) < 0.05)) return;
        if (prophet.Stage == ProphetStage.Imprisoned && !here) return;

        var movement = w.Religion.Movements[prophet.Movement];
        string god = w.Religion.Deities[prophet.Deity].Name;
        var theme = prophet.MainTheme();
        double share = movement.Share(s.Id);
        double score = 0.1 + 0.6 * p[Trait.Charisma] + 0.8 * share + (here ? 0.1 : 0);
        if (h.Valence == Valence.Bad)
        {
            score += 0.5 * s.Hunger;
            if (aimed && (prophet[Theme.Judgement] > 0.3 || prophet[Theme.Repentance] > 0.3)) score += 0.5; // the prophecy is fulfilled
        }
        if (h.Valence == Valence.Strange && here) score += 0.5;

        var ruler = w.PersonOrNull(s.Ruler);
        var grammar = g.With(("deity", god), ("prophet", p.Name), ("ruler", ruler?.Name ?? "the rulers"));
        string oracle = h.Valence switch
        {
            Valence.Bad => Oracles.TryGetValue(theme, out var o) ? o : "This is the hand of #deity#.",
            Valence.Good => "#deity# has heard the cry of the faithful.",
            _ => "#deity# has sent me, and this is the sign.",
        };
        string claim = h.Valence switch
        {
            Valence.Bad => $"the {h.What} is the word of {god}: {Themes.Gist(theme)}",
            Valence.Good => $"{god} has heard the faithful",
            _ => $"the {h.What} proves {god} has sent {(p.Sex == Sex.Male ? "him" : "her")}",
        };
        double gain = (h.Valence == Valence.Bad ? 0.05 : 0.03) + (h.Valence == Valence.Strange && here ? 0.12 : 0);
        readings.Add(new Reading
        {
            Kind = "interpret.prophecy", Score = score, Deity = prophet.Deity, Speaker = p.Id, Prophet = prophet.Id, Movement = movement.Id,
            Text = $"In {s.Name}, the prophet {p.Name} cries that {claim}.",
            Chronicle = "#date#, #happening#. And #prophet# stood in the gate and #said#, \"" + oracle + "\"",
            Grammar = grammar,
            Apply = () =>
            {
                movement.Followers[s.Id] = Math.Min(0.95, share + gain * (0.6 + p[Trait.Charisma]));
                s.Belief.AddDevotion(prophet.Deity, 0.03);
                s.Belief[theme] += 0.02;
                s.Fervour += 0.08;
                if (h.Valence == Valence.Strange) s.Sanctity += 0.1;
            },
        });
    }

    // ------------------------------------------------------------------ material feedback

    /// <summary>Famine soon after the priests promised the god's favour: some turn away from that god.</summary>
    private static void Disillusion(TickContext ctx, Settlement s)
    {
        var w = ctx.World;
        if (s.PromisedBy < 0 || ctx.Tick - s.PromisedTick > 3 * SimDate.TicksPerYear) return;
        int deity = s.PromisedBy;
        s.PromisedBy = -1;
        if (!ctx.Rng.Chance(0.6)) return;
        var b = s.Belief;
        if (deity < b.Devotion.Length) b.Devotion[deity] = Math.Max(0, b.Devotion[deity] - 0.1);
        b.Normalise();
        s.Fervour -= 0.1;
        string god = w.Religion.Deities[deity].Name;
        var level = s.Type >= SettlementType.Town ? Significance.Normal : Significance.Minor;
        ctx.Events.Publish(new ReligionEvent("interpret.disillusion", Cause.Human, level,
            $"In {s.Name}, the offerings to {god} did not avert famine; many turn away from {god}.", Settlement: s.Id, Deity: deity));
        var g = new Grammar(Annals.Rules).With(("date", Annals.Date(w, s, ctx.Tick)), ("deity", god));
        w.Chronicle.Add(new ChronicleEntry(ctx.Tick, s.Id,
            g.Expand("#date#, though they had filled the house of #deity# with gifts, there was famine; and many turned away from #deity#.", ctx.Rng)));
    }

    /// <summary>
    /// Good years quietly reinforce the gods of the harvest. Rain the player sent counts as the
    /// player's act, unknowingly credited to those gods.
    /// </summary>
    private static void Plenty(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var s in w.ActiveSettlements)
        {
            if (s.Hunger > 0.01 || s.Food < s.Population * 2.5) continue;
            int deity = DeityFor(w, s, Domain.Fertility | Domain.Storm | Domain.River);
            s.Belief.AddDevotion(deity, 0.004);
            double weight = 0.05 * (0.3 + Math.Min(1.5, s.Population / 40000));
            var god = w.Religion.Deities[deity];
            god.Attributed += weight;
            if (w.Climate.Forcing[s.Region] > 0) god.AttributedDivine += weight * 4;
        }
    }
}
