using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Ports;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using showData.Models;
using showData.Services;
using showData.Services.Sensor;

namespace showData.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly AppConfigService _config;
    private readonly StandardConfigService _standardService;
    private readonly AcquisitionService _acquisition;

    public string[] Modes { get; } = { "Simulator", "ModbusRtu" };
    public string[] TriggerModes { get; } = { "Weight", "Gpio" };
    public int[] BaudRates { get; } = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200 };
    public int[] DataBitsOptions { get; } = { 8, 7 };
    public string[] Parities { get; } = { "None", "Even", "Odd" };
    public string[] StopBitsOptions { get; } = { "One", "Two" };
    public string[] DataTypes { get; } = { "Int32", "Int16", "UInt16", "UInt32", "Float32" };
    public string[] WordOrders { get; } = { "HighLow", "LowHigh" };
    public ObservableCollection<TestStandard> Products { get; } = new();

    [ObservableProperty] private string _selectedMode = "Simulator";
    [ObservableProperty] private string _sensorName = "";
    [ObservableProperty] private string _portName = "";
    [ObservableProperty] private int _selectedBaudRate = 9600;
    [ObservableProperty] private int _selectedDataBits = 8;
    [ObservableProperty] private string _selectedParity = "None";
    [ObservableProperty] private string _selectedStopBits = "One";
    [ObservableProperty] private string _slaveIdText = "1";
    [ObservableProperty] private string _startAddressText = "80";
    [ObservableProperty] private string _registerCountText = "2";
    [ObservableProperty] private string _selectedDataType = "Int32";
    [ObservableProperty] private string _selectedWordOrder = "HighLow";
    [ObservableProperty] private string _scaleText = "1000";
    [ObservableProperty] private string _pollIntervalText = "20";
    [ObservableProperty] private string _readTimeoutText = "500";
    [ObservableProperty] private string _triggerMode = "Weight";
    [ObservableProperty] private string _triggerEndpoint = "tcp://*:5570";
    [ObservableProperty] private string _triggerSubscribeEndpoint = "tcp://127.0.0.1:5577";
    [ObservableProperty] private string _triggerPinName = "";

    [ObservableProperty] private string _captureIdleMsText = "2000";
    [ObservableProperty] private string _emptyThresholdMgText = "500";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _testResultText = "";
    [ObservableProperty] private bool _isTesting;
    [ObservableProperty] private bool _hasTestOutput;
    [ObservableProperty] private string _testLiveText = "";
    [ObservableProperty] private string _testStatsText = "";
    [ObservableProperty] private string _standardsPath = "";
    [ObservableProperty] private TestStandard? _selectedProduct;
    [ObservableProperty] private string _productName = "";
    [ObservableProperty] private string _productNominalText = "";
    [ObservableProperty] private string _productToleranceText = "";

    public SettingsViewModel(AppConfigService config, StandardConfigService standards, AcquisitionService acquisition)
    {
        _config = config;
        _standardService = standards;
        _acquisition = acquisition;

        var sensor = config.Config.Sensor;
        SelectedMode = sensor.Mode;
        SensorName = sensor.SensorName;
        PortName = sensor.PortName;
        SelectedBaudRate = BaudRates.Contains(sensor.BaudRate) ? sensor.BaudRate : 9600;
        SelectedDataBits = sensor.DataBits == 7 ? 7 : 8;
        SelectedParity = Parities.Contains(sensor.Parity) ? sensor.Parity : "None";
        SelectedStopBits = StopBitsOptions.Contains(sensor.StopBits) ? sensor.StopBits : "One";
        SlaveIdText = sensor.SlaveId.ToString(CultureInfo.CurrentCulture);
        StartAddressText = sensor.StartAddress.ToString(CultureInfo.CurrentCulture);
        RegisterCountText = sensor.RegisterCount.ToString(CultureInfo.CurrentCulture);
        SelectedDataType = DataTypes.Contains(sensor.DataType) ? sensor.DataType : "Int32";
        SelectedWordOrder = WordOrders.Contains(sensor.WordOrder) ? sensor.WordOrder : "HighLow";
        ScaleText = sensor.Scale.ToString("0.###", CultureInfo.CurrentCulture);
        PollIntervalText = sensor.PollIntervalMs.ToString(CultureInfo.CurrentCulture);
        ReadTimeoutText = sensor.ReadTimeoutMs.ToString(CultureInfo.CurrentCulture);

        TriggerMode = config.Config.Trigger.Mode;
        TriggerEndpoint = config.Config.Trigger.BindEndpoint;
        TriggerSubscribeEndpoint = config.Config.Trigger.SubscribeEndpoint;
        TriggerPinName = config.Config.Trigger.PinName;
        CaptureIdleMsText = config.Config.Capture.IdleTimeoutMs.ToString(CultureInfo.CurrentCulture);
        EmptyThresholdMgText = standards.Criteria.StartWeightMg.ToString(CultureInfo.CurrentCulture);
        StandardsPath = AppPaths.StandardsFile;
        StatusText = $"数据库：{config.DatabasePath}";
        ReloadProducts();
    }

    private void ReloadProducts()
    {
        var selectedId = SelectedProduct?.Id;
        Products.Clear();
        foreach (var p in _standardService.AllStandards) Products.Add(p);
        SelectedProduct = Products.FirstOrDefault(p => p.Id == selectedId) ?? Products.FirstOrDefault();
    }

    partial void OnSelectedProductChanged(TestStandard? value)
    {
        if (value is null) return;
        ProductName = value.Name;
        ProductNominalText = value.NominalG.ToString("0.###", CultureInfo.CurrentCulture);
        ProductToleranceText = value.ToleranceG.ToString("0.###", CultureInfo.CurrentCulture);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!TryApplySensorInputs(out var sensor)) return;
        if (!TryParseInt(CaptureIdleMsText, 100, 60_000, "无新信号收尾", out var captureIdle)) return;
        if (!TryParseInt(EmptyThresholdMgText, 1, 500_000, "空转阈值", out var emptyThreshold)) return;

        var cfg = _config.Config;
        cfg.Sensor = sensor;
        cfg.Trigger.Mode = TriggerMode;
        cfg.Trigger.BindEndpoint = TriggerEndpoint.Trim();
        cfg.Trigger.SubscribeEndpoint = TriggerSubscribeEndpoint.Trim();
        cfg.Trigger.PinName = TriggerPinName.Trim();
        cfg.Capture.IdleTimeoutMs = captureIdle;
        try
        {
            _config.Save(cfg);
            await _standardService.SaveStartWeightAsync(emptyThreshold);
            StatusText = "采集设置已保存（采集参数重启后生效；空转阈值立即生效）";
        }
        catch (Exception ex)
        {
            StatusText = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>把界面上的输入解析成配置对象，非法输入直接提示并不落盘。</summary>
    private bool TryApplySensorInputs(out SensorOptions sensor)
    {
        // 构造新对象而不是改旧实例：正在运行的采集线程仍持有旧配置，重启后才换新。
        // 量程/分度界面不可编辑，必须从现有配置带过来，否则保存会把它们重置成默认值。
        sensor = new SensorOptions
        {
            CapacityMg = _config.Config.Sensor.CapacityMg,
            ResolutionMg = _config.Config.Sensor.ResolutionMg
        };
        if (!TryParseInt(SlaveIdText, 1, 247, "从站地址", out var slaveId)) return false;
        if (!TryParseInt(StartAddressText, 0, 65535, "起始寄存器", out var startAddress)) return false;
        if (!TryParseInt(RegisterCountText, 1, 64, "寄存器数量", out var registerCount)) return false;
        if (!TryParseInt(PollIntervalText, 10, 50, "采样周期", out var pollInterval)) return false;
        if (!TryParseInt(ReadTimeoutText, 100, 5000, "读取超时", out var readTimeout)) return false;
        if (!double.TryParse(ScaleText, NumberStyles.Float, CultureInfo.CurrentCulture, out var scale)
            || scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale))
        {
            StatusText = "换算系数必须是大于 0 的数字（mg/计数）";
            return false;
        }

        sensor.Mode = SelectedMode;
        sensor.SensorName = string.IsNullOrWhiteSpace(SensorName) ? "称重传感器" : SensorName.Trim();
        sensor.PortName = (PortName ?? "").Trim();
        if (string.Equals(sensor.Mode, "ModbusRtu", StringComparison.OrdinalIgnoreCase) && sensor.PortName.Length == 0)
        {
            StatusText = "ModbusRtu 模式必须填写串口名（如 COM3 或 /dev/ttyUSB0）";
            return false;
        }
        sensor.BaudRate = SelectedBaudRate;
        sensor.DataBits = SelectedDataBits;
        sensor.Parity = SelectedParity;
        sensor.StopBits = SelectedStopBits;
        sensor.SlaveId = slaveId;
        sensor.StartAddress = startAddress;
        sensor.RegisterCount = registerCount;
        sensor.DataType = SelectedDataType;
        sensor.WordOrder = SelectedWordOrder;
        sensor.Scale = scale;
        sensor.PollIntervalMs = pollInterval;
        sensor.ReadTimeoutMs = readTimeout;
        return true;
    }

    private bool TryParseInt(string text, int min, int max, string label, out int value)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out value)
            || value < min || value > max)
        {
            StatusText = $"{label}必须是 {min}~{max} 之间的整数";
            value = 0;
            return false;
        }

        return true;
    }

    // ================= 测试读取传感器 =================

    private CancellationTokenSource? _testCts;
    private readonly List<double> _testSamples = new();
    private DateTimeOffset _testStarted;

    /// <summary>「测试读取」按钮文案随运行状态切换。</summary>
    public string TestButtonText => IsTesting ? "停止测试" : "测试读取";

    partial void OnIsTestingChanged(bool value) => OnPropertyChanged(nameof(TestButtonText));

    /// <summary>
    /// 用当前界面参数连续读取传感器，实时显示重量并统计均值/极差/标准差/速率。
    /// 采集线程正在跑时直接复用它的样本，避免两个主站抢同一个串口。
    /// </summary>
    /// <remarks>必须允许并发执行：否则命令执行期间按钮被禁用，就点不到「停止测试」了。</remarks>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleTestReadAsync()
    {
        if (IsTesting)
        {
            StopTestRead();
            return;
        }

        if (!TryApplySensorInputs(out var sensor)) return;
        if (string.Equals(sensor.Mode, "Simulator", StringComparison.OrdinalIgnoreCase))
        {
            HasTestOutput = true;
            TestLiveText = "—";
            TestStatsText = "";
            TestResultText = "当前是模拟传感器模式；要测真实读数请先把「数据源」切换为 ModbusRtu。";
            return;
        }

        var reuseAcquisition = _acquisition.IsEnabled;
        ModbusRtuSensorClient? client = null;
        _testSamples.Clear();
        _testStarted = DateTimeOffset.Now;
        _testCts = new CancellationTokenSource();
        var token = _testCts.Token;

        HasTestOutput = true;
        IsTesting = true;
        TestLiveText = "等待数据…";
        TestStatsText = "";
        TestResultText = reuseAcquisition
            ? "采集正在运行，直接复用采集线程的样本（不占用串口）。"
            : $"正在读取 {sensor.PortName}@{sensor.BaudRate} 站号 {sensor.SlaveId}，按「停止测试」结束。";

        try
        {
            if (!reuseAcquisition) client = new ModbusRtuSensorClient(sensor);

            var lastUiUpdate = DateTimeOffset.MinValue;
            while (!token.IsCancellationRequested)
            {
                double raw;
                if (reuseAcquisition)
                {
                    var latest = _acquisition.LastReading;
                    if (latest.Timestamp == default)
                    {
                        await Task.Delay(100, token);
                        continue;
                    }

                    raw = latest.Raw;
                }
                else
                {
                    raw = (await client!.ReadAsync(token)).Raw;
                }

                _testSamples.Add(raw);
                var now = DateTimeOffset.Now;
                if ((now - lastUiUpdate).TotalMilliseconds >= 200)
                {
                    lastUiUpdate = now;
                    UpdateTestDisplay(raw, sensor);
                }

                // 复用采集时它的节拍更快，这里只做显示刷新。
                await Task.Delay(reuseAcquisition ? 100 : Math.Max(20, sensor.PollIntervalMs), token);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止。
        }
        catch (Exception ex)
        {
            TestResultText = $"读取失败：{DescribeSensorError(ex, sensor)}";
        }
        finally
        {
            if (client is not null) await client.DisposeAsync();
            _testCts?.Dispose();
            _testCts = null;
            IsTesting = false;

            if (_testSamples.Count > 0)
            {
                UpdateTestDisplay(_testSamples[^1], sensor);
                if (!TestResultText.StartsWith("读取失败", StringComparison.Ordinal))
                {
                    TestResultText = $"已停止：共 {_testSamples.Count} 个样本，用时 {(DateTimeOffset.Now - _testStarted).TotalSeconds:0.0} s。";
                }
            }
        }
    }

    private void StopTestRead()
    {
        _testCts?.Cancel();
        TestResultText = "正在停止…";
    }

    /// <summary>把串口异常翻译成现场能照做的提示，而不是原始英文异常。</summary>
    private static string DescribeSensorError(Exception ex, SensorOptions sensor)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return $"串口 {sensor.PortName} 不存在：检查 USB-RS485 转换器是否插好，再点「刷新串口」重新选择。";
            }

            if (e is UnauthorizedAccessException)
            {
                return $"串口 {sensor.PortName} 被占用：先点「停止」结束采集，或关掉其他占用该串口的程序。";
            }
        }

        if (ex is TimeoutException)
        {
            return $"读取超时：检查波特率（当前 {sensor.BaudRate}）、站号（当前 {sensor.SlaveId}）与 A/B 接线。";
        }

        return ex.Message;
    }

    private void UpdateTestDisplay(double raw, SensorOptions sensor)
    {
        var gramsPerCount = sensor.Scale / 1000.0;
        TestLiveText = $"{raw * gramsPerCount:0.000} g";
        if (_testSamples.Count == 0) return;

        var n = _testSamples.Count;
        var mean = _testSamples.Average();
        var min = _testSamples.Min();
        var max = _testSamples.Max();
        var std = n > 1
            ? Math.Sqrt(_testSamples.Sum(v => (v - mean) * (v - mean)) / (n - 1))
            : 0;
        var seconds = (DateTimeOffset.Now - _testStarted).TotalSeconds;
        var rate = seconds > 0.05 ? n / seconds : 0;

        TestStatsText =
            $"原始值 {raw:0.###} · 样本 {n} · 均值 {mean * gramsPerCount:0.000} g · " +
            $"极差 {(max - min) * gramsPerCount:0.000} g · 标准差 {std * gramsPerCount:0.000} g · {rate:0.0} Hz";
    }

    [RelayCommand]
    private void RefreshPorts()
    {
        try
        {
            var ports = SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            StatusText = ports.Length == 0
                ? "未发现串口，请检查 USB-RS485 转换器是否插好"
                : $"可用串口：{string.Join("、", ports)}";
            if (ports.Length > 0 && !ports.Contains(PortName, StringComparer.OrdinalIgnoreCase))
            {
                PortName = ports[0];
            }
        }
        catch (Exception ex)
        {
            StatusText = $"枚举串口失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task AddProductAsync()
    {
        if (!TryReadProduct(out var name, out var nominal, out var tolerance)) return;
        var id = NextId();
        var product = new TestStandard
        {
            Id = id,
            Name = name,
            NominalG = nominal,
            ToleranceG = tolerance,
            RepeatCount = 1,
            Enabled = true
        };
        Products.Add(product);
        SelectedProduct = product;
        await SaveProductsAsync();
    }

    [RelayCommand]
    private async Task UpdateProductAsync()
    {
        if (SelectedProduct is null) return;
        if (!TryReadProduct(out var name, out var nominal, out var tolerance)) return;
        SelectedProduct.Name = name;
        SelectedProduct.NominalG = nominal;
        SelectedProduct.ToleranceG = tolerance;
        SelectedProduct.Enabled = true;
        await SaveProductsAsync();
    }

    [RelayCommand]
    private async Task DeleteProductAsync()
    {
        if (SelectedProduct is null) return;
        if (Products.Count <= 1)
        {
            StatusText = "至少保留一个产品";
            return;
        }

        Products.Remove(SelectedProduct);
        SelectedProduct = Products.FirstOrDefault();
        await SaveProductsAsync();
    }

    [RelayCommand]
    private async Task SaveProductsAsync()
    {
        try
        {
            await _standardService.SaveAsync(Products.ToList());
            ReloadProducts();
            StatusText = "产品配置已保存";
        }
        catch (Exception ex)
        {
            StatusText = $"产品配置保存失败：{ex.Message}";
        }
    }

    private bool TryReadProduct(out string name, out double nominal, out double tolerance)
    {
        name = ProductName.Trim();
        nominal = 0;
        tolerance = 0;
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusText = "产品名称不能为空";
            return false;
        }

        if (!double.TryParse(ProductNominalText, NumberStyles.Float, CultureInfo.CurrentCulture, out nominal)
            || nominal <= 0)
        {
            StatusText = "参考重量必须是大于 0 的数字（g）";
            return false;
        }

        if (!double.TryParse(ProductToleranceText, NumberStyles.Float, CultureInfo.CurrentCulture, out tolerance)
            || tolerance < 0)
        {
            StatusText = "公差必须是不小于 0 的数字（g）";
            return false;
        }

        return true;
    }

    private static string NextId() => "P" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    [RelayCommand]
    private void ReloadStandards()
    {
        _standardService.Reload();
        ReloadProducts();
        StatusText = "标准重量配置已重新加载";
    }

    [RelayCommand]
    private void OpenStandards()
    {
        try
        {
            Process.Start(new ProcessStartInfo(StandardsPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"无法打开文件：{ex.Message}";
        }
    }
}
