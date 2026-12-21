namespace showData.Services.Sensor;

/// <summary>一次称重采样：换算后的重量（mg）、原始寄存器值和时间戳。</summary>
public readonly record struct SensorReading(int WeightMg, DateTimeOffset Timestamp, double Raw = 0);

/// <summary>称重数据源。实现可以是真实传感器（Modbus RTU）或模拟传感器。</summary>
public interface ISensorClient : IAsyncDisposable
{
    string Name { get; }
    bool IsConnected { get; }
    Task<SensorReading> ReadAsync(CancellationToken ct);
}
