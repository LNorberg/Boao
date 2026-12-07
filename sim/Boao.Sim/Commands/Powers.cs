using Boao.Sim.Events;
using Boao.Sim.Systems;
using Boao.Sim.World;

namespace Boao.Sim.Commands;

/// <summary>Presence costs of the divine powers (DESIGN.md §2.2), drawn from the target's region.</summary>
public static class Powers
{
    public const double DreamCost = 4;
    public const double SignCost = 12;
    public const double WeatherCost = 20;
    public const double VoiceCost = 30;

    /// <summary>Whether the region holds enough Presence for a power (always, with free powers).</summary>
    public static bool CanAfford(WorldState w, int region, double cost) =>
        w.Religion.FreePowers || (region >= 0 && region < w.Religion.Presence.Length && w.Religion.Presence[region] >= cost);

    internal static bool Spend(TickContext ctx, int region, double cost)
    {
        if (!CanAfford(ctx.World, region, cost)) return false;
        if (!ctx.World.Religion.FreePowers) ctx.World.Religion.Presence[region] -= cost;
        return true;
    }

    internal static Person? LivingPerson(WorldState w, int id) => w.PersonOrNull(id) is { IsAlive: true } p ? p : null;
}

/// <summary>The Dream power: an image placed in a sleeper's mind. Cheap; what they make of it is theirs.</summary>
public sealed record DreamCommand(int Person, Theme Theme) : PlayerCommand
{
    public override bool Apply(TickContext ctx)
    {
        var w = ctx.World;
        if (Powers.LivingPerson(w, Person) is not { } p) return false;
        var s = w.Settlements[p.Settlement];
        if (!Powers.Spend(ctx, s.Region, Powers.DreamCost)) return false;
        p.Dreams++;
        p.LastDreamTick = ctx.Tick;
        p.DreamTheme = Theme;
        ctx.Events.Publish(new DivineDream(p.Id, s.Id, Theme, $"You send {p.Name} of {s.Name} a dream: \"{Themes.Gist(Theme)}\"."));
        return true;
    }
}

/// <summary>The Voice power: direct revelation, awake. Expensive; makes a candidate prophet.</summary>
public sealed record VoiceCommand(int Person, Theme First, Theme? Second = null) : PlayerCommand
{
    public override bool Apply(TickContext ctx)
    {
        var w = ctx.World;
        if (Powers.LivingPerson(w, Person) is not { } p || Second == First) return false;
        if (p.Prophet >= 0 && w.Religion.Prophets[p.Prophet].Active) return false;
        var s = w.Settlements[p.Settlement];
        if (!Powers.Spend(ctx, s.Region, Powers.VoiceCost)) return false;
        string message = Second is { } t2 ? $"\"{Themes.Gist(First)}\" and \"{Themes.Gist(t2)}\"" : $"\"{Themes.Gist(First)}\"";
        ctx.Events.Publish(new DivineVoice(p.Id, s.Id, First, Second, $"You speak to {p.Name} of {s.Name}: {message}."));
        return true;
    }
}

/// <summary>The Sign power: a strange thing seen in a settlement. Ambiguous by design.</summary>
public sealed record SignCommand(int Settlement) : PlayerCommand
{
    private static readonly string[] Kinds =
    {
        "a light that is not of the sun hangs over", "a pillar of smoke stands all day above", "fire falls on the high place of",
        "the moon turns the colour of blood over", "a flock of white birds circles three days above", "the spring runs red at",
    };

    public override bool Apply(TickContext ctx)
    {
        var w = ctx.World;
        if (Settlement < 0 || Settlement >= w.Settlements.Count || !w.Settlements[Settlement].IsActive) return false;
        var s = w.Settlements[Settlement];
        if (!Powers.Spend(ctx, s.Region, Powers.SignCost)) return false;
        string kind = Kinds[ctx.Rng.NextInt(Kinds.Length)];
        ctx.Events.Publish(new DivineSign(s.Id, s.Region, kind, $"You send a sign: {kind} {s.Name}."));
        return true;
    }
}

public sealed record DivineDream(int Person, int Settlement, Theme Theme, string Text) : SimEvent
{
    public override Cause Cause => Cause.Divine;
    public override string Kind => "divine.dream";
    public override string Describe() => Text;
}

public sealed record DivineVoice(int Person, int Settlement, Theme First, Theme? Second, string Text) : SimEvent
{
    public override Cause Cause => Cause.Divine;
    public override string Kind => "divine.voice";
    public override string Describe() => Text;
}

public sealed record DivineSign(int Settlement, int Region, string What, string Text) : SimEvent
{
    public override Cause Cause => Cause.Divine;
    public override string Kind => "divine.sign";
    public override string Describe() => Text;
}
