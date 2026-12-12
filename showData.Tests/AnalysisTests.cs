using showData.Models;
using showData.Services;
using Xunit;

namespace showData.Tests;

public class AnalysisTests
{
    [Fact]
    public void Sample_std_matches_manual_value()
    {
        var values = new List<double> { 1, 2, 3, 4, 5 };
        var std = AnalysisService.SampleStd(values);
        Assert.Equal(Math.Sqrt(2.5), std, 10);
    }

    [Fact]
    public void Session_stats_passes_when_within_criteria()
    {
        var standard = new TestStandard { Id = "W100", NominalG = 100, ToleranceG = 0.2 };
        var criteria = new CriteriaConfig { MinSamples = 30, SigmaLimitG = 0.02, RangeLimitG = 0.05 };
        var measurements = Enumerable.Range(0, 30)
            .Select(i => new Measurement
            {
                WeightMg = 100_000 + (i % 3) * 5,
                Status = MeasurementStatus.Valid
            })
            .ToList();

        var stats = AnalysisService.SessionStats(measurements, standard, criteria);
        Assert.True(stats.Passed);
        Assert.InRange(stats.Mean, 99.99, 100.01);
    }

    [Fact]
    public void Session_stats_fails_when_bias_too_large()
    {
        var standard = new TestStandard { Id = "W100", NominalG = 100, ToleranceG = 0.1 };
        var criteria = new CriteriaConfig { MinSamples = 30, SigmaLimitG = 0.02, RangeLimitG = 0.05 };
        var measurements = Enumerable.Range(0, 30)
            .Select(_ => new Measurement { WeightMg = 100_500, Status = MeasurementStatus.Valid })
            .ToList();

        var stats = AnalysisService.SessionStats(measurements, standard, criteria);
        Assert.False(stats.Passed);
        Assert.Equal(0.5, stats.Bias, 3);
    }

    [Fact]
    public void Non_valid_measurements_are_excluded()
    {
        var standard = new TestStandard { Id = "W100", NominalG = 100, ToleranceG = 0.2 };
        var criteria = new CriteriaConfig { MinSamples = 2, SigmaLimitG = 1, RangeLimitG = 1 };
        var measurements = new List<Measurement>
        {
            new() { WeightMg = 100_000, Status = MeasurementStatus.Valid },
            new() { WeightMg = 100_001, Status = MeasurementStatus.Valid },
            new() { WeightMg = 0, Status = MeasurementStatus.Empty },
            new() { WeightMg = 90_000, Status = MeasurementStatus.Unstable }
        };

        var stats = AnalysisService.SessionStats(measurements, standard, criteria);
        Assert.True(stats.Passed);
        Assert.InRange(stats.Mean, 99.999, 100.001);
    }
}
