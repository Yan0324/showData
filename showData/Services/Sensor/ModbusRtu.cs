namespace showData.Services.Sensor;

/// <summary>
/// Modbus RTU 报文工具：CRC16、FC03 请求构造、应答解析、寄存器解码。
/// 与串口无关，便于单元测试；Y201 数字重量变送器的毛重固定为「2 个寄存器、32 位有符号、高字在前」。
/// </summary>
public static class ModbusRtu
{
    private const byte FuncReadHolding = 0x03;
    private const byte ExceptionFlag = 0x80;

    /// <summary>Modbus 标准 CRC16（多项式 0xA001，初值 0xFFFF，低字节先发）。</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
            }
        }

        return crc;
    }

    /// <summary>构造 FC03 请求：站号 | 03 | 起址高 | 起址低 | 数量高 | 数量低 | CRC低 | CRC高。</summary>
    public static byte[] BuildReadRequest(byte slaveId, ushort startAddress, ushort count)
    {
        var frame = new byte[8];
        frame[0] = slaveId;
        frame[1] = FuncReadHolding;
        frame[2] = (byte)(startAddress >> 8);
        frame[3] = (byte)startAddress;
        frame[4] = (byte)(count >> 8);
        frame[5] = (byte)count;
        var crc = Crc16(frame.AsSpan(0, 6));
        frame[6] = (byte)crc;
        frame[7] = (byte)(crc >> 8);
        return frame;
    }

    /// <summary>解析 FC03 应答，校验站号、功能码、字节数和 CRC；失败时给出可读原因。</summary>
    public static bool TryParseReadResponse(ReadOnlySpan<byte> frame, byte slaveId, int expectedCount,
        out ushort[] registers, out string error)
    {
        registers = Array.Empty<ushort>();
        error = "";

        if (frame.Length < 5)
        {
            error = $"应答帧过短（{frame.Length} 字节）";
            return false;
        }

        if (frame[0] != slaveId)
        {
            error = $"站号不匹配：期望 {slaveId}，实际 {frame[0]}（检查从站地址）";
            return false;
        }

        if ((frame[1] & ExceptionFlag) != 0)
        {
            var code = frame[2];
            error = $"设备返回异常码 {code}（{ExceptionText(code)}）";
            return false;
        }

        if (frame[1] != FuncReadHolding)
        {
            error = $"功能码不匹配：期望 03，实际 {frame[1]:X2}";
            return false;
        }

        var byteCount = frame[2];
        if (frame.Length != 3 + byteCount + 2)
        {
            error = $"应答帧长度不符：字节数 {byteCount}，实际数据 {Math.Max(0, frame.Length - 5)} 字节";
            return false;
        }

        var crcCalculated = Crc16(frame[..^2]);
        var crcInFrame = (ushort)(frame[^2] | (frame[^1] << 8));
        if (crcCalculated != crcInFrame)
        {
            error = $"CRC 校验失败（计算 {crcCalculated:X4}，帧内 {crcInFrame:X4}）";
            return false;
        }

        if (byteCount != expectedCount * 2)
        {
            error = $"寄存器数量不符：期望 {expectedCount} 个，应答 {byteCount / 2} 个";
            return false;
        }

        registers = new ushort[expectedCount];
        for (var i = 0; i < expectedCount; i++)
        {
            registers[i] = (ushort)((frame[3 + i * 2] << 8) | frame[4 + i * 2]);
        }

        return true;
    }

    /// <summary>按数据类型与字序把寄存器解码为原始数值（未乘系数）。</summary>
    public static double Decode(IReadOnlyList<ushort> registers, string dataType, string wordOrder)
    {
        if (registers.Count == 0) throw new InvalidOperationException("没有可解码的寄存器数据");

        var type = (dataType ?? "").Trim().ToLowerInvariant();
        if (type is "int16") return (short)registers[0];
        if (type is "uint16" or "") return registers[0];

        var highWordFirst = (wordOrder ?? "").Trim().ToLowerInvariant() is "highlow" or "bigendian";
        var raw32 = Combine32(registers, highWordFirst);
        return type switch
        {
            "int32" => (int)raw32,
            "uint32" => raw32,
            "float32" or "real" or "float" => BitConverter.Int32BitsToSingle((int)raw32),
            _ => registers[0]
        };
    }

    private static uint Combine32(IReadOnlyList<ushort> registers, bool highWordFirst)
    {
        if (registers.Count < 2)
        {
            throw new InvalidOperationException($"32 位数据需要 2 个寄存器，实际只有 {registers.Count} 个");
        }

        return highWordFirst
            ? ((uint)registers[0] << 16) | registers[1]
            : ((uint)registers[1] << 16) | registers[0];
    }

    private static string ExceptionText(byte code) => code switch
    {
        0x01 => "非法功能码",
        0x02 => "非法数据地址，寄存器起始地址超出设备范围",
        0x03 => "非法数据值，寄存器数量超出设备范围",
        0x04 => "从站设备故障",
        0x06 => "从站设备忙",
        _ => "未知异常"
    };
}
