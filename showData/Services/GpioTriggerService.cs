using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetMQ;
using NetMQ.Sockets;
using showData.Models;
using showData.Services.Gpio;

namespace showData.Services;

/// <summary>
/// GPIO 服务的触发接收，两条通道并存（与 /home/qt/win/auto-feeding 的 AutoFeeding 插件同款）：
///
/// 1) **SUB（主用）**：connect GPIO 的输入事件 PUB（默认 <c>tcp://127.0.0.1:5577</c>）。
///    GPIO 的 PUB 发的是**单帧 JSON**，topic 在 JSON 字段里，不是 ZMQ 主题前缀，
///    因此必须用空前缀订阅全部、再按字段过滤（按 topic 字符串订阅会一帧都收不到）。
///    旁路接收，不占用 GPIO 的 REQ/REP 触发口，可与视觉主控 main-service 并存。
///
/// 2) **REP（可选）**：bind GPIO 的 <c>trigger_request_endpoint</c>（默认 <c>tcp://*:5570</c>），
///    收到触发后立即应答 accepted / ignored（记录期间一律受理，不再有 busy）。该端口常被视觉主控占用，
///    **绑定失败不致命**，自动退化为仅用订阅。
///
/// 两条通道携带同一个 request_id（<c>gpio-&lt;ts_ms&gt;-&lt;pin_line&gt;</c>），
/// 由 <see cref="TriggerDeduplicator"/> 去重：一次物理触发只测量一次，后到的通道回放首次判定。
///
/// 记录由 <see cref="TestRunService"/> 在后台按信号分段完成，不阻塞 GPIO 的快速应答。
/// </summary>
public sealed class GpioTriggerService : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private const string TriggerTopic = "gpio/input/trigger";
    private const string DoneTopic = "gpio/input/done";

    private readonly AppConfigService _config;
    private readonly TestRunService _testRun;
    private readonly ILogger<GpioTriggerService> _logger;
    private readonly TriggerDeduplicator _dedupe = new();

    private NetMQPoller? _poller;
    private ResponseSocket? _socket;
    private SubscriberSocket? _subSocket;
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

        BindRep(options);
        ConnectSub(options);

        if (_socket is null && _subSocket is null)
        {
            _logger.LogWarning(
                "GPIO 触发通道均不可用（REP 绑定失败且未配置订阅端点），本次运行不会响应 GPIO 触发");
            return;
        }

        _poller = new NetMQPoller();

        if (_socket is not null)
        {
            _socket.ReceiveReady += OnRepReady;
            _poller.Add(_socket);
        }

        if (_subSocket is not null)
        {
            _subSocket.ReceiveReady += OnSubReady;
            _poller.Add(_subSocket);
        }

        try
        {
            await Task.Run(() => _poller.Run(), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // 正常关闭
        }
    }

    /// <summary>REP 通道：可选的"一问一答"触发口。失败只降级，不中止服务。</summary>
    private void BindRep(TriggerOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.BindEndpoint))
        {
            _logger.LogInformation("GPIO 触发 REP 未配置，跳过（仅使用 PUB/SUB 订阅）");
            return;
        }

        ResponseSocket? socket = null;
        try
        {
            socket = new ResponseSocket();
            socket.Bind(options.BindEndpoint);
            _socket = socket;
            _logger.LogInformation("GPIO 触发 REP 已监听 {Endpoint}", options.BindEndpoint);
        }
        catch (Exception ex)
        {
            // 该端点常被视觉主控（main-service）占用。以前这里直接 return，导致整条触发通道失效；
            // 现在降级为仅用订阅，订阅才是与视觉主控并存的那条路。
            try { socket?.Dispose(); } catch { /* 忽略 */ }
            _logger.LogWarning(
                "GPIO 触发 REP 绑定失败，改为仅用 PUB/SUB 订阅：{Endpoint}（{Reason}）",
                options.BindEndpoint, ex.Message);
        }
    }

    /// <summary>SUB 通道：订阅 GPIO 的输入事件 PUB，旁路接收，不需要应答。</summary>
    private void ConnectSub(TriggerOptions options)
    {
        var endpoint = options.SubscribeEndpoint?.Trim();
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            _logger.LogInformation("GPIO 触发订阅端点未配置，跳过（仅使用 REP）");
            return;
        }

        SubscriberSocket? socket = null;
        try
        {
            socket = new SubscriberSocket();
            socket.Connect(endpoint);
            // GPIO 的 PUB 发单帧 JSON、topic 在 JSON 字段里，必须空前缀订阅全部再按字段过滤。
            socket.Subscribe(string.Empty);
            _subSocket = socket;
            _logger.LogInformation(
                "GPIO 触发已订阅 {Endpoint}（topic={Topic}，输入={Pin}）",
                endpoint, TriggerTopic, string.IsNullOrWhiteSpace(options.PinName) ? "任意" : options.PinName);
        }
        catch (Exception ex)
        {
            try { socket?.Dispose(); } catch { /* 忽略 */ }
            _logger.LogError(ex, "GPIO 触发订阅失败：{Endpoint}", endpoint);
        }
    }

    private void OnRepReady(object? sender, NetMQSocketEventArgs e)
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

        string reply;
        try
        {
            var message = Parse(request);
            reply = message is null ? Error("invalid request") : Process(message, "REP");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPIO 触发请求处理失败");
            reply = Error("internal error");
        }

        try
        {
            e.Socket.SendFrame(reply);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPIO 触发应答发送失败");
        }
    }

    private void OnSubReady(object? sender, NetMQSocketEventArgs e)
    {
        string frame;
        try
        {
            frame = e.Socket.ReceiveFrameString();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPIO 订阅帧接收失败");
            return;
        }

        var message = Parse(frame);
        if (message is null)
        {
            _logger.LogDebug("忽略无法解析的 GPIO 订阅帧：{Frame}", frame);
            return;
        }

        try
        {
            // 订阅通道是旁路，没有应答对象，返回值丢弃。
            Process(message, "SUB");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GPIO 订阅帧处理失败");
        }
    }

    /// <summary>两条通道共用的解析、过滤、去重与受理逻辑；返回给 REP 的应答 JSON。</summary>
    private string Process(TriggerMessage message, string transport)
    {
        if (string.IsNullOrWhiteSpace(message.Topic))
        {
            return Error("invalid request");
        }

        if (string.Equals(message.Topic, DoneTopic, StringComparison.OrdinalIgnoreCase))
        {
            // 完成信号只做应答，不进入测量流程。
            return Reply("accepted", "已受理", message.RequestId);
        }

        if (!string.Equals(message.Topic, TriggerTopic, StringComparison.OrdinalIgnoreCase))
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

        var requestId = message.RequestId ?? "";
        var now = Environment.TickCount64;

        if (!_dedupe.TryBegin(requestId, now, out var previousStatus))
        {
            // 同一次物理触发经 REP 与 SUB 各到达一次：只测量一次，重复的那次回放首次判定，
            // 避免 GPIO 因拿不到 accepted 而判 NG 剔除。
            var replay = previousStatus ?? TriggerAcceptStatus.Accepted;
            _logger.LogDebug(
                "GPIO 重复触发（{Transport}）：{Pin} {RequestId}，回放 {Status}",
                transport, pinName, requestId, replay);
            return Reply(StatusText(replay), "重复触发，已忽略重复测量", message.RequestId);
        }

        var trigger = new GpioTriggerEvent(
            message.Topic,
            requestId,
            message.PinLine ?? -1,
            pinName,
            message.Value ?? 0,
            message.Timestamp ?? 0);
        var result = _testRun.TryTrigger(trigger);
        _dedupe.Complete(requestId, result, now);

        switch (result)
        {
            case TriggerAcceptStatus.Accepted:
                _logger.LogInformation("GPIO 触发已受理（{Transport}）：{Pin} {RequestId}", transport, pinName, requestId);
                return Reply(StatusText(result), "已受理", message.RequestId);
            default:
                _logger.LogInformation("GPIO 触发被忽略（未开始记录，{Transport}）：{Pin} {RequestId}", transport, pinName, requestId);
                return Reply(StatusText(result), "未开始记录", message.RequestId);
        }
    }

    private static TriggerMessage? Parse(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<TriggerMessage>(payload, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string StatusText(TriggerAcceptStatus status) => status switch
    {
        TriggerAcceptStatus.Accepted => "accepted",
        TriggerAcceptStatus.Busy => "busy",
        _ => "ignored"
    };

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
        try { _subSocket?.Dispose(); } catch (ObjectDisposedException) { }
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
