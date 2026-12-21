using System.Text.Json;
using showData.Models;
using Xunit;

namespace showData.Tests;

/// <summary>测量兜底超时（criteria.measureTimeoutMs）的解析与生效值。</summary>
public class MeasureTimeoutConfigTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public void Absent_key_falls_back_to_max_measure_plus_padding()
    {
        // 已部署机器的 standards.json 没有这个键，必须保持原有 8000 ms 行为
        var json = """
        {
          "criteria": {
            "maxMeasureMs": 5000,
            "emptyDetectMs": 3000
          },
          "standards": [{ "id": "P1", "name": "A", "nominalG": 5, "toleranceG": 0.1 }]
        }
        """;

        var doc = JsonSerializer.Deserialize<StandardsDocument>(json, Options)!;

        Assert.Equal(0, doc.Criteria.MeasureTimeoutMs);
        Assert.Equal(8000, doc.Criteria.EffectiveMeasureTimeoutMs);
    }

    [Fact]
    public void Explicit_value_wins()
    {
        var criteria = new CriteriaConfig { MaxMeasureMs = 5000, MeasureTimeoutMs = 12_000 };
        Assert.Equal(12_000, criteria.EffectiveMeasureTimeoutMs);
    }

    [Fact]
    public void Auto_value_tracks_max_measure_ms()
    {
        var criteria = new CriteriaConfig { MaxMeasureMs = 8000 };
        Assert.Equal(11_000, criteria.EffectiveMeasureTimeoutMs);
    }

    [Fact]
    public void Non_positive_value_means_auto()
    {
        Assert.Equal(6000, new CriteriaConfig { MaxMeasureMs = 3000, MeasureTimeoutMs = -1 }.EffectiveMeasureTimeoutMs);
        Assert.Equal(6000, new CriteriaConfig { MaxMeasureMs = 3000, MeasureTimeoutMs = 0 }.EffectiveMeasureTimeoutMs);
    }

    [Fact]
    public void Key_round_trips_through_json()
    {
        var doc = new StandardsDocument { Criteria = new CriteriaConfig { MeasureTimeoutMs = 15_000 } };
        var json = JsonSerializer.Serialize(doc, Options);
        Assert.Contains("\"measureTimeoutMs\":15000", json);

        var back = JsonSerializer.Deserialize<StandardsDocument>(json, Options)!;
        Assert.Equal(15_000, back.Criteria.EffectiveMeasureTimeoutMs);
    }
}
