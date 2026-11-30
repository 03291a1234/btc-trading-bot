using SpxQuant.Domain.Market;

namespace SpxQuant.Domain.Indicators;

/// <summary>
/// Indicator series over CONFIRMED bars. Every function is causal: element i depends only on bars[0..i], so evaluating a
/// prefix of the input yields exactly the prefix of the output (no repainting). This is enforced by property tests.
/// Values are null until enough history exists (warm-up) — never back-filled.
/// </summary>
public static class Series
{
    public static double[] Closes(IReadOnlyList<Bar> bars) => bars.Select(b => (double)b.Close).ToArray();

    /// <summary>EMA seeded with the SMA of the first <paramref name="period"/> values.</summary>
    public static double?[] Ema(IReadOnlyList<double> x, int period)
    {
        Check(period);
        var r = new double?[x.Count];
        if (x.Count < period) return r;
        var k = 2.0 / (period + 1);
        var ema = x.Take(period).Average();
        r[period - 1] = ema;
        for (var i = period; i < x.Count; i++) r[i] = ema = x[i] * k + ema * (1 - k);
        return r;
    }

    /// <summary>Wilder smoothing (RMA) seeded with an SMA; used by RSI, ATR and ADX.</summary>
    public static double?[] Rma(IReadOnlyList<double?> x, int period)
    {
        Check(period);
        var r = new double?[x.Count];
        int start = -1;
        for (var i = 0; i < x.Count; i++) if (x[i] is not null) { start = i; break; }
        if (start < 0 || x.Count - start < period) return r;
        var window = x.Skip(start).Take(period).ToArray();
        if (window.Any(v => v is null)) return r;
        var v0 = window.Average(v => v!.Value);
        r[start + period - 1] = v0;
        for (var i = start + period; i < x.Count; i++)
        {
            if (x[i] is not { } xi) return r; // gap: stop rather than invent values
            r[i] = v0 = (v0 * (period - 1) + xi) / period;
        }
        return r;
    }

    public static double?[] Rsi(IReadOnlyList<double> close, int period = 14)
    {
        var gains = new double?[close.Count]; var losses = new double?[close.Count];
        for (var i = 1; i < close.Count; i++) { var d = close[i] - close[i - 1]; gains[i] = Math.Max(d, 0); losses[i] = Math.Max(-d, 0); }
        var ag = Rma(gains, period); var al = Rma(losses, period);
        return ag.Select((g, i) => g is { } gv && al[i] is { } lv ? (double?)(lv == 0 ? (gv == 0 ? 50 : 100) : 100 - 100 / (1 + gv / lv)) : null).ToArray();
    }

    public static double?[] TrueRange(IReadOnlyList<Bar> b)
    {
        var tr = new double?[b.Count];
        for (var i = 1; i < b.Count; i++)
        {
            double h = (double)b[i].High, l = (double)b[i].Low, pc = (double)b[i - 1].Close;
            tr[i] = Math.Max(h - l, Math.Max(Math.Abs(h - pc), Math.Abs(l - pc)));
        }
        return tr;
    }

    public static double?[] Atr(IReadOnlyList<Bar> b, int period = 14) => Rma(TrueRange(b), period);

    public sealed record AdxResult(double?[] Adx, double?[] PlusDi, double?[] MinusDi);

    /// <summary>Wilder ADX / +DI / -DI.</summary>
    public static AdxResult Adx(IReadOnlyList<Bar> b, int period = 14)
    {
        var plus = new double?[b.Count]; var minus = new double?[b.Count];
        for (var i = 1; i < b.Count; i++)
        {
            var up = (double)(b[i].High - b[i - 1].High); var down = (double)(b[i - 1].Low - b[i].Low);
            plus[i] = up > down && up > 0 ? up : 0; minus[i] = down > up && down > 0 ? down : 0;
        }
        var atr = Atr(b, period); var sp = Rma(plus, period); var sm = Rma(minus, period);
        var pdi = new double?[b.Count]; var mdi = new double?[b.Count]; var dx = new double?[b.Count];
        for (var i = 0; i < b.Count; i++)
        {
            if (atr[i] is not { } a || a == 0 || sp[i] is not { } p || sm[i] is not { } m) continue;
            pdi[i] = 100 * p / a; mdi[i] = 100 * m / a;
            var s = pdi[i]!.Value + mdi[i]!.Value;
            dx[i] = s == 0 ? 0 : 100 * Math.Abs(pdi[i]!.Value - mdi[i]!.Value) / s;
        }
        return new(Rma(dx, period), pdi, mdi);
    }

    /// <summary>Rate of change in percent over <paramref name="lag"/> bars.</summary>
    public static double?[] Roc(IReadOnlyList<double> x, int lag)
    {
        Check(lag);
        return x.Select((v, i) => i >= lag && x[i - lag] != 0 ? (double?)(100 * (v / x[i - lag] - 1)) : null).ToArray();
    }

    /// <summary>Difference of consecutive ROC values (momentum acceleration).</summary>
    public static double?[] Acceleration(IReadOnlyList<double?> roc) =>
        roc.Select((v, i) => i > 0 && v is { } a && roc[i - 1] is { } b ? (double?)(a - b) : null).ToArray();

    /// <summary>Annualized realized volatility of log returns over a rolling window (minute bars: 252 x 390 periods/year).</summary>
    public static double?[] RealizedVol(IReadOnlyList<double> close, int window, double periodsPerYear = 252 * 390)
    {
        Check(window);
        var r = new double?[close.Count];
        for (var i = window; i < close.Count; i++)
        {
            var rets = Enumerable.Range(i - window + 1, window).Select(j => Math.Log(close[j] / close[j - 1])).ToArray();
            var mean = rets.Average();
            r[i] = Math.Sqrt(rets.Sum(v => (v - mean) * (v - mean)) / (window - 1) * periodsPerYear);
        }
        return r;
    }

    /// <summary>Highest high / lowest low of the PREVIOUS <paramref name="n"/> bars (excludes the current bar).</summary>
    public static (double?[] High, double?[] Low) PriorRange(IReadOnlyList<Bar> b, int n)
    {
        Check(n);
        var hi = new double?[b.Count]; var lo = new double?[b.Count];
        for (var i = n; i < b.Count; i++)
        {
            hi[i] = (double)b.Skip(i - n).Take(n).Max(x => x.High);
            lo[i] = (double)b.Skip(i - n).Take(n).Min(x => x.Low);
        }
        return (hi, lo);
    }

    private static void Check(int period) { if (period < 1) throw new ArgumentOutOfRangeException(nameof(period)); }
}
