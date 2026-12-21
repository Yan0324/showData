namespace showData.Services.Gpio;

/// <summary>
/// 按 request_id 对触发去重。
///
/// GPIO 服务的两条通道携带**同一个** request_id（格式 <c>gpio-&lt;ts_ms&gt;-&lt;pin_line&gt;</c>，
/// 由同一 emit_ts_ms 生成）：
/// - PUB <c>gpio/input/trigger</c>（本程序 SUB 旁路接收）；
/// - REQ <c>gpio/input/trigger</c>（本程序 REP 应答）。
///
/// 两条通道同时启用时，一次物理触发会到达两次。本类型保证只进入测量流程一次，
/// 并保留首次判定结果，供后到的那条通道回放应答（避免 GPIO 因拿不到 accepted 而判定 NG）。
/// 窗口期外的同 id 事件视作新触发（request_id 含毫秒时间戳，实际不会重复）。
/// </summary>
public sealed class TriggerDeduplicator
{
    private sealed class Entry
    {
        public long FirstSeenMs;
        public TriggerAcceptStatus? Status;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private readonly int _capacity;
    private readonly long _windowMs;

    /// <param name="capacity">同时保留的 request_id 上限，超出按最早淘汰。</param>
    /// <param name="windowMs">去重窗口；超过该时长的事件不再视为重复。</param>
    public TriggerDeduplicator(int capacity = 256, long windowMs = 10_000)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (windowMs <= 0) throw new ArgumentOutOfRangeException(nameof(windowMs));
        _capacity = capacity;
        _windowMs = windowMs;
    }

    /// <summary>当前缓存的 request_id 数量（测试与诊断用）。</summary>
    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    /// <summary>
    /// 判断是否为首次见到该 request_id。
    /// </summary>
    /// <param name="requestId">GPIO 下发的 request_id；为空时无法去重，一律视为首次且不入缓存。</param>
    /// <param name="nowMs">单调递增的毫秒时间（调用方传 <see cref="Environment.TickCount64"/>）。</param>
    /// <param name="previousStatus">
    /// 重复时返回首次判定结果；首次入缓存但尚未 Complete 时为 <c>null</c>。
    /// </param>
    /// <returns><c>true</c> 表示首次，应继续进入测量流程；<c>false</c> 表示重复，应跳过测量。</returns>
    public bool TryBegin(string? requestId, long nowMs, out TriggerAcceptStatus? previousStatus)
    {
        previousStatus = null;
        if (string.IsNullOrWhiteSpace(requestId)) return true;

        lock (_gate)
        {
            Prune(nowMs);

            if (_entries.TryGetValue(requestId, out var existing))
            {
                previousStatus = existing.Status;
                return false;
            }

            _entries[requestId] = new Entry { FirstSeenMs = nowMs };
            _order.Enqueue(requestId);
            Prune(nowMs);
            return true;
        }
    }

    /// <summary>记录首次判定结果，供重复通道回放。</summary>
    public void Complete(string? requestId, TriggerAcceptStatus status, long nowMs)
    {
        if (string.IsNullOrWhiteSpace(requestId)) return;

        lock (_gate)
        {
            if (_entries.TryGetValue(requestId, out var entry))
            {
                entry.Status = status;
                return;
            }

            _entries[requestId] = new Entry { FirstSeenMs = nowMs, Status = status };
            _order.Enqueue(requestId);
            Prune(nowMs);
        }
    }

    private void Prune(long nowMs)
    {
        while (_order.Count > 0)
        {
            var id = _order.Peek();
            if (!_entries.TryGetValue(id, out var entry))
            {
                _order.Dequeue();
                continue;
            }

            var expired = nowMs - entry.FirstSeenMs >= _windowMs;
            var overflow = _entries.Count > _capacity;
            if (!expired && !overflow) break;

            _order.Dequeue();
            _entries.Remove(id);
        }
    }
}
