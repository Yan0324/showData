using showData.Models;
using showData.Services;
using Xunit;

namespace showData.Tests;

public class StabilityJudgeTests
{
    private static JudgeOptions Options() => new()
    {
        StartWeightMg = 500,
        StableBandMg = 20,
        StableWindowMs = 200,
        HoldAfterStableMs = 200,
        SlopeLimitMgS = 50,
        MaxMeasureMs = 5000,
        EmptyDetectMs = 3000
    };

    [Fact]
    public void Stable_weight_produces_valid_result()
    {
        var judge = new StabilityJudge(Options());
        judge.Start(0);
        JudgeOutcome? result = null;
        for (var t = 0; t <= 1500 && result is null; t += 20)
        {
            var noise = (t / 20) % 2 == 0 ? 2 : -2;
            result = judge.Add(100_000 + noise, t);
        }

        Assert.NotNull(result);
        Assert.Equal(MeasurementStatus.Valid, result!.Status);
        Assert.InRange(result.WeightMg, 99_990, 100_010);
        Assert.NotNull(result.StdMg);
        Assert.NotNull(result.StableMs);
        Assert.True(result.Points.Count > 5);
    }

    [Fact]
    public void No_weight_produces_empty_result()
    {
        var judge = new StabilityJudge(Options());
        judge.Start(0);
        JudgeOutcome? result = null;
        for (var t = 0; t <= 3200 && result is null; t += 20)
        {
            result = judge.Add(0, t);
        }

        Assert.NotNull(result);
        Assert.Equal(MeasurementStatus.Empty, result!.Status);
        Assert.Equal(0, result.WeightMg);
    }

    [Fact]
    public void Rising_weight_never_stabilizes_and_times_out()
    {
        var judge = new StabilityJudge(Options());
        judge.Start(0);
        JudgeOutcome? result = null;
        for (var t = 0; t <= 5200 && result is null; t += 20)
        {
            var weight = t < 20 ? 0 : 1000 + t * 100; // 100 mg/ms = 100 g/s
            result = judge.Add(weight, t);
        }

        Assert.NotNull(result);
        Assert.Equal(MeasurementStatus.Unstable, result!.Status);
    }

    [Fact]
    public void Cancel_stops_the_cycle()
    {
        var judge = new StabilityJudge(Options());
        judge.Start(0);
        judge.Add(0, 20);
        judge.Cancel();
        Assert.Null(judge.Add(100_000, 40));
    }
}
