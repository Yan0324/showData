using showData.Models;
using showData.Services.Storage;

namespace showData.Services;

public sealed class StandardStat
{
    public required TestStandard Standard { get; init; }
    public int ValidCount { get; set; }
    public double MeanG { get; set; }
    public double StdG { get; set; }
    public double RangeG { get; set; }
    public double BiasG { get; set; }
    public double RelativeErrorPct { get; set; }
    public bool EnoughSamples { get; set; }
    public bool Passed { get; set; }

    public string NominalText => $"{Standard.NominalG:0.###} g";
    public string DisplayName => $"{Standard.Name} · {Standard.NominalG:0.###} g";
    public string MeanText => $"{MeanG:0.000} g";
    public string BiasText => $"{BiasG:+0.000;-0.000;0.000} g";
    public string StdText => $"{StdG:0.000} g";
    public string RangeText => $"{RangeG:0.000} g";
    public string PassedText => Passed ? "稳定" : EnoughSamples ? "不稳定" : "样本不足";
}

public sealed class AnalysisReport
{
    public List<StandardStat> Standards { get; } = new();
    public StandardStat? MinStable { get; set; }
}

public sealed class AnalysisService
{
    private readonly MeasurementRepository _repo;
    private readonly StandardConfigService _standards;

    public AnalysisService(MeasurementRepository repo, StandardConfigService standards)
    {
        _repo = repo;
        _standards = standards;
    }

    public async Task<AnalysisReport> BuildReportAsync(CancellationToken ct = default)
    {
        var criteria = _standards.Criteria;
        var report = new AnalysisReport();
        foreach (var std in _standards.Standards.OrderBy(s => s.NominalG))
        {
            var rows = await _repo.GetValidForStandardAsync(std.Id, ct: ct);
            var weights = rows.Select(r => r.WeightMg / 1000.0).ToList();
            var stat = new StandardStat
            {
                Standard = std,
                ValidCount = weights.Count,
                EnoughSamples = weights.Count >= criteria.MinSamples
            };
            if (weights.Count > 0)
            {
                var mean = weights.Average();
                stat.MeanG = mean;
                stat.BiasG = mean - std.NominalG;
                stat.RelativeErrorPct = std.NominalG > 0 ? Math.Abs(stat.BiasG) / std.NominalG * 100 : 0;
                stat.StdG = SampleStd(weights);
                stat.RangeG = weights.Max() - weights.Min();
            }

            stat.Passed = stat.EnoughSamples
                          && stat.StdG * 1000 <= criteria.SigmaLimitMg
                          && stat.RangeG * 1000 <= criteria.RangeLimitMg
                          && Math.Abs(stat.BiasG) * 1000 <= std.ToleranceMg;
            report.Standards.Add(stat);
        }

        report.MinStable = report.Standards.FirstOrDefault(s => s.Passed);
        return report;
    }

    public static double SampleStd(IReadOnlyList<double> values)
    {
        if (values.Count < 2) return 0;
        var mean = values.Average();
        var sum = values.Sum(v => (v - mean) * (v - mean));
        return Math.Sqrt(sum / (values.Count - 1));
    }

    public static (double Mean, double Std, double Range, double Bias, bool Passed) SessionStats(
        IReadOnlyList<Measurement> measurements, TestStandard standard, CriteriaConfig criteria)
    {
        var valid = measurements.Where(m => m.Status == MeasurementStatus.Valid).ToList();
        if (valid.Count == 0) return (0, 0, 0, 0, false);
        var weights = valid.Select(m => m.WeightMg / 1000.0).ToList();
        var mean = weights.Average();
        var std = SampleStd(weights);
        var range = weights.Max() - weights.Min();
        var bias = mean - standard.NominalG;
        var passed = valid.Count >= criteria.MinSamples
                     && std * 1000 <= criteria.SigmaLimitMg
                     && range * 1000 <= criteria.RangeLimitMg
                     && Math.Abs(bias) * 1000 <= standard.ToleranceMg;
        return (mean, std, range, bias, passed);
    }
}
