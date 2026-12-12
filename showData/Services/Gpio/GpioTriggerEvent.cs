namespace showData.Services.Gpio;

/// <summary>GPIO 服务经 ZMQ 上报的输入触发事件（gpio/input/trigger）。</summary>
public sealed record GpioTriggerEvent(
    string Topic,
    string RequestId,
    int PinLine,
    string PinName,
    int Value,
    long Timestamp);

public enum TriggerAcceptStatus
{
    Accepted,
    Busy,
    Ignored
}
