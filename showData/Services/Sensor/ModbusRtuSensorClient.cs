using System.IO.Ports;
using System.Text;
using showData.Models;

namespace showData.Services.Sensor;

/// <summary>
/// Y201 数字重量变送器的 Modbus RTU 客户端（RS485/RS232，FC03 读保持寄存器）。
/// 毛重默认取 40081-40082 两个寄存器，按 32 位有符号、高字在前解码后乘换算系数得到 mg。
/// </summary>
public sealed class ModbusRtuSensorClient : ISensorClient
{
    private readonly SensorOptions _options;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private SerialPort? _port;

    public ModbusRtuSensorClient(SensorOptions options) => _options = options;

    public string Name => $"{_options.SensorName}（{_options.PortName}@{_options.BaudRate}）";
    public bool IsConnected => _port?.IsOpen == true;

    public async Task<SensorReading> ReadAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var raw = await Task.Run(() => ReadRaw(ct), ct).ConfigureAwait(false);
            var mg = (int)Math.Round(raw * _options.Scale);
            return new SensorReading(mg, DateTimeOffset.Now, raw);
        }
        catch
        {
            // 串口出错后关掉连接，下一次读取重新打开，实现断线重试。
            Close();
            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    private double ReadRaw(CancellationToken ct)
    {
        var port = EnsureOpen();
        var count = Math.Clamp(_options.RegisterCount, 1, 64);
        var slaveId = (byte)Math.Clamp(_options.SlaveId, 1, 247);
        var start = (ushort)Math.Clamp(_options.StartAddress, 0, ushort.MaxValue);

        try
        {
            port.DiscardInBuffer();
            var request = ModbusRtu.BuildReadRequest(slaveId, start, (ushort)count);
            port.Write(request, 0, request.Length);

            var header = ReadExact(port, 3, ct);
            if ((header[1] & 0x80) != 0)
            {
                // 异常应答：站号 | 83 | 异常码 | CRC低 | CRC高
                var tail = ReadExact(port, 2, ct);
                var exceptionFrame = new[] { header[0], header[1], header[2], tail[0], tail[1] };
                ModbusRtu.TryParseReadResponse(exceptionFrame, slaveId, count, out _, out var reason);
                throw new IOException($"{Name}：{reason}");
            }

            if (header[2] > 250)
            {
                throw new IOException($"{Name}：应答字节数异常（{header[2]}），检查站号与帧格式");
            }

            var payload = ReadExact(port, header[2] + 2, ct);
            var frame = new byte[3 + payload.Length];
            header.CopyTo(frame, 0);
            payload.CopyTo(frame, 3);

            if (!ModbusRtu.TryParseReadResponse(frame, slaveId, count, out var registers, out var error))
            {
                throw new IOException($"{Name}：{error}");
            }

            return ModbusRtu.Decode(registers, _options.DataType, _options.WordOrder);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"{Name} 读取超时（{_options.ReadTimeoutMs} ms）：检查串口、波特率、站号与接线");
        }
    }

    private SerialPort EnsureOpen()
    {
        if (_port is { IsOpen: true }) return _port;
        Close();

        var portName = (_options.PortName ?? "").Trim();
        if (portName.Length == 0) throw new InvalidOperationException("未配置串口（PortName 为空）");

        var port = new SerialPort(portName, _options.BaudRate, ParseParity(_options.Parity),
            Math.Clamp(_options.DataBits, 5, 8), ParseStopBits(_options.StopBits))
        {
            ReadTimeout = Math.Clamp(_options.ReadTimeoutMs, 100, 5000),
            WriteTimeout = 1000,
            Handshake = Handshake.None,
            Encoding = Encoding.ASCII
        };

        try
        {
            port.Open();
        }
        catch (Exception ex)
        {
            port.Dispose();
            throw new IOException($"打开串口 {portName} 失败：{ex.Message}", ex);
        }

        _port = port;
        return port;
    }

    private static byte[] ReadExact(SerialPort port, int count, CancellationToken ct)
    {
        if (count <= 0) throw new IOException("应答帧字节数异常");
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            ct.ThrowIfCancellationRequested();
            var read = port.Read(buffer, offset, count - offset);
            if (read <= 0) throw new IOException("串口读取失败：设备无响应");
            offset += read;
        }

        return buffer;
    }

    private static Parity ParseParity(string? value) => (value ?? "None").Trim().ToLowerInvariant() switch
    {
        "even" => Parity.Even,
        "odd" => Parity.Odd,
        "mark" => Parity.Mark,
        "space" => Parity.Space,
        _ => Parity.None
    };

    private static StopBits ParseStopBits(string? value) => (value ?? "One").Trim().ToLowerInvariant() switch
    {
        "two" or "2" => StopBits.Two,
        "onepointfive" => StopBits.OnePointFive,
        _ => StopBits.One
    };

    private void Close()
    {
        var port = _port;
        _port = null;
        if (port is null) return;
        try
        {
            if (port.IsOpen) port.Close();
        }
        catch
        {
            // 关闭失败不影响重连。
        }

        try
        {
            port.Dispose();
        }
        catch
        {
            // 同上。
        }
    }

    public ValueTask DisposeAsync()
    {
        Close();
        _lock.Dispose();
        return ValueTask.CompletedTask;
    }
}
