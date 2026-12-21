namespace showData.Services;

/// <summary>
/// 按触发信号切分记录段：一段 = 本信号时刻 → 下一个信号时刻（B 方案）。
/// 只负责记录，不做任何稳定性判定。
/// </summary>
public sealed class SignalSegmenter
{
    private readonly TimeSpan _idleTimeout;
    private DateTimeOffset? _openStart;

    public SignalSegmenter(TimeSpan idleTimeout)
    {
        if (idleTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(idleTimeout));
        _idleTimeout = idleTimeout;
    }

    /// <summary>当前开着的段的起点；没有开段时为 null。</summary>
    public DateTimeOffset? OpenStart => _openStart;

    /// <summary>当前段应在何时因“无新信号”而收尾；没有开段时为 null。</summary>
    public DateTimeOffset? IdleDeadline => _openStart is { } start ? start + _idleTimeout : null;

    /// <summary>
    /// 收到一个信号：返回上一段（若有）的区间 [上次信号, 本次信号)，并把新段开在本次信号时刻。
    /// </summary>
    public (DateTimeOffset Start, DateTimeOffset End)? OnSignal(DateTimeOffset at)
    {
        var closed = _openStart is { } start ? (start, at) : ((DateTimeOffset, DateTimeOffset)?)null;
        _openStart = at;
        return closed;
    }

    /// <summary>无新信号满一个空闲超时：把当前段按 now 收尾并清空；未到点返回 null。</summary>
    public (DateTimeOffset Start, DateTimeOffset End)? OnIdle(DateTimeOffset now)
    {
        if (_openStart is not { } start || now - start < _idleTimeout) return null;
        _openStart = null;
        return (start, now);
    }

    /// <summary>停止记录：把当前段按 at 收尾并清空，不丢已采到的数据。</summary>
    public (DateTimeOffset Start, DateTimeOffset End)? Flush(DateTimeOffset at)
    {
        if (_openStart is not { } start) return null;
        _openStart = null;
        return (start, at);
    }
}
