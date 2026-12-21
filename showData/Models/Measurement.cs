namespace showData.Models;

/// <summary>曲线采样点：相对本次测量起点的毫秒偏移与重量（mg）。</summary>
public readonly record struct CurvePoint(int OffsetMs, int WeightMg);

public sealed class Measurement
{
    public long Id { get; set; }
    public long? SessionId { get; set; }
    public int SensorId { get; set; } = 1;
    public string? StandardId { get; set; }
    public int? NominalMg { get; set; }
    public int WeightMg { get; set; }
    public int? DeviationMg { get; set; }
    public DateTimeOffset MeasuredAt { get; set; } = DateTimeOffset.Now;
    public int? StableMs { get; set; }
    public int? SampleCount { get; set; }
    public int? StableStdMg { get; set; }
    public int? PeakMg { get; set; }
    public int? MinMg { get; set; }
    /// <summary>本段采样时长（信号到下一信号/收尾），来自 MeasurementCurve.DurationMs。</summary>
    public int? DurationMs { get; set; }
    public MeasurementStatus Status { get; set; } = MeasurementStatus.Valid;
    public int QualityFlags { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public List<CurvePoint> Curve { get; set; } = new();

    public string StatusText => Status.ToText();
    public string? StandardName { get; set; }
}
