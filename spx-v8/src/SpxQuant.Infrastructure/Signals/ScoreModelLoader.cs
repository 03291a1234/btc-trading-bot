using System.Text.Json;
using System.Text.Json.Serialization;
using SpxQuant.Application.Services;
using SpxQuant.Domain.Signals;

namespace SpxQuant.Infrastructure.Signals;

/// <summary>Loads fitted score models (config/models/*.json). An invalid or duplicate model blocks startup; none is fine (UNCALIBRATED).</summary>
public static class ScoreModelLoader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static ScoreModelSet Load(string directory)
    {
        if (!Directory.Exists(directory)) return new(new Dictionary<StrategyId, ScoreModel>(), []);
        var models = new Dictionary<StrategyId, ScoreModel>();
        var sources = new List<string>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal))
        {
            var m = JsonSerializer.Deserialize<ScoreModel>(File.ReadAllText(file), Json) ?? throw new InvalidDataException($"{file}: empty model");
            var problems = m.Validate();
            if (problems.Count > 0) throw new InvalidDataException($"{file}: invalid score model: {string.Join("; ", problems)}");
            if (!models.TryAdd(m.Strategy, m)) throw new InvalidDataException($"{file}: second model for {m.Strategy}");
            sources.Add($"{Path.GetFileName(file)} ({m.Strategy} {m.Version})");
        }
        return new(models, sources);
    }
}
