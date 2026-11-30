using SpxQuant.Domain.Common;
using SpxQuant.Domain.Market;

namespace SpxQuant.Domain.Indicators;

public enum AnchorPriceKind
{
    /// <summary>Volume-weighted average price of the session (requires real volume).</summary>
    Vwap,
    /// <summary>Time-weighted (equal-weight typical price). Used when the instrument has no volume — e.g. the SPX index.</summary>
    Twap,
}

public static class SessionIndicators
{
    /// <summary>
    /// Session-anchored average price, reset at each Eastern trading date. The kind is chosen by the CALLER per instrument,
    /// never inferred from the data (inferring it from later bars would repaint earlier values). SPX is an index with no traded
    /// volume (vendors report 0), so SPX uses <see cref="AnchorPriceKind.Twap"/>. With Vwap, a bar without positive volume
    /// makes the rest of that session null rather than silently mixing weightings.
    /// </summary>
    public static double?[] SessionAverage(IReadOnlyList<Bar> b, AnchorPriceKind kind)
    {
        var r = new double?[b.Count];
        double num = 0, den = 0; DateOnly? day = null; var broken = false;
        for (var i = 0; i < b.Count; i++)
        {
            var d = EasternTime.DateOf(b[i].Start);
            if (d != day) { num = 0; den = 0; day = d; broken = false; }
            if (kind == AnchorPriceKind.Vwap && b[i].Volume is not > 0) broken = true;
            if (broken) continue;
            var typical = (double)(b[i].High + b[i].Low + b[i].Close) / 3;
            var w = kind == AnchorPriceKind.Vwap ? (double)b[i].Volume!.Value : 1.0;
            num += typical * w; den += w;
            r[i] = num / den;
        }
        return r;
    }

    /// <summary>Slope of a series in units per bar over <paramref name="lag"/> bars.</summary>
    public static double?[] Slope(IReadOnlyList<double?> x, int lag) =>
        x.Select((v, i) => i >= lag && v is { } a && x[i - lag] is { } b ? (double?)((a - b) / lag) : null).ToArray();

    public sealed record OpeningRange(DateOnly Date, double High, double Low, DateTimeOffset CompleteAt);

    /// <summary>
    /// Opening range of the session containing <paramref name="asOf"/>: high/low of the first <paramref name="minutes"/> minutes.
    /// Null until the range has fully elapsed and every constituent bar exists.
    /// </summary>
    public static OpeningRange? Range(IReadOnlyList<Bar> oneMinute, DateTimeOffset sessionOpen, int minutes, DateTimeOffset asOf)
    {
        var complete = sessionOpen.AddMinutes(minutes);
        if (asOf < complete) return null;
        var window = oneMinute.Where(x => x.Start >= sessionOpen && x.End <= complete && x.IsConfirmedAt(asOf)).ToArray();
        if (window.Length != minutes) return null;
        return new(EasternTime.DateOf(sessionOpen), (double)window.Max(x => x.High), (double)window.Min(x => x.Low), complete);
    }
}
