using showData.Services.Gpio;
using Xunit;

namespace showData.Tests;

public class TriggerDeduplicatorTests
{
    [Fact]
    public void First_trigger_is_accepted()
    {
        var dedupe = new TriggerDeduplicator();

        Assert.True(dedupe.TryBegin("gpio-1000-48", 0, out var previous));
        Assert.Null(previous);
        Assert.Equal(1, dedupe.Count);
    }

    [Fact]
    public void Duplicate_request_id_is_rejected_and_replays_first_status()
    {
        var dedupe = new TriggerDeduplicator();

        Assert.True(dedupe.TryBegin("gpio-1000-48", 0, out _));
        dedupe.Complete("gpio-1000-48", TriggerAcceptStatus.Busy, 0);

        // 同一 request_id 经第二条通道再次到达
        Assert.False(dedupe.TryBegin("gpio-1000-48", 100, out var previous));
        Assert.Equal(TriggerAcceptStatus.Busy, previous);
    }

    [Fact]
    public void Duplicate_is_accepted_again_after_window()
    {
        var dedupe = new TriggerDeduplicator(windowMs: 1_000);

        Assert.True(dedupe.TryBegin("gpio-1000-48", 0, out _));
        Assert.False(dedupe.TryBegin("gpio-1000-48", 999, out _));
        Assert.True(dedupe.TryBegin("gpio-1000-48", 1_000, out _));
    }

    [Fact]
    public void Empty_request_id_is_never_deduplicated()
    {
        var dedupe = new TriggerDeduplicator();

        Assert.True(dedupe.TryBegin("", 0, out _));
        Assert.True(dedupe.TryBegin(null, 0, out _));
        Assert.True(dedupe.TryBegin("   ", 0, out _));
        Assert.Equal(0, dedupe.Count);
    }

    [Fact]
    public void Capacity_evicts_oldest_entry()
    {
        var dedupe = new TriggerDeduplicator(capacity: 2);

        Assert.True(dedupe.TryBegin("a", 0, out _));
        Assert.True(dedupe.TryBegin("b", 10, out _));
        Assert.True(dedupe.TryBegin("c", 20, out _));
        Assert.Equal(2, dedupe.Count);

        // a 已被淘汰，应重新视作新触发
        Assert.True(dedupe.TryBegin("a", 30, out _));
    }
}
