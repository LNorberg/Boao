using Boao.Sim.Core;
using Boao.Sim.Events;
using Boao.Sim.World;

namespace Boao.Sim.Systems;

/// <summary>
/// Keeps each settlement's annals for the ordinary turns of history: reigns, famines,
/// foundings, ruins and departures. Interpretations, prophets and echoes write their own
/// entries where they happen. The annals record what people saw, never true causes.
/// </summary>
public sealed class ChronicleSystem : ISimSystem
{
    public string Name => "chronicle";
    public Phase Phase => Phase.Chronicle;

    public void Update(TickContext ctx)
    {
        var w = ctx.World;
        foreach (var e in ctx.Events.ThisTick)
        {
            switch (e)
            {
                case RulerSucceeded r when r.OldRuler >= 0:
                {
                    var s = w.Settlements[r.Settlement];
                    var old = w.Persons[r.OldRuler];
                    var heir = w.Persons[r.NewRuler];
                    string template = r.NewDynasty
                        ? "And #old# died, and there was none of #his# house to rule; and #new# of the #house# took the throne of #city#."
                        : old.Father == -1 || (heir.Father != old.Id && heir.Mother != old.Id)
                            ? "And #old# slept with #his# fathers, and #new# reigned in #his# stead."
                            : "And #old# slept with #his# fathers, and #new# #his# #child# reigned in #his# stead.";
                    if (old.IsAlive) template = "And #old# was cast down, and #new# reigned in #city#.";
                    Write(ctx, s, template, ("old", old.Name), ("new", heir.Name), ("his", old.Sex == Sex.Male ? "his" : "her"),
                        ("child", heir.Sex == Sex.Male ? "son" : "daughter"),
                        ("house", heir.House >= 0 ? w.Houses[heir.House].Name : "people"));
                    break;
                }
                case FamineEnded f when f.Deaths > 0:
                {
                    var s = w.Settlements[f.Settlement];
                    Write(ctx, s, f.Emigrants > 50
                            ? "#date#, the famine was ended, after #seasons# seasons; and many had died, and many had gone away."
                            : "#date#, the famine was ended, after #seasons# seasons; and many had died.",
                        ("seasons", f.Seasons.ToString()));
                    break;
                }
                case SettlementFounded f:
                {
                    var s = w.Settlements[f.Settlement];
                    string from = f.FoundedFrom >= 0 ? w.Settlements[f.FoundedFrom].Name : "the wilderness";
                    Write(ctx, s, "#date#, people went out from #from# and built #city#, and dwelt there.", ("from", from));
                    break;
                }
                case SettlementAbandoned a when a.MergedInto >= 0:
                {
                    var into = w.Settlements[a.MergedInto];
                    Write(ctx, into, "#date#, #ruin# was left desolate, and the last of its people came to #city#.",
                        ("ruin", w.Settlements[a.Settlement].Name));
                    break;
                }
                case HouseholdMigrated h:
                {
                    var from = w.Settlements[h.From];
                    var to = w.Settlements[h.To];
                    var head = w.Persons[h.Head];
                    Write(ctx, from, "#date#, because of the famine, #head# went down to #to# with all #his# household.",
                        ("head", head.Name), ("to", to.Name), ("his", head.Sex == Sex.Male ? "his" : "her"));
                    break;
                }
            }
        }
    }

    private static void Write(TickContext ctx, Settlement s, string template, params (string, string)[] vars)
    {
        var w = ctx.World;
        var g = new Grammar(Annals.Rules).With(vars.Append(("date", Annals.Date(w, s, ctx.Tick))).Append(("city", s.Name)).ToArray());
        w.Chronicle.Add(new ChronicleEntry(ctx.Tick, s.Id, g.Expand(template, ctx.Rng)));
    }
}
