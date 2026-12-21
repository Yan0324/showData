namespace showData.Models;

public sealed class AppConfig
{
    public SensorOptions Sensor { get; set; } = new();
    public TriggerOptions Trigger { get; set; } = new();
    public CaptureOptions Capture { get; set; } = new();
    public StorageOptions Storage { get; set; } = new();
}

/// <summary>按信号分段的采集设置（只记录，不做稳定性判定）。</summary>
public sealed class CaptureOptions
{
    /// <summary>无新信号多少毫秒后把当前段收尾入库。默认 2000 ms。</summary>
    public int IdleTimeoutMs { get; set; } = 2_000;
}

public sealed class TriggerOptions
{
    /// <summary>Weight（重量上升触发）或 Gpio（订阅 GPIO 服务的输入事件 PUB）。</summary>
    public string Mode { get; set; } = "Weight";

    /// <summary>
    /// 本程序作为 REP 绑定的地址；必须与 GPIO 服务 trigger_request_endpoint 对应。
    /// 该端口常被视觉主控（main-service）占用，绑定失败时自动退化为仅用订阅；留空表示不启用 REP。
    /// </summary>
    public string BindEndpoint { get; set; } = "tcp://*:5570";

    /// <summary>
    /// 订阅 GPIO 服务输入事件 PUB（zmq.input_event_publish_bind_endpoint）的地址；留空表示不订阅。
    /// 旁路接收，不占用 REP 端口，可与视觉主控并存。
    /// </summary>
    public string SubscribeEndpoint { get; set; } = "tcp://127.0.0.1:5577";

    /// <summary>只接受该逻辑输入口（如 I1）；为空表示接受任意触发口。</summary>
    public string PinName { get; set; } = "I1";
}

/// <summary>称重数据源配置：模拟传感器，或 Y201 数字重量变送器的 Modbus RTU 串口。</summary>
public sealed class SensorOptions
{
    /// <summary>Simulator 或 ModbusRtu。</summary>
    public string Mode { get; set; } = "Simulator";
    public string SensorName { get; set; } = "称重传感器";

    /// <summary>量程（mg），对应变送器「最大称量」寄存器 0x0056。现场 Y201 读到 2000（g），即 2 kg。</summary>
    public int CapacityMg { get; set; } = 2_000_000;

    /// <summary>分度（mg），对应「称台分度」寄存器 0x0058。现场 Y201 读到 0x000C = 1 g。</summary>
    public int ResolutionMg { get; set; } = 1_000;

    // ---- 串口（对应变送器 F7 通信参数）----
    /// <summary>串口名：Windows 如 COM3，Linux 如 /dev/ttyUSB0。</summary>
    public string PortName { get; set; } = "COM3";
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    /// <summary>None / Even / Odd / Mark / Space，对应 F7-04 数据帧格式。</summary>
    public string Parity { get; set; } = "None";
    /// <summary>One / Two。</summary>
    public string StopBits { get; set; } = "One";
    /// <summary>从站地址，对应 F7-03 通信地址。</summary>
    public int SlaveId { get; set; } = 1;
    public int ReadTimeoutMs { get; set; } = 500;

    // ---- 寄存器 ----
    /// <summary>起始寄存器地址（十进制）。Y201 毛重为 080/081，即 40081/40082。</summary>
    public int StartAddress { get; set; } = 80;
    public int RegisterCount { get; set; } = 2;
    /// <summary>Int16 / UInt16 / Int32 / UInt32 / Float32；Y201 毛重为 Int32。</summary>
    public string DataType { get; set; } = "Int32";
    /// <summary>HighLow（高字在前，Y201 默认）/ LowHigh。</summary>
    public string WordOrder { get; set; } = "HighLow";
    /// <summary>
    /// 原始值 × Scale = 毫克。分度 0.01 g → 10；分度 0.1 g → 100；
    /// 分度 1 g（现场 Y201：0x0058 = 0x000C）→ 1000。
    /// </summary>
    public double Scale { get; set; } = 1_000.0;

    /// <summary>采样周期（ms）。调小受串口波特率与设备应答时间限制。</summary>
    public int PollIntervalMs { get; set; } = 20;
}

public sealed class StorageOptions
{
    public string DatabasePath { get; set; } = "";
    public int RetentionDays { get; set; } = 1095;
}
