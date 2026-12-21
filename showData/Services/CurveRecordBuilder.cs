using showData.Models;
using showData.Services.Sensor;

namespace showData.Services;

/// <summary>把一段采样切成可入库的原始曲线记录（不做稳定性判定）。</summary>
public static class CurveRecordBuilder
{
    /// <summary>整段超过该点数时等间隔抽稀（正常 2 s 窗口最多约 200 点）。</summary>
    public const int MaxPoints = 2_000;

    /// <summary>
    /// 构造一条记录：曲线偏移相对段起点（触发时刻），峰值/最小覆盖整段全部采样。
    /// 没有任何采样点时仍返回一条空曲线记录，保证“一个信号一条记录”。
    /// 整段最高重量低于 <paramref name="emptyThresholdMg"/> 时标记为“空转”（空秤转了一圈），
    /// 其余记“已记录”；不做任何稳定性判定。
    /// </summary>
    public static Measurement Build(long sessionId, TestStandard product, DateTimeOffset start,
        DateTimeOffset end, IReadOnlyList<SensorReading> samples, int emptyThresholdMg)
    {
        var step = samples.Count > MaxPoints ? (int)Math.Ceiling(samples.Count / (double)MaxPoints) : 1;
        var points = new List<CurvePoint>((samples.Count + step - 1) / step);
        var peak = int.MinValue;
        var min = int.MaxValue;
        foreach (var s in samples)
        {
            if (s.WeightMg > peak) peak = s.WeightMg;
            if (s.WeightMg < min) min = s.WeightMg;
        }

        for (var i = 0; i < samples.Count; i += step)
        {
            var s = samples[i];
            var offset = (int)Math.Round((s.Timestamp - start).TotalMilliseconds);
            if (offset < 0) offset = 0;
            points.Add(new CurvePoint(offset, s.WeightMg));
        }

        var duration = (int)Math.Round((end - start).TotalMilliseconds);
        if (duration < 0) duration = 0;

        return new Measurement
        {
            SessionId = sessionId,
            SensorId = 1,
            StandardId = product.Id,
            NominalMg = product.NominalMg,
            WeightMg = samples.Count > 0 ? samples[^1].WeightMg : 0,
            MeasuredAt = start,
            SampleCount = samples.Count,
            PeakMg = samples.Count > 0 ? peak : null,
            MinMg = samples.Count > 0 ? min : null,
            Status = samples.Count > 0 && peak >= emptyThresholdMg
                ? MeasurementStatus.Recorded
                : MeasurementStatus.Empty,
            DurationMs = duration,
            Curve = points
        };
    }
}
