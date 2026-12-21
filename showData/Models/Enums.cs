namespace showData.Models;

public enum MeasurementStatus
{
    Valid = 0,
    Unstable = 1,
    Empty = 2,
    Excluded = 3,
    /// <summary>按信号采集到的原始曲线记录（不做稳定性判定）。</summary>
    Recorded = 4
}

public static class MeasurementStatusText
{
    public static string ToText(this MeasurementStatus s) => s switch
    {
        MeasurementStatus.Valid => "有效",
        MeasurementStatus.Unstable => "不稳定",
        MeasurementStatus.Empty => "空转",
        MeasurementStatus.Excluded => "剔除",
        MeasurementStatus.Recorded => "已记录",
        _ => "未知"
    };
}
