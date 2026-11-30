using SpxQuant.Domain.Calendar;
using SpxQuant.Domain.Common;
using SpxQuant.Domain.Indicators;
using SpxQuant.Domain.Market;

namespace SpxQuant.Domain.Signals;

/// <summary>
/// Pure, causal signal evaluation. Input: 1-minute bars (any amount of prior history). Only bars CONFIRMED at
/// <c>now</c> are used; 5-minute bars are rebuilt from complete 1-minute buckets. Regime comes from confirmed 5-minute bars,
/// entry timing from the last confirmed 1-minute bar. Because every input is filtered by <c>now</c>, evaluating with extra
/// future bars present gives the identical result (tested property).
/// </summary>
public sealed class SignalEngine(TradingCalendar calendar, SignalParameters parameters, IReadOnlyDictionary<StrategyId, ScoreModel>? models = null)
{
    public const int Min1mBars = 60;
    public const int Min5mBars = 64; // EMA50 + ADX(14) warm-up

    public SignalEvaluation Evaluate(IEnumerable<Bar> oneMinute, DateTimeOffset now)
    {
        var p = parameters;
        var b1 = oneMinute.Where(b => b.Duration == TimeSpan.FromMinutes(1) && b.IsConfirmedAt(now))
            .GroupBy(b => b.Start).Select(g => g.First()).OrderBy(b => b.Start).ToArray();
        var b5 = BarAggregator.Aggregate(b1, TimeSpan.FromMinutes(5), now).ToArray();
        var session = calendar.SessionAt(now);
        var noTrade = new List<NoTradeReason>();
        var features = new Dictionary<string, double?>();
        var lastEnd = b1.Length > 0 ? b1[^1].End : (DateTimeOffset?)null;

        if (session.Status == SessionStatus.Unknown) noTrade.Add(NoTradeReason.CalendarUnknown);
        else if (!session.IsTradingDay) noTrade.Add(NoTradeReason.MarketClosed);
        if (!calendar.IsEntryAllowed(now, out _) && session.IsTradingDay) noTrade.Add(NoTradeReason.OutsideEntryWindow);
        if (b1.Length < Min1mBars || b5.Length < Min5mBars)
        {
            noTrade.Add(NoTradeReason.InsufficientHistory);
            return new(now, lastEnd, Regime.Unknown, [$"Need >= {Min1mBars} 1m and {Min5mBars} complete 5m bars; have {b1.Length} / {b5.Length}"],
                noTrade, features, [], []);
        }

        // ---- 1-minute series (entry timing)
        var c1 = Series.Closes(b1);
        var ema9 = Series.Ema(c1, 9); var ema21 = Series.Ema(c1, 21); var ema50 = Series.Ema(c1, 50);
        var rsi = Series.Rsi(c1, 14); var atr1 = Series.Atr(b1, 14);
        var roc = Series.Roc(c1, 5); var acc = Series.Acceleration(roc); var rv = Series.RealizedVol(c1, 30);
        var anchor = SessionIndicators.SessionAverage(b1, p.AnchorKind);
        var anchorSlope = SessionIndicators.Slope(anchor, 5);
        var (rangeHi, rangeLo) = Series.PriorRange(b1, p.BreakoutLookback);
        var (momHi, momLo) = Series.PriorRange(b1, p.MomentumLookback);
        var i = b1.Length - 1;

        // ---- 5-minute series (regime)
        var c5 = Series.Closes(b5);
        var e9 = Series.Ema(c5, 9); var e21 = Series.Ema(c5, 21); var e50 = Series.Ema(c5, 50);
        var adx = Series.Adx(b5, 14); var atr5 = Series.Atr(b5, 14);
        var adxSlope = SessionIndicators.Slope(adx.Adx, 3);
        var j = b5.Length - 1;
        double? atrPct = null;
        if (atr5[j] is { } a5)
        {
            var window = atr5.Skip(Math.Max(0, j - p.CompressionLookback5m + 1)).Take(p.CompressionLookback5m).Where(v => v is not null).Select(v => v!.Value).ToArray();
            if (window.Length == p.CompressionLookback5m) atrPct = window.Count(v => v <= a5) / (double)window.Length;
        }

        var close = c1[i];
        var or = session.IsTradingDay ? SessionIndicators.Range(b1, session.Open!.Value, p.OpeningRangeMinutes, now) : null;
        double? Div(double? a, double? b) => a is { } x && b is { } y && y != 0 ? x / y : null;
        features["close"] = close;
        features["ema9_1m"] = ema9[i]; features["ema21_1m"] = ema21[i]; features["ema50_1m"] = ema50[i];
        features["rsi14_1m"] = rsi[i]; features["atr14_1m"] = atr1[i];
        features["roc5_1m"] = roc[i]; features["accel_1m"] = acc[i]; features["rv30_1m"] = rv[i];
        features["anchor"] = anchor[i];
        features["anchor_dev_atr"] = Div(anchor[i] is { } an ? close - an : null, atr1[i]);
        features["anchor_slope_atr"] = Div(anchorSlope[i], atr1[i]);
        features["dist_ema21_atr"] = Div(ema21[i] is { } m21 ? close - m21 : null, atr1[i]);
        features["ema9_5m"] = e9[j]; features["ema21_5m"] = e21[j]; features["ema50_5m"] = e50[j];
        features["adx14_5m"] = adx.Adx[j]; features["pdi14_5m"] = adx.PlusDi[j]; features["mdi14_5m"] = adx.MinusDi[j];
        features["adx_slope_5m"] = adxSlope[j]; features["atr_pct_5m"] = atrPct;
        features["minutes_since_open"] = session.Open is { } o ? (now - o).TotalMinutes : null;
        features["minutes_to_close"] = session.Close is { } cl ? (cl - now).TotalMinutes : null;
        features["or_high"] = or?.High; features["or_low"] = or?.Low;
        features["or_position"] = or is { } r && r.High > r.Low ? (close - r.Low) / (r.High - r.Low) : null;

        // ---- G: data quality / volatility gates
        if (session.IsTradingDay)
        {
            var from = now.AddMinutes(-p.GapLookbackMinutes) > session.Open!.Value ? now.AddMinutes(-p.GapLookbackMinutes) : session.Open.Value;
            var recent = b1.Where(b => b.Start >= from).ToArray();
            var expected = 0;
            for (var t = from; t + TimeSpan.FromMinutes(1) <= now && t < session.Close!.Value; t = t.AddMinutes(1)) expected++;
            if (recent.Length < expected) noTrade.Add(NoTradeReason.DataGap);
            if (now >= session.Open.Value.AddMinutes(2) && now <= session.Close!.Value && lastEnd < now.AddMinutes(-2)) noTrade.Add(NoTradeReason.StaleBars);
        }
        if (rv[i] is { } vol && vol > p.MaxRealizedVol) noTrade.Add(NoTradeReason.ExtremeVolatility);

        // ---- Regime (5-minute, confirmed)
        var regimeWhy = new List<string>();
        var regime = Regime.Unknown;
        if (e9[j] is { } f9 && e21[j] is { } f21 && e50[j] is { } f50 && adx.Adx[j] is { } ax && adx.PlusDi[j] is { } pd && adx.MinusDi[j] is { } md)
        {
            if (f9 > f21 && f21 > f50 && ax >= p.TrendAdxMin && pd > md) { regime = Regime.TrendUp; regimeWhy.Add($"5m EMA9>EMA21>EMA50, ADX {ax:F1} >= {p.TrendAdxMin}, +DI {pd:F1} > -DI {md:F1}"); }
            else if (f9 < f21 && f21 < f50 && ax >= p.TrendAdxMin && md > pd) { regime = Regime.TrendDown; regimeWhy.Add($"5m EMA9<EMA21<EMA50, ADX {ax:F1} >= {p.TrendAdxMin}, -DI {md:F1} > +DI {pd:F1}"); }
            else if (ax < p.TrendAdxMin && atrPct is { } ap && ap <= p.CompressionAtrPercentileMax) { regime = Regime.Compression; regimeWhy.Add($"ADX {ax:F1} < {p.TrendAdxMin} and 5m ATR in bottom {ap:P0} of last {p.CompressionLookback5m}"); }
            else if (ax < p.TrendAdxMin) { regime = Regime.Range; regimeWhy.Add($"ADX {ax:F1} < {p.TrendAdxMin}"); }
            else { regime = Regime.Transition; regimeWhy.Add($"ADX {ax:F1} but EMAs/DI not aligned"); }
        }
        else regimeWhy.Add("5m indicators still warming up");

        // ---- Strategies A–F on the last confirmed 1-minute bar
        var raw = new List<(StrategyId, OptionRight, List<string>)>();
        var bar = b1[i]; var prev = b1[i - 1];
        bool Has(params double?[] v) => v.All(x => x is not null);
        var nowEt = EasternTime.ToEastern(now).TimeOfDay;

        if (regime == Regime.TrendUp && Has(ema9[i], ema21[i], rsi[i]))
        {
            var touched = b1.Skip(i - p.PullbackLookback).Take(p.PullbackLookback).Any(x => (double)x.Low <= ema21[i]!.Value);
            if (touched && close > ema9[i] && bar.Close > bar.Open && rsi[i] is >= 40 and <= 70)
                raw.Add((StrategyId.TrendPullbackLong, OptionRight.Call, [$"5m TrendUp; low touched 1m EMA21 within {p.PullbackLookback} bars", $"close {close:F2} > EMA9 {ema9[i]:F2}, bullish bar", $"RSI {rsi[i]:F1} in [40,70]"]));
        }
        if (regime == Regime.TrendDown && Has(ema9[i], ema21[i], rsi[i]))
        {
            var touched = b1.Skip(i - p.PullbackLookback).Take(p.PullbackLookback).Any(x => (double)x.High >= ema21[i]!.Value);
            if (touched && close < ema9[i] && bar.Close < bar.Open && rsi[i] is >= 30 and <= 60)
                raw.Add((StrategyId.RallyRejectionShort, OptionRight.Put, [$"5m TrendDown; high touched 1m EMA21 within {p.PullbackLookback} bars", $"close {close:F2} < EMA9 {ema9[i]:F2}, bearish bar", $"RSI {rsi[i]:F1} in [30,60]"]));
        }
        if (regime is Regime.Range && Has(anchor[i - 1], atr1[i - 1], rsi[i], rsi[i - 1]))
        {
            var prevDev = ((double)prev.Close - anchor[i - 1]!.Value) / atr1[i - 1]!.Value;
            if (prevDev <= -p.MeanReversionDevAtr && bar.Close > prev.Close && rsi[i] > rsi[i - 1] && rsi[i - 1] < 35)
                raw.Add((StrategyId.AnchorMeanReversion, OptionRight.Call, [$"5m Range; prior close {prevDev:F2} ATR below session {p.AnchorKind}", "close turned up", $"RSI rising from {rsi[i - 1]:F1}"]));
            if (prevDev >= p.MeanReversionDevAtr && bar.Close < prev.Close && rsi[i] < rsi[i - 1] && rsi[i - 1] > 65)
                raw.Add((StrategyId.AnchorMeanReversion, OptionRight.Put, [$"5m Range; prior close {prevDev:F2} ATR above session {p.AnchorKind}", "close turned down", $"RSI falling from {rsi[i - 1]:F1}"]));
        }
        if (or is { } orr && nowEt < p.OrbLatestEntry.ToTimeSpan() && prev.Start >= orr.CompleteAt.AddMinutes(-1))
        {
            if (close > orr.High && (double)prev.Close <= orr.High && regime != Regime.TrendDown)
                raw.Add((StrategyId.OpeningRangeBreakout, OptionRight.Call, [$"close {close:F2} broke {p.OpeningRangeMinutes}m OR high {orr.High:F2}", $"before {p.OrbLatestEntry:HH\\:mm} ET", $"5m regime {regime} (not TrendDown)"]));
            if (close < orr.Low && (double)prev.Close >= orr.Low && regime != Regime.TrendUp)
                raw.Add((StrategyId.OpeningRangeBreakout, OptionRight.Put, [$"close {close:F2} broke {p.OpeningRangeMinutes}m OR low {orr.Low:F2}", $"before {p.OrbLatestEntry:HH\\:mm} ET", $"5m regime {regime} (not TrendUp)"]));
        }
        if (regime == Regime.Compression && Has(rangeHi[i], rangeLo[i]))
        {
            if (close > rangeHi[i]) raw.Add((StrategyId.CompressionBreakout, OptionRight.Call, [$"5m Compression (ATR pct {atrPct:P0})", $"close {close:F2} > prior {p.BreakoutLookback}-bar high {rangeHi[i]:F2}"]));
            if (close < rangeLo[i]) raw.Add((StrategyId.CompressionBreakout, OptionRight.Put, [$"5m Compression (ATR pct {atrPct:P0})", $"close {close:F2} < prior {p.BreakoutLookback}-bar low {rangeLo[i]:F2}"]));
        }
        if (Has(roc[i], acc[i], adxSlope[j], momHi[i], momLo[i]) && adxSlope[j] > 0)
        {
            if (regime == Regime.TrendUp && roc[i] > 0 && acc[i] > 0 && close > momHi[i])
                raw.Add((StrategyId.MomentumContinuation, OptionRight.Call, ["5m TrendUp with rising ADX", $"ROC5 {roc[i]:F3}% accelerating", $"new {p.MomentumLookback}-bar high"]));
            if (regime == Regime.TrendDown && roc[i] < 0 && acc[i] < 0 && close < momLo[i])
                raw.Add((StrategyId.MomentumContinuation, OptionRight.Put, ["5m TrendDown with rising ADX", $"ROC5 {roc[i]:F3}% accelerating down", $"new {p.MomentumLookback}-bar low"]));
        }

        var scored = raw.Select(r => new SignalCandidate(r.Item1, r.Item2, bar.End, r.Item3,
            models is not null && models.TryGetValue(r.Item1, out var m) ? m.Score(WithDirection(features, r.Item2)) : ScoreResult.Uncalibrated(r.Item1))).ToArray();
        return noTrade.Count == 0
            ? new(now, lastEnd, regime, regimeWhy, noTrade, features, scored, [])
            : new(now, lastEnd, regime, regimeWhy, noTrade, features, [], scored);
    }

    /// <summary>Models are fitted on direction-normalized features (+1 for CALL, −1 for PUT) so one model serves both sides.</summary>
    public static IReadOnlyDictionary<string, double?> WithDirection(IReadOnlyDictionary<string, double?> f, OptionRight right)
    {
        var d = new Dictionary<string, double?>(f) { ["direction"] = right == OptionRight.Call ? 1 : -1 };
        foreach (var k in new[] { "anchor_dev_atr", "anchor_slope_atr", "dist_ema21_atr", "roc5_1m", "accel_1m" })
            d[k + "_dir"] = f.TryGetValue(k, out var v) && v is { } x ? x * (right == OptionRight.Call ? 1 : -1) : null;
        return d;
    }
}
