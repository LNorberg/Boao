namespace Boao.Sim.Core;

public enum Season { Spring, Summer, Autumn, Winter }

/// <summary>
/// Converts simulation ticks (one per season) to calendar dates.
/// Years are stored astronomically (1 BCE = 0, 2 BCE = -1) so arithmetic has no gap;
/// they are displayed with BCE/CE, which has no year zero.
/// </summary>
public readonly record struct SimDate(long Tick)
{
    public const int TicksPerYear = 4;

    /// <summary>Astronomical year of tick 0: 2000 BCE.</summary>
    public const int StartAstronomicalYear = -1999;

    /// <summary>Astronomical year of the soft end of a run: 700 CE.</summary>
    public const int EndAstronomicalYear = 700;

    public static long EndTick => (long)(EndAstronomicalYear - StartAstronomicalYear + 1) * TicksPerYear;

    // Floor division: ticks before the start (births of the first generation) are negative.
    public long AstronomicalYear => StartAstronomicalYear + (long)Math.Floor(Tick / (double)TicksPerYear);

    public Season Season => (Season)(((Tick % TicksPerYear) + TicksPerYear) % TicksPerYear);

    public bool IsBce => AstronomicalYear <= 0;

    /// <summary>Year number as displayed, without era (e.g. 2000 for 2000 BCE).</summary>
    public long DisplayYear => IsBce ? 1 - AstronomicalYear : AstronomicalYear;

    public static long TicksForYears(int years) => (long)years * TicksPerYear;

    public static SimDate FromYear(long displayYear, bool bce, Season season = Season.Spring)
    {
        long astro = bce ? 1 - displayYear : displayYear;
        return new SimDate((astro - StartAstronomicalYear) * TicksPerYear + (int)season);
    }

    public override string ToString() => $"{DisplayYear} {(IsBce ? "BCE" : "CE")}, {Season}";
}
