using System.Diagnostics;
using Boao.Sim;
using Boao.Sim.Commands;
using Boao.Sim.Core;

// Headless runner: simulate a history without the game, for tuning and regression checks.
//
//   boao-sim [--seed N] [--years N | --full] [--ledger PATH] [--report-every YEARS] [--weather REGION:rain|dry:SEASONS@YEAR]...
//
// Prints a summary: elapsed time, simulated years per second, event counts by kind and the
// Ledger hash (identical for identical seed + inputs).

var opts = Options.Parse(args);
if (opts == null) return 1;

var sim = new Simulation(opts.Seed);

// Scripted divine interventions.
foreach (var (tick, command) in opts.Weather) sim.Schedule(tick, command);

long endTick = opts.Full ? SimDate.EndTick : SimDate.TicksForYears(opts.Years);
Console.WriteLine($"Boao sim: seed {opts.Seed}, {sim.World.Map.Regions.Count} regions, {endTick / SimDate.TicksPerYear} years");

var sw = Stopwatch.StartNew();
if (opts.ReportEvery > 0)
{
    Console.WriteLine($"  {"date",-14} {"sett.",5} {"pop",10} {"named",6} {"houses",6} {"famine",6}");
    long step = SimDate.TicksForYears(opts.ReportEvery);
    for (long t = 0; t < endTick; t = Math.Min(endTick, t + step))
    {
        sim.StepUntil(Math.Min(endTick, t + step));
        Report(sim);
    }
}
sim.StepUntil(endTick);
sw.Stop();

double years = endTick / (double)SimDate.TicksPerYear;
Console.WriteLine($"Reached {sim.Date} in {sw.Elapsed.TotalMilliseconds:F0} ms ({years / Math.Max(sw.Elapsed.TotalSeconds, 1e-9):N0} years/s)");
Console.WriteLine($"Ledger: {sim.Ledger.Count} events, hash {sim.Ledger.ComputeHash()[..16]}");
Console.WriteLine("  per year: " + string.Join(", ", sim.Ledger.Entries.GroupBy(e => e.Significance).OrderBy(g => g.Key)
    .Select(g => $"{g.Key} {g.Count() / years:0.0}")));
foreach (var g in sim.Ledger.Entries.GroupBy(e => (e.Kind, e.Cause)).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Cause))
    Console.WriteLine($"  {g.Key.Kind,-16} {g.Key.Cause,-8} {g.Count(),6}");

if (opts.LedgerPath != null)
{
    using var writer = new StreamWriter(opts.LedgerPath);
    sim.Ledger.WriteText(writer);
    Console.WriteLine($"Ledger written to {opts.LedgerPath}");
}
return 0;

static void Report(Simulation sim)
{
    var w = sim.World;
    var active = w.ActiveSettlements.ToList();
    Console.WriteLine($"  {sim.Date.ToString(),-14} {active.Count,5} {active.Sum(s => s.Population),10:N0} {w.Active.Count,6} " +
                      $"{w.Houses.Count(h => !h.Extinct),6} {active.Count(s => s.InFamine),6}");
}

sealed class Options
{
    public ulong Seed { get; private set; } = 1;
    public int Years { get; private set; } = 300;
    public bool Full { get; private set; }
    public int ReportEvery { get; private set; }
    public string? LedgerPath { get; private set; }
    public List<(long Tick, PlayerCommand Command)> Weather { get; } = new();

    public static Options? Parse(string[] args)
    {
        var o = new Options();
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--seed": o.Seed = ulong.Parse(Next()); break;
                    case "--years": o.Years = int.Parse(Next()); break;
                    case "--full": o.Full = true; break;
                    case "--report-every": o.ReportEvery = int.Parse(Next()); break;
                    case "--ledger": o.LedgerPath = Next(); break;
                    case "--weather": o.Weather.Add(ParseWeather(Next())); break;
                    case "-h":
                    case "--help":
                        PrintUsage();
                        return null;
                    default: throw new ArgumentException($"Unknown option {args[i]}");
                }
            }
            if (o.Years <= 0) throw new ArgumentException("--years must be positive");
            return o;
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
        {
            Console.Error.WriteLine(e.Message);
            PrintUsage();
            return null;
        }
    }

    // REGION:rain|dry:SEASONS@YEAR, YEAR counted from the start of the run.
    private static (long, PlayerCommand) ParseWeather(string spec)
    {
        var at = spec.Split('@');
        var parts = at[0].Split(':');
        if (parts.Length != 3) throw new ArgumentException($"Bad --weather '{spec}'");
        var intent = parts[1] switch
        {
            "rain" => WeatherIntent.SendRain,
            "dry" => WeatherIntent.WithholdRain,
            _ => throw new ArgumentException($"Weather must be rain or dry, got '{parts[1]}'"),
        };
        long tick = at.Length > 1 ? SimDate.TicksForYears(int.Parse(at[1])) : 0;
        return (tick, new WeatherCommand(parts[0], intent, int.Parse(parts[2])));
    }

    private static void PrintUsage() => Console.Error.WriteLine(
        "usage: boao-sim [--seed N] [--years N | --full] [--ledger PATH] [--report-every YEARS] [--weather REGION:rain|dry:SEASONS@YEAR]...");
}
