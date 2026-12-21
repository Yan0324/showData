using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using showData.Models;
using showData.Services.Gpio;
using showData.Services.Sensor;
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
/// 按信号连续记录（只记录原始曲线，不做稳定性判定）：
/// - 每个信号开一段，下一信号到达时把上一段收尾（B 方案：段 = 本信号到下一信号）；
/// - 无新信号超过空闲超时（默认 2 s）时收尾当前段；
/// - 落库在单独的写队列里异步做，信号处理只登记时刻，不等待、不丢弃。
/// </summary>
public sealed class TestRunService
{
    private sealed record SignalInfo(DateTimeOffset At, string Name, string RequestId);

    private readonly MeasurementRepository _repo;
    private readonly StandardConfigService _standards;
    private readonly ISensorClient _sensor;
    private readonly AcquisitionService _acquisition;
    private readonly AppConfigService _config;
    private readonly ILogger<TestRunService> _logger;
    private readonly Channel<SignalInfo> _signals = Channel.CreateUnbounded<SignalInfo>();
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _runTask;

    public event EventHandler<TestRunProgress>? ProgressChanged;
    public event EventHandler<Measurement>? MeasurementCompleted;
    public event EventHandler<int>? SessionCompleted;

    public bool IsRunning => _runTask is { IsCompleted: false };

    public bool IsGpioMode => string.Equals(_config.Config.Trigger.Mode, "Gpio", StringComparison.OrdinalIgnoreCase);

    public TestRunService(MeasurementRepository repo, StandardConfigService standards,
        ISensorClient sensor, AcquisitionService acquisition, AppConfigService config, ILogger<TestRunService> logger)
    {
        _repo = repo;
        _standards = standards;
        _sensor = sensor;
        _acquisition = acquisition;
        _config = config;
        _logger = logger;
    }

    public void Start(TestStandard product)
    {
        if (IsRunning) return;
        lock (_gate)
        {
            while (_signals.Reader.TryRead(out _)) { }
        }

        _acquisition.SetEnabled(true);
        _cts = new CancellationTokenSource();
        _runTask = Task.Run(() => RunAsync(product, _cts.Token));
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        if (_runTask is not null)
        {
            try { await _runTask; } catch (OperationCanceledException) { }
        }

        lock (_gate)
        {
            while (_signals.Reader.TryRead(out _)) { }
        }

        _acquisition.SetEnabled(false);
    }

    /// <summary>
    /// 信号入口：只把信号时刻放进队列，立即返回。
    /// 记录期间一律受理（不再有 busy）；未开始记录时返回 Ignored。
    /// </summary>
    public TriggerAcceptStatus TryTrigger(GpioTriggerEvent trigger)
    {
        if (!IsGpioMode) return TriggerAcceptStatus.Ignored;
        lock (_gate)
        {
            if (!IsRunning || _cts?.IsCancellationRequested == true) return TriggerAcceptStatus.Ignored;
            var name = string.IsNullOrWhiteSpace(trigger.PinName) ? "GPIO" : trigger.PinName;
            _signals.Writer.TryWrite(new SignalInfo(DateTimeOffset.Now, name, trigger.RequestId));
            return TriggerAcceptStatus.Accepted;
        }
    }

    private async Task RunAsync(TestStandard product, CancellationToken ct)
    {
        var sessionId = await _repo.CreateSessionAsync(1, product.Id, 0, ct);
        var idleTimeout = TimeSpan.FromMilliseconds(Math.Max(100, _config.Config.Capture.IdleTimeoutMs));
        var segmenter = new SignalSegmenter(idleTimeout);
        var writes = Channel.CreateUnbounded<Measurement>(new UnboundedChannelOptions { SingleReader = true });
        var writer = Task.Run(() => WriteLoopAsync(writes.Reader));
        var completed = 0;

        using var weightCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var weightWatcher = IsGpioMode ? null : Task.Run(() => WatchWeightAsync(product, weightCts.Token));

        void Close((DateTimeOffset Start, DateTimeOffset End)? range)
        {
            if (range is not { } r) return;
            var samples = _acquisition.GetSamples(r.Start, r.End);
            var emptyThreshold = _standards.Criteria.StartWeightMg;
            var measurement = CurveRecordBuilder.Build(sessionId, product, r.Start, r.End, samples, emptyThreshold);
            writes.Writer.TryWrite(measurement);
            Interlocked.Increment(ref completed);
        }

        try
        {
            Report(product, 0, IsGpioMode ? "等待信号…" : "等待产品到位…");
            while (!ct.IsCancellationRequested)
            {
                if (segmenter.OpenStart is null)
                {
                    var signal = await _signals.Reader.ReadAsync(ct);
                    segmenter.OnSignal(signal.At);
                    Report(product, Volatile.Read(ref completed), $"收到信号（{signal.Name}），记录中…");
                    continue;
                }

                var deadline = segmenter.IdleDeadline!.Value;
                var wait = deadline - DateTimeOffset.Now;
                if (wait <= TimeSpan.Zero)
                {
                    Close(segmenter.OnIdle(DateTimeOffset.Now));
                    Report(product, Volatile.Read(ref completed), "无新信号，本段已入库");
                    continue;
                }

                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                waitCts.CancelAfter(wait);
                try
                {
                    var signal = await _signals.Reader.ReadAsync(waitCts.Token);
                    Close(segmenter.OnSignal(signal.At));
                    Report(product, Volatile.Read(ref completed), $"收到信号（{signal.Name}），记录中…");
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    Close(segmenter.OnIdle(DateTimeOffset.Now));
                    Report(product, Volatile.Read(ref completed), "无新信号，本段已入库");
                }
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
            weightCts.Cancel();
            if (weightWatcher is not null)
            {
                try { await weightWatcher; } catch (OperationCanceledException) { }
            }

            Close(segmenter.Flush(DateTimeOffset.Now));
            writes.Writer.TryComplete();
            await writer;

            var total = Volatile.Read(ref completed);
            try
            {
                await _repo.CompleteSessionAsync(sessionId, total, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "会话统计保存失败");
            }

            lock (_gate)
            {
                while (_signals.Reader.TryRead(out _)) { }
            }

            _acquisition.SetEnabled(false);
            SessionCompleted?.Invoke(this, total);
        }
    }

    /// <summary>写队列：异步落库并通知界面，不占用采样/信号处理线程。</summary>
    private async Task WriteLoopAsync(ChannelReader<Measurement> reader)
    {
        await foreach (var measurement in reader.ReadAllAsync())
        {
            try
            {
                await _repo.InsertAsync(measurement, CancellationToken.None);
                MeasurementCompleted?.Invoke(this, measurement);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "记录落库失败（{At}）", measurement.MeasuredAt);
            }
        }
    }

    /// <summary>
    /// 重量触发模式（仅开发/演示用）：重量上升越过起秤阈值时视为一个信号，回落到一半以下重新武装。
    /// 模拟传感器下自动放置/取下，便于本地看曲线。
    /// </summary>
    private async Task WatchWeightAsync(TestStandard product, CancellationToken ct)
    {
        var sim = _sensor as SimulatedSensorClient;
        var inWeight = false;
        var lastChange = DateTimeOffset.Now;
        while (!ct.IsCancellationRequested)
        {
            var criteria = _standards.Criteria;
            var threshold = Math.Max(1, criteria.StartWeightMg);
            var release = Math.Max(1, threshold / 2);
            var now = DateTimeOffset.Now;
            var weight = _acquisition.LastReading.WeightMg;

            if (!inWeight && weight >= threshold)
            {
                inWeight = true;
                lastChange = now;
                _signals.Writer.TryWrite(new SignalInfo(now, "重量", "weight"));
            }
            else if (inWeight && weight < release)
            {
                inWeight = false;
                lastChange = now;
            }

            if (sim is not null)
            {
                if (inWeight && now - lastChange > TimeSpan.FromSeconds(1.0))
                {
                    sim.Remove();
                }
                else if (!inWeight && !sim.HasProduct && now - lastChange > TimeSpan.FromSeconds(1.2))
                {
                    sim.Place(product.NominalMg);
                    lastChange = now;
                }
            }

            try
            {
                await Task.Delay(20, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void Report(TestStandard product, int completed, string message) =>
        ProgressChanged?.Invoke(this, new TestRunProgress
        {
            Standard = product,
            Completed = completed,
            Total = 0,
            Message = message
        });
}
