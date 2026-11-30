using SpxQuant.Domain.Signals;
using Xunit;

namespace SpxQuant.Domain.Tests;

public class ScoreModelTests
{
    private static ScoreModel Model(double[]? coef = null, double[]? isoX = null, double[]? isoY = null, int testCount = 50) => new(1,
        StrategyId.OpeningRangeBreakout, "test-1", new LabelDefinition(30, 1, 1), ["a", "b"], [0, 10], [1, 2], coef ?? [1, -0.5], 0.2,
        isoX ?? [0, 1], isoY ?? [0, 1],
        new TrainingSummary(new(2026, 1, 1), new(2026, 6, 30), new(2026, 7, 1), new(2026, 9, 30), 400, testCount, 0.21, 0.4, "Observed"));

    [Fact] public void ScoreIsCalibratedLogisticWithExplanations()
    {
        var r = Model().Score(new Dictionary<string, double?> { ["a"] = 1, ["b"] = 14 });
        // linear = 0.2 + 1*(1-0)/1 + -0.5*(14-10)/2 = 0.2 + 1 - 1 = 0.2 -> sigmoid 0.5498
        Assert.Equal(ScoreStatus.Calibrated, r.Status);
        Assert.Equal(0.5498, r.Probability!.Value, 4);
        Assert.Equal(55, r.Score);
        Assert.Equal(1.0, r.Contributions!["a"]);
        Assert.Equal(-1.0, r.Contributions["b"]);
    }

    [Fact] public void IsotonicMapIsApplied()
    {
        var r = Model(isoX: [0, 0.5, 1], isoY: [0.1, 0.3, 0.3]).Score(new Dictionary<string, double?> { ["a"] = 0, ["b"] = 10 });
        // raw = sigmoid(0.2) = 0.5498 -> between 0.5 and 1 -> 0.3
        Assert.Equal(0.3, r.Probability!.Value, 6);
    }

    [Fact] public void MissingFeatureGivesNoScore() =>
        Assert.Equal(ScoreStatus.Unavailable, Model().Score(new Dictionary<string, double?> { ["a"] = 1, ["b"] = null }).Status);

    [Fact] public void ValidationRejectsBrokenModels()
    {
        Assert.Empty(Model().Validate());
        Assert.NotEmpty(Model(coef: [1]).Validate());
        Assert.NotEmpty(Model(isoX: [0, 0], isoY: [0, 1]).Validate());
        Assert.NotEmpty(Model(isoX: [0, 1], isoY: [0.5, 0.2]).Validate());
        Assert.NotEmpty(Model(testCount: 0).Validate()); // no out-of-sample evidence -> not allowed
    }

    [Fact] public void DirectionNormalizedFeatures()
    {
        var f = SignalEngine.WithDirection(new Dictionary<string, double?> { ["roc5_1m"] = 0.2 }, Market.OptionRight.Put);
        Assert.Equal(-1, f["direction"]);
        Assert.Equal(-0.2, f["roc5_1m_dir"]);
    }
}
