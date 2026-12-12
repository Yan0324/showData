using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using showData.Models;
using showData.Services;
using showData.Services.Storage;

namespace showData.ViewModels;

public partial class TestRunViewModel : ViewModelBase
{
    private readonly StandardConfigService _standards;
    private readonly TestRunService _testRun;
    private readonly AcquisitionService _acquisition;
    private readonly MeasurementRepository _repo;
    private DateTimeOffset _lastUiUpdate;
    private int _recordedCount;
    private readonly List<double> _sessionWeights = new();

    public ObservableCollection<TestStandard> Products { get; } = new();
    public ObservableCollection<MeasurementRow> Recent { get; } = new();

    [ObservableProperty] private TestStandard? _selectedProduct;
    [ObservableProperty] private string _currentWeightText = "—";
    [ObservableProperty] private string _statusText = "等待开始";
    [ObservableProperty] private string _progressText = "已记录 0 袋";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private string _meanText = "-";
    [ObservableProperty] private string _stdText = "-";
    [ObservableProperty] private string _rangeText = "-";
    [ObservableProperty] private string _biasText = "-";
    [ObservableProperty] private string _countText = "-";
    [ObservableProperty] private string _verdictText = "—";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isPassed;
    [ObservableProperty] private IReadOnlyList<CurvePoint> _curvePoints = Array.Empty<CurvePoint>();
    [ObservableProperty] private int _targetMg;

    public bool IsNotRunning => !IsRunning;

    public TestRunViewModel(StandardConfigService standards, TestRunService testRun,
        AcquisitionService acquisition, MeasurementRepository repo)
    {
        _standards = standards;
        _testRun = testRun;
        _acquisition = acquisition;
        _repo = repo;

        ReloadProducts();
        _standards.Changed += (_, _) => Dispatcher.UIThread.Post(ReloadProducts);
        _testRun.ProgressChanged += OnProgress;
        _testRun.MeasurementCompleted += OnMeasurement;
        _testRun.SessionCompleted += OnSessionCompleted;
        _acquisition.SampleReceived += OnSample;

        _ = LoadRecentAsync();
    }

    private void ReloadProducts()
    {
        var selectedId = SelectedProduct?.Id;
        Products.Clear();
        foreach (var s in _standards.Standards) Products.Add(s);
        SelectedProduct = Products.FirstOrDefault(s => s.Id == selectedId) ?? Products.FirstOrDefault();
        TargetMg = SelectedProduct?.NominalMg ?? 0;
    }

    partial void OnSelectedProductChanged(TestStandard? value)
    {
        TargetMg = value?.NominalMg ?? 0;
        MeanText = StdText = RangeText = BiasText = "-";
        VerdictText = "—";
        IsPassed = false;
    }

    private async Task LoadRecentAsync()
    {
        var rows = await _repo.GetRecentAsync(50);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Recent.Clear();
            foreach (var m in rows.Take(20)) Recent.Add(new MeasurementRow { Source = m });
        });
    }

    private void OnSample(object? sender, PlcReading reading)
    {
        if (!IsRunning) return;
        var now = DateTimeOffset.Now;
        if ((now - _lastUiUpdate).TotalMilliseconds < 50) return;
        _lastUiUpdate = now;
        var text = $"{reading.WeightMg / 1000.0:0.000} g";
        Dispatcher.UIThread.Post(() => CurrentWeightText = text);
    }

    private void OnProgress(object? sender, TestRunProgress p)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ProgressText = p.Total > 0 ? $"{p.Completed} / {p.Total}" : $"已记录 {p.Completed} 袋";
            if (p.Total > 0) ProgressValue = p.Completed * 100.0 / p.Total;
            StatusText = p.Message;
        });
    }

    private void OnMeasurement(object? sender, Measurement m)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Recent.Insert(0, new MeasurementRow { Source = m });
            while (Recent.Count > 50) Recent.RemoveAt(Recent.Count - 1);
            CurvePoints = m.Curve;
            VerdictText = m.StatusText;
            IsPassed = m.Status == MeasurementStatus.Valid;
            _recordedCount++;
            ProgressText = $"已记录 {_recordedCount} 袋";
            if (m.Status == MeasurementStatus.Valid)
            {
                _sessionWeights.Add(m.WeightMg / 1000.0);
                UpdateLiveStats();
            }
        });
    }

    private void OnSessionCompleted(object? sender,
        (TestStandard Product, int Count, double Mean, double Std, double Range, double Bias, bool Passed) e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsRunning = false;
            OnPropertyChanged(nameof(IsNotRunning));
            MeanText = e.Count == 0 ? "-" : $"{e.Mean:0.000} g";
            StdText = e.Count < 2 ? "-" : $"{e.Std:0.000} g";
            RangeText = e.Count == 0 ? "-" : $"{e.Range:0.000} g";
            BiasText = e.Count == 0 ? "-" : $"{e.Bias:+0.000;-0.000;0.000} g";
            VerdictText = $"已记录 {e.Count} 袋";
            IsPassed = false;
            CountText = e.Count.ToString();
            CurrentWeightText = "—";
            StatusText = e.Count == 0 ? "已停止，未记录到产品" : "已停止记录";
        });
    }

    [RelayCommand]
    private void Start()
    {
        if (SelectedProduct is null || IsRunning) return;
        IsRunning = true;
        OnPropertyChanged(nameof(IsNotRunning));
        Recent.Clear();
        CurrentWeightText = "—";
        _recordedCount = 0;
        _sessionWeights.Clear();
        CurvePoints = Array.Empty<CurvePoint>();
        ProgressText = "已记录 0 袋";
        StatsReset();
        StatusText = "开始记录，等待产品…";
        _testRun.Start(SelectedProduct);
    }

    private void StatsReset()
    {
        MeanText = StdText = RangeText = BiasText = "-";
        CountText = "-";
        VerdictText = "—";
        IsPassed = false;
    }

    private void UpdateLiveStats()
    {
        if (_sessionWeights.Count == 0) return;
        var mean = _sessionWeights.Average();
        var std = _sessionWeights.Count >= 2 ? AnalysisService.SampleStd(_sessionWeights) : 0;
        var range = _sessionWeights.Max() - _sessionWeights.Min();
        var nominal = SelectedProduct?.NominalG ?? 0;
        MeanText = $"{mean:0.000} g";
        StdText = _sessionWeights.Count >= 2 ? $"{std:0.000} g" : "-";
        RangeText = $"{range:0.000} g";
        BiasText = $"{mean - nominal:+0.000;-0.000;0.000} g";
        CountText = _sessionWeights.Count.ToString();
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        await _testRun.StopAsync();
        IsRunning = false;
        OnPropertyChanged(nameof(IsNotRunning));
        CurrentWeightText = "—";
        StatusText = "已停止";
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadRecentAsync();
        ReloadProducts();
    }
}
