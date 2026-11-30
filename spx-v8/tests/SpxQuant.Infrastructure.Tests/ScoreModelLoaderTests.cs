using SpxQuant.Domain.Signals;
using SpxQuant.Infrastructure.Signals;
using Xunit;

namespace SpxQuant.Infrastructure.Tests;

public sealed class ScoreModelLoaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spxq-models-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact] public void LoadsTheModelWrittenByThePythonResearchCode()
    {
        // tests/fixtures/models/synthetic-orb.json is produced by research/tests (SPXQ_WRITE_FIXTURE=1): the schema contract between the languages.
        var set = ScoreModelLoader.Load(Path.Combine(RepoPaths.Root, "tests/fixtures/models"));
        var m = Assert.Single(set.Models).Value;
        Assert.Equal(StrategyId.OpeningRangeBreakout, m.Strategy);
        Assert.Equal("Synthetic", m.Training.DataProvenance);
        var r = m.Score(new Dictionary<string, double?> { ["f"] = 0.5 });
        Assert.Equal(ScoreStatus.Calibrated, r.Status);
        Assert.InRange(r.Probability!.Value, 0, 1);
    }

    [Fact] public void MissingDirectoryMeansNoModels() => Assert.Empty(ScoreModelLoader.Load(_dir).Models);

    [Fact] public void RepositoryShipsNoModels() => Assert.Empty(ScoreModelLoader.Load(Path.Combine(RepoPaths.Root, "config/models")).Models);

    [Fact] public void InvalidOrDuplicateModelsBlockLoading()
    {
        Directory.CreateDirectory(_dir);
        var good = File.ReadAllText(Path.Combine(RepoPaths.Root, "tests/fixtures/models/synthetic-orb.json"));
        File.WriteAllText(Path.Combine(_dir, "a.json"), good);
        File.WriteAllText(Path.Combine(_dir, "b.json"), good);
        Assert.Contains("second model", Assert.Throws<InvalidDataException>(() => ScoreModelLoader.Load(_dir)).Message);
        File.Delete(Path.Combine(_dir, "b.json"));
        File.WriteAllText(Path.Combine(_dir, "a.json"), good.Replace("\"testCount\": ", "\"testCount\": 0, \"x\": "));
        Assert.Contains("out-of-sample", Assert.Throws<InvalidDataException>(() => ScoreModelLoader.Load(_dir)).Message);
    }
}
