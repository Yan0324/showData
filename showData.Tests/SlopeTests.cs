using showData.Models;
using showData.Services;
using Xunit;

namespace showData.Tests;

public class SlopeTests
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
    public void Slow_ramp_with_small_range_is_rejected_by_slope()
    {
        var judge = new StabilityJudge(Options());
        judge.Start(0);
        JudgeOutcome? result = null;
        // 每 20 ms 上涨 1.5 mg = 75 mg/s；200 ms 内极差约 13.5 mg，但斜率超过 50 mg/s
        for (var t = 0; t <= 5200 && result is null; t += 20)
        {
            var weight = t < 20 ? 0 : 100_000 + t * 75 / 1000;
            result = judge.Add(weight, t);
            if (result is not null) Assert.NotEqual(MeasurementStatus.Valid, result.Status);
        }

        Assert.NotNull(result);
        Assert.Equal(MeasurementStatus.Unstable, result!.Status);
    }
}
