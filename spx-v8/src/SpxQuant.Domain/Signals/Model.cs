using SpxQuant.Domain.Indicators;
using SpxQuant.Domain.Market;

namespace SpxQuant.Domain.Signals;

public enum StrategyId
{
    /// <summary>A: bullish trend pullback.</summary>
    TrendPullbackLong,
    /// <summary>B: bearish rally rejection.</summary>
    RallyRejectionShort,
    /// <summary>C: VWAP/TWAP mean reversion.</summary>
    AnchorMeanReversion,
    /// <summary>D: opening range breakout.</summary>
    OpeningRangeBreakout,
    /// <summary>E: volatility compression breakout.</summary>
    CompressionBreakout,
    /// <summary>F: momentum continuation.</summary>
    MomentumContinuation,
}

public enum Regime { Unknown, TrendUp, TrendDown, Range, Compression, Transition }

/// <summary>G: reasons the no-trade layer vetoes every strategy at this instant.</summary>
public enum NoTradeReason
{
    InsufficientHistory,
    DataGap,
    StaleBars,
    OutsideEntryWindow,
    MarketClosed,
    CalendarUnknown,
    ExtremeVolatility,
}

/// <summary>
/// Rule parameters. These are UNTESTED STARTING HYPOTHESES chosen from common practice, not values optimized on data.
/// Phase 8 walk-forward validation decides whether any strategy survives; parameters are frozen per validation fold.
/// </summary>
public sealed record SignalParameters
{
    public AnchorPriceKind AnchorKind { get; init; } = AnchorPriceKind.Twap;
    public int OpeningRangeMinutes { get; init; } = 15;
    public double TrendAdxMin { get; init; } = 20;
    public double CompressionAtrPercentileMax { get; init; } = 0.20;
    public int CompressionLookback5m { get; init; } = 20;
    public int PullbackLookback { get; init; } = 3;
    public double MeanReversionDevAtr { get; init; } = 2.0;
    public int BreakoutLookback { get; init; } = 20;
    public int MomentumLookback { get; init; } = 10;
    public TimeOnly OrbLatestEntry { get; init; } = new(11, 30);
    public double MaxRealizedVol { get; init; } = 0.60;
    public int GapLookbackMinutes { get; init; } = 15;
}

public sealed record SignalCandidate(
    StrategyId Strategy,
    OptionRight Direction,
    /// <summary>Close time of the 1-minute bar the decision is based on (the earliest moment it could be known).</summary>
    DateTimeOffset DecisionAt,
    IReadOnlyList<string> Rationale,
    ScoreResult Score);

public sealed record SignalEvaluation(
    DateTimeOffset EvaluatedAt,
    DateTimeOffset? LastBarEnd,
    Regime Regime,
    IReadOnlyList<string> RegimeRationale,
    IReadOnlyList<NoTradeReason> NoTrade,
    IReadOnlyDictionary<string, double?> Features,
    IReadOnlyList<SignalCandidate> Candidates,
    /// <summary>Raw rule hits that the no-trade layer vetoed (kept for research; never actionable).</summary>
    IReadOnlyList<SignalCandidate> Vetoed);
