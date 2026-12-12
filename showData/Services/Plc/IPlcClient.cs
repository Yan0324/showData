namespace showData.Services;

public readonly record struct PlcReading(int WeightMg, DateTimeOffset Timestamp);

public interface IPlcClient : IAsyncDisposable
{
    string Name { get; }
    bool IsConnected { get; }
    Task<PlcReading> ReadAsync(CancellationToken ct);
}
