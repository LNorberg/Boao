using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Boao.Sim;
using Boao.Sim.Commands;
using Boao.Sim.Events;
using Godot;

namespace Boao.Game;

/// <summary>
/// Runs the simulation on a background thread and hands results to the main thread.
/// <para>
/// The main thread never touches <see cref="Simulation.World"/>. It reads the latest
/// immutable <see cref="WorldSnapshot"/>, drains new events from a queue, and submits commands,
/// which the simulation accepts from any thread.
/// </para>
/// </summary>
public partial class SimRunner : Node
{
    /// <summary>Simulated seasons per real second for each speed setting; 0 is paused.</summary>
    public static readonly int[] Speeds = { 0, 2, 4, 20, 100, 400 };

    private readonly ConcurrentQueue<SimEvent> _newEvents = new();
    private readonly object _lock = new();
    private Simulation _sim = null!;
    private Thread? _thread;
    private volatile bool _stopping;
    private volatile int _ticksPerSecond;
    private volatile WorldSnapshot? _latest;

    public ulong Seed => _sim.Seed;
    public Boao.Sim.World.WorldMap Map => _sim.World.Map;

    /// <summary>Most recent snapshot, or null before the first tick.</summary>
    public WorldSnapshot? Latest => _latest;

    public int TicksPerSecond
    {
        get => _ticksPerSecond;
        set => _ticksPerSecond = Mathf.Max(0, value);
    }

    public void Start(ulong seed)
    {
        if (_thread != null) throw new System.InvalidOperationException("Already started.");
        _sim = new Simulation(seed);
        _latest = _sim.CreateSnapshot();
        _thread = new Thread(Loop) { IsBackground = true, Name = "Boao simulation" };
        _thread.Start();
    }

    public void Submit(PlayerCommand command) => _sim.Submit(command);

    public bool TryDequeueEvent(out SimEvent e) => _newEvents.TryDequeue(out e!);

    /// <summary>
    /// Reads live simulation state from the main thread, pausing the sim thread meanwhile.
    /// Keep the query short and return copies, never live objects.
    /// </summary>
    public T Query<T>(System.Func<Simulation, T> query)
    {
        lock (_lock) return query(_sim);
    }

    public override void _ExitTree()
    {
        _stopping = true;
        _thread?.Join();
    }

    private void Loop()
    {
        var clock = Stopwatch.StartNew();
        double owed = 0; // ticks we are behind schedule
        double last = 0;

        while (!_stopping)
        {
            double now = clock.Elapsed.TotalSeconds;
            int tps = _ticksPerSecond;
            owed = tps == 0 ? 0 : System.Math.Min(owed + (now - last) * tps, 8);
            last = now;

            if (owed < 1)
            {
                Thread.Sleep(tps == 0 ? 15 : 2);
                continue;
            }

            lock (_lock)
            {
                int before = _sim.Ledger.Count;
                _sim.Step();
                for (int i = before; i < _sim.Ledger.Count; i++) _newEvents.Enqueue(_sim.Ledger.Entries[i]);
                _latest = _sim.CreateSnapshot();
            }
            owed -= 1;
        }
    }
}
