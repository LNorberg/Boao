using Boao.Sim.Commands;
using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Prophets and their movements (DESIGN.md §5.4): calling, proclamation, opposition, crisis,
/// outcome, and the afterlife of the message. Prophets arise from the player's Voice and
/// Dreams (true), from hard times read as revelation (sincere), and from ambition (political).
/// </summary>
public sealed class ProphetSystem : ISimSystem
{
    public string Name => "prophets";
    public Phase Phase => Phase.Belief;

    public const double AdoptAt = 0.6;

    public void Update(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var e in ctx.Events.ThisTick.ToList())
        {
            switch (e)
            {
                case DivineVoice v:
                    var themes = new List<Theme> { v.First };
                    if (v.Second is { } second) themes.Add(second);
                    Calling(ctx, w.Persons[v.Person], themes, ProphetOrigin.True, sentByPlayer: true);
                    break;
                case DivineDream d:
                    Dream(ctx, w.Persons[d.Person], d.Theme);
                    break;
                case PersonDied died when w.Persons[died.Person].Prophet >= 0:
                    Afterlife(ctx, w.Religion.Prophets[w.Persons[died.Person].Prophet]);
                    break;
                case FamineBegan f:
                    Sincere(ctx, w.Settlements[f.Settlement], 0.004);
                    break;
                case RulerSucceeded r when r.NewDynasty && w.Settlements[r.Settlement].Type >= SettlementType.Town:
                    Political(ctx, w.Settlements[r.Settlement]);
                    break;
            }
        }

        _held = HeldShares(w);
        foreach (var prophet in w.Religion.Prophets.Where(p => p.Active).ToList())
        {
            if (!w.Persons[prophet.Person].IsAlive) continue;
            Proclaim(ctx, prophet);
            Journey(ctx, prophet);
        }
        foreach (var m in w.Religion.Movements.Where(m => m.Live).ToList()) Diffuse(ctx, m);

        if (ctx.Tick % SimDate.TicksPerYear == 3)
        {
            foreach (var s in w.ActiveSettlements.ToList())
                if (ctx.Rng.Chance(0.00008)) Sincere(ctx, s, 1);
            foreach (var prophet in w.Religion.Prophets.Where(p => p.Active).ToList())
            {
                if (!w.Persons[prophet.Person].IsAlive) continue;
                Oppose(ctx, prophet);
                Departure(ctx, prophet);
                if (prophet.Active) Obscurity(ctx, prophet);
            }
            foreach (var m in w.Religion.Movements.Where(m => m.Live).ToList())
            {
                UpdateMomentum(w, m);
                Disciples(ctx, m);
                Spread(ctx, m);
                Adopt(ctx, m);
                Dissolve(ctx, m);
            }
        }
    }

    private static string He(Person p) => p.Sex == Sex.Male ? "he" : "she";
    private static string His(Person p) => p.Sex == Sex.Male ? "his" : "her";
    private static Significance Level(Settlement s, Significance big, Significance small) => s.Type >= SettlementType.Town ? big : small;

    private static double FollowersPeople(WorldState w, Movement m) =>
        m.Followers.Sum(kv => kv.Value * w.Settlements[kv.Key].Population);

    private static void Chronicle(TickContext ctx, Settlement s, string template, params (string, string)[] vars)
    {
        var w = ctx.World;
        var g = new Grammar(Annals.Rules).With(vars.Append(("date", Annals.Date(w, s, ctx.Tick))).Append(("city", s.Name)).ToArray());
        w.Chronicle.Add(new ChronicleEntry(ctx.Tick, s.Id, g.Expand(template, ctx.Rng)));
    }

    // ------------------------------------------------------------------ calling

    private static void Dream(TickContext ctx, Person p, Theme theme)
    {
        var w = ctx.World;
        var s = w.Settlements[p.Settlement];
        double tell = 0.25 + 0.5 * p[Trait.Mysticism] + 0.2 * p[Trait.Piety];
        if (ctx.Rng.Chance(tell))
        {
            bool ruler = s.Ruler == p.Id;
            s.Belief[theme] += ruler ? 0.06 : 0.03;
            s.Fervour += 0.03;
            ctx.Events.Publish(new ReligionEvent("dream.told", Cause.Human, ruler ? Significance.Normal : Significance.Minor,
                $"{p.Name} of {s.Name} tells of a dream: \"{Themes.Gist(theme)}\".", Settlement: s.Id, Person: p.Id));
            Chronicle(ctx, s, "#date#, #dreamer# dreamed a dream, and in the morning #said#, \"#gist#.\"",
                ("dreamer", p.Name), ("gist", BeliefSystem.Capitalise(Themes.Gist(theme))));
        }
        // Repeated dreams can make a prophet.
        bool repeated = p.Dreams >= 3 || (p.Dreams >= 2 && p[Trait.Mysticism] + p[Trait.Piety] > 1.1);
        if (repeated && p.Prophet < 0) Calling(ctx, p, new List<Theme> { theme }, ProphetOrigin.True, sentByPlayer: true, viaDreams: true);
    }

    /// <summary>A sincere prophet: hard times read as revelation by a mystic.</summary>
    private static void Sincere(TickContext ctx, Settlement s, double chancePerCandidate)
    {
        var w = ctx.World;
        foreach (var p in w.Residents(s.Id).Where(p => w.IsAdult(p) && p.Prophet < 0 && s.Ruler != p.Id).ToList())
        {
            if (p[Trait.Mysticism] + p[Trait.Piety] < 1.25 || !ctx.Rng.Chance(chancePerCandidate)) continue;
            var themes = new List<Theme>();
            themes.Add(p[Trait.Zeal] > p[Trait.Compassion] ? (s.Hunger > 0.1 ? Theme.Judgement : Theme.Purity)
                                                             : (s.Hunger > 0.1 ? Theme.Repentance : Theme.Justice));
            var second = (p[Trait.Piety] > 0.7 ? Theme.Exclusivity : p[Trait.Compassion] > 0.7 ? Theme.Hope : Theme.Law);
            if (second != themes[0]) themes.Add(second);
            Calling(ctx, p, themes, ProphetOrigin.Sincere, sentByPlayer: false);
            return;
        }
    }

    /// <summary>A political prophet: an ambitious noble claims the gods reject the new dynasty.</summary>
    private static void Political(TickContext ctx, Settlement s)
    {
        var w = ctx.World;
        if (!ctx.Rng.Chance(0.08)) return;
        var p = w.Residents(s.Id)
            .Where(p => w.IsAdult(p) && p.Prophet < 0 && s.Ruler != p.Id && p[Trait.Ambition] + p[Trait.Cunning] > 1.3)
            .OrderByDescending(p => p[Trait.Ambition] + p[Trait.Cunning]).ThenBy(p => p.Id).FirstOrDefault();
        if (p != null) Calling(ctx, p, new List<Theme> { Theme.Kingship, Theme.Judgement }, ProphetOrigin.Political, sentByPlayer: false);
    }

    private static void Calling(TickContext ctx, Person p, List<Theme> sent, ProphetOrigin origin, bool sentByPlayer, bool viaDreams = false)
    {
        var w = ctx.World;
        var rel = w.Religion;
        var s = w.Settlements[p.Settlement];
        if (p.Prophet >= 0 && rel.Prophets[p.Prophet] is { Active: true } existing)
        {
            foreach (var t in sent) existing.Themes[(int)t] = Math.Min(1, existing.Themes[(int)t] + 0.4);
            return;
        }
        if (p.Prophet >= 0) return; // once a prophet, always remembered as one

        if (origin == ProphetOrigin.True && !viaDreams)
        {
            double accept = 0.35 + 0.35 * p[Trait.Courage] + 0.3 * p[Trait.Piety] - 0.25 * p[Trait.Scepticism] + 0.15 * p.CallingsRefused;
            if (!ctx.Rng.Chance(accept))
            {
                p.CallingsRefused++;
                ctx.Events.Publish(new ReligionEvent("calling.refused", Cause.Human, Significance.Normal,
                    p[Trait.Courage] < 0.4
                        ? $"{p.Name} of {s.Name} hears the voice, is afraid, and flees from it."
                        : $"{p.Name} of {s.Name} hears the voice and tells no one.",
                    Settlement: s.Id, Person: p.Id));
                return;
            }
        }

        var prophet = new Prophet
        {
            Id = rel.Prophets.Count, Person = p.Id, Origin = origin, CalledTick = ctx.Tick, CalledAt = s.Id, CalledRegion = s.Region,
        };
        if (sentByPlayer) prophet.Sent.AddRange(sent);
        for (int i = 0; i < sent.Count; i++) prophet.Themes[(int)sent[i]] = i == 0 ? 1 : 0.8;
        Distort(prophet, p, ctx.Rng);
        if (prophet[Theme.Law] > 0.3)
        {
            var forms = w.Data.LawForms[p.Culture];
            prophet.LawForm = forms[ctx.Rng.NextInt(forms.Length)];
        }
        prophet.Deity = ChooseDeity(ctx, p, s, prophet);
        prophet.Target = ChooseTarget(w, s, prophet);
        prophet.Stage = ProphetStage.Proclaiming;
        prophet.StageTick = ctx.Tick;
        rel.Prophets.Add(prophet);
        p.Prophet = prophet.Id;
        if (origin == ProphetOrigin.True)
        {
            s.Sanctity += 0.3;
            // The revelation itself is credited to the prophet's god.
            rel.Deities[prophet.Deity].Attributed += 3;
            rel.Deities[prophet.Deity].AttributedDivine += 3;
        }

        var movement = Found(ctx, prophet, p, s);
        prophet.Movement = movement.Id;
        p.Follows = movement.Id;

        string god = rel.Deities[prophet.Deity].Name;
        string said = string.Join(" and ", Enumerable.Range(0, Themes.Count).Where(i => prophet.Themes[i] >= 0.35)
            .OrderByDescending(i => prophet.Themes[i]).Take(3).Select(i => $"\"{Themes.Gist((Theme)i)}\""));
        string law = prophet.LawForm != null ? $", and gives {prophet.LawForm}" : "";
        string meant = sentByPlayer ? $" (you said {string.Join(" and ", prophet.Sent.Select(t => $"\"{Themes.Gist(t)}\""))})" : "";
        string kind = origin switch
        {
            ProphetOrigin.True => "",
            ProphetOrigin.Sincere => ", believing hard times a revelation,",
            _ => ", seeing advantage in it,",
        };
        ctx.Events.Publish(new ReligionEvent("prophet.arose", Cause.Human, origin == ProphetOrigin.True ? Significance.Major : Significance.Normal,
            $"{p.Name} of {s.Name}{kind} begins to prophesy in the name of {god}: {said}{law}.{meant}",
            Settlement: s.Id, Person: p.Id, Prophet: prophet.Id, Movement: movement.Id, Deity: prophet.Deity));

        var father = w.PersonOrNull(p.Father);
        Chronicle(ctx, s, "#date#, the word of #deity# came to #prophet##parent#, saying, \"#gist#.\"",
            ("deity", god), ("prophet", p.Name),
            ("parent", father != null ? $", {(p.Sex == Sex.Male ? "son" : "daughter")} of {father.Name}" : ""),
            ("gist", BeliefSystem.Capitalise(Themes.Gist(prophet.MainTheme()))));
    }

    /// <summary>
    /// The recipient bends the message (DESIGN.md §5.4): zeal hardens it, compassion softens it,
    /// ambition turns it toward themselves, mysticism widens it.
    /// </summary>
    private static void Distort(Prophet prophet, Person p, Rng rng)
    {
        var t = prophet.Themes;
        double zeal = p[Trait.Zeal], mercy = p[Trait.Compassion], ambition = p[Trait.Ambition], myst = p[Trait.Mysticism];
        foreach (var hard in new[] { Theme.Judgement, Theme.Exclusivity, Theme.Purity })
            if (t[(int)hard] > 0) t[(int)hard] *= 1 + 0.5 * zeal;
        if (zeal > 0.6) t[(int)Theme.Judgement] += 0.3 * zeal;

        double judgement = t[(int)Theme.Judgement];
        t[(int)Theme.Judgement] -= judgement * 0.4 * mercy;
        t[(int)Theme.Repentance] += judgement * 0.3 * mercy;
        t[(int)Theme.Hope] += judgement * 0.2 * mercy;
        if (mercy > 0.6) t[(int)Theme.Justice] += 0.2 * mercy;

        if (ambition > 0.6) t[(int)Theme.Kingship] += 0.4 * ambition;
        if (myst > 0.6) { t[(int)Theme.Universality] += 0.15 * myst; t[(int)Theme.Hope] += 0.1 * myst; }
        for (int i = 0; i < t.Length; i++) t[i] = Math.Max(0, t[i] + 0.04 * rng.NextGaussian());

        double max = t.Max();
        for (int i = 0; i < t.Length; i++) t[i] = Math.Clamp(t[i] / max, 0, 1);
    }

    private static int ChooseDeity(TickContext ctx, Person p, Settlement s, Prophet prophet)
    {
        var w = ctx.World;
        var rel = w.Religion;
        double radical = Math.Max(prophet[Theme.Exclusivity], prophet[Theme.Universality]);
        double newGod = radical < 0.5 ? 0 : 0.3 + 0.4 * p[Trait.Mysticism] - 0.3 * s.Belief.Devotion.Max();
        if (ctx.Rng.Chance(newGod))
        {
            var father = w.PersonOrNull(p.Father);
            string name = father != null ? $"the God of {father.Name}" : $"the God of {p.Name}";
            if (rel.Deities.Any(d => d.Name == name)) name = $"the God of {p.Name}";
            var deity = new Deity
            {
                Id = rel.Deities.Count, Name = name, Epithet = "who spoke to " + p.Name, Domains = Domain.Sky | Domain.Justice,
                Transcendence = 0.85, Personal = 0.9, Morality = 0.85, Revealer = prophet.Id, FirstTick = ctx.Tick,
            };
            rel.Deities.Add(deity);
            foreach (var x in w.Settlements) x.Belief.EnsureDeities(rel.Deities.Count);
            return deity.Id;
        }
        // Otherwise the god of the place who most cares about people and conduct.
        var dev = s.Belief.Devotion;
        int best = s.Belief.ChiefDeity();
        double bestScore = -1;
        for (int d = 0; d < dev.Length && d < rel.Deities.Count; d++)
        {
            if (dev[d] <= 0) continue;
            var g = rel.Deities[d];
            double score = dev[d] * (0.5 + g.Personal + 0.5 * g.Morality) * (1 + 2 * g.DivineShare);
            if (score > bestScore) { bestScore = score; best = d; }
        }
        return best;
    }

    /// <summary>Judgement and Kingship go to the seat of power: the largest town of the region, or home.</summary>
    private static int ChooseTarget(WorldState w, Settlement home, Prophet prophet)
    {
        bool aimed = prophet[Theme.Judgement] > 0.4 || prophet[Theme.Kingship] > 0.4 || prophet[Theme.Repentance] > 0.4;
        if (!aimed) return -1;
        if (home.Type >= SettlementType.Town) return home.Id;
        var seat = w.ActiveSettlements.Where(x => x.Region == home.Region && x.Type >= SettlementType.Town)
            .OrderByDescending(x => x.Population).FirstOrDefault();
        return seat?.Id ?? home.Id;
    }

    private static Movement Found(TickContext ctx, Prophet prophet, Person p, Settlement s)
    {
        var w = ctx.World;
        var rel = w.Religion;
        var profile = s.Belief.Clone();
        profile.EnsureDeities(rel.Deities.Count);
        double excl = prophet[Theme.Exclusivity];
        if (excl > 0.3)
            for (int d = 0; d < profile.Devotion.Length; d++)
                if (d != prophet.Deity) profile.Devotion[d] *= 1 - 0.85 * excl;
        profile.AddDevotion(prophet.Deity, 0.3 + 0.6 * excl);
        for (int t = 0; t < Themes.Count; t++)
            profile.Doctrine[t] = Math.Max(profile.Doctrine[t], prophet.Themes[t] >= 0.2 ? 0.25 + 0.65 * prophet.Themes[t] : 0);

        var m = new Movement
        {
            Id = rel.Movements.Count, Name = MovementName(rel, prophet, p, s), Founder = prophet.Id, FoundedTick = ctx.Tick,
            Profile = profile, Leader = p.Id,
        };
        m.Followers[s.Id] = Math.Min(0.02, 30 / Math.Max(1, s.Population));
        rel.Movements.Add(m);

        // Family first.
        foreach (int kin in new[] { p.Spouse }.Concat(p.Children))
        {
            var k = w.PersonOrNull(kin);
            if (k is { IsAlive: true } && k.Follows < 0 && w.IsAdult(k) && k[Trait.Piety] > 0.35)
            {
                k.Follows = m.Id;
                prophet.Disciples.Add(k.Id);
            }
        }
        return m;
    }

    private static string MovementName(ReligionState rel, Prophet prophet, Person p, Settlement s)
    {
        string god = rel.Deities[prophet.Deity].Name;
        string name = prophet.MainTheme() switch
        {
            Theme.Law => $"the Covenant of {god}",
            Theme.Exclusivity => $"the Way of {god}",
            Theme.Purity => $"the Set-Apart of {god}",
            Theme.Judgement or Theme.Repentance => $"the Penitents of {god}",
            Theme.Justice => $"the Poor of {god}",
            Theme.Hope => $"the Watchers for {god}",
            Theme.Universality => $"the Assembly of {god}",
            Theme.Kingship => $"the party of {p.Name}",
            Theme.Sanctuary => $"the House of {god}",
            Theme.Departure => $"the Wanderers of {god}",
            Theme.Promise => $"the Heirs of {god}",
            _ => $"the followers of {p.Name}",
        };
        if (rel.Movements.Any(m => m.Name == name)) name = $"{name} of {s.Name}";
        if (rel.Movements.Any(m => m.Name == name)) name = $"the followers of {p.Name}";
        return name;
    }

    // ------------------------------------------------------------------ proclamation

    // Settlement -> total share held by all live movements this season (they compete for the same people).
    private Dictionary<int, double> _held = new();

    private static Dictionary<int, double> HeldShares(WorldState w)
    {
        var held = new Dictionary<int, double>();
        foreach (var m in w.Religion.Movements)
        {
            if (!m.Live) continue;
            foreach (var (sid, share) in m.Followers) held[sid] = held.GetValueOrDefault(sid) + share;
        }
        return held;
    }

    /// <summary>Sets a movement's share, keeping all live movements together below the whole population.</summary>
    private void SetShare(Movement m, int sid, double share)
    {
        double old = m.Share(sid);
        double others = _held.GetValueOrDefault(sid) - old;
        share = Math.Clamp(share, 0, Math.Max(old, 0.97 - others));
        m.Followers[sid] = share;
        _held[sid] = others + share;
    }

    private static void UpdateMomentum(WorldState w, Movement m)
    {
        var leader = w.PersonOrNull(m.Leader);
        bool proclaiming = leader is { IsAlive: true } && leader.Prophet >= 0 && w.Religion.Prophets[leader.Prophet] is { } p
            && p.Movement == m.Id && (p.Active || p.Stage == ProphetStage.Triumphant);
        m.Momentum = proclaiming ? 1 : m.Momentum * (leader is { IsAlive: true } ? 0.95 : 0.9);
    }

    private static double Fit(Settlement s, Movement m) => Math.Clamp(1 - 2 * BeliefProfile.Distance(s.Belief, m.Profile), 0, 1);

    private void Proclaim(TickContext ctx, Prophet prophet)
    {
        var w = ctx.World;
        var p = w.Persons[prophet.Person];
        var s = w.Settlements[p.Settlement];
        var m = w.Religion.Movements[prophet.Movement];
        double share = m.Share(s.Id);
        double receptivity = 0.5 + 1.5 * s.Hunger + 0.5 * Fit(s, m) + 0.3 * s.Fervour;
        double persuasion = 0.4 + 0.8 * p[Trait.Charisma];
        double held = prophet.Stage == ProphetStage.Imprisoned ? 0.3 : 1;
        double growth = (0.003 + 0.04 * share * (1 - share)) * persuasion * receptivity * held;
        SetShare(m, s.Id, share + growth - 0.01 * share * (1 - Fit(s, m)));
    }

    /// <summary>Followers away from the prophet grow slowly through disciples, or drift away.</summary>
    private void Diffuse(TickContext ctx, Movement m)
    {
        var w = ctx.World;
        var leader = w.PersonOrNull(m.Leader);
        int here = leader is { IsAlive: true } ? leader.Settlement : -1;
        bool prophetHere = leader is { IsAlive: true } && leader.Prophet >= 0 && w.Religion.Prophets[leader.Prophet].Active;
        foreach (var (sid, share) in m.Followers.ToList())
        {
            if (sid == here && prophetHere) continue;
            var s = w.Settlements[sid];
            if (!s.IsActive) { m.Followers.Remove(sid); continue; }
            double receptivity = 0.4 + 1.2 * s.Hunger + 0.6 * Fit(s, m) + 0.2 * s.Fervour;
            // An adopted movement holds its people; elsewhere, without momentum, they drift back.
            double erosion = m.Adopted.Contains(sid) ? 0 : 0.006 * share * (1 - Fit(s, m)) + 0.015 * share * (1 - m.Momentum);
            SetShare(m, sid, share + 0.012 * m.Momentum * share * (1 - share) * receptivity - erosion);
        }
    }

    private static void Disciples(TickContext ctx, Movement m)
    {
        var w = ctx.World;
        if (m.Momentum < 0.3) return;
        var founder = w.Religion.Prophets[m.Founder];
        foreach (var (sid, share) in m.Followers)
        {
            if (share < 0.04) continue;
            foreach (var p in w.Residents(sid).ToList())
            {
                if (p.Follows >= 0 || p.Prophet >= 0 || !w.IsAdult(p) || w.Settlements[sid].Ruler == p.Id) continue;
                double chance = share * (p[Trait.Piety] + p[Trait.Mysticism]) / 2 * 0.25;
                if (!ctx.Rng.Chance(chance)) continue;
                p.Follows = m.Id;
                founder.Disciples.Add(p.Id);
                ctx.Events.Publish(new ReligionEvent("movement.disciple", Cause.Human, Significance.Minor,
                    $"{p.Name} of {w.Settlements[sid].Name} becomes a follower of {m.Name}.", Settlement: sid, Person: p.Id, Movement: m.Id));
            }
        }
    }

    private static void Spread(TickContext ctx, Movement m)
    {
        var w = ctx.World;
        if (m.Momentum < 0.2) return;
        foreach (var (sid, share) in m.Followers.ToList())
        {
            if (share < 0.2) continue;
            var from = w.Settlements[sid];
            foreach (var to in w.ActiveSettlements.ToList())
            {
                if (m.Followers.ContainsKey(to.Id) || to.Id == sid) continue;
                bool near = to.Region == from.Region || w.Map[from.Region].Neighbours.Contains(to.Region);
                if (!near || !ctx.Rng.Chance(0.04 * m.Momentum * share * (to.Region == from.Region ? 1 : 0.4))) continue;
                m.Followers[to.Id] = 0.01;
                ctx.Events.Publish(new ReligionEvent("movement.spread", Cause.Human, Level(to, Significance.Normal, Significance.Minor),
                    $"Followers of {m.Name} appear in {to.Name}, carried from {from.Name}.", Settlement: to.Id, Movement: m.Id));
            }
        }
    }

    /// <summary>Where most people follow, the movement becomes the established belief of the place.</summary>
    private static void Adopt(TickContext ctx, Movement m)
    {
        var w = ctx.World;
        var rel = w.Religion;
        foreach (var (sid, share) in m.Followers.ToList())
        {
            if (share < AdoptAt || m.Adopted.Contains(sid)) continue;
            var s = w.Settlements[sid];
            m.Adopted.Add(sid);
            s.Belief.BlendToward(m.Profile, 0.6);
            s.Fervour += 0.2;
            string god = rel.Deities[m.Profile.ChiefDeity()].Name;
            var founder = rel.Prophets[m.Founder];
            var prophetPerson = w.Persons[founder.Person];
            ctx.Events.Publish(new ReligionEvent("movement.adopted", Cause.Human, Level(s, Significance.Major, Significance.Normal),
                $"{s.Name} turns to {m.Name}: {god} is honoured there above all gods.", Settlement: sid, Movement: m.Id,
                Prophet: founder.Id, Deity: m.Profile.ChiefDeity()));
            Chronicle(ctx, s, "#date#, #city# turned to #deity#, according to the word of #prophet##law#.",
                ("deity", god), ("prophet", prophetPerson.Name),
                ("law", founder.LawForm != null ? $"; and they bound themselves to {founder.LawForm}" : ""));

            if (prophetPerson.IsAlive && prophetPerson.Settlement == sid && founder.Active)
            {
                Overthrow(ctx, founder, s, m);
                founder.Stage = ProphetStage.Triumphant;
                founder.StageTick = ctx.Tick;
            }
        }
    }

    /// <summary>A persecuting ruler who loses the people to a prophet of Kingship is cast out.</summary>
    private static void Overthrow(TickContext ctx, Prophet prophet, Settlement s, Movement m)
    {
        var w = ctx.World;
        if (!prophet.Persecuted || prophet[Theme.Kingship] < 0.3) return;
        if (w.PersonOrNull(s.Ruler) is not { IsAlive: true } old || old.Follows == m.Id) return;
        var p = w.Persons[prophet.Person];
        var heir = p[Trait.Ambition] > 0.6 ? p
            : prophet.Disciples.Select(id => w.Persons[id]).Where(d => d.IsAlive && d.Settlement == s.Id && w.IsAdult(d))
                .OrderByDescending(d => d[Trait.Charisma] + d[Trait.Ambition]).ThenBy(d => d.Id).FirstOrDefault() ?? p;
        s.Ruler = heir.Id;
        s.RulerSince = ctx.Tick;
        string god = w.Religion.Deities[prophet.Deity].Name;
        string who = heir.Id == p.Id ? $"the prophet {p.Name} {He(p)}self" : $"{heir.Name}, anointed by {p.Name}";
        ctx.Events.Publish(new ReligionEvent("prophet.overthrow", Cause.Human, Significance.Major,
            $"The people of {s.Name} cast out {old.Name}; {who} rules in the name of {god}.",
            Settlement: s.Id, Person: heir.Id, Prophet: prophet.Id, Movement: m.Id, Deity: prophet.Deity));
        Chronicle(ctx, s, "And #people# rose up against #old#, and #anointed# was made #title# over #city#, as #deity# had spoken.",
            ("old", old.Name), ("anointed", heir.Name), ("title", w.RulerTitle(s, heir).ToLowerInvariant()), ("deity", god));
    }

    // ------------------------------------------------------------------ movement and opposition

    /// <summary>Called to the seat of power, the prophet goes there (as Jonah to the great city).</summary>
    private static void Journey(TickContext ctx, Prophet prophet)
    {
        var w = ctx.World;
        var p = w.Persons[prophet.Person];
        if (prophet.Target < 0 || prophet.Target == p.Settlement || prophet.Stage != ProphetStage.Proclaiming) return;
        if (ctx.Tick - prophet.CalledTick < SimDate.TicksPerYear || !ctx.Rng.Chance(0.15 * (0.3 + p[Trait.Courage]))) return;
        var target = w.Settlements[prophet.Target];
        if (!target.IsActive || Families.IsRuler(w, p)) { prophet.Target = -1; return; }
        var from = w.Settlements[p.Settlement];
        Families.MoveHousehold(w, p, target.Id);
        var m = w.Religion.Movements[prophet.Movement];
        m.Followers[target.Id] = Math.Max(m.Share(target.Id), 0.003);
        ctx.Events.Publish(new ReligionEvent("prophet.journey", Cause.Human, Level(target, Significance.Normal, Significance.Minor),
            $"The prophet {p.Name} leaves {from.Name} for {target.Name}, to proclaim there the word of {w.Religion.Deities[prophet.Deity].Name}.",
            Settlement: target.Id, Person: p.Id, Prophet: prophet.Id, Movement: m.Id));
    }

    private static void Oppose(TickContext ctx, Prophet prophet)
    {
        var w = ctx.World;
        var p = w.Persons[prophet.Person];
        var s = w.Settlements[p.Settlement];
        var m = w.Religion.Movements[prophet.Movement];
        double share = m.Share(s.Id);
        bool aimed = prophet.Target == s.Id;
        double crown = share * (1 + 2 * prophet[Theme.Kingship] + (aimed ? 1.5 * prophet[Theme.Judgement] : 0)) + (aimed ? 0.04 : 0);
        bool foreignGod = s.Belief.ChiefDeity() != prophet.Deity;
        double temple = share * (1 + 2 * prophet[Theme.Exclusivity] + prophet[Theme.Purity] + (foreignGod ? 1 : 0));
        var ruler = w.PersonOrNull(s.Ruler) is { IsAlive: true } r && r.Id != p.Id && r.Follows != m.Id ? r : null;

        switch (prophet.Stage)
        {
            case ProphetStage.Proclaiming when Math.Max(crown, temple) > 0.06:
            {
                prophet.Stage = ProphetStage.Opposed;
                prophet.StageTick = ctx.Tick;
                string god = w.Religion.Deities[prophet.Deity].Name;
                string by = crown >= temple && ruler != null
                    ? $"{w.RulerTitle(s, ruler)} {ruler.Name} denounces"
                    : $"the priests of {w.Religion.Deities[s.Belief.ChiefDeity()].Name} denounce";
                ctx.Events.Publish(new ReligionEvent("prophet.opposed", Cause.Human, Level(s, Significance.Normal, Significance.Minor),
                    $"In {s.Name}, {by} the prophet {p.Name} and the word of {god}.",
                    Settlement: s.Id, Person: p.Id, Prophet: prophet.Id, Movement: m.Id));
                break;
            }
            case ProphetStage.Opposed when ruler != null:
            {
                double fit = Fit(s, m);
                bool rebuke = prophet[Theme.Judgement] > 0.3 || prophet[Theme.Repentance] > 0.3 || prophet[Theme.Kingship] > 0.3;
                // Rulers may repent of sins, but rarely of ruling.
                double repent = 0.06 * (ruler[Trait.Piety] + ruler[Trait.Compassion]) * (0.5 + fit) * (rebuke ? 1.5 : 1) * (share > 0.2 ? 1.5 : 1)
                                * (1 - 0.7 * prophet[Theme.Kingship]) * (prophet.Origin == ProphetOrigin.Political ? 0.3 : 1);
                double persecute = Math.Min(1, 5 * crown + 3 * temple) * 0.35 * (ruler[Trait.Ambition] + 1 - ruler[Trait.Compassion]) / 2 * (1 - 0.5 * ruler[Trait.Piety]);
                double roll = ctx.Rng.NextDouble();
                if (roll < repent) Repent(ctx, prophet, s, ruler, m);
                else if (roll < repent + persecute) Arrest(ctx, prophet, s, ruler, m);
                break;
            }
            case ProphetStage.Imprisoned:
                Judge(ctx, prophet, s, ruler, m);
                break;
        }
    }

    private static void Repent(TickContext ctx, Prophet prophet, Settlement s, Person ruler, Movement m)
    {
        var w = ctx.World;
        var p = w.Persons[prophet.Person];
        prophet.RulerRepented = true;
        ruler.Follows = m.Id;
        m.Followers[s.Id] = Math.Min(0.97, m.Share(s.Id) + 0.2);
        s.Belief.BlendToward(m.Profile, 0.3);
        prophet.Stage = ProphetStage.Proclaiming;
        prophet.StageTick = ctx.Tick;
        string god = w.Religion.Deities[prophet.Deity].Name;
        string title = w.RulerTitle(s, ruler);
        ctx.Events.Publish(new ReligionEvent("prophet.repentance", Cause.Human, Significance.Major,
            $"{title} {ruler.Name} of {s.Name} humbles {(ruler.Sex == Sex.Male ? "himself" : "herself")} before the word of {god} spoken by {p.Name}.",
            Settlement: s.Id, Person: ruler.Id, Prophet: prophet.Id, Movement: m.Id, Deity: prophet.Deity));
        Chronicle(ctx, s, "#date#, #ruler# heard the words of #prophet#, and tore #his# garments, and humbled #self# before #deity#.",
            ("ruler", ruler.Name), ("prophet", p.Name), ("his", His(ruler)), ("self", ruler.Sex == Sex.Male ? "himself" : "herself"), ("deity", god));
    }

    private static void Arrest(TickContext ctx, Prophet prophet, Settlement s, Person ruler, Movement m)
    {
        var w = ctx.World;
        var p = w.Persons[prophet.Person];
        prophet.Persecuted = true;
        prophet.Stage = ProphetStage.Imprisoned;
        prophet.StageTick = ctx.Tick;
        string title = w.RulerTitle(s, ruler);
        ctx.Events.Publish(new ReligionEvent("prophet.arrested", Cause.Human, Level(s, Significance.Major, Significance.Normal),
            $"{title} {ruler.Name} of {s.Name} has the prophet {p.Name} seized and imprisoned.",
            Settlement: s.Id, Person: p.Id, Prophet: prophet.Id, Movement: m.Id));
        Chronicle(ctx, s, "#date#, #ruler# seized #prophet# and cast #him# into the pit, for #he# had spoken against #city#.",
            ("ruler", ruler.Name), ("prophet", p.Name), ("him", p.Sex == Sex.Male ? "him" : "her"), ("he", He(p)));
    }

    private static void Judge(TickContext ctx, Prophet prophet, Settlement s, Person? ruler, Movement m)
    {
        var w = ctx.World;
        var p = w.Persons[prophet.Person];
        double share = m.Share(s.Id);
        double cruelty = ruler == null ? 0 : (1 - ruler[Trait.Compassion]) * (0.5 + ruler[Trait.Ambition]);
        double execute = 0.3 * cruelty * (share < 0.3 ? 1 : 0.5);
        double exile = 0.3;
        double release = ruler == null ? 1 : 0.15 + share;
        double roll = ctx.Rng.NextDouble() * Math.Max(1, execute + exile + release);
        string god = w.Religion.Deities[prophet.Deity].Name;

        if (roll < execute && ruler != null)
        {
            Families.Bury(w, p, ctx.Tick, DeathCause.Executed);
            s.Sanctity += 0.5;
            foreach (var key in m.Followers.Keys.ToList()) m.Followers[key] = Math.Min(0.97, m.Followers[key] * 1.25 + 0.02);
            ctx.Events.Publish(new ReligionEvent("prophet.executed", Cause.Human, Significance.Major,
                $"{w.RulerTitle(s, ruler)} {ruler.Name} of {s.Name} has the prophet {p.Name} put to death. {BeliefSystem.Capitalise(m.Name)} grows in grief.",
                Settlement: s.Id, Person: p.Id, Prophet: prophet.Id, Movement: m.Id, Deity: prophet.Deity));
            Chronicle(ctx, s, "#date#, #ruler# put #prophet# to death outside the gate. But the word of #deity# was not bound.",
                ("ruler", ruler.Name), ("prophet", p.Name), ("deity", god));
            Afterlife(ctx, prophet);
        }
        else if (roll < execute + exile)
        {
            var refuge = Refuge(w, s, m, ctx.Rng);
            if (refuge == null) return;
            Families.MoveHousehold(w, p, refuge.Id);
            m.Followers[refuge.Id] = Math.Max(m.Share(refuge.Id), 0.01);
            prophet.Stage = ProphetStage.Exiled;
            prophet.StageTick = ctx.Tick;
            ctx.Events.Publish(new ReligionEvent("prophet.exiled", Cause.Human, Level(s, Significance.Major, Significance.Normal),
                $"The prophet {p.Name} is driven out of {s.Name} and takes refuge in {refuge.Name}.",
                Settlement: refuge.Id, Person: p.Id, Prophet: prophet.Id, Movement: m.Id, From: s.Id));
            Chronicle(ctx, s, "#date#, #prophet# was driven out of #city#, and went to #refuge#.", ("prophet", p.Name), ("refuge", refuge.Name));
            // In exile the prophet proclaims afresh.
            prophet.Stage = ProphetStage.Proclaiming;
        }
        else if (roll < execute + exile + release)
        {
            prophet.Stage = ProphetStage.Proclaiming;
            prophet.StageTick = ctx.Tick;
            ctx.Events.Publish(new ReligionEvent("prophet.released", Cause.Human, Level(s, Significance.Normal, Significance.Minor),
                $"Fearing the people, the rulers of {s.Name} release the prophet {p.Name}.",
                Settlement: s.Id, Person: p.Id, Prophet: prophet.Id, Movement: m.Id));
        }
    }

    private static Settlement? Refuge(WorldState w, Settlement from, Movement m, Rng rng)
    {
        var options = w.ActiveSettlements.Where(x => x.Id != from.Id && x.Population > 500 &&
                (x.Region == from.Region || w.Map[from.Region].Neighbours.Contains(x.Region)))
            .OrderByDescending(x => m.Share(x.Id)).ThenByDescending(x => x.Population).Take(4).ToList();
        return options.Count == 0 ? null : options[rng.NextInt(options.Count)];
    }

    /// <summary>A prophet of Departure leads followers away to a new land.</summary>
    private static void Departure(TickContext ctx, Prophet prophet)
    {
        var w = ctx.World;
        if (prophet[Theme.Departure] < 0.5 || prophet.Stage is not (ProphetStage.Proclaiming or ProphetStage.Opposed)) return;
        var p = w.Persons[prophet.Person];
        var from = w.Settlements[p.Settlement];
        var m = w.Religion.Movements[prophet.Movement];
        double share = m.Share(from.Id);
        if (share < 0.12 || ctx.Tick - prophet.CalledTick < 2 * SimDate.TicksPerYear || !ctx.Rng.Chance(0.3)) return;
        if (Families.IsRuler(w, p)) return;

        var dest = w.ActiveSettlements
            .Where(x => x.Region != from.Region && w.Map[from.Region].Neighbours.Contains(x.Region))
            .OrderBy(x => x.Hunger).ThenBy(x => x.Population).ThenBy(x => x.Id).FirstOrDefault();
        if (dest == null) return;
        double movers = Math.Round(from.Population * share * 0.6);
        from.Population -= movers;
        dest.Population += movers;
        dest.Food += movers;
        Families.MoveHousehold(w, p, dest.Id);
        foreach (int d in prophet.Disciples)
            if (w.Persons[d] is { IsAlive: true } dis && dis.Settlement == from.Id && !Families.IsRuler(w, dis)) Families.MoveHousehold(w, dis, dest.Id);
        m.Followers[from.Id] = share * 0.4;
        m.Followers[dest.Id] = Math.Min(0.9, m.Share(dest.Id) + movers / Math.Max(1, dest.Population));
        prophet.Stage = ProphetStage.Proclaiming;
        prophet.Themes[(int)Theme.Departure] *= 0.3; // the journey is made
        prophet.Themes[(int)Theme.Promise] = Math.Max(prophet.Themes[(int)Theme.Promise], 0.5);

        string god = w.Religion.Deities[prophet.Deity].Name;
        ctx.Events.Publish(new ReligionEvent("movement.departure", Cause.Human, Significance.Major,
            $"{p.Name} leads {movers:N0} followers out of {from.Name} to {dest.Name} in {w.Map[dest.Region].Name}, as {god} commanded.",
            Settlement: dest.Id, Person: p.Id, Prophet: prophet.Id, Movement: m.Id, Deity: prophet.Deity, From: from.Id));
        Chronicle(ctx, from, "#date#, #prophet# arose and went out of #city#, and all who believed went with #him#, to the land #deity# would show them.",
            ("prophet", p.Name), ("him", p.Sex == Sex.Male ? "him" : "her"), ("deity", god));
    }

    private static void Obscurity(TickContext ctx, Prophet prophet)
    {
        var w = ctx.World;
        var m = w.Religion.Movements[prophet.Movement];
        if (ctx.Tick - prophet.CalledTick < 8 * SimDate.TicksPerYear || FollowersPeople(w, m) > 200) return;
        var p = w.Persons[prophet.Person];
        prophet.Stage = ProphetStage.Obscure;
        prophet.StageTick = ctx.Tick;
        ctx.Events.Publish(new ReligionEvent("prophet.obscure", Cause.Human, Significance.Minor,
            $"No one listens to {p.Name} any more; {He(p)} falls silent.", Settlement: p.Settlement, Person: p.Id, Prophet: prophet.Id, Movement: m.Id));
    }

    // ------------------------------------------------------------------ afterlife

    /// <summary>The prophet is dead: a grave, and a dispute over who leads.</summary>
    private static void Afterlife(TickContext ctx, Prophet prophet)
    {
        var w = ctx.World;
        var rel = w.Religion;
        if (prophet.Stage == ProphetStage.Dead) return;
        bool wasActive = prophet.Active || prophet.Stage == ProphetStage.Triumphant;
        prophet.Stage = ProphetStage.Dead;
        prophet.StageTick = ctx.Tick;
        var p = w.Persons[prophet.Person];
        var grave = w.Settlements[p.Settlement];
        grave.Sanctity += 0.4;
        if (prophet.Movement < 0) return;
        var m = rel.Movements[prophet.Movement];
        if (m.Dissolved || m.Leader != p.Id || !wasActive || FollowersPeople(w, m) < 300) return;

        // Family against companions.
        var family = p.Children.Select(c => w.Persons[c]).Where(c => c.IsAlive && w.IsAdult(c))
            .OrderBy(c => c.BirthTick).ThenBy(c => c.Id).FirstOrDefault();
        var companion = prophet.Disciples.Select(id => w.Persons[id])
            .Where(d => d.IsAlive && w.IsAdult(d) && d.Follows == m.Id && d.Father != p.Id && d.Mother != p.Id && d.Id != p.Spouse)
            .OrderByDescending(d => d[Trait.Piety] + d[Trait.Charisma]).ThenBy(d => d.Id).FirstOrDefault();
        if (family == null && companion == null) return;

        double familyClaim = family == null ? -1 : 0.4 + 0.4 * family[Trait.Charisma] + 0.2 * family[Trait.Ambition];
        double companionClaim = companion == null ? -1 : 0.3 + 0.25 * (companion[Trait.Piety] + companion[Trait.Charisma]);
        string god = rel.Deities[prophet.Deity].Name;

        if (family != null && companion != null && Math.Abs(familyClaim - companionClaim) < 0.25 && ctx.Rng.Chance(0.6))
        {
            Schism(ctx, prophet, m, family, companion);
            return;
        }

        var heir = familyClaim >= companionClaim ? family! : companion!;
        m.Leader = heir.Id;
        heir.Follows = m.Id;
        string how = heir == family ? $"{His(p)} {(heir.Sex == Sex.Male ? "son" : "daughter")} {heir.Name}" : $"{His(p)} companion {heir.Name}";
        ctx.Events.Publish(new ReligionEvent("movement.succession", Cause.Human, Significance.Normal,
            $"After the death of {p.Name}, {how} leads {m.Name}.", Settlement: heir.Settlement, Person: heir.Id, Prophet: prophet.Id, Movement: m.Id, Deity: prophet.Deity));
        Chronicle(ctx, grave, "And #prophet# was buried in #city#, and #heir# took up the mantle.", ("prophet", p.Name), ("heir", heir.Name));
    }

    private static void Schism(TickContext ctx, Prophet prophet, Movement m, Person family, Person companion)
    {
        var w = ctx.World;
        var rel = w.Religion;
        var p = w.Persons[prophet.Person];
        var profile = m.Profile.Clone();
        // The companions keep the teaching; the family keeps the line.
        profile[Theme.Law] += 0.2;
        profile[Theme.Purity] += 0.1;
        m.Profile[Theme.Kingship] += 0.2;
        var split = new Movement
        {
            Id = rel.Movements.Count, Name = $"the companions of {companion.Name}", Founder = prophet.Id, FoundedTick = ctx.Tick,
            Profile = profile, Leader = companion.Id, Parent = m.Id,
        };
        foreach (var (sid, share) in m.Followers.ToList())
        {
            double part = ctx.Rng.Range(0.3, 0.6);
            split.Followers[sid] = share * part;
            m.Followers[sid] = share * (1 - part);
        }
        rel.Movements.Add(split);
        m.Leader = family.Id;
        family.Follows = m.Id;
        companion.Follows = split.Id;
        foreach (int d in prophet.Disciples)
            if (w.Persons[d] is { IsAlive: true } dis && dis.Follows == m.Id && dis.Id != family.Id && ctx.Rng.Chance(0.5)) dis.Follows = split.Id;

        var grave = w.Settlements[p.Settlement];
        ctx.Events.Publish(new ReligionEvent("movement.schism", Cause.Human, Significance.Major,
            $"After the death of {p.Name}, {His(p)} followers divide: some follow {His(p)} {(family.Sex == Sex.Male ? "son" : "daughter")} {family.Name}, others {His(p)} companion {companion.Name}.",
            Settlement: grave.Id, Person: p.Id, Prophet: prophet.Id, Movement: split.Id));
        Chronicle(ctx, grave, "And when #prophet# was dead, there was strife among #his# followers: some said, \"The mantle belongs to #family#, of #his# blood,\" and others said, \"To #companion#, who walked with #him#.\" And they parted.",
            ("prophet", p.Name), ("his", His(p)), ("him", p.Sex == Sex.Male ? "him" : "her"), ("family", family.Name), ("companion", companion.Name));
    }

    private static void Dissolve(TickContext ctx, Movement m)
    {
        var w = ctx.World;
        foreach (var (sid, share) in m.Followers.ToList())
            if (share < 0.002) m.Followers.Remove(sid);
        var leader = w.PersonOrNull(m.Leader);
        bool prophetAlive = leader is { IsAlive: true } && leader.Prophet >= 0 && w.Religion.Prophets[leader.Prophet].Active;
        if (prophetAlive || ctx.Tick - m.FoundedTick < 4 * SimDate.TicksPerYear) return;
        if (m.Adopted.Count > 0)
        {
            // Spent, but it has become the faith of the places that adopted it.
            if (m.Momentum < 0.05) m.Settled = true;
            return;
        }
        if (m.Followers.Count > 0 && FollowersPeople(w, m) > 50 && m.Momentum > 0.05) return;
        m.Dissolved = true;
        m.Followers.Clear();
        ctx.Events.Publish(new ReligionEvent("movement.dissolved", Cause.Human, Significance.Normal,
            $"The followers of {m.Name} are scattered and forgotten.", Movement: m.Id));
    }
}
