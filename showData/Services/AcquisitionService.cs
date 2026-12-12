using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using showData.Models;
using showData.Services.Plc;

namespace showData.Services;

public sealed class AcquisitionService : BackgroundService
{
    private readonly IPlcClient _client;
    private readonly MeasurementEngine _engine;
    private readonly AppConfigService _config;
    private readonly ILogger<AcquisitionService> _logger;
    private readonly object _bufferGate = new();
    private readonly List<PlcReading> _recent = new();
    private volatile bool _enabled;

    public event EventHandler<PlcReading>? SampleReceived;
    public event EventHandler<bool>? ConnectionChanged;

    public bool IsConnected => _client.IsConnected;
    public PlcReading LastReading { get; private set; }

    /// <summary>是否允许采集。只有“开始记录”后才打开，停止/启动时默认关闭。</summary>
    public bool IsEnabled => _enabled;

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        LastReading = default;
        lock (_bufferGate) _recent.Clear();
    }

    public AcquisitionService(IPlcClient client, MeasurementEngine engine, AppConfigService config,
        ILogger<AcquisitionService> logger)
    {
        _client = client;
        _engine = engine;
        _config = config;
        _logger = logger;
    }

    /// <summary>取最近 ms 毫秒的采样，用于给一次测量补预触发曲线。</summary>
    public IReadOnlyList<PlcReading> GetRecent(int milliseconds)
    {
        var since = DateTimeOffset.Now.AddMilliseconds(-milliseconds);
        lock (_bufferGate)
        {
            return _recent.Where(r => r.Timestamp >= since).ToList();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Clamp(_config.Config.Plc.PollIntervalMs, 10, 50));
        var timer = new PeriodicTimer(interval);
        var lastState = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!_enabled)
            {
                try
                {
                    await Task.Delay(30, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            try
            {
                var reading = await _client.ReadAsync(stoppingToken);
                LastReading = reading;
                lock (_bufferGate)
                {
                    _recent.Add(reading);
                    var cutoff = DateTimeOffset.Now.AddSeconds(-2);
                    if (_recent.Count > 200) _recent.RemoveAll(r => r.Timestamp < cutoff);
                }

                _engine.OnSample(reading);
                SampleReceived?.Invoke(this, reading);
                if (_client.IsConnected != lastState)
                {
                    lastState = _client.IsConnected;
                    ConnectionChanged?.Invoke(this, lastState);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (lastState)
                {
                    lastState = false;
                    ConnectionChanged?.Invoke(this, false);
                }

                _logger.LogWarning("采集失败：{Reason}，1 秒后重试", ex.Message);
                _logger.LogDebug(ex, "采集失败详情");
                try
                {
                    await Task.Delay(1000, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        await _client.DisposeAsync().ConfigureAwait(false);
    }
}
