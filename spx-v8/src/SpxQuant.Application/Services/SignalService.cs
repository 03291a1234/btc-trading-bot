using SpxQuant.Application.Abstractions;
using SpxQuant.Domain.Common;
using SpxQuant.Domain.Market;
using SpxQuant.Domain.Signals;

namespace SpxQuant.Application.Services;

public sealed record SignalOptions
{
    /// <summary>Calendar days of 1m history fetched before "now" (must cover >= ~320 session minutes for 5m warm-up).</summary>
    public int LookbackDays { get; init; } = 7;
    /// <summary>The engine always sees exactly the last N confirmed 1m bars, live and in history, so both paths agree.</summary>
    public int WindowBars { get; init; } = 1200;
    public string Symbol { get; init; } = "SPX";
}

public sealed record ScoreModelSet(IReadOnlyDictionary<StrategyId, ScoreModel> Models, IReadOnlyList<string> Sources);

public sealed record SignalHistoryRow(DateTimeOffset EvaluatedAt, Regime Regime, IReadOnlyList<NoTradeReason> NoTrade,
    IReadOnlyList<SignalCandidate> Candidates, IReadOnlyList<SignalCandidate> Vetoed, IReadOnlyDictionary<string, double?> Features);

/// <summary>
/// Runs the signal engine on bars from the configured source. Signals are research output: they create no orders or
/// positions, and an LLM is never in this path. Each newly seen actionable candidate is written to the audit log once.
/// </summary>
public sealed class SignalService(IBarSource bars, ITradingCalendarProvider calendar, IClock clock, IAuditLog audit,
    SignalParameters parameters, ScoreModelSet models, SignalOptions options)
{
    private readonly HashSet<string> _audited = [];
    private readonly object _gate = new();
    private SignalEngine Engine => new(calendar.Calendar, parameters, models.Models);

    public async Task<SignalEvaluation> CurrentAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var history = await bars.GetOneMinuteBarsAsync(options.Symbol, now.AddDays(-options.LookbackDays), now, ct);
        var evaluation = Engine.Evaluate(Window(history, now), now);
        foreach (var c in evaluation.Candidates)
        {
            var key = $"{c.Strategy}|{c.Direction}|{c.DecisionAt:O}";
            bool isNew;
            lock (_gate) isNew = _audited.Add(key);
            if (isNew)
                await audit.AppendAsync("SIGNAL_CANDIDATE", c.Strategy.ToString(), new
                {
                    strategy = c.Strategy.ToString(), direction = c.Direction.ToString().ToUpperInvariant(), c.DecisionAt,
                    regime = evaluation.Regime.ToString(), score = c.Score.Score, scoreStatus = c.Score.Status.ToString(),
                    modelVersion = c.Score.ModelVersion, rationale = c.Rationale,
                }, ct);
        }
        return evaluation;
    }

    /// <summary>
    /// Walk-forward replay of one session: the engine is evaluated at the close of every minute using only bars confirmed
    /// by then. This is the research dataset (features at decision time) — the same code path as live, so no parity gap.
    /// </summary>
    public async Task<IReadOnlyList<SignalHistoryRow>> HistoryAsync(DateOnly date, bool candidatesOnly, CancellationToken ct)
    {
        var session = calendar.Calendar.SessionFor(date);
        if (!session.IsTradingDay) return [];
        var now = clock.UtcNow;
        var end = session.Close!.Value < now ? session.Close.Value : now;
        var all = (await bars.GetOneMinuteBarsAsync(options.Symbol, session.Open!.Value.AddDays(-options.LookbackDays), end, ct))
            .Where(b => b.IsConfirmedAt(end)).OrderBy(b => b.Start).ToArray();
        var engine = Engine;
        var rows = new List<SignalHistoryRow>();
        for (var t = session.Open.Value.AddMinutes(1); t <= end; t = t.AddMinutes(1))
        {
            ct.ThrowIfCancellationRequested();
            var e = engine.Evaluate(Window(all, t), t);
            if (candidatesOnly && e.Candidates.Count == 0 && e.Vetoed.Count == 0) continue;
            rows.Add(new(t, e.Regime, e.NoTrade, e.Candidates, e.Vetoed, e.Features));
        }
        return rows;
    }

    private IReadOnlyList<Bar> Window(IEnumerable<Bar> source, DateTimeOffset at)
    {
        var confirmed = source.Where(b => b.IsConfirmedAt(at)).OrderBy(b => b.Start).ToArray();
        return confirmed.Length <= options.WindowBars ? confirmed : confirmed[^options.WindowBars..];
    }
}
