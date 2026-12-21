using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using showData.Models;
using showData.Services.Sensor;

namespace showData.Services;

/// <summary>
/// 连续采样：只要处于“记录中”，就把每个采样带时间戳追加进缓冲。
/// 采集本身不等待任何业务处理（不做判定、不等落库），信号分段由 TestRunService 按时间切片。
/// </summary>
public sealed class AcquisitionService : BackgroundService
{
    /// <summary>缓冲保留的最近采样时长：远大于一个分段的空闲收尾超时即可。</summary>
    private const int RetentionMs = 10_000;
    private const int MaxBuffered = 4_000;

    private readonly ISensorClient _client;
    private readonly AppConfigService _config;
    private readonly ILogger<AcquisitionService> _logger;
    private readonly object _bufferGate = new();
    private readonly List<SensorReading> _recent = new();
    private volatile bool _enabled;

    public event EventHandler<SensorReading>? SampleReceived;
    public event EventHandler<bool>? ConnectionChanged;

    public bool IsConnected => _client.IsConnected;
    public SensorReading LastReading { get; private set; }

    /// <summary>是否允许采集。只有“开始记录”后才打开，停止/启动时默认关闭。</summary>
    public bool IsEnabled => _enabled;

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        LastReading = default;
        lock (_bufferGate) _recent.Clear();
    }

    public AcquisitionService(ISensorClient client, AppConfigService config, ILogger<AcquisitionService> logger)
    {
        _client = client;
        _config = config;
        _logger = logger;
    }

    /// <summary>取 [from, to) 时间范围内的全部采样，用于把一段信号区间切成曲线。</summary>
    public IReadOnlyList<SensorReading> GetSamples(DateTimeOffset from, DateTimeOffset to)
    {
        lock (_bufferGate)
        {
            var list = new List<SensorReading>(_recent.Count);
            foreach (var reading in _recent)
            {
                if (reading.Timestamp >= from && reading.Timestamp < to) list.Add(reading);
            }

            return list;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("称重数据源：{Source}", _client.Name);
        var interval = TimeSpan.FromMilliseconds(Math.Clamp(_config.Config.Sensor.PollIntervalMs, 10, 50));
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
                    var cutoff = DateTimeOffset.Now.AddMilliseconds(-RetentionMs);
                    while (_recent.Count > 0 && _recent[0].Timestamp < cutoff) _recent.RemoveAt(0);
                    if (_recent.Count > MaxBuffered)
                    {
                        _recent.RemoveRange(0, _recent.Count - MaxBuffered);
                    }
                }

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
