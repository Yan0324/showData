using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using showData.Models;
using showData.Services;
using showData.Services.Storage;

namespace showData.ViewModels;

public sealed class MeasurementRow
{
    public required Measurement Source { get; init; }
    public string ProductText { get; init; } = "-";
    public string TimeText => Source.MeasuredAt.LocalDateTime.ToString("MM-dd HH:mm:ss.fff");
    public string StandardText => Source.NominalMg is { } n ? $"{n / 1000.0:0.###} g" : "-";
    public string WeightText => $"{Source.WeightMg / 1000.0:0.000} g";
    public string DeviationText => Source.DeviationMg is { } d ? $"{d / 1000.0:+0.000;-0.000;0.000} g" : "-";
    public string StatusText => Source.StatusText;
    public string StableText => Source.StableMs is { } ms ? $"{ms / 1000.0:0.00} s" : "-";
}

public sealed record ProductFilterItem(string? Id, string Name);

public partial class RecordsViewModel : ViewModelBase
{
    private readonly MeasurementRepository _repo;
    private readonly StandardConfigService _standards;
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
    [ObservableProperty] private string _detailText = "选择一条记录查看曲线与过程指标";

    public RecordsViewModel(MeasurementRepository repo, StandardConfigService standards)
    {
        _repo = repo;
        _standards = standards;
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
            DetailText =
                $"产品：{ResolveProductName(m.StandardId)}    时间：{m.MeasuredAt.LocalDateTime:yyyy-MM-dd HH:mm:ss.fff}\n" +
                $"标准：{(m.NominalMg is { } n ? $"{n / 1000.0:0.000} g" : "-")}    实际：{m.WeightMg / 1000.0:0.000} g\n" +
                $"偏差：{(m.DeviationMg is { } d ? $"{d / 1000.0:+0.000;-0.000;0.000} g" : "-")}    状态：{m.StatusText}\n" +
                $"稳定时长：{(m.StableMs is { } ms ? $"{ms / 1000.0:0.00} s" : "-")}    采样点：{m.SampleCount?.ToString() ?? "-"}\n" +
                $"峰值：{(m.PeakMg is { } p ? $"{p / 1000.0:0.000} g" : "-")}    最小：{(m.MinMg is { } lo ? $"{lo / 1000.0:0.000} g" : "-")}";
        });
    }
}
