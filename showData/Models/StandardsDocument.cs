using System.Text.Json.Serialization;

namespace showData.Models;

/// <summary>全局判据；配置文件里以 g 为单位，运行时换算为 mg。</summary>
public sealed class CriteriaConfig
{
    public double SigmaLimitG { get; set; } = 0.02;
    public double RangeLimitG { get; set; } = 0.05;
    public int MinSamples { get; set; } = 30;
    public int EmptyDetectMs { get; set; } = 3000;
    public int StableBandMg { get; set; } = 20;
    public int StableWindowMs { get; set; } = 200;
    public int HoldAfterStableMs { get; set; } = 200;
    public double SlopeLimitMgS { get; set; } = 50;
    public int MaxMeasureMs { get; set; } = 5000;
    public int StartWeightMg { get; set; } = 500;

    [JsonIgnore] public int SigmaLimitMg => (int)Math.Round(SigmaLimitG * 1000.0);
    [JsonIgnore] public int RangeLimitMg => (int)Math.Round(RangeLimitG * 1000.0);
}

public sealed class StandardsDocument
{
    public int SchemaVersion { get; set; } = 1;
    public CriteriaConfig Criteria { get; set; } = new();
    public List<TestStandard> Standards { get; set; } = new();
}
