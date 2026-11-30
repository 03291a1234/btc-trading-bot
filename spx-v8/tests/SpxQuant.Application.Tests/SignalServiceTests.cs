using System.Text.Json;
using SpxQuant.Application.Services;
using SpxQuant.Domain.Calendar;
using SpxQuant.Domain.Common;
using SpxQuant.Domain.Market;
using SpxQuant.Domain.Signals;
using Xunit;

namespace SpxQuant.Application.Tests;

public class SignalServiceTests
{
    // SYNTHETIC: Monday flat-ish, Tuesday ORB breakout at 10:00 ET (09:59 bar closes above the 15-minute OR high).
    private static List<Bar> Bars()
    {
        var cal = new FakeCalendar().Calendar; var list = new List<Bar>(); var k = 0;
        foreach (var d in new[] { new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 3) })
        {
            var s = cal.SessionFor(d);
            for (var t = s.Open!.Value; t < s.Close!.Value; t = t.AddMinutes(1), k++)
            {
                double P(int i) => i < 420 ? 7600 + (i % 2 == 0 ? 1.5 : -1.5) : 7608 + 0.5 * (i - 420);
                double o = P(k), c = P(k + 1);
                list.Add(new Bar(t.ToUniversalTime(), TimeSpan.FromMinutes(1), (decimal)o, (decimal)(Math.Max(o, c) + 0.2), (decimal)(Math.Min(o, c) - 0.2), (decimal)c, 0));
            }
        }
        return list;
    }

    private static readonly DateTimeOffset At = EasternTime.At(new(2026, 11, 3), new(10, 0));

    private static (SignalService Service, MemoryAudit Audit, MutableClock Clock) Make()
    {
        var market = new FakeMarket { Bars = Bars() };
        var audit = new MemoryAudit(); var clock = new MutableClock(At);
        var svc = new SignalService(market, new FakeCalendar(), clock, audit, new SignalParameters(),
            new ScoreModelSet(new Dictionary<StrategyId, ScoreModel>(), []), new SignalOptions());
        return (svc, audit, clock);
    }

    [Fact] public async Task CurrentAuditsEachCandidateOnce()
    {
        var (svc, audit, _) = Make();
        var e = await svc.CurrentAsync(default);
        Assert.Contains(e.Candidates, c => c.Strategy == StrategyId.OpeningRangeBreakout && c.Direction == OptionRight.Call);
        await svc.CurrentAsync(default);
        Assert.Single(audit.Records, r => r.Kind == "SIGNAL_CANDIDATE" && r.Subject == "OpeningRangeBreakout");
        Assert.Contains("Uncalibrated", audit.Records[0].PayloadJson);
    }

    [Fact] public async Task HistoryRowEqualsLiveEvaluationAtTheSameMinute()
    {
        // History is computed after the session (clock at 16:30) but must match what live evaluation saw at 10:00.
        var (live, _, _) = Make();
        var current = await live.CurrentAsync(default);
        var (later, _, clock) = Make();
        clock.UtcNow = EasternTime.At(new(2026, 11, 3), new(16, 30));
        var rows = await later.HistoryAsync(new DateOnly(2026, 11, 3), candidatesOnly: false, default);
        var row = rows.Single(r => r.EvaluatedAt == At);
        Assert.Equal(JsonSerializer.Serialize(current.Features), JsonSerializer.Serialize(row.Features));
        Assert.Equal(JsonSerializer.Serialize(current.Candidates), JsonSerializer.Serialize(row.Candidates));
        Assert.Equal(390, rows.Count); // every minute close 09:31..16:00
    }

    [Fact] public async Task HistoryForAClosedDayIsEmpty()
    {
        var (svc, _, _) = Make();
        Assert.Empty(await svc.HistoryAsync(new DateOnly(2026, 11, 26), true, default));
    }
}
