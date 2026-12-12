using showData.Models;

namespace showData.Services;

/// <summary>把 PLC 采样送入判定器，并产出一条可入库的测量记录。</summary>
public sealed class MeasurementEngine
{
    private readonly object _gate = new();
    private StabilityJudge? _judge;
    private TestStandard? _standard;
    private DateTimeOffset _startAt;
    private TaskCompletionSource<Measurement>? _tcs;

    public event EventHandler<Measurement>? Completed;

    public bool IsCycleActive
    {
        get { lock (_gate) return _judge?.IsActive == true; }
    }

    /// <summary>开始一次测量；可选地送入触发前的预采样，让曲线从重量上升前开始。</summary>
    public Task<Measurement> StartCycle(TestStandard standard, JudgeOptions options,
        IReadOnlyList<PlcReading>? preSamples = null)
    {
        lock (_gate)
        {
            _standard = standard;
            _startAt = preSamples is { Count: > 0 } ? preSamples[0].Timestamp : DateTimeOffset.Now;
            _judge = new StabilityJudge(options);
            _judge.Start(0);
            if (preSamples is not null)
            {
                foreach (var sample in preSamples)
                {
                    if (sample.WeightMg >= options.StartWeightMg) continue;
                    var offset = (sample.Timestamp - _startAt).TotalMilliseconds;
                    if (offset >= 0) _judge.Add(sample.WeightMg, offset);
                }
            }

            _tcs = new TaskCompletionSource<Measurement>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _tcs.Task;
        }
    }

    public void OnSample(PlcReading reading)
    {
        Measurement? result = null;
        TaskCompletionSource<Measurement>? tcs = null;
        lock (_gate)
        {
            if (_judge is null || !_judge.IsActive) return;
            var elapsed = (reading.Timestamp - _startAt).TotalMilliseconds;
            var outcome = _judge.Add(reading.WeightMg, elapsed);
            if (outcome is null) return;

            result = new Measurement
            {
                SensorId = 1,
                StandardId = _standard?.Id,
                NominalMg = _standard?.NominalMg,
                WeightMg = outcome.WeightMg,
                DeviationMg = _standard is null ? null : outcome.WeightMg - _standard.NominalMg,
                MeasuredAt = reading.Timestamp,
                StableMs = outcome.StableMs,
                SampleCount = outcome.Points.Count,
                StableStdMg = outcome.StdMg,
                PeakMg = outcome.PeakMg,
                MinMg = outcome.MinMg,
                Status = outcome.Status,
                Curve = outcome.Points
            };
            _judge = null;
            tcs = _tcs;
            _tcs = null;
        }

        if (result is not null)
        {
            Completed?.Invoke(this, result);
            tcs?.TrySetResult(result);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _judge?.Cancel();
            _judge = null;
            _tcs?.TrySetCanceled();
            _tcs = null;
        }
    }
}
