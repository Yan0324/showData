using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using showData.Models;
using showData.Services;
using showData.Services.Export;
using showData.Services.Storage;

namespace showData.ViewModels;

public sealed class MeasurementRow
{
    public required Measurement Source { get; init; }
    public string ProductText { get; init; } = "-";
    public string TimeText => Source.MeasuredAt.LocalDateTime.ToString("MM-dd HH:mm:ss.fff");
    public string DurationText => Source.DurationMs is { } ms ? $"{ms / 1000.0:0.00} s" : "-";
    public string PointsText => Source.SampleCount?.ToString() ?? "-";
    public string PeakText => Source.PeakMg is { } p ? $"{p / 1000.0:0.000} g" : "-";
    public string MinText => Source.MinMg is { } lo ? $"{lo / 1000.0:0.000} g" : "-";
    public string StatusText => Source.StatusText;
}

public sealed record ProductFilterItem(string? Id, string Name);

public partial class RecordsViewModel : ViewModelBase
{
    private readonly MeasurementRepository _repo;
    private readonly StandardConfigService _standards;
    private readonly ExportService _export;
    private bool _suppressFilterRefresh;
    private bool _initialized;

    public ObservableCollection<MeasurementRow> Rows { get; } = new();
    public ObservableCollection<ProductFilterItem> ProductFilters { get; } = new();

    [ObservableProperty] private string _summary = "暂无数据";
    [ObservableProperty] private ProductFilterItem? _selectedProductFilter;
    [ObservableProperty] private DateTimeOffset? _fromDate;
    [ObservableProperty] private DateTimeOffset? _toDate;
    [ObservableProperty] private MeasurementRow? _selectedRow;
    [ObservableProperty] private IReadOnlyList<CurvePoint> _selectedCurve = Array.Empty<CurvePoint>();
    [ObservableProperty] private int _selectedTargetMg;
    [ObservableProperty] private string _detailText = "选择一条记录查看重量曲线";
    [ObservableProperty] private string _exportStatus = "";
    [ObservableProperty] private bool _isExporting;

    public RecordsViewModel(MeasurementRepository repo, StandardConfigService standards, ExportService export)
    {
        _repo = repo;
        _standards = standards;
        _export = export;
        _standards.Changed += (_, _) => Dispatcher.UIThread.Post(ReloadProductFilters);

        ReloadProductFilters();
        FromDate = DateTimeOffset.Now.Date.AddDays(-6);
        ToDate = DateTimeOffset.Now.Date;
        _initialized = true;
        _ = RefreshAsync();
    }

    private void ReloadProductFilters()
    {
        var selectedId = SelectedProductFilter?.Id;
        _suppressFilterRefresh = true;
        ProductFilters.Clear();
        ProductFilters.Add(new ProductFilterItem(null, "全部产品"));
        foreach (var p in _standards.AllStandards.OrderBy(p => p.NominalG))
        {
            ProductFilters.Add(new ProductFilterItem(p.Id, p.Name));
        }

        SelectedProductFilter = ProductFilters.FirstOrDefault(f => f.Id == selectedId) ?? ProductFilters[0];
        _suppressFilterRefresh = false;
        if (_initialized) _ = RefreshAsync();
    }

    partial void OnSelectedProductFilterChanged(ProductFilterItem? value)
    {
        if (_suppressFilterRefresh) return;
        _ = RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        var from = ToOffset(FromDate, endExclusive: false);
        var to = ToOffset(ToDate, endExclusive: true);
        if (from is not null && to is not null && from >= to)
        {
            Summary = "开始日期不能晚于结束日期";
            return;
        }

        var rows = await _repo.QueryAsync(SelectedProductFilter?.Id, from, to, 500);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Rows.Clear();
            foreach (var m in rows)
            {
                Rows.Add(new MeasurementRow
                {
                    Source = m,
                    ProductText = ResolveProductName(m.StandardId)
                });
            }

            var product = SelectedProductFilter?.Id is null ? "全部产品" : SelectedProductFilter.Name;
            var range = (from, to) switch
            {
                (null, null) => "全部日期",
                ({ } f, { } t) => $"{f:yyyy-MM-dd} ~ {t.AddDays(-1):yyyy-MM-dd}",
                ({ } f, null) => $"{f:yyyy-MM-dd} 起",
                (null, { } t) => $"{t.AddDays(-1):yyyy-MM-dd} 前"
            };
            Summary = $"{product} · {range} · 共 {rows.Count} 条" + (rows.Count >= 500 ? "（仅显示最近 500 条）" : "");
        });
    }

    private static DateTimeOffset? ToOffset(DateTimeOffset? date, bool endExclusive)
    {
        if (date is not { } d) return null;
        var day = d.Date;
        if (endExclusive) day = day.AddDays(1);
        return new DateTimeOffset(day, TimeZoneInfo.Local.GetUtcOffset(day));
    }

    private string ResolveProductName(string? standardId)
    {
        if (string.IsNullOrWhiteSpace(standardId)) return "-";
        return _standards.AllStandards.FirstOrDefault(p => p.Id == standardId)?.Name ?? standardId;
    }

    [RelayCommand]
    private async Task TodayAsync()
    {
        FromDate = DateTimeOffset.Now.Date;
        ToDate = DateTimeOffset.Now.Date;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task Last7DaysAsync()
    {
        FromDate = DateTimeOffset.Now.Date.AddDays(-6);
        ToDate = DateTimeOffset.Now.Date;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task AllAsync()
    {
        FromDate = null;
        ToDate = null;
        await RefreshAsync();
    }

    /// <summary>
    /// 按当前筛选条件导出：JSON（含曲线，供 analysis 前端）+ CSV（汇总，供 Excel）。
    /// 输出到程序目录 export/，不使用文件对话框。
    /// </summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (IsExporting) return;
        IsExporting = true;
        ExportStatus = "正在导出…";
        try
        {
            var from = ToOffset(FromDate, endExclusive: false);
            var to = ToOffset(ToDate, endExclusive: true);
            var result = await _export.ExportAsync(SelectedProductFilter?.Id, from, to);
            ExportStatus = result.RecordCount == 0
                ? $"当前筛选没有记录，已生成空导出 → {Path.GetDirectoryName(result.JsonPath)}"
                : $"已导出 {result.RecordCount} 条 → {result.JsonPath}（JSON {result.JsonBytes / 1024.0:0.#} KB）";
        }
        catch (Exception ex)
        {
            ExportStatus = $"导出失败：{ex.Message}";
        }
        finally
        {
            IsExporting = false;
        }
    }

    partial void OnSelectedRowChanged(MeasurementRow? value)
    {
        if (value is null) return;
        _ = LoadDetailAsync(value.Source.Id);
    }

    private async Task LoadDetailAsync(long id)
    {
        var m = await _repo.GetAsync(id);
        if (m is null) return;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            SelectedCurve = m.Curve;
            SelectedTargetMg = m.NominalMg ?? 0;
            var duration = m.DurationMs is { } ms ? $"{ms / 1000.0:0.00} s" : "-";
            var points = m.SampleCount?.ToString() ?? "-";
            var peak = m.PeakMg is { } p ? $"{p / 1000.0:0.000} g" : "-";
            var min = m.MinMg is { } lo ? $"{lo / 1000.0:0.000} g" : "-";
            DetailText =
                $"产品：{ResolveProductName(m.StandardId)}    时间：{m.MeasuredAt.LocalDateTime:yyyy-MM-dd HH:mm:ss.fff}\n" +
                $"采样时长：{duration}    采样点：{points}\n" +
                $"峰值：{peak}    最小：{min}\n" +
                $"状态：{m.StatusText}";
        });
    }
}
