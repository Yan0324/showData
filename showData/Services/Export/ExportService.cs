using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using showData.Models;
using showData.Services.Storage;

namespace showData.Services.Export;

/// <summary>一次导出的产物路径与规模。</summary>
public sealed record ExportResult(
    string JsonPath,
    string CsvPath,
    int RecordCount,
    long JsonBytes,
    long CsvBytes);

/// <summary>导出范围（与记录页筛选一致）。</summary>
public sealed class ExportRange
{
    public string? ProductId { get; init; }
    public string? From { get; init; }
    public string? ToExclusive { get; init; }
    public int Count { get; init; }
}

public sealed class ExportProduct
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public double NominalG { get; init; }
    public bool Enabled { get; init; }
}

/// <summary>一条原始记录：只有曲线和描述性数字，没有判定结论。</summary>
public sealed class ExportMeasurement
{
    public long Id { get; init; }
    public string? ProductId { get; init; }
    public string ProductName { get; init; } = "";
    public int? NominalMg { get; init; }
    public string MeasuredAt { get; init; } = "";
    public int? DurationMs { get; init; }
    public int? SampleCount { get; init; }
    public int? PeakMg { get; init; }
    public int? MinMg { get; init; }

    /// <summary>曲线采样点，元素为 [相对毫秒偏移, 重量 mg]。</summary>
    public List<int[]> Curve { get; init; } = new();
}

/// <summary>导出包：重量单位统一为 mg（整数）。schemaVersion=2：去掉判定字段。</summary>
public sealed class ExportBundle
{
    public int SchemaVersion { get; init; } = 2;
    public string App { get; init; } = "WeighSense";
    public string ExportedAt { get; init; } = "";
    public ExportRange Range { get; init; } = new();
    public List<ExportProduct> Products { get; init; } = new();
    public List<ExportMeasurement> Measurements { get; init; } = new();
}

/// <summary>
/// 把记录导出为「JSON（含曲线）+ CSV（汇总）」两份文件。
/// 输出到固定目录 <see cref="AppPaths.ExportDirectory"/>，不使用文件选择对话框。
/// </summary>
public sealed class ExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        // 不把中文转义成 \uXXXX：导出文件要能直接看，体积也更小。
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    private readonly MeasurementRepository _repo;
    private readonly StandardConfigService _standards;

    public ExportService(MeasurementRepository repo, StandardConfigService standards)
    {
        _repo = repo;
        _standards = standards;
    }

    public async Task<ExportResult> ExportAsync(string? productId, DateTimeOffset? from,
        DateTimeOffset? toExclusive, CancellationToken ct = default)
    {
        var rows = await _repo.QueryAllWithCurvesAsync(productId, from, toExclusive, ct);
        var now = DateTimeOffset.Now;
        var products = _standards.AllStandards;

        var bundle = BuildBundle(rows, products, productId, from, toExclusive, now);
        var json = JsonSerializer.Serialize(bundle, JsonOptions);
        var csv = BuildCsv(rows, products);

        Directory.CreateDirectory(AppPaths.ExportDirectory);
        var stamp = now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var jsonPath = Path.Combine(AppPaths.ExportDirectory, $"weighsense-{stamp}.json");
        var csvPath = Path.Combine(AppPaths.ExportDirectory, $"weighsense-{stamp}.csv");

        await File.WriteAllTextAsync(jsonPath, json, new UTF8Encoding(false), ct);
        // CSV 带 BOM，Excel 双击打开中文才不乱码。
        await File.WriteAllTextAsync(csvPath, csv, new UTF8Encoding(true), ct);

        return new ExportResult(jsonPath, csvPath, rows.Count,
            new FileInfo(jsonPath).Length, new FileInfo(csvPath).Length);
    }

    /// <summary>构造导出包（纯函数，便于测试）。</summary>
    public static ExportBundle BuildBundle(IReadOnlyList<Measurement> rows, IReadOnlyList<TestStandard> products,
        string? productId, DateTimeOffset? from, DateTimeOffset? toExclusive, DateTimeOffset now)
    {
        var names = products.ToDictionary(p => p.Id, p => p.Name, StringComparer.OrdinalIgnoreCase);

        var measurements = new List<ExportMeasurement>(rows.Count);
        foreach (var m in rows)
        {
            var name = m.StandardId is { } id && names.TryGetValue(id, out var n) ? n : (m.StandardId ?? "-");
            var curve = new List<int[]>(m.Curve.Count);
            foreach (var p in m.Curve) curve.Add(new[] { p.OffsetMs, p.WeightMg });

            measurements.Add(new ExportMeasurement
            {
                Id = m.Id,
                ProductId = m.StandardId,
                ProductName = name,
                NominalMg = m.NominalMg,
                MeasuredAt = m.MeasuredAt.ToString("O", CultureInfo.InvariantCulture),
                DurationMs = m.DurationMs,
                SampleCount = m.SampleCount,
                PeakMg = m.PeakMg,
                MinMg = m.MinMg,
                Curve = curve
            });
        }

        return new ExportBundle
        {
            ExportedAt = now.ToString("O", CultureInfo.InvariantCulture),
            Range = new ExportRange
            {
                ProductId = productId,
                From = from?.ToString("O", CultureInfo.InvariantCulture),
                ToExclusive = toExclusive?.ToString("O", CultureInfo.InvariantCulture),
                Count = rows.Count
            },
            Products = products.Select(p => new ExportProduct
            {
                Id = p.Id,
                Name = p.Name,
                NominalG = p.NominalG,
                Enabled = p.Enabled
            }).ToList(),
            Measurements = measurements
        };
    }

    /// <summary>构造 CSV 汇总（不含曲线，纯函数，便于测试）。</summary>
    public static string BuildCsv(IReadOnlyList<Measurement> rows, IReadOnlyList<TestStandard> products)
    {
        var names = products.ToDictionary(p => p.Id, p => p.Name, StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        sb.Append("序号,时间,产品ID,产品名称,采样时长(s),采样点,峰值(g),最小(g)\r\n");

        var index = 0;
        foreach (var m in rows)
        {
            index++;
            var name = m.StandardId is { } id && names.TryGetValue(id, out var n) ? n : (m.StandardId ?? "-");
            sb.Append(index.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Csv(m.MeasuredAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))).Append(',')
                .Append(Csv(m.StandardId ?? "")).Append(',')
                .Append(Csv(name)).Append(',')
                .Append(m.DurationMs is { } d ? (d / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) : "").Append(',')
                .Append(m.SampleCount?.ToString(CultureInfo.InvariantCulture) ?? "").Append(',')
                .Append(G(m.PeakMg)).Append(',')
                .Append(G(m.MinMg)).Append("\r\n");
        }

        return sb.ToString();
    }

    private static string G(int? mg) => mg is { } v ? (v / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) : "";

    private static string Csv(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
