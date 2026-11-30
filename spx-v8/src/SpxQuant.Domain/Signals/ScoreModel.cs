namespace SpxQuant.Domain.Signals;

/// <summary>
/// Probability model for one strategy, FITTED OFFLINE on labeled historical outcomes (research/spxquant/calibration.py).
/// Probability = isotonic( sigmoid( intercept + Σ coef_i · (x_i − mean_i) / std_i ) ). Score = round(100 · probability).
/// No hand-set weights: a strategy without a fitted model is reported UNCALIBRATED with no score.
/// </summary>
public sealed record ScoreModel(
    int SchemaVersion,
    StrategyId Strategy,
    string Version,
    LabelDefinition Label,
    IReadOnlyList<string> Features,
    IReadOnlyList<double> Means,
    IReadOnlyList<double> Stds,
    IReadOnlyList<double> Coefficients,
    double Intercept,
    IReadOnlyList<double> IsotonicX,
    IReadOnlyList<double> IsotonicY,
    TrainingSummary Training)
{
    public IReadOnlyList<string> Validate()
    {
        var e = new List<string>();
        if (SchemaVersion != 1) e.Add("unsupported schema");
        var n = Features.Count;
        if (n == 0 || Means.Count != n || Stds.Count != n || Coefficients.Count != n) e.Add("feature/coefficient length mismatch");
        if (Stds.Any(s => !(s > 0) || double.IsNaN(s))) e.Add("standard deviations must be positive");
        if (Coefficients.Concat(Means).Append(Intercept).Any(v => double.IsNaN(v) || double.IsInfinity(v))) e.Add("non-finite parameter");
        if (IsotonicX.Count != IsotonicY.Count || IsotonicX.Count < 2) e.Add("isotonic table needs >= 2 matching points");
        for (var i = 1; i < IsotonicX.Count && i < IsotonicY.Count; i++)
        {
            if (IsotonicX[i] <= IsotonicX[i - 1]) e.Add("isotonic x must increase strictly");
            if (IsotonicY[i] < IsotonicY[i - 1]) e.Add("isotonic y must be non-decreasing");
        }
        if (IsotonicY.Any(y => y is < 0 or > 1)) e.Add("isotonic y must be in [0,1]");
        if (Training.TestCount < 1) e.Add("model has no out-of-sample evaluation");
        return e.Distinct().ToArray();
    }

    public ScoreResult Score(IReadOnlyDictionary<string, double?> features)
    {
        var linear = Intercept;
        var contributions = new Dictionary<string, double>();
        for (var i = 0; i < Features.Count; i++)
        {
            if (!features.TryGetValue(Features[i], out var v) || v is not { } x || double.IsNaN(x))
                return ScoreResult.Unavailable(Strategy, $"feature '{Features[i]}' unavailable", Version);
            var c = Coefficients[i] * (x - Means[i]) / Stds[i];
            contributions[Features[i]] = Math.Round(c, 4);
            linear += c;
        }
        var raw = 1 / (1 + Math.Exp(-linear));
        var p = Isotonic(raw);
        return new ScoreResult(ScoreStatus.Calibrated, (int)Math.Round(100 * p), Math.Round(p, 4), Version,
            contributions.OrderByDescending(kv => Math.Abs(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value), null, Label, Training);
    }

    private double Isotonic(double raw)
    {
        if (raw <= IsotonicX[0]) return IsotonicY[0];
        if (raw >= IsotonicX[^1]) return IsotonicY[^1];
        var i = 1;
        while (IsotonicX[i] < raw) i++;
        var t = (raw - IsotonicX[i - 1]) / (IsotonicX[i] - IsotonicX[i - 1]);
        return IsotonicY[i - 1] + t * (IsotonicY[i] - IsotonicY[i - 1]);
    }
}

/// <summary>What the probability means: underlying reaches +Target·ATR before −Stop·ATR within Horizon minutes (index proxy, not option P&L).</summary>
public sealed record LabelDefinition(int HorizonMinutes, double TargetAtr, double StopAtr);

public sealed record TrainingSummary(DateOnly TrainFrom, DateOnly TrainTo, DateOnly TestFrom, DateOnly TestTo, int TrainCount, int TestCount,
    double TestBrier, double TestBaseRate, string DataProvenance);

public enum ScoreStatus { Calibrated, Uncalibrated, Unavailable }

public sealed record ScoreResult(
    ScoreStatus Status,
    int? Score,
    double? Probability,
    string? ModelVersion,
    IReadOnlyDictionary<string, double>? Contributions,
    string? Note,
    LabelDefinition? Label = null,
    TrainingSummary? Training = null)
{
    public static ScoreResult Uncalibrated(StrategyId s) => new(ScoreStatus.Uncalibrated, null, null, null, null,
        $"No fitted model for {s}; score withheld (no hand-set weights). Not eligible for paper trading.");
    public static ScoreResult Unavailable(StrategyId s, string why, string version) => new(ScoreStatus.Unavailable, null, null, version, null, why);
}
