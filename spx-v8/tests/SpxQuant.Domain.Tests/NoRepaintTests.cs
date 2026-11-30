using System.Text.Json;
using SpxQuant.Domain.Indicators;
using SpxQuant.Domain.Market;
using SpxQuant.Domain.Signals;
using Xunit;

namespace SpxQuant.Domain.Tests;

/// <summary>
/// The no-repaint property (backlog P3-02): a value computed at bar i from bars[0..i] must equal the value at i computed
/// later from more bars. Checked for every indicator on random synthetic paths, and for the full engine.
/// </summary>
public class NoRepaintTests
{
    private static readonly List<Bar> Bars = SyntheticBars.Sessions(new(2026, 11, 2), new(2026, 11, 4), SyntheticBars.RandomWalk(7, step: 1.5));

    public static IEnumerable<object[]> Indicators() => new (string, Func<IReadOnlyList<Bar>, double?[]>)[]
    {
        ("ema21", b => Series.Ema(Series.Closes(b), 21)),
        ("rsi14", b => Series.Rsi(Series.Closes(b), 14)),
        ("atr14", b => Series.Atr(b, 14)),
        ("adx14", b => Series.Adx(b, 14).Adx),
        ("pdi14", b => Series.Adx(b, 14).PlusDi),
        ("roc5", b => Series.Roc(Series.Closes(b), 5)),
        ("accel", b => Series.Acceleration(Series.Roc(Series.Closes(b), 5))),
        ("rv30", b => Series.RealizedVol(Series.Closes(b), 30)),
        ("priorHigh20", b => Series.PriorRange(b, 20).High),
        ("twap", b => SessionIndicators.SessionAverage(b, AnchorPriceKind.Twap)),
        ("twapSlope", b => SessionIndicators.Slope(SessionIndicators.SessionAverage(b, AnchorPriceKind.Twap), 5)),
    }.Select(x => new object[] { x.Item1, x.Item2 });

    [Theory, MemberData(nameof(Indicators))]
    public void PrefixEvaluationEqualsFullEvaluation(string name, Func<IReadOnlyList<Bar>, double?[]> f)
    {
        var full = f(Bars);
        var rng = new Random(name.GetHashCode(StringComparison.Ordinal));
        for (var trial = 0; trial < 25; trial++)
        {
            var k = rng.Next(1, Bars.Count);
            var prefix = f(Bars.Take(k).ToArray());
            for (var i = 0; i < k; i++) Assert.True(prefix[i] == full[i], $"{name} repaints at {i} (prefix {k}): {prefix[i]} vs {full[i]}");
        }
    }

    [Fact]
    public void EngineIgnoresBarsThatHaveNotClosedYet()
    {
        var engine = new SignalEngine(SyntheticBars.Calendar, new SignalParameters());
        var times = Enumerable.Range(0, 40).Select(i => SyntheticBars.Et(2026, 11, 4, 9, 36).AddMinutes(i * 9).AddSeconds(i % 3 * 20)).ToArray();
        foreach (var t in times)
        {
            var withFuture = engine.Evaluate(Bars, t);
            var withoutFuture = engine.Evaluate(Bars.Where(b => b.Start < t), t); // includes the forming bar, which must also be ignored
            Assert.Equal(JsonSerializer.Serialize(withoutFuture), JsonSerializer.Serialize(withFuture));
        }
    }
}
