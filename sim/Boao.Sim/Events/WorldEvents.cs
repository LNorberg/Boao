namespace Boao.Sim.Events;

// Events about settlements and people. Each carries the ids later systems need (interpretation,
// archetype detection) plus a prepared Ledger line.

public sealed record FamineBegan(int Settlement, int Region, Significance Level, string Text) : SimEvent
{
    public override Cause Cause => Cause.Nature;
    public override string Kind => "famine.began";
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

public sealed record FamineEnded(int Settlement, int Seasons, int Deaths, int Emigrants, Significance Level, string Text) : SimEvent
{
    public override Cause Cause => Cause.Nature;
    public override string Kind => "famine.ended";
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

public sealed record MigrationBegan(int From, int To, int ToRegion, Significance Level, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "migration.began";
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

public sealed record SettlementFounded(int Settlement, int Region, int FoundedFrom, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "settlement.founded";
    public override Significance Significance => Significance.Major;
    public override string Describe() => Text;
}

public sealed record SettlementAbandoned(int Settlement, int MergedInto, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "settlement.abandoned";
    public override Significance Significance => Significance.Major;
    public override string Describe() => Text;
}

public sealed record SettlementGrew(int Settlement, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "settlement.grew";
    public override string Describe() => Text;
}

public sealed record PersonBorn(int Person, int Father, int Mother, int Settlement, Significance Level, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "person.born";
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

public sealed record PersonDied(int Person, int Settlement, Boao.Sim.World.DeathCause DeathCause, Significance Level, string Text) : SimEvent
{
    public override Cause Cause => Cause.Nature;
    public override string Kind => "person.died";
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

public sealed record Married(int A, int B, int Settlement, Significance Level, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "person.married";
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

public sealed record RulerSucceeded(int Settlement, int NewRuler, int OldRuler, bool NewDynasty, Significance Level, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "ruler.succeeded";
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

public sealed record HouseholdMigrated(int Head, int From, int To, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "household.migrated";
    public override Significance Significance => Significance.Normal;
    public override string Describe() => Text;
}

public sealed record HouseRose(int House, int Settlement, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "house.rose";
    public override Significance Significance => Significance.Minor;
    public override string Describe() => Text;
}

public sealed record HouseExtinct(int House, int Settlement, string Text) : SimEvent
{
    public override Cause Cause => Cause.Human;
    public override string Kind => "house.extinct";
    public override Significance Significance => Significance.Minor;
    public override string Describe() => Text;
}

public sealed record WorldPopulated(int Settlements, long People, int Named, string Text) : SimEvent
{
    public override Cause Cause => Cause.System;
    public override string Kind => "world.populated";
    public override string Describe() => Text;
}
