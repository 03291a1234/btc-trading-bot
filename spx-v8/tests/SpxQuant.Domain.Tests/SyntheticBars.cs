using SpxQuant.Domain.Calendar;
using SpxQuant.Domain.Market;

namespace SpxQuant.Domain.Tests;

/// <summary>Deterministic SYNTHETIC 1-minute SPX-like sessions for tests. Not market data.</summary>
internal static class SyntheticBars
{
    public static readonly TradingCalendar Calendar = new(new(2026, 1, 1), new(2026, 12, 31),
        [new(new(2026, 11, 26), SessionStatus.Closed), new(new(2026, 11, 27), SessionStatus.EarlyClose, new TimeOnly(13, 0))], "test");

    /// <summary>Bars for every session in [from, to], price(i) = f(global minute index), small wick around open/close.</summary>
    public static List<Bar> Sessions(DateOnly from, DateOnly to, Func<int, double> price, double wick = 0.3)
    {
        var bars = new List<Bar>(); var k = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var s = Calendar.SessionFor(d);
            if (!s.IsTradingDay) continue;
            for (var t = s.Open!.Value; t < s.Close!.Value; t = t.AddMinutes(1), k++)
            {
                double o = price(k), c = price(k + 1);
                bars.Add(new Bar(t.ToUniversalTime(), TimeSpan.FromMinutes(1), (decimal)Math.Round(o, 2), (decimal)Math.Round(Math.Max(o, c) + wick, 2),
                    (decimal)Math.Round(Math.Min(o, c) - wick, 2), (decimal)Math.Round(c, 2), 0));
            }
        }
        return bars;
    }

    public static Func<int, double> RandomWalk(int seed, double drift = 0, double step = 1.0)
    {
        var rng = new Random(seed); var path = new List<double> { 7600 };
        return i => { while (path.Count <= i) path.Add(path[^1] + drift + (rng.NextDouble() - 0.5) * 2 * step); return path[i]; };
    }

    public static DateTimeOffset Et(int y, int m, int d, int h, int min) => Common.EasternTime.At(new(y, m, d), new(h, min));
}
