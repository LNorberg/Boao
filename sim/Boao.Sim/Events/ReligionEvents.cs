using Boao.Sim.World;

namespace Boao.Sim.Events;

/// <summary>
/// Something that happened in the religious life of the world: an interpretation, a prophet's
/// calling or arrest, a movement spreading, a faith emerging. One record type with a stable
/// <see cref="Kind"/> keeps the many kinds cheap; subjects are ids (-1 when not applicable).
/// </summary>
public sealed record ReligionEvent(
    string KindId, Cause TrueCause, Significance Level, string Text,
    int Settlement = -1, int Person = -1, int Prophet = -1, int Movement = -1, int Deity = -1, int Faith = -1, int From = -1) : SimEvent
{
    public override Cause Cause => TrueCause;
    public override string Kind => KindId;
    public override Significance Significance => Level;
    public override string Describe() => Text;
}

/// <summary>
/// An echo: history has fallen into the shape of a familiar story (DESIGN.md §6). Recorded by
/// the archetype detectors with a strength and a scripture-style passage.
/// </summary>
public sealed record EchoDetected(
    string Archetype, string Title, double Strength, string Summary, string Passage,
    int Settlement, int Person, int Prophet) : SimEvent
{
    public override Cause Cause => Cause.System;
    public override string Kind => "echo." + Archetype;
    public override Significance Significance => Significance.Major;
    public override string Describe() => $"Echo of {Title} ({Strength:P0}): {Summary}";
}
