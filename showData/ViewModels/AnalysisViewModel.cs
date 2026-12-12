using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using showData.Services;

namespace showData.ViewModels;

public partial class AnalysisViewModel : ViewModelBase
{
    private readonly AnalysisService _analysis;
    private readonly StandardConfigService _standards;

    public ObservableCollection<StandardStat> Stats { get; } = new();

    [ObservableProperty] private string _minStableText = "暂无结论";
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private string _statusText = "点击刷新生成分析";

    public AnalysisViewModel(AnalysisService analysis, StandardConfigService standards)
    {
        _analysis = analysis;
        _standards = standards;
        _standards.Changed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var report = await _analysis.BuildReportAsync();
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Stats.Clear();
            foreach (var s in report.Standards) Stats.Add(s);
            MinStableText = report.MinStable is null
                ? "当前判据下无稳定测点"
                : $"{report.MinStable.Standard.NominalG:0.###} g";
            SummaryText = report.MinStable is null
                ? "建议检查安装、环境振动或放宽判据"
                : $"判据：σ ≤ {_standards.Criteria.SigmaLimitG:0.000} g，极差 ≤ {_standards.Criteria.RangeLimitG:0.000} g，样本 ≥ {_standards.Criteria.MinSamples}";
            StatusText = $"已分析 {report.Standards.Count} 个测点";
        });
    }
}
