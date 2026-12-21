using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using showData.Models;
using showData.Services;
using showData.Services.Sensor;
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

    public ObservableCollection<TestStandard> Products { get; } = new();
    public ObservableCollection<MeasurementRow> Recent { get; } = new();

    [ObservableProperty] private TestStandard? _selectedProduct;
    [ObservableProperty] private string _currentWeightText = "—";
    [ObservableProperty] private string _statusText = "等待开始";
    [ObservableProperty] private string _progressText = "已记录 0 条";
    [ObservableProperty] private string _countText = "0";
    [ObservableProperty] private bool _isRunning;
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

    private void OnSample(object? sender, SensorReading reading)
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
        Dispatcher.UIThread.Post(() => StatusText = p.Message);
    }

    private void OnMeasurement(object? sender, Measurement m)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Recent.Insert(0, new MeasurementRow { Source = m });
            while (Recent.Count > 50) Recent.RemoveAt(Recent.Count - 1);
            CurvePoints = m.Curve;
            _recordedCount++;
            ProgressText = $"已记录 {_recordedCount} 条";
            CountText = _recordedCount.ToString();
        });
    }

    private void OnSessionCompleted(object? sender, int count)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsRunning = false;
            OnPropertyChanged(nameof(IsNotRunning));
            CountText = count.ToString();
            CurrentWeightText = "—";
            StatusText = count == 0 ? "已停止，未记录到数据" : "已停止记录";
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
        CurvePoints = Array.Empty<CurvePoint>();
        ProgressText = "已记录 0 条";
        CountText = "0";
        StatusText = "开始记录，等待信号…";
        _testRun.Start(SelectedProduct);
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
