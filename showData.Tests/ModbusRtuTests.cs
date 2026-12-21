using showData.Models;
using showData.Services.Sensor;
using Xunit;

namespace showData.Tests;

/// <summary>
/// Y201 数字重量变送器 Modbus RTU 报文测试。
/// 帧样例取自说明书 9.2 节：读毛重发送 01 03 00 50 00 02 C4 1A，应答 01 03 04 00 00 00 84 FA 50。
/// </summary>
public class ModbusRtuTests
{
    [Fact]
    public void Read_request_matches_manual_frame()
    {
        var request = ModbusRtu.BuildReadRequest(1, 80, 2);
        Assert.Equal(new byte[] { 0x01, 0x03, 0x00, 0x50, 0x00, 0x02, 0xC4, 0x1A }, request);
    }

    [Fact]
    public void Document_response_parses_to_132()
    {
        var frame = new byte[] { 0x01, 0x03, 0x04, 0x00, 0x00, 0x00, 0x84, 0xFA, 0x50 };
        Assert.True(ModbusRtu.TryParseReadResponse(frame, 1, 2, out var registers, out var error), error);
        Assert.Equal(new ushort[] { 0x0000, 0x0084 }, registers);
        Assert.Equal(132d, ModbusRtu.Decode(registers, "Int32", "HighLow"));
    }

    [Fact]
    public void Negative_weight_uses_twos_complement()
    {
        var registers = new ushort[] { 0xFFFF, 0xFEC9 };
        Assert.Equal(-311d, ModbusRtu.Decode(registers, "Int32", "HighLow"));
    }

    [Fact]
    public void Word_order_high_low_and_low_high_differ()
    {
        var registers = new ushort[] { 0x0001, 0x0002 };
        Assert.Equal((double)0x00010002, ModbusRtu.Decode(registers, "Int32", "HighLow"));
        Assert.Equal((double)0x00020001, ModbusRtu.Decode(registers, "Int32", "LowHigh"));
    }

    [Fact]
    public void Int16_and_float32_decode()
    {
        Assert.Equal(-2d, ModbusRtu.Decode(new ushort[] { 0xFFFE }, "Int16", "HighLow"));
        Assert.Equal(1.5f, (float)ModbusRtu.Decode(new ushort[] { 0x3FC0, 0x0000 }, "Float32", "HighLow"));
    }

    [Fact]
    public void Corrupted_crc_is_rejected()
    {
        var frame = new byte[] { 0x01, 0x03, 0x04, 0x00, 0x00, 0x00, 0x84, 0xFA, 0x51 };
        Assert.False(ModbusRtu.TryParseReadResponse(frame, 1, 2, out _, out var error));
        Assert.Contains("CRC", error);
    }

    [Fact]
    public void Exception_response_reports_code()
    {
        // 01 83 02：非法数据地址（起始寄存器超出设备范围）
        var frame = new byte[5];
        frame[0] = 0x01;
        frame[1] = 0x83;
        frame[2] = 0x02;
        var crc = ModbusRtu.Crc16(frame.AsSpan(0, 3));
        frame[3] = (byte)crc;
        frame[4] = (byte)(crc >> 8);

        Assert.False(ModbusRtu.TryParseReadResponse(frame, 1, 2, out _, out var error));
        Assert.Contains("异常码 2", error);
    }

    [Fact]
    public void Wrong_register_count_is_rejected()
    {
        var frame = Response(1, 0x0000, 0x0084);
        Assert.False(ModbusRtu.TryParseReadResponse(frame, 1, 3, out _, out var error));
        Assert.Contains("寄存器数量不符", error);
    }

    [Fact]
    public void Wrong_slave_id_is_rejected()
    {
        var frame = Response(1, 0x0000, 0x0084);
        Assert.False(ModbusRtu.TryParseReadResponse(frame, 2, 2, out _, out var error));
        Assert.Contains("站号不匹配", error);
    }

    [Fact]
    public void Default_sensor_options_target_y201_gross_weight()
    {
        var options = new SensorOptions();
        Assert.Equal(80, options.StartAddress);
        Assert.Equal(2, options.RegisterCount);
        Assert.Equal("Int32", options.DataType);
        Assert.Equal("HighLow", options.WordOrder);
        Assert.Equal(8, options.DataBits);
        Assert.Equal("None", options.Parity);
        Assert.Equal("One", options.StopBits);
    }

    [Fact]
    public async Task Missing_serial_port_reports_open_failure()
    {
        var options = new SensorOptions
        {
            Mode = "ModbusRtu",
            PortName = "COM_DOES_NOT_EXIST",
            ReadTimeoutMs = 200
        };
        await using var client = new ModbusRtuSensorClient(options);

        var ex = await Assert.ThrowsAsync<IOException>(() => client.ReadAsync(CancellationToken.None));
        Assert.Contains("打开串口", ex.Message);
        Assert.False(client.IsConnected);
    }

    private static byte[] Response(byte slaveId, params ushort[] registers)
    {
        var frame = new byte[3 + registers.Length * 2 + 2];
        frame[0] = slaveId;
        frame[1] = 0x03;
        frame[2] = (byte)(registers.Length * 2);
        for (var i = 0; i < registers.Length; i++)
        {
            frame[3 + i * 2] = (byte)(registers[i] >> 8);
            frame[4 + i * 2] = (byte)registers[i];
        }

        var crc = ModbusRtu.Crc16(frame.AsSpan(0, frame.Length - 2));
        frame[^2] = (byte)crc;
        frame[^1] = (byte)(crc >> 8);
        return frame;
    }
}
