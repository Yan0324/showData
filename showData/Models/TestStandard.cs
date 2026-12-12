using System.Text.Json.Serialization;

namespace showData.Models;

/// <summary>标准重量（测试点），对应 standards.json 中的一项。</summary>
public sealed class TestStandard
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double NominalG { get; set; }
    public double ToleranceG { get; set; }
    public int RepeatCount { get; set; } = 30;
    public double? StableBandMg { get; set; }
    public int? StableWindowMs { get; set; }
    public bool Enabled { get; set; } = true;
    public string? Note { get; set; }

    [JsonIgnore]
    public int NominalMg => (int)Math.Round(NominalG * 1000.0);

    [JsonIgnore]
    public int ToleranceMg => (int)Math.Round(ToleranceG * 1000.0);

    [JsonIgnore]
    public string DisplayName => $"{Name}（{NominalG:0.###} g）";

    public TestStandard Clone() => (TestStandard)MemberwiseClone();
}
