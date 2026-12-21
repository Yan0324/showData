using showData.Controls;
using showData.Models;
using Xunit;

namespace showData.Tests;

public class ChartAxisTests
{
    [Theory]
    [InlineData(10_001, 1_000)]   // 10 g 量程：严格 1 g 一格
    [InlineData(10_000, 1_000)]
    [InlineData(2_000, 1_000)]
    [InlineData(25_000, 5_000)]   // 25 g：1 g 会画 25 条，退到 5 g
    [InlineData(100_200, 10_000)] // 100 g：退到 10 g
    [InlineData(1_000_000, 100_000)]
    public void Weight_step_fits_at_most_eleven_lines(int maxWeightMg, int expectedStepMg)
    {
        Assert.Equal(expectedStepMg, ChartAxis.PickWeightStepMg(maxWeightMg));
    }

    [Fact]
    public void Weight_ticks_start_at_zero_and_stay_inside_range()
    {
        var ticks = ChartAxis.WeightTicksMg(10_001);

        Assert.Equal(0, ticks[0]);
        Assert.Equal(10_000, ticks[^1]);
        Assert.True(ticks.Count <= ChartAxis.MaxGridLines);
        Assert.Equal(11, ticks.Count);
        Assert.All(ticks, t => Assert.True(t <= 10_001));
    }

    [Fact]
    public void Weight_ticks_never_exceed_grid_limit_for_large_ranges()
    {
        foreach (var maxWeightMg in new[] { 10_001, 25_000, 100_200, 500_000, 1_000_000, 5_000_000 })
        {
            var ticks = ChartAxis.WeightTicksMg(maxWeightMg);
            Assert.InRange(ticks.Count, 2, ChartAxis.MaxGridLines);
        }
    }

    [Fact]
    public void Sub_gram_range_falls_back_to_finer_step()
    {
        // 600 mg 上 1 g 只有一格（0），必须退到 100 mg 才有意义
        Assert.Equal(100, ChartAxis.PickWeightStepMg(600));
        Assert.Equal(new[] { 0, 100, 200, 300, 400, 500, 600 }, ChartAxis.WeightTicksMg(600));
    }

    [Theory]
    [InlineData(1_600, 900, 200)]   // 1.6 s/900 px：0.2 s 一格，间距 118 px
    [InlineData(6_000, 900, 500)]   // 6 s：0.2 s 只剩 30 px，退到 0.5 s
    [InlineData(20_000, 900, 2_000)]
    public void Time_step_keeps_labels_apart(int maxOffsetMs, double width, int expectedStepMs)
    {
        Assert.Equal(expectedStepMs, ChartAxis.PickTimeStepMs(maxOffsetMs, width));
    }

    [Fact]
    public void Minor_step_follows_the_sampling_interval()
    {
        var twenty = Points(step: 20);
        var forty = Points(step: 40);

        Assert.Equal(20, ChartAxis.PickMinorStepMs(twenty, twenty[^1].OffsetMs));
        Assert.Equal(40, ChartAxis.PickMinorStepMs(forty, forty[^1].OffsetMs));
    }

    [Fact]
    public void Minor_step_never_draws_a_solid_comb()
    {
        var points = Points(step: 5, count: 1_000); // 5 s，1 ms 一个点
        var step = ChartAxis.PickMinorStepMs(points, points[^1].OffsetMs);

        Assert.True(points[^1].OffsetMs / step <= 80);
        Assert.True(step >= 5);
    }

    private static List<CurvePoint> Points(int step, int count = 81)
    {
        var list = new List<CurvePoint>(count);
        for (var i = 0; i < count; i++) list.Add(new CurvePoint(i * step, 0));
        return list;
    }
}
