namespace Boao.Sim.Events;

/// <summary>
/// Publishes events into the Ledger and to subscribers.
/// <para>
/// Systems that react within the same tick subscribe by type. Systems that process the whole
/// tick's output at once (interpretation, archetype detection) read <see cref="ThisTick"/>
/// from their later pipeline phase.
/// </para>
/// </summary>
public sealed class EventBus
{
    private readonly Ledger _ledger;
    private readonly List<SimEvent> _thisTick = new();
    private readonly Dictionary<Type, List<Action<SimEvent>>> _handlers = new();

    public EventBus(Ledger ledger) => _ledger = ledger;

    public long CurrentTick { get; private set; }

    /// <summary>Events published so far in the current tick, in order.</summary>
    public IReadOnlyList<SimEvent> ThisTick => _thisTick;

    public void Subscribe<T>(Action<T> handler) where T : SimEvent
    {
        if (!_handlers.TryGetValue(typeof(T), out var list))
            _handlers[typeof(T)] = list = new List<Action<SimEvent>>();
        list.Add(e => handler((T)e));
    }

    public T Publish<T>(T e) where T : SimEvent
    {
        e.Tick = CurrentTick;
        _ledger.Append(e);
        _thisTick.Add(e);

        // Dispatch to handlers registered for this type or any base type.
        for (Type? t = e.GetType(); t != null && t != typeof(object); t = t.BaseType)
        {
            if (_handlers.TryGetValue(t, out var list))
                foreach (var h in list) h(e);
        }
        return e;
    }

    internal void BeginTick(long tick)
    {
        CurrentTick = tick;
        _thisTick.Clear();
    }
}
