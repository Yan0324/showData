namespace showData.Models;

public sealed class AppConfig
{
    public PlcOptions Plc { get; set; } = new();
    public TriggerOptions Trigger { get; set; } = new();
    public StorageOptions Storage { get; set; } = new();
}

public sealed class TriggerOptions
{
    /// <summary>Weight（重量上升触发）或 Gpio（GPIO 服务 ZMQ 触发）。</summary>
    public string Mode { get; set; } = "Weight";

    /// <summary>本程序作为 REP 绑定的地址；必须与 GPIO 服务 trigger_request_endpoint 对应。</summary>
    public string BindEndpoint { get; set; } = "tcp://*:5570";

    /// <summary>只接受该逻辑输入口（如 I1）；为空表示接受任意触发口。</summary>
    public string PinName { get; set; } = "";
}

public sealed class PlcOptions
{
    /// <summary>Simulator 或 ModbusTcp。</summary>
    public string Mode { get; set; } = "Simulator";
    public string SensorName { get; set; } = "传感器 A";
    public int CapacityMg { get; set; } = 500_000;
    public int ResolutionMg { get; set; } = 10;
    public string IpAddress { get; set; } = "192.168.1.10";
    public int Port { get; set; } = 502;
    public int UnitId { get; set; } = 1;
    public int StartAddress { get; set; } = 100;
    public int PollIntervalMs { get; set; } = 20;
    public int RegisterCount { get; set; } = 10;
    /// <summary>Int16 / UInt16 / Int32 / Float32。</summary>
    public string DataType { get; set; } = "Int16";
    /// <summary>LowHigh / HighLow / BigEndian / LittleEndian（32 位时生效）。</summary>
    public string WordOrder { get; set; } = "LowHigh";
    /// <summary>原始值 × Scale = 毫克。</summary>
    public double Scale { get; set; } = 1.0;
}

public sealed class StorageOptions
{
    public string DatabasePath { get; set; } = "";
    public int RetentionDays { get; set; } = 1095;
}
