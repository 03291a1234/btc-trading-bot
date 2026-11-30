using SpxQuant.Domain.Market;
using SpxQuant.Domain.Signals;
using Xunit;
using static SpxQuant.Domain.Tests.SyntheticBars;

namespace SpxQuant.Domain.Tests;

public class SignalEngineTests
{
    private static SignalEngine Engine(SignalParameters? p = null, IReadOnlyDictionary<StrategyId, ScoreModel>? m = null) => new(SyntheticBars.Calendar, p ?? new SignalParameters(), m);
    private static readonly DateOnly Mon = new(2026, 11, 2), Tue = new(2026, 11, 3);

    [Fact] public void InsufficientHistoryIsNoTradeWithUnknownRegime()
    {
        var bars = Sessions(Tue, Tue, i => 7600);
        var e = Engine().Evaluate(bars, Et(2026, 11, 3, 10, 0));
        Assert.Equal(Regime.Unknown, e.Regime);
        Assert.Contains(NoTradeReason.InsufficientHistory, e.NoTrade);
    }

    [Fact] public void SteadyUptrendIsTrendUpAndDowntrendIsTrendDown()
    {
        Assert.Equal(Regime.TrendUp, Engine().Evaluate(Sessions(Mon, Tue, i => 7500 + 0.2 * i + Math.Sin(i / 3.0)), Et(2026, 11, 3, 11, 0)).Regime);
        Assert.Equal(Regime.TrendDown, Engine().Evaluate(Sessions(Mon, Tue, i => 7700 - 0.2 * i + Math.Sin(i / 3.0)), Et(2026, 11, 3, 11, 0)).Regime);
    }

    [Fact] public void QuietMarketIsRangeOrCompression()
    {
        var e = Engine().Evaluate(Sessions(Mon, Tue, i => 7600 + 2 * Math.Sin(i / 7.0)), Et(2026, 11, 3, 11, 0));
        Assert.Contains(e.Regime, new[] { Regime.Range, Regime.Compression });
    }

    [Fact] public void OpeningRangeBreakoutFiresOnceOnTheCross()
    {
        // Monday flat; Tuesday: 15-minute OR between 7598 and 7602, flat until 10:00, then a jump above the OR high.
        Func<int, double> price = i => i < 390 + 30 ? 7600 + (i % 2 == 0 ? 1.5 : -1.5) : 7608 + 0.5 * (i - 420);
        var bars = Sessions(Mon, Tue, price, wick: 0.2);
        var at = Et(2026, 11, 3, 10, 0); // the 09:59 bar closes at price(420), the first value above the OR
        var e = Engine().Evaluate(bars, at);
        var orb = Assert.Single(e.Candidates.Concat(e.Vetoed), c => c.Strategy == StrategyId.OpeningRangeBreakout);
        Assert.Equal(OptionRight.Call, orb.Direction);
        Assert.Equal(at, orb.DecisionAt);
        Assert.Contains(orb.Rationale, r => r.Contains("OR high"));
        // One minute later price is still above the OR, but there's no new cross.
        var later = Engine().Evaluate(bars, at.AddMinutes(1));
        Assert.DoesNotContain(later.Candidates.Concat(later.Vetoed), c => c.Strategy == StrategyId.OpeningRangeBreakout);
    }

    [Fact] public void OrbNotAllowedAfterCutoff()
    {
        Func<int, double> price = i => i < 390 + 150 ? 7600 + (i % 2 == 0 ? 1.5 : -1.5) : 7610;
        var e = Engine().Evaluate(Sessions(Mon, Tue, price, wick: 0.2), Et(2026, 11, 3, 12, 1));
        Assert.DoesNotContain(e.Candidates.Concat(e.Vetoed), c => c.Strategy == StrategyId.OpeningRangeBreakout);
    }

    [Fact] public void TrendPullbackLongFiresAfterTouchingEma21()
    {
        // Strong uptrend with a sharp 3-bar dip at Tuesday 11:00, then a bullish recovery bar.
        Func<int, double> price = i =>
        {
            var baseLine = 7500 + 0.25 * i;
            var k = i - (390 + 90);
            return k switch { 0 => baseLine, 1 => baseLine - 4, 2 => baseLine - 6, 3 => baseLine - 3, _ => baseLine };
        };
        var bars = Sessions(Mon, Tue, price, wick: 0.1);
        var hits = Enumerable.Range(0, 5).Select(m => Engine().Evaluate(bars, Et(2026, 11, 3, 11, 1).AddMinutes(m)))
            .SelectMany(e => e.Candidates.Concat(e.Vetoed)).Where(c => c.Strategy == StrategyId.TrendPullbackLong).ToArray();
        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.Equal(OptionRight.Call, h.Direction));
    }

    [Fact] public void CompressionBreakoutFiresOnRangeExpansion()
    {
        // Monday volatile, Tuesday very quiet until 11:00, then a break above the prior 20-bar high.
        Func<int, double> price = i => i < 390 ? 7600 + 15 * Math.Sin(i / 5.0) : i < 390 + 90 ? 7600 + 0.3 * Math.Sin(i) : 7603 + 0.5 * (i - 480);
        var bars = Sessions(Mon, Tue, price, wick: 0.05);
        var e = Engine().Evaluate(bars, Et(2026, 11, 3, 11, 1));
        Assert.Equal(Regime.Compression, e.Regime);
        Assert.Contains(e.Candidates.Concat(e.Vetoed), c => c.Strategy == StrategyId.CompressionBreakout && c.Direction == OptionRight.Call);
    }

    [Fact] public void NoTradeGatesVetoCandidates()
    {
        Func<int, double> price = i => i < 390 + 30 ? 7600 + (i % 2 == 0 ? 1.5 : -1.5) : 7608 + 0.5 * (i - 420);
        var bars = Sessions(Mon, Tue, price, wick: 0.2);
        // Data gap: drop the 09:55 minute.
        var gap = bars.Where(b => b.Start != Et(2026, 11, 3, 9, 50)).ToArray();
        var e = Engine().Evaluate(gap, Et(2026, 11, 3, 10, 0));
        Assert.Contains(NoTradeReason.DataGap, e.NoTrade);
        Assert.Empty(e.Candidates);
        Assert.Contains(e.Vetoed, c => c.Strategy == StrategyId.OpeningRangeBreakout);
        // Stale: 5 minutes past the last bar during the session.
        var stale = bars.Where(b => b.Start < Et(2026, 11, 3, 10, 0)).ToArray();
        Assert.Contains(NoTradeReason.StaleBars, Engine().Evaluate(stale, Et(2026, 11, 3, 10, 5)).NoTrade);
        // Before 09:35 ET.
        Assert.Contains(NoTradeReason.OutsideEntryWindow, Engine().Evaluate(bars, Et(2026, 11, 3, 9, 33)).NoTrade);
        // Weekend.
        Assert.Contains(NoTradeReason.MarketClosed, Engine().Evaluate(bars, Et(2026, 11, 7, 11, 0)).NoTrade);
        // Extreme volatility (tiny ceiling).
        Assert.Contains(NoTradeReason.ExtremeVolatility, Engine(new SignalParameters { MaxRealizedVol = 0.0001 }).Evaluate(bars, Et(2026, 11, 3, 10, 0)).NoTrade);
    }

    [Fact] public void CandidatesWithoutModelsAreUncalibrated()
    {
        Func<int, double> price = i => i < 390 + 30 ? 7600 + (i % 2 == 0 ? 1.5 : -1.5) : 7608 + 0.5 * (i - 420);
        var e = Engine().Evaluate(Sessions(Mon, Tue, price, wick: 0.2), Et(2026, 11, 3, 10, 0));
        Assert.NotEmpty(e.Candidates);
        Assert.All(e.Candidates, c => { Assert.Equal(ScoreStatus.Uncalibrated, c.Score.Status); Assert.Null(c.Score.Score); });
    }
}
