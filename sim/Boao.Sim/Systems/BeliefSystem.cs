using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Belief dynamics (DESIGN.md §5.2): drift, transmission between neighbours, the pull of
/// movements, syncretism; the player's regional Presence (§2.2); and the periodic clustering of
/// settlements into named faiths (§5.1). Belief changes here only by contact and time: what
/// events mean is decided by the interpretation system.
/// </summary>
public sealed class BeliefSystem : ISimSystem
{
    public const double FaithThreshold = 0.2;
    public const int ClusterEveryYears = 10;

    public const double PresenceFloor = 30;
    public const double PresenceFloorRefill = 0.25;
    public const double PresenceCap = 400;
    public const double PresenceDiffusion = 0.03;
    public const double PresenceAccrual = 0.6;

    /// <summary>Share of a god's reputation forgotten each year: recent deeds count most.</summary>
    public const double ReputationFade = 0.02;

    public string Name => "belief";
    public Phase Phase => Phase.Belief;

    // ------------------------------------------------------------------ setup

    /// <summary>The gods of the starting world and each settlement's ancestral cult.</summary>
    internal static void Setup(WorldState w, Rng rng)
    {
        var rel = w.Religion;
        foreach (var d in w.Data.Deities)
        {
            rel.Deities.Add(new Deity
            {
                Id = rel.Deities.Count, Name = d.Name, Epithet = d.Epithet, Domains = d.Domains,
                Transcendence = d.Transcendence, Personal = d.Personal, Morality = d.Morality, Culture = d.Culture,
            });
        }
        int n = rel.Deities.Count;

        foreach (var s in w.Settlements)
        {
            var b = new BeliefProfile(n);
            for (int i = 0; i < n; i++)
            {
                double share = w.Data.Deities[i].Worship[s.Culture];
                if (share > 0) b.Devotion[i] = share * Math.Max(0.3, 1 + 0.25 * rng.NextGaussian());
            }
            b.Normalise();
            foreach (var t in Themes.All) b[t] = rng.Range(0.02, 0.2);
            bool big = s.Type >= SettlementType.Town;
            b[Theme.Sanctuary] = rng.Range(0.15, 0.3) + (big ? 0.3 : 0);
            b[Theme.Kingship] = rng.Range(0.1, 0.25) + (s.Type == SettlementType.City ? 0.35 : 0);
            b[Theme.Purity] = rng.Range(0.05, 0.4);
            b[Theme.Exclusivity] = rng.Range(0, 0.08);
            b[Theme.Universality] = rng.Range(0, 0.05);
            s.Belief = b;
            s.Fervour = rng.Range(0.3, 0.5);
            s.Sanctity = big ? rng.Range(0.1, 0.3) : rng.Range(0, 0.1);
        }
        for (int r = 0; r < rel.Presence.Length; r++) rel.Presence[r] = PresenceFloor;
    }

    // ------------------------------------------------------------------ per tick

    public void Update(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var s in w.Settlements) s.Belief.EnsureDeities(w.Religion.Deities.Count);

        CarryWithMigrants(ctx);
        UpdatePresence(w);

        if (ctx.Tick % SimDate.TicksPerYear == 1)
        {
            Drift(ctx);
            foreach (var d in w.Religion.Deities)
            {
                d.Attributed *= 1 - ReputationFade;
                d.AttributedDivine *= 1 - ReputationFade;
            }
            Transmit(w);
            MovementPull(w);
            Syncretism(ctx);
        }
        if (ctx.Tick % (SimDate.TicksPerYear * ClusterEveryYears) == 0) Cluster(ctx);
    }

    /// <summary>New settlements take their founders' belief; migrants bring theirs and their prophets'.</summary>
    private static void CarryWithMigrants(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var e in ctx.Events.ThisTick)
        {
            switch (e)
            {
                case SettlementFounded f when f.FoundedFrom >= 0:
                    foreach (var m in w.Religion.Movements)
                    {
                        double share = m.Share(f.FoundedFrom);
                        if (share > 0.01 && m.Live) m.Followers[f.Settlement] = Math.Min(1, share * 1.2);
                    }
                    break;
                case MigrationBegan mig:
                    var from = w.Settlements[mig.From];
                    var to = w.Settlements[mig.To];
                    to.Belief.BlendToward(from.Belief, 0.04);
                    foreach (var m in w.Religion.Movements)
                    {
                        double share = m.Share(mig.From);
                        if (share > 0.01 && m.Live)
                            m.Followers[mig.To] = Math.Min(1, m.Share(mig.To) + share * 0.04);
                    }
                    break;
                case SettlementAbandoned a:
                    foreach (var m in w.Religion.Movements)
                    {
                        if (!m.Followers.Remove(a.Settlement, out double share) || a.MergedInto < 0) continue;
                        m.Followers[a.MergedInto] = Math.Min(1, m.Share(a.MergedInto) + share * 0.2);
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Presence accrues from devotion to gods credited with the player's acts, seeps to
    /// neighbouring regions, and refills slowly toward a small floor everywhere.
    /// </summary>
    private static void UpdatePresence(WorldState w)
    {
        var rel = w.Religion;
        var gain = new double[rel.Presence.Length];
        foreach (var s in w.ActiveSettlements)
        {
            double credited = 0;
            var dev = s.Belief.Devotion;
            for (int d = 0; d < dev.Length && d < rel.Deities.Count; d++) credited += dev[d] * rel.Deities[d].DivineShare;
            gain[s.Region] += PresenceAccrual * Math.Pow(s.Population, 0.7) / 1000 * (0.5 + s.Fervour) * credited;
        }

        var next = (double[])rel.Presence.Clone();
        for (int r = 0; r < next.Length; r++)
        {
            var region = w.Map.Regions[r];
            if (region.Neighbours.Length > 0)
            {
                double out_ = rel.Presence[r] * PresenceDiffusion;
                next[r] -= out_;
                foreach (int n in region.Neighbours) next[n] += out_ / region.Neighbours.Length;
            }
        }
        for (int r = 0; r < next.Length; r++)
        {
            double p = next[r] + gain[r];
            if (p < PresenceFloor) p = Math.Min(PresenceFloor, p + PresenceFloorRefill);
            rel.Presence[r] = Math.Min(PresenceCap, p);
        }
    }

    private static void Drift(TickContext ctx)
    {
        foreach (var s in ctx.World.ActiveSettlements)
        {
            var b = s.Belief;
            for (int i = 0; i < Themes.Count; i++) b.Doctrine[i] = Math.Clamp(b.Doctrine[i] + 0.008 * ctx.Rng.NextGaussian(), 0, 1);
            for (int d = 0; d < b.Devotion.Length; d++)
                if (b.Devotion[d] > 0) b.Devotion[d] *= Math.Max(0.5, 1 + 0.03 * ctx.Rng.NextGaussian());
            b.Normalise();
            // Fervour relaxes toward its everyday level.
            s.Fervour += (0.4 - s.Fervour) * 0.1;
        }
    }

    /// <summary>Neighbours converge: strongly within a region, weakly across borders. Temples resist.</summary>
    private static void Transmit(WorldState w)
    {
        var active = w.ActiveSettlements.ToList();
        var targets = new Dictionary<int, BeliefProfile>();
        int n = w.Religion.Deities.Count;
        foreach (var s in active)
        {
            var mix = new BeliefProfile(n);
            double total = 0;
            foreach (var o in active)
            {
                if (o.Id == s.Id) continue;
                double weight = o.Region == s.Region ? 1 : w.Map[s.Region].Neighbours.Contains(o.Region) ? 0.2 : 0;
                if (weight == 0) continue;
                if (o.Culture != s.Culture) weight *= 0.15; // peoples keep their own gods
                weight *= Math.Sqrt(o.Population);
                for (int d = 0; d < n; d++) mix.Devotion[d] += o.Belief.Devotion[d] * weight;
                for (int t = 0; t < Themes.Count; t++) mix.Doctrine[t] += o.Belief.Doctrine[t] * weight;
                total += weight;
            }
            if (total <= 0) continue;
            for (int d = 0; d < n; d++) mix.Devotion[d] /= total;
            for (int t = 0; t < Themes.Count; t++) mix.Doctrine[t] /= total;
            targets[s.Id] = mix;
        }
        foreach (var s in active)
        {
            if (!targets.TryGetValue(s.Id, out var mix)) continue;
            double inertia = 0.5 * s.Belief[Theme.Sanctuary] + 0.4 * s.Belief[Theme.Exclusivity];
            s.Belief.BlendToward(mix, 0.02 * (1 - inertia));
        }
    }

    /// <summary>Where a movement has followers, the settlement's belief leans its way.</summary>
    private static void MovementPull(WorldState w)
    {
        foreach (var m in w.Religion.Movements)
        {
            if (!m.Live) continue;
            foreach (var (sid, share) in m.Followers.ToList())
            {
                var s = w.Settlements[sid];
                if (!s.IsActive) { m.Followers.Remove(sid); continue; }
                s.Belief.BlendToward(m.Profile, share * share * 0.25);
            }
        }
    }

    /// <summary>
    /// Where two gods with a shared domain are both worshipped and no one insists on one alone,
    /// the greater may absorb the lesser: "Qatab is hailed with the titles of Tarsel".
    /// </summary>
    private static void Syncretism(TickContext ctx)
    {
        var w = ctx.World;
        var deities = w.Religion.Deities;
        foreach (var s in w.ActiveSettlements)
        {
            var b = s.Belief;
            if (b[Theme.Exclusivity] > 0.3 || !ctx.Rng.Chance(0.012)) continue;
            var worshipped = Enumerable.Range(0, b.Devotion.Length).Where(d => b.Devotion[d] >= 0.12)
                .OrderByDescending(d => b.Devotion[d]).ToList();
            foreach (int big in worshipped)
            {
                int small = worshipped.FirstOrDefault(o => o != big && b.Devotion[o] < b.Devotion[big] && (deities[o].Domains & deities[big].Domains) != 0, -1);
                if (small < 0) continue;
                b.Devotion[big] += b.Devotion[small] * 0.7;
                b.Devotion[small] *= 0.3;
                b.Normalise();

                var gained = deities[small].Domains & ~deities[big].Domains;
                int known = System.Numerics.BitOperations.PopCount((uint)deities[big].Domains);
                if (gained != Domain.None && known < 5)
                {
                    deities[big].Domains |= gained;
                    string what = gained.ToString().ToLowerInvariant().Replace(", ", " and ");
                    var level = s.Type >= SettlementType.Town ? Significance.Normal : Significance.Minor;
                    ctx.Events.Publish(new ReligionEvent("belief.syncretism", Cause.Human, level,
                        $"In {s.Name}, {deities[big].Name} is hailed with the titles of {deities[small].Name}, and now rules over {what} too.",
                        Settlement: s.Id, Deity: big));
                }
                break;
            }
        }
    }

    // ------------------------------------------------------------------ faiths

    private sealed class FaithCluster
    {
        public List<Settlement> Members { get; } = new();
        public BeliefProfile Centre = null!;
        public Faith? Faith;
        public double Population => Members.Sum(s => s.Population);
    }

    /// <summary>
    /// Groups settlements into faiths by belief distance. Faiths persist: a settlement stays in
    /// its faith unless its belief has drifted clearly away (hysteresis), faiths whose centres
    /// converge merge, and settlements that fit no faith form new ones.
    /// </summary>
    internal static void Cluster(TickContext ctx)
    {
        var w = ctx.World;
        var rel = w.Religion;
        int n = rel.Deities.Count;
        var active = w.ActiveSettlements.OrderByDescending(s => s.Population).ThenBy(s => s.Id).ToList();

        // 1. Existing faiths, re-centred on their members' current belief.
        var clusters = new List<FaithCluster>();
        foreach (var f in rel.Faiths.Where(f => !f.Extinct))
        {
            var members = active.Where(s => rel.FaithOf.TryGetValue(s.Id, out int fid) && fid == f.Id).ToList();
            if (members.Count > 0) clusters.Add(new FaithCluster { Faith = f, Centre = Centre(members, n) });
        }

        // 2. Each settlement stays, joins the nearest faith, or starts a new one.
        foreach (var s in active)
        {
            FaithCluster? home = null;
            if (rel.FaithOf.TryGetValue(s.Id, out int fid))
            {
                var own = clusters.FirstOrDefault(c => c.Faith?.Id == fid);
                if (own != null && BeliefProfile.Distance(own.Centre, s.Belief) < FaithThreshold * 1.3) home = own;
            }
            home ??= clusters.Where(c => BeliefProfile.Distance(c.Centre, s.Belief) < FaithThreshold)
                .OrderBy(c => BeliefProfile.Distance(c.Centre, s.Belief)).FirstOrDefault();
            if (home == null) clusters.Add(home = new FaithCluster { Centre = s.Belief.Clone() });
            home.Members.Add(s);
        }
        clusters.RemoveAll(c => c.Members.Count == 0);
        foreach (var c in clusters) c.Centre = Centre(c.Members, n);

        // 3. Faiths that have grown together become one.
        var merged = new List<(Faith Gone, Faith Into)>();
        bool again = true;
        while (again)
        {
            again = false;
            foreach (var a in clusters.Where(c => c.Faith != null).OrderByDescending(c => c.Population).ToList())
            {
                var b = clusters.FirstOrDefault(c => c != a && c.Faith != null && BeliefProfile.Distance(a.Centre, c.Centre) < FaithThreshold * 0.5);
                if (b == null) continue;
                var (big, small) = a.Population >= b.Population ? (a, b) : (b, a);
                big.Members.AddRange(small.Members);
                big.Centre = Centre(big.Members, n);
                merged.Add((small.Faith!, big.Faith!));
                clusters.Remove(small);
                again = true;
                break;
            }
        }

        // 4. Record the result; announce new, merged and vanished faiths.
        rel.FaithOf.Clear();
        var alive = new HashSet<int>();
        foreach (var c in clusters.OrderByDescending(c => c.Population))
        {
            var faith = c.Faith;
            if (faith == null)
            {
                int movement = DominantMovement(rel, c.Members);
                faith = new Faith
                {
                    Id = rel.Faiths.Count, FoundedTick = ctx.Tick, Movement = movement,
                    Name = FaithName(w, c.Centre, movement, c.Members),
                };
                rel.Faiths.Add(faith);
                if (ctx.Tick > 0)
                {
                    var biggest = c.Members[0];
                    string where = c.Members.Count == 1 ? biggest.Name : $"{biggest.Name} and {c.Members.Count - 1} other places";
                    var level = movement >= 0 ? Significance.Major : c.Population >= 5000 ? Significance.Normal : Significance.Minor;
                    ctx.Events.Publish(new ReligionEvent("faith.emerged", Cause.Human, level,
                        $"A distinct faith is recognised: {faith.Name}, held in {where}.",
                        Settlement: biggest.Id, Movement: movement, Faith: faith.Id, Deity: c.Centre.ChiefDeity()));
                }
            }
            faith.Centre = c.Centre;
            Rename(ctx, faith, c.Members);
            faith.Settlements.Clear();
            foreach (var s in c.Members)
            {
                faith.Settlements.Add(s.Id);
                rel.FaithOf[s.Id] = faith.Id;
            }
            alive.Add(faith.Id);
        }

        foreach (var f in rel.Faiths.Where(f => !f.Extinct && !alive.Contains(f.Id)).ToList())
        {
            f.Extinct = true;
            f.EndTick = ctx.Tick;
            f.Settlements.Clear();
            var into = merged.FirstOrDefault(m => m.Gone.Id == f.Id).Into;
            ctx.Events.Publish(new ReligionEvent(into != null ? "faith.merged" : "faith.vanished", Cause.Human, Significance.Normal,
                into != null
                    ? $"{Capitalise(f.Name)} and {into.Name} have grown together and are now one faith."
                    : $"{Capitalise(f.Name)} is no longer held apart: its people have joined other faiths.",
                Faith: f.Id));
        }
    }

    /// <summary>A traditional faith is known by its chief god; when another god comes first, its name follows.</summary>
    private static void Rename(TickContext ctx, Faith faith, List<Settlement> members)
    {
        var w = ctx.World;
        string chief = w.Religion.Deities[faith.Centre.ChiefDeity()].Name;
        if (faith.Movement >= 0)
        {
            // A faith born of a movement keeps its name while its god still comes first, or near it.
            int god = w.Religion.Movements[faith.Movement].Profile.ChiefDeity();
            var dev = faith.Centre.Devotion;
            if (god < dev.Length && dev[god] >= 0.75 * dev[faith.Centre.ChiefDeity()]) return;
            string was = faith.Name;
            faith.Movement = -1;
            faith.Name = "";
            faith.Name = FaithName(w, faith.Centre, -1, members);
            if (ctx.Tick > 0)
                ctx.Events.Publish(new ReligionEvent("faith.lapsed", Cause.Human, Significance.Normal,
                    $"{Capitalise(was)} has drifted back to the old gods; it is now {faith.Name}.", Faith: faith.Id));
            return;
        }
        if (!faith.Name.StartsWith("the worship of ", StringComparison.Ordinal)) return;
        if (faith.Name.StartsWith($"the worship of {chief}", StringComparison.Ordinal)) return;
        // Only when the new chief clearly leads the god the faith is named for.
        var named = w.Religion.Deities.FirstOrDefault(d => faith.Name.StartsWith($"the worship of {d.Name}", StringComparison.Ordinal));
        if (named != null && named.Id < faith.Centre.Devotion.Length
            && faith.Centre.Devotion[named.Id] >= 0.75 * faith.Centre.Devotion[faith.Centre.ChiefDeity()]) return;
        string old = faith.Name;
        faith.Name = "";
        faith.Name = FaithName(w, faith.Centre, -1, members);
        if (ctx.Tick > 0)
            ctx.Events.Publish(new ReligionEvent("faith.renamed", Cause.Human, Significance.Minor,
                $"{Capitalise(old)} now honours {chief} above its other gods, and is called {faith.Name}.", Faith: faith.Id));
    }

    private static BeliefProfile Centre(List<Settlement> members, int deities)
    {
        var c = new BeliefProfile(deities);
        double total = 0;
        foreach (var s in members)
        {
            double weight = Math.Sqrt(Math.Max(1, s.Population));
            for (int d = 0; d < deities && d < s.Belief.Devotion.Length; d++) c.Devotion[d] += s.Belief.Devotion[d] * weight;
            for (int t = 0; t < Themes.Count; t++) c.Doctrine[t] += s.Belief.Doctrine[t] * weight;
            total += weight;
        }
        for (int t = 0; t < Themes.Count; t++) c.Doctrine[t] /= total;
        c.Normalise();
        return c;
    }

    private static int DominantMovement(ReligionState rel, List<Settlement> members)
    {
        int best = -1;
        double bestPop = 0;
        foreach (var m in rel.Movements)
        {
            double pop = members.Where(s => m.Adopted.Contains(s.Id)).Sum(s => s.Population);
            if (pop > bestPop) { best = m.Id; bestPop = pop; }
        }
        return bestPop > members.Sum(s => s.Population) * 0.3 ? best : -1;
    }

    private static string FaithName(WorldState w, BeliefProfile centre, int movement, List<Settlement> members)
    {
        var rel = w.Religion;
        string name = movement >= 0 ? rel.Movements[movement].Name : $"the worship of {rel.Deities[centre.ChiefDeity()].Name}";
        if (rel.Faiths.Any(f => !f.Extinct && f.Name == name))
        {
            var biggest = members.OrderByDescending(s => s.Population).First();
            string inRegion = $"{name} in {w.Map[biggest.Region].Name}";
            name = rel.Faiths.Any(f => !f.Extinct && f.Name == inRegion) ? $"{name} at {biggest.Name}" : inRegion;
        }
        return name;
    }

    internal static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
