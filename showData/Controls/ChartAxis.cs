using showData.Models;

namespace showData.Controls;

/// <summary>
/// 曲线控件的刻度选择逻辑：与绘制分离，便于单元测试。
/// 纵轴优先 1 g 一格，量程大了自动加粗；横轴按 0.2 s 标注，细刻度取一个采样节拍。
/// </summary>
public static class ChartAxis
{
    /// <summary>纵轴最多画多少条网格线（含 0 g 那条）。</summary>
    public const int MaxGridLines = 11;

    // 单位 mg：100 mg 只在亚克量程用得上；1 g 起步覆盖常规产品，再往上按 2/5/10 加粗。
    private static readonly int[] WeightStepsMg =
    {
        100, 200, 500,
        1_000, 2_000, 5_000,
        10_000, 20_000, 50_000,
        100_000, 200_000, 500_000,
        1_000_000, 2_000_000, 5_000_000
    };

    // 单位 ms：0.2 s 起步，太密时退到 0.5/1/2/5 s。
    private static readonly int[] TimeStepsMs = { 200, 500, 1_000, 2_000, 5_000 };

    /// <summary>纵轴步长（mg）：量程 ≥ 2 g 时最小 1 g 一格；更大时按 2/5/10… 加粗，保证网格不超过 11 条。</summary>
    public static int PickWeightStepMg(int maxWeightMg)
    {
        var floor = maxWeightMg >= 2_000 ? 1_000 : 100;
        foreach (var step in WeightStepsMg)
        {
            if (step < floor) continue;
            if ((int)Math.Ceiling(maxWeightMg / (double)step) <= MaxGridLines) return step;
        }

        return WeightStepsMg[^1];
    }

    /// <summary>纵轴刻度值（mg），从 0 起、按步长递增，不越过量程上限。</summary>
    public static IReadOnlyList<int> WeightTicksMg(int maxWeightMg)
    {
        var ticks = new List<int>();
        if (maxWeightMg <= 0)
        {
            ticks.Add(0);
            return ticks;
        }

        var step = PickWeightStepMg(maxWeightMg);
        for (var v = 0; v <= maxWeightMg; v += step) ticks.Add(v);
        return ticks;
    }

    /// <summary>横轴主刻度步长（ms）：默认 0.2 s，按可用宽度保证刻度间距 ≥ 52 px。</summary>
    public static int PickTimeStepMs(int maxOffsetMs, double axisWidth)
    {
        if (maxOffsetMs <= 0 || axisWidth <= 0) return TimeStepsMs[0];
        foreach (var step in TimeStepsMs)
        {
            if (axisWidth * step / maxOffsetMs >= 52) return step;
        }

        return TimeStepsMs[^1];
    }

    /// <summary>横轴细刻度步长 = 一个采样节拍（相邻点间隔的中位数）；过密时成倍加粗，最多约 80 格。</summary>
    public static double PickMinorStepMs(IReadOnlyList<CurvePoint> points, int maxOffsetMs, int maxTicks = 80)
    {
        var step = 20.0;
        if (points.Count > 1)
        {
            var diffs = new List<int>(points.Count - 1);
            for (var i = 1; i < points.Count; i++)
            {
                var diff = points[i].OffsetMs - points[i - 1].OffsetMs;
                if (diff > 0) diffs.Add(diff);
            }

            if (diffs.Count > 0)
            {
                diffs.Sort();
                step = diffs[diffs.Count / 2];
            }
        }

        step = Math.Clamp(step, 5, 200);
        while (maxOffsetMs / step > maxTicks) step *= 2;
        return step;
    }
}
