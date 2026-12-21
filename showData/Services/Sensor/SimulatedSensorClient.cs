using System.Diagnostics;

namespace showData.Services.Sensor;

/// <summary>模拟称重传感器：一阶响应 + 噪声，用于无硬件开发和演示。</summary>
public sealed class SimulatedSensorClient : ISensorClient
{
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _random = new();
    private double _targetMg;
    private double _weightMg;
    private double _lastReadMs;

    public string Name => "模拟传感器";
    public bool IsConnected => true;

    /// <summary>当前是否已放置产品（目标重量大于 0）。</summary>
    public bool HasProduct
    {
        get { lock (_gate) return _targetMg > 0; }
    }

    public SimulatedSensorClient()
    {
        _lastReadMs = _clock.Elapsed.TotalMilliseconds;
    }

    /// <summary>放置砝码：权重按一阶响应爬升到目标值。</summary>
    public void Place(int weightMg)
    {
        lock (_gate)
        {
            _targetMg = weightMg;
        }
    }

    /// <summary>取下砝码。</summary>
    public void Remove()
    {
        lock (_gate)
        {
            _targetMg = 0;
        }
    }

    public Task<SensorReading> ReadAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            var now = _clock.Elapsed.TotalMilliseconds;
            var dt = Math.Max(0, now - _lastReadMs);
            _lastReadMs = now;

            var tau = _targetMg > 0 ? 120.0 : 80.0;
            var k = Math.Min(1.0, dt / tau);
            _weightMg += (_targetMg - _weightMg) * k;

            // 稳定后叠加小幅噪声和慢漂移
            var noise = _random.NextDouble() * 6 - 3;
            if (Math.Abs(_targetMg - _weightMg) < 20)
            {
                noise += Math.Sin(now / 900.0) * 1.5;
            }

            var value = (int)Math.Round(Math.Max(0, _weightMg + noise));
            return Task.FromResult(new SensorReading(value, DateTimeOffset.Now, value));
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
