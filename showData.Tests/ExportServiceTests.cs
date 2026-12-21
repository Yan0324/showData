using showData.Models;
using showData.Services;
using showData.Services.Export;
using showData.Services.Storage;
using Xunit;

namespace showData.Tests;

public class ExportServiceTests
{
    private static readonly List<TestStandard> Products = new()
    {
        new TestStandard { Id = "P1", Name = "产品 A", NominalG = 5, ToleranceG = 0.1, Enabled = true },
        new TestStandard { Id = "P9", Name = "带,逗号和\"引号", NominalG = 100, ToleranceG = 0.5, Enabled = true }
    };

    private static Measurement Sample(long id = 1, string? standardId = "P1", int nominalMg = 5000,
        int weightMg = 5003) => new()
    {
        Id = id,
        StandardId = standardId,
        NominalMg = nominalMg,
        WeightMg = weightMg,
        Status = MeasurementStatus.Recorded,
        MeasuredAt = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(8)),
        DurationMs = 420,
        SampleCount = 96,
        PeakMg = 5012,
        MinMg = 4990,
        Curve = { new CurvePoint(0, 120), new CurvePoint(20, 4800) }
    };

    [Fact]
    public void Csv_has_header_and_only_raw_record_columns()
    {
        var csv = ExportService.BuildCsv(new[] { Sample() }, Products);
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("序号,时间,产品ID,产品名称,采样时长(s),采样点,峰值(g),最小(g)", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Contains("产品 A", lines[1]);
        Assert.Contains("0.42", lines[1]);   // 采样时长
        Assert.Contains("96", lines[1]);     // 采样点
        Assert.Contains("5.012", lines[1]);  // 峰值
        Assert.Contains("4.990", lines[1]);  // 最小
        Assert.DoesNotContain("有效", lines[1]);
    }

    [Fact]
    public void Csv_quotes_fields_containing_delimiters()
    {
        var csv = ExportService.BuildCsv(new[] { Sample(2, "P9", 100_000, 100_500) }, Products);
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains("\"带,逗号和\"\"引号\"", lines[1]);
    }

    [Fact]
    public void Csv_of_empty_set_is_header_only()
    {
        var csv = ExportService.BuildCsv(Array.Empty<Measurement>(), Products);
        Assert.Single(csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Bundle_resolves_product_name_and_keeps_curve()
    {
        var bundle = ExportService.BuildBundle(
            new[] { Sample() }, Products, null, null, null, DateTimeOffset.UnixEpoch);

        Assert.Equal(2, bundle.SchemaVersion);
        Assert.Single(bundle.Measurements);
        Assert.Equal(1, bundle.Range.Count);

        var m = bundle.Measurements[0];
        Assert.Equal("产品 A", m.ProductName);
        Assert.Equal(420, m.DurationMs);
        Assert.Equal(96, m.SampleCount);
        Assert.Equal(5012, m.PeakMg);
        Assert.Equal(4990, m.MinMg);
        Assert.Equal(2, m.Curve.Count);
        Assert.Equal(new[] { 0, 120 }, m.Curve[0]);
        Assert.Equal(new[] { 20, 4800 }, m.Curve[1]);
        Assert.Equal(2, bundle.Products.Count);
    }

    [Fact]
    public void Bundle_falls_back_to_product_id_when_unknown()
    {
        var bundle = ExportService.BuildBundle(
            new[] { Sample(3, "UNKNOWN", 1000, 1010) }, Products, null, null, null, DateTimeOffset.UnixEpoch);

        Assert.Equal("UNKNOWN", bundle.Measurements[0].ProductName);
    }

    [Fact]
    public void Bundle_records_range()
    {
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8));
        var to = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.FromHours(8));

        var bundle = ExportService.BuildBundle(new[] { Sample() }, Products, "P1", from, to,
            DateTimeOffset.UnixEpoch);

        Assert.Equal("P1", bundle.Range.ProductId);
        Assert.Equal(1, bundle.Range.Count);
    }

    /// <summary>走真实 SQLite + 真实文件：确认导出确实落盘、曲线进 JSON、CSV 带 BOM。</summary>
    [Fact]
    public async Task Export_writes_json_and_csv_to_export_directory()
    {
        var dbPath = Path.Combine(AppContext.BaseDirectory, $"weighsense-{Guid.NewGuid():N}.db");
        string? jsonPath = null;
        string? csvPath = null;
        StandardConfigService? standards = null;
        try
        {
            var repo = new MeasurementRepository(dbPath);
            await repo.InitializeAsync();
            await repo.InsertAsync(new Measurement
            {
                StandardId = "P1",
                NominalMg = 5000,
                WeightMg = 5003,
                MeasuredAt = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(8)),
                Status = MeasurementStatus.Recorded,
                DurationMs = 420,
                SampleCount = 2,
                Curve = { new CurvePoint(0, 10), new CurvePoint(20, 5000) }
            });

            standards = new StandardConfigService();
            var service = new ExportService(repo, standards);
            var result = await service.ExportAsync("P1", null, null);
            jsonPath = result.JsonPath;
            csvPath = result.CsvPath;

            Assert.Equal(1, result.RecordCount);
            Assert.True(File.Exists(jsonPath));
            Assert.True(File.Exists(csvPath));
            Assert.Equal(AppPaths.ExportDirectory, Path.GetDirectoryName(jsonPath));

            var json = await File.ReadAllTextAsync(jsonPath);
            Assert.Contains("\"productName\":\"产品 A\"", json);
            Assert.Contains("\"curve\":[[0,10],[20,5000]]", json);
            Assert.Contains("\"schemaVersion\":2", json);
            Assert.DoesNotContain("\"status\"", json);

            var bytes = await File.ReadAllBytesAsync(csvPath);
            Assert.True(bytes.Length > 3);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        }
        finally
        {
            standards?.Dispose();
            foreach (var p in new[] { jsonPath, csvPath })
            {
                try { if (p is not null) File.Delete(p); } catch { /* 忽略 */ }
            }
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                try { File.Delete(dbPath + suffix); } catch { /* 忽略 */ }
            }
        }
    }
}
