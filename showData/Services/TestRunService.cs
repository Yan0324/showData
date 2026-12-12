using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using showData.Models;
using showData.Services.Gpio;
using showData.Services.Plc;
using showData.Services.Storage;

namespace showData.Services;

public sealed class TestRunProgress
{
    public required TestStandard Standard { get; init; }
    public int Completed { get; init; }
    public int Total { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>
/// 连续产品称重：
/// - Weight 模式：等待重量上升到起称阈值后测量；
/// - Gpio 模式：等待 GPIO 服务经 ZMQ REP 上报的 gpio/input/trigger，收到后立即测量。
/// 记录完成并等产品取下后才接收下一次触发。
/// </summary>
public sealed class TestRunService
{
    private readonly MeasurementEngine _engine;
    private readonly MeasurementRepository _repo;
    private readonly StandardConfigService _standards;
    private readonly IPlcClient _plc;
    private readonly AcquisitionService _acquisition;
    private readonly AppConfigService _config;
    private readonly ILogger<TestRunService> _logger;
    private readonly Channel<GpioTriggerEvent> _triggers = Channel.CreateBounded<GpioTriggerEvent>(1);
    private readonly object _triggerGate = new();
    private bool _busy;
    private bool _pending;
    private CancellationTokenSource? _cts;
    private Task? _runTask;

    public event EventHandler<TestRunProgress>? ProgressChanged;
    public event EventHandler<Measurement>? MeasurementCompleted;
    public event EventHandler<(TestStandard Product, int Count, double Mean, double Std, double Range, double Bias, bool Passed)>? SessionCompleted;

    public bool IsRunning => _runTask is { IsCompleted: false };

    public bool IsGpioMode => string.Equals(_config.Config.Trigger.Mode, "Gpio", StringComparison.OrdinalIgnoreCase);

    public TestRunService(MeasurementEngine engine, MeasurementRepository repo,
        StandardConfigService standards, IPlcClient plc, AcquisitionService acquisition,
        AppConfigService config, ILogger<TestRunService> logger)
    {
        _engine = engine;
        _repo = repo;
        _standards = standards;
        _plc = plc;
        _acquisition = acquisition;
        _config = config;
        _logger = logger;
    }

    public void Start(TestStandard product)
    {
        if (IsRunning) return;
        lock (_triggerGate)
        {
            _busy = false;
            _pending = false;
            while (_triggers.Reader.TryRead(out _)) { }
        }

        _acquisition.SetEnabled(true);
        _cts = new CancellationTokenSource();
        _runTask = Task.Run(() => RunAsync(product, _cts.Token));
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        _engine.Cancel();
        if (_plc is SimulatedPlcClient sim) sim.Remove();
        if (_runTask is not null)
        {
            try { await _runTask; } catch (OperationCanceledException) { }
        }

        lock (_triggerGate)
        {
            _busy = false;
            _pending = false;
            while (_triggers.Reader.TryRead(out _)) { }
        }

        _acquisition.SetEnabled(false);
    }

    /// <summary>
    /// GPIO 触发入口：只做快速受理判断，立即返回；真正测量在 RunAsync 中执行。
    /// </summary>
    public TriggerAcceptStatus TryTrigger(GpioTriggerEvent trigger)
    {
        if (!IsGpioMode) return TriggerAcceptStatus.Ignored;
        lock (_triggerGate)
        {
            if (!IsRunning || _cts?.IsCancellationRequested == true) return TriggerAcceptStatus.Ignored;
            if (_busy || _pending) return TriggerAcceptStatus.Busy;
            _pending = true;
            if (_triggers.Writer.TryWrite(trigger)) return TriggerAcceptStatus.Accepted;
            _pending = false;
            return TriggerAcceptStatus.Busy;
        }
    }

    private async Task RunAsync(TestStandard product, CancellationToken ct)
    {
        var criteria = _standards.Criteria;
        var gpioMode = IsGpioMode;
        var sessionId = await _repo.CreateSessionAsync(1, product.Id, 0, ct);
        var collected = new List<Measurement>();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                GpioTriggerEvent? trigger = null;
                if (gpioMode)
                {
                    Report(product, collected.Count, "等待 GPIO 触发…");
                    try
                    {
                        trigger = await _triggers.Reader.ReadAsync(ct);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    lock (_triggerGate)
                    {
                        _pending = false;
                        _busy = true;
                    }

                    Report(product, collected.Count, $"GPIO 触发 {trigger.PinName}，测量中…");
                    if (_plc is SimulatedPlcClient simGpio) simGpio.Place(product.NominalMg);
                }
                else
                {
                    Report(product, collected.Count, "等待产品到位…");
                    while (!ct.IsCancellationRequested && _acquisition.LastReading.WeightMg < criteria.StartWeightMg)
                    {
                        if (_plc is SimulatedPlcClient sim && !sim.HasProduct)
                        {
                            sim.Place(product.NominalMg);
                        }

                        await Task.Delay(20, ct);
                    }
                }

                if (ct.IsCancellationRequested) break;

                var pre = _acquisition.GetRecent(500);
                var options = BuildOptions(product, criteria);
                var pending = _engine.StartCycle(product, options, pre);
                if (!gpioMode) Report(product, collected.Count, "检测到产品，测量中…");

                var timeout = Task.Delay(
                    TimeSpan.FromMilliseconds(criteria.MaxMeasureMs + 3000), ct);
                var finished = await Task.WhenAny(pending, timeout);
                Measurement? measurement = finished == pending ? await pending : null;

                if (measurement is null)
                {
                    _engine.Cancel();
                    if (ct.IsCancellationRequested) break;
                    measurement = new Measurement
                    {
                        SensorId = 1,
                        StandardId = product.Id,
                        NominalMg = product.NominalMg,
                        WeightMg = _acquisition.LastReading.WeightMg,
                        DeviationMg = _acquisition.LastReading.WeightMg - product.NominalMg,
                        MeasuredAt = DateTimeOffset.Now,
                        Status = MeasurementStatus.Unstable,
                        QualityFlags = 1
                    };
                }

                measurement.SessionId = sessionId;
                await _repo.InsertAsync(measurement, ct);
                collected.Add(measurement);
                MeasurementCompleted?.Invoke(this, measurement);
                var source = trigger is null ? "" : $"（{trigger.PinName}）";
                Report(product, collected.Count,
                    $"{measurement.StatusText}{source}：{measurement.WeightMg / 1000.0:0.000} g，请取下产品");

                if (_plc is SimulatedPlcClient sim2) sim2.Remove();
                await WaitForUnloadAsync(criteria.StartWeightMg, ct);
                lock (_triggerGate) _busy = false;
                await Task.Delay(150, ct);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("连续称重被停止");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "连续称重运行失败");
        }
        finally
        {
            if (_plc is SimulatedPlcClient sim3) sim3.Remove();
            lock (_triggerGate)
            {
                _busy = false;
                _pending = false;
                while (_triggers.Reader.TryRead(out _)) { }
            }

            _acquisition.SetEnabled(false);
            var stats = AnalysisService.SessionStats(collected, product, criteria);
            try
            {
                await _repo.CompleteSessionAsync(sessionId, collected.Count, stats.Mean * 1000, stats.Std * 1000,
                    stats.Range * 1000, stats.Bias * 1000, stats.Passed, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "会话统计保存失败");
            }

            SessionCompleted?.Invoke(this, (product, collected.Count, stats.Mean, stats.Std, stats.Range, stats.Bias, stats.Passed));
        }
    }

    private async Task WaitForUnloadAsync(int startWeightMg, CancellationToken ct)
    {
        var threshold = Math.Max(1, startWeightMg / 2);
        while (!ct.IsCancellationRequested && _acquisition.LastReading.WeightMg >= threshold)
        {
            await Task.Delay(50, ct);
        }
    }

    private static JudgeOptions BuildOptions(TestStandard std, CriteriaConfig c) => new()
    {
        StartWeightMg = c.StartWeightMg,
        StableBandMg = std.StableBandMg is { } band ? (int)Math.Round(band) : c.StableBandMg,
        StableWindowMs = std.StableWindowMs ?? c.StableWindowMs,
        HoldAfterStableMs = c.HoldAfterStableMs,
        SlopeLimitMgS = c.SlopeLimitMgS,
        MaxMeasureMs = c.MaxMeasureMs,
        EmptyDetectMs = c.EmptyDetectMs
    };

    private void Report(TestStandard product, int completed, string message) =>
        ProgressChanged?.Invoke(this, new TestRunProgress
        {
            Standard = product,
            Completed = completed,
            Total = 0,
            Message = message
        });
}
