using SpxQuant.Domain.Indicators;
using SpxQuant.Domain.Market;
using Xunit;

namespace SpxQuant.Domain.Tests;

public class IndicatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 14, 30, 0, TimeSpan.Zero);
    private static Bar B(int i, double o, double h, double l, double c, long? v = 0) =>
        new(T0.AddMinutes(i), TimeSpan.FromMinutes(1), (decimal)o, (decimal)h, (decimal)l, (decimal)c, v);

    [Fact] public void EmaGoldenValues()
    {
        // period 3: seed = SMA(1,2,3)=2; k=0.5 -> 2*0.5+4*0.5=3; 3*0.5+5*0.5=4
        Assert.Equal(new double?[] { null, null, 2, 3, 4 }, Series.Ema([1, 2, 3, 4, 5], 3));
        Assert.All(Series.Ema([1, 2], 3), v => Assert.Null(v));
    }

    [Fact] public void RsiExtremesAndBalanced()
    {
        var up = Enumerable.Range(0, 30).Select(i => 100.0 + i).ToArray();
        Assert.Equal(100, Series.Rsi(up, 14)[^1]);
        Assert.Equal(0, Series.Rsi(up.Reverse().ToArray(), 14)[^1]);
        var zigzag = Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? 100.0 : 101.0).ToArray();
        Assert.InRange(Series.Rsi(zigzag, 14)[^1]!.Value, 45, 55);
        Assert.Null(Series.Rsi(up, 14)[13]); // warm-up: first value at index 14
        Assert.NotNull(Series.Rsi(up, 14)[14]);
    }

    [Fact] public void AtrOfConstantRangeBarsEqualsRange()
    {
        var bars = Enumerable.Range(0, 40).Select(i => B(i, 100, 101, 99, 100)).ToArray();
        Assert.Equal(2.0, Series.Atr(bars, 14)[^1]!.Value, 9);
        Assert.Null(Series.TrueRange(bars)[0]); // needs a previous close
    }

    [Fact] public void AdxDetectsUptrend()
    {
        var bars = Enumerable.Range(0, 80).Select(i => B(i, 100 + i, 101.5 + i, 99.5 + i, 101 + i)).ToArray();
        var r = Series.Adx(bars, 14);
        Assert.True(r.PlusDi[^1] > r.MinusDi[^1]);
        Assert.True(r.Adx[^1] > 50);
    }

    [Fact] public void RocAccelerationAndRealizedVol()
    {
        Assert.Equal(10.0, Series.Roc([100, 105, 110], 2)[2]!.Value, 9);
        Assert.Equal(new double?[] { null, null, 2 }, Series.Acceleration([null, 1, 3]));
        var geometric = Enumerable.Range(0, 50).Select(i => 100 * Math.Pow(1.001, i)).ToArray();
        Assert.Equal(0, Series.RealizedVol(geometric, 20)[^1]!.Value, 6); // constant return -> zero volatility
    }

    [Fact] public void PriorRangeExcludesCurrentBar()
    {
        var bars = new[] { B(0, 1, 2, 0.5, 1), B(1, 1, 3, 0.8, 1), B(2, 1, 10, 0.1, 1) };
        var (hi, lo) = Series.PriorRange(bars, 2);
        Assert.Equal(3, hi[2]); Assert.Equal(0.5, lo[2]);
    }

    [Fact] public void SessionAverageResetsDailyAndVwapNeedsVolume()
    {
        var d1 = new[] { B(0, 10, 12, 8, 10), B(1, 10, 12, 8, 10) };
        var nextDay = new Bar(T0.AddDays(1), TimeSpan.FromMinutes(1), 20, 22, 18, 20, 0);
        var twap = SessionIndicators.SessionAverage([.. d1, nextDay], AnchorPriceKind.Twap);
        Assert.Equal(10, twap[1]); Assert.Equal(20, twap[2]);
        Assert.All(SessionIndicators.SessionAverage(d1, AnchorPriceKind.Vwap), v => Assert.Null(v)); // SPX volume 0
        var withVol = new[] { B(0, 10, 12, 8, 10, 100), B(1, 20, 22, 18, 20, 300) };
        Assert.Equal(17.5, SessionIndicators.SessionAverage(withVol, AnchorPriceKind.Vwap)[1]!.Value, 9);
    }

    [Fact] public void OpeningRangeOnlyWhenCompleteAndConfirmed()
    {
        var bars = Enumerable.Range(0, 20).Select(i => B(i, 100, 100 + i, 100 - i, 100)).ToArray();
        Assert.Null(SessionIndicators.Range(bars, T0, 15, T0.AddMinutes(14).AddSeconds(59)));
        var or = SessionIndicators.Range(bars, T0, 15, T0.AddMinutes(15))!;
        Assert.Equal(114, or.High); Assert.Equal(86, or.Low);
        Assert.Null(SessionIndicators.Range(bars.Where((_, i) => i != 3).ToArray(), T0, 15, T0.AddMinutes(20))); // missing minute
    }
}
