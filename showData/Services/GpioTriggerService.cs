using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetMQ;
using NetMQ.Sockets;
using showData.Services.Gpio;

namespace showData.Services;

/// <summary>
/// 作为 GPIO 服务的上游 REP：
/// GPIO 的 zmq.trigger_request_endpoint（默认 tcp://127.0.0.1:5570）connect 到这里，
/// 本服务 bind 同一个端点，接收 gpio/input/trigger 并立即应答 accepted / busy / ignored。
/// 真正的测量由 TestRunService 在后台完成，不阻塞 GPIO 的 100ms 快速应答。
/// </summary>
public sealed class GpioTriggerService : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppConfigService _config;
    private readonly TestRunService _testRun;
    private readonly ILogger<GpioTriggerService> _logger;
    private NetMQPoller? _poller;
    private ResponseSocket? _socket;
    private bool _pollerStopped;
    private bool _disposed;

    public GpioTriggerService(AppConfigService config, TestRunService testRun, ILogger<GpioTriggerService> logger)
    {
        _config = config;
        _testRun = testRun;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = _config.Config.Trigger;
        if (!string.Equals(options.Mode, "Gpio", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            _socket = new ResponseSocket();
            _socket.Bind(options.BindEndpoint);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GPIO 触发 REP 绑定失败：{Endpoint}", options.BindEndpoint);
            _socket?.Dispose();
            _socket = null;
            return;
        }

        _socket.ReceiveReady += OnReceiveReady;
        _poller = new NetMQPoller { _socket };
        _logger.LogInformation("GPIO 触发 REP 已监听 {Endpoint}", options.BindEndpoint);

        try
        {
            await Task.Run(() => _poller.Run(), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // 正常关闭
        }
    }

    private void OnReceiveReady(object? sender, NetMQSocketEventArgs e)
    {
        string request;
        try
        {
            request = e.Socket.ReceiveFrameString();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPIO 触发请求接收失败");
            return;
        }

        var reply = Handle(request);
        try
        {
            e.Socket.SendFrame(reply);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPIO 触发应答发送失败");
        }
    }

    private string Handle(string request)
    {
        TriggerMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<TriggerMessage>(request, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPIO 触发 JSON 解析失败：{Request}", request);
            return Error("invalid request");
        }

        if (message is null || string.IsNullOrWhiteSpace(message.Topic))
        {
            return Error("invalid request");
        }

        if (string.Equals(message.Topic, "gpio/input/done", StringComparison.OrdinalIgnoreCase))
        {
            return Reply("accepted", "已受理", message.RequestId);
        }

        if (!string.Equals(message.Topic, "gpio/input/trigger", StringComparison.OrdinalIgnoreCase))
        {
            return Reply("ignored", "不支持的 topic", message.RequestId);
        }

        var options = _config.Config.Trigger;
        var pinName = message.PinName ?? message.PinLine?.ToString() ?? "";
        if (!string.IsNullOrWhiteSpace(options.PinName)
            && !string.Equals(options.PinName.Trim(), pinName, StringComparison.OrdinalIgnoreCase))
        {
            return Reply("ignored", "触发口不匹配", message.RequestId);
        }

        var trigger = new GpioTriggerEvent(
            message.Topic,
            message.RequestId ?? "",
            message.PinLine ?? -1,
            pinName,
            message.Value ?? 0,
            message.Timestamp ?? 0);
        var result = _testRun.TryTrigger(trigger);
        switch (result)
        {
            case TriggerAcceptStatus.Accepted:
                _logger.LogInformation("GPIO 触发已受理：{Pin} {RequestId}", pinName, message.RequestId);
                return Reply("accepted", "已受理", message.RequestId);
            case TriggerAcceptStatus.Busy:
                _logger.LogInformation("GPIO 触发忙，剔除：{Pin} {RequestId}", pinName, message.RequestId);
                return Reply("busy", "检测进行中，信号不进入检测流程", message.RequestId);
            default:
                _logger.LogInformation("GPIO 触发被忽略（未开始记录）：{Pin} {RequestId}", pinName, message.RequestId);
                return Reply("ignored", "未开始记录", message.RequestId);
        }
    }

    private static string Reply(string status, string message, string? requestId) =>
        JsonSerializer.Serialize(new { status, message, request_id = requestId });

    private static string Error(string message) => JsonSerializer.Serialize(new { status = "error", message });

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        StopPoller();
        return base.StopAsync(cancellationToken);
    }

    private void StopPoller()
    {
        if (_pollerStopped) return;
        _pollerStopped = true;
        try
        {
            _poller?.Stop();
        }
        catch (ObjectDisposedException)
        {
            // poller 已经随 Run 结束释放
        }
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopPoller();
        try { _socket?.Dispose(); } catch (ObjectDisposedException) { }
        try { _poller?.Dispose(); } catch (ObjectDisposedException) { }
        base.Dispose();
    }

    private sealed class TriggerMessage
    {
        [JsonPropertyName("topic")] public string? Topic { get; set; }
        [JsonPropertyName("request_id")] public string? RequestId { get; set; }
        [JsonPropertyName("pin_line")] public int? PinLine { get; set; }
        [JsonPropertyName("pin_name")] public string? PinName { get; set; }
        [JsonPropertyName("value")] public int? Value { get; set; }
        [JsonPropertyName("timestamp")] public long? Timestamp { get; set; }
    }
}
