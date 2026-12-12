using System.Buffers.Binary;
using System.Net.Sockets;
using showData.Models;

namespace showData.Services.Plc;

/// <summary>最小 Modbus TCP 客户端：FC03 读取保持寄存器。</summary>
public sealed class ModbusTcpPlcClient : IPlcClient
{
    private readonly PlcOptions _options;
    private TcpClient? _client;
    private NetworkStream? _stream;
    private ushort _transactionId;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public ModbusTcpPlcClient(PlcOptions options) => _options = options;

    public string Name => $"{_options.SensorName} ({_options.IpAddress}:{_options.Port})";
    public bool IsConnected => _client?.Connected == true;

    public async Task<PlcReading> ReadAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await EnsureConnectedAsync(ct);
            var registers = await ReadRegistersAsync(_options.StartAddress, _options.RegisterCount, ct);
            var raw = Decode(registers);
            var mg = (int)Math.Round(raw * _options.Scale);
            return new PlcReading(mg, DateTimeOffset.Now);
        }
        catch
        {
            Close();
            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken ct)
    {
        if (_client?.Connected == true && _stream is not null) return;
        Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        _client = new TcpClient { NoDelay = true };
        try
        {
            await _client.ConnectAsync(_options.IpAddress, _options.Port, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"连接 {_options.IpAddress}:{_options.Port} 超时");
        }

        _stream = _client.GetStream();
        _stream.ReadTimeout = 1000;
        _stream.WriteTimeout = 1000;
    }

    private async Task<ushort[]> ReadRegistersAsync(int startAddress, int count, CancellationToken ct)
    {
        if (_stream is null) throw new IOException("未连接");
        var tid = ++_transactionId;
        var request = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(0), tid);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4), 6);
        request[6] = (byte)_options.UnitId;
        request[7] = 0x03;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(8), (ushort)startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(10), (ushort)count);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(800));
        try
        {
            await _stream.WriteAsync(request, timeout.Token);

            var header = new byte[9];
            await ReadExactAsync(header, timeout.Token);
            var responseTid = BinaryPrimitives.ReadUInt16BigEndian(header);
            if (responseTid != tid) throw new IOException("Modbus 事务号不匹配");
            if (header[7] == 0x83) throw new IOException($"Modbus 异常码 {header[8]}");
            var byteCount = header[8];
            if (byteCount != count * 2) throw new IOException($"寄存器数量不匹配：{byteCount}");

            var data = new byte[byteCount];
            await ReadExactAsync(data, timeout.Token);
            var registers = new ushort[count];
            for (var i = 0; i < count; i++)
            {
                registers[i] = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i * 2));
            }

            return registers;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Modbus 读取超时");
        }
    }

    private async Task ReadExactAsync(byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await _stream!.ReadAsync(buffer.AsMemory(offset), ct);
            if (read == 0) throw new IOException("连接已关闭");
            offset += read;
        }
    }

    private double Decode(ushort[] registers)
    {
        var type = _options.DataType.Trim().ToLowerInvariant();
        if (type is "int16")
        {
            return (short)registers[0];
        }

        if (type is "uint16")
        {
            return registers[0];
        }

        uint raw32 = _options.WordOrder.ToLowerInvariant() switch
        {
            "highlow" => ((uint)registers[0] << 16) | registers[1],
            _ => ((uint)registers[1] << 16) | registers[0]
        };

        return type switch
        {
            "int32" => (int)raw32,
            "float32" or "real" or "float" => BitConverter.Int32BitsToSingle((int)raw32),
            _ => registers[0]
        };
    }

    private void Close()
    {
        try { _stream?.Dispose(); } catch { }
        try { _client?.Dispose(); } catch { }
        _stream = null;
        _client = null;
    }

    public ValueTask DisposeAsync()
    {
        Close();
        _lock.Dispose();
        return ValueTask.CompletedTask;
    }
}
