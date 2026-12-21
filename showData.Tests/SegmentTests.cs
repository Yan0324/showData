using showData.Models;
using showData.Services;
using showData.Services.Sensor;
using Xunit;

namespace showData.Tests;

public class SignalSegmenterTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 0, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void Segment_ends_at_next_signal_and_never_overlaps()
    {
        var segmenter = new SignalSegmenter(TimeSpan.FromSeconds(2));

        Assert.Null(segmenter.OnSignal(T0));
        Assert.Equal(T0, segmenter.OpenStart);

        var closed = segmenter.OnSignal(T0.AddMilliseconds(1760));
        Assert.NotNull(closed);
        Assert.Equal(T0, closed.Value.Start);
        Assert.Equal(T0.AddMilliseconds(1760), closed.Value.End);
        Assert.Equal(T0.AddMilliseconds(1760), segmenter.OpenStart);
    }

    [Fact]
    public void Rapid_signals_each_produce_a_segment_and_none_is_dropped()
    {
        var segmenter = new SignalSegmenter(TimeSpan.FromSeconds(2));
        var closed = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        for (var i = 0; i < 50; i++)
        {
            var at = T0.AddMilliseconds(i * 100);
            if (segmenter.OnSignal(at) is { } segment) closed.Add(segment);
        }

        Assert.Equal(49, closed.Count);
        Assert.Equal(T0, closed[0].Start);
        Assert.Equal(T0.AddMilliseconds(100), closed[0].End);
        Assert.Equal(T0.AddMilliseconds(4900), closed[^1].End);
        Assert.Equal(T0.AddMilliseconds(4900), segmenter.OpenStart);
    }

    [Fact]
    public void Idle_timeout_closes_open_segment_once()
    {
        var segmenter = new SignalSegmenter(TimeSpan.FromMilliseconds(2000));
        segmenter.OnSignal(T0);

        Assert.Null(segmenter.OnIdle(T0.AddMilliseconds(1999)));
        var closed = segmenter.OnIdle(T0.AddMilliseconds(2000));
        Assert.NotNull(closed);
        Assert.Equal(T0, closed.Value.Start);
        Assert.Equal(T0.AddMilliseconds(2000), closed.Value.End);
        Assert.Null(segmenter.OpenStart);
        Assert.Null(segmenter.OnIdle(T0.AddMilliseconds(2100)));
    }

    [Fact]
    public void Flush_closes_open_segment_on_stop()
    {
        var segmenter = new SignalSegmenter(TimeSpan.FromSeconds(2));
        segmenter.OnSignal(T0);

        var closed = segmenter.Flush(T0.AddMilliseconds(700));
        Assert.NotNull(closed);
        Assert.Equal(T0.AddMilliseconds(700), closed.Value.End);
        Assert.Null(segmenter.Flush(T0.AddMilliseconds(800)));
    }
}

public class CurveRecordBuilderTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 0, 0, 0, TimeSpan.FromHours(8));
    private static readonly TestStandard Product = new() { Id = "P3", Name = "产品", NominalG = 20 };

    [Fact]
    public void Builds_offsets_peak_min_and_duration_without_any_judgment()
    {
        var samples = new List<SensorReading>
        {
            new(100, T0),
            new(500, T0.AddMilliseconds(500)),
            new(200, T0.AddMilliseconds(1000))
        };

        var m = CurveRecordBuilder.Build(7, Product, T0, T0.AddMilliseconds(1500), samples, emptyThresholdMg: 400);

        Assert.Equal(7, m.SessionId);
        Assert.Equal("P3", m.StandardId);
        Assert.Equal(20_000, m.NominalMg);
        Assert.Equal(MeasurementStatus.Recorded, m.Status);
        Assert.Equal(3, m.SampleCount);
        Assert.Equal(3, m.Curve.Count);
        Assert.Equal(new CurvePoint(0, 100), m.Curve[0]);
        Assert.Equal(new CurvePoint(500, 500), m.Curve[1]);
        Assert.Equal(new CurvePoint(1000, 200), m.Curve[2]);
        Assert.Equal(500, m.PeakMg);
        Assert.Equal(100, m.MinMg);
        Assert.Equal(1500, m.DurationMs);
        Assert.Equal(200, m.WeightMg);
        Assert.Null(m.StableMs);
        Assert.Null(m.DeviationMg);
    }

    [Fact]
    public void Empty_segment_still_produces_a_record_and_is_marked_empty()
    {
        var m = CurveRecordBuilder.Build(1, Product, T0, T0.AddMilliseconds(300),
            Array.Empty<SensorReading>(), emptyThresholdMg: 500);

        Assert.Empty(m.Curve);
        Assert.Null(m.PeakMg);
        Assert.Null(m.MinMg);
        Assert.Equal(300, m.DurationMs);
        Assert.Equal(0, m.SampleCount);
        Assert.Equal(0, m.WeightMg);
        Assert.Equal(MeasurementStatus.Empty, m.Status);
    }

    [Fact]
    public void Segment_below_the_threshold_is_marked_empty_and_its_curve_is_kept()
    {
        var samples = new List<SensorReading>
        {
            new(0, T0),
            new(120, T0.AddMilliseconds(200)),
            new(80, T0.AddMilliseconds(500))
        };

        var m = CurveRecordBuilder.Build(1, Product, T0, T0.AddMilliseconds(800), samples, emptyThresholdMg: 500);

        Assert.Equal(MeasurementStatus.Empty, m.Status);
        Assert.Equal(3, m.Curve.Count);
        Assert.Equal(120, m.PeakMg);
    }

    [Fact]
    public void Segment_reaching_the_threshold_is_marked_recorded()
    {
        var samples = new List<SensorReading>
        {
            new(0, T0),
            new(20_000, T0.AddMilliseconds(200)),
            new(19_990, T0.AddMilliseconds(500))
        };

        var m = CurveRecordBuilder.Build(1, Product, T0, T0.AddMilliseconds(800), samples, emptyThresholdMg: 500);

        Assert.Equal(MeasurementStatus.Recorded, m.Status);
    }

    [Fact]
    public void Long_segment_is_decimated_but_peak_min_cover_all_samples()
    {
        var samples = new List<SensorReading>();
        for (var i = 0; i < 5_000; i++)
        {
            samples.Add(new SensorReading(i == 1234 ? 90_000 : i, T0.AddMilliseconds(i)));
        }

        var m = CurveRecordBuilder.Build(1, Product, T0, T0.AddMilliseconds(5_000), samples, emptyThresholdMg: 500);

        Assert.True(m.Curve.Count <= CurveRecordBuilder.MaxPoints);
        Assert.Equal(90_000, m.PeakMg);
        Assert.Equal(0, m.MinMg);
        Assert.Equal(5_000, m.SampleCount);
    }
}
