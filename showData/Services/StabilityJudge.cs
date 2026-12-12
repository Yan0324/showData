using showData.Models;

namespace showData.Services;

public sealed class JudgeOptions
{
    public int StartWeightMg { get; init; } = 500;
    public int StableBandMg { get; init; } = 20;
    public int StableWindowMs { get; init; } = 200;
    public int HoldAfterStableMs { get; init; } = 200;
    public double SlopeLimitMgS { get; init; } = 50;
    public int MaxMeasureMs { get; init; } = 5000;
    public int EmptyDetectMs { get; init; } = 3000;
    public int MaxPoints { get; init; } = 256;
}

public sealed class JudgeOutcome
{
    public required MeasurementStatus Status { get; init; }
    public required int WeightMg { get; init; }
    public int? StdMg { get; init; }
    public int? StableMs { get; init; }
    public required int PeakMg { get; init; }
    public required int MinMg { get; init; }
    public required List<CurvePoint> Points { get; init; }
}

/// <summary>
/// 单次测量的判定状态机：空转 / 不稳定 / 有效。
/// 时间使用相对本次测量起点的毫秒数，便于单元测试。
/// </summary>
public sealed class StabilityJudge
{
    private readonly JudgeOptions _o;
    private readonly List<(double T, int W)> _samples = new();
    private bool _active;
    private bool _sawWeight;
    private bool _holding;
    private double _startMs;
    private double _holdStartMs;
    private int _holdStartIndex;
    private int _peak;
    private int _min;

    public StabilityJudge(JudgeOptions options) => _o = options;

    public bool IsActive => _active;

    public void Start(double nowMs)
    {
        _active = true;
        _sawWeight = false;
        _holding = false;
        _samples.Clear();
        _startMs = nowMs;
        _holdStartMs = 0;
        _holdStartIndex = 0;
        _peak = int.MinValue;
        _min = int.MaxValue;
    }

    public void Cancel() => _active = false;

    public JudgeOutcome? Add(int weightMg, double tMs)
    {
        if (!_active) return null;
        var offset = tMs - _startMs;
        _samples.Add((offset, weightMg));
        _peak = Math.Max(_peak, weightMg);
        _min = Math.Min(_min, weightMg);

        if (!_sawWeight)
        {
            if (weightMg >= _o.StartWeightMg)
            {
                _sawWeight = true;
            }
            else if (offset >= _o.EmptyDetectMs)
            {
                _active = false;
                return Build(MeasurementStatus.Empty, 0, null, null);
            }
            else
            {
                return null;
            }
        }

        if (!_holding)
        {
            if (TryGetStableWindow(offset, out var range, out var slope)
                && range <= _o.StableBandMg
                && Math.Abs(slope) <= _o.SlopeLimitMgS)
            {
                _holding = true;
                _holdStartMs = offset;
                _holdStartIndex = _samples.Count;
            }
            else if (offset >= _o.MaxMeasureMs)
            {
                _active = false;
                return BuildUnstable(offset);
            }
        }

        if (_holding && offset - _holdStartMs >= _o.HoldAfterStableMs)
        {
            _active = false;
            var hold = _samples.Skip(_holdStartIndex).ToList();
            var mean = (int)Math.Round(hold.Average(p => p.W), MidpointRounding.AwayFromZero);
            var std = StdDev(hold.Select(p => p.W));
            var holdRange = hold.Max(p => p.W) - hold.Min(p => p.W);
            var status = holdRange <= _o.StableBandMg * 2 ? MeasurementStatus.Valid : MeasurementStatus.Unstable;
            return new JudgeOutcome
            {
                Status = status,
                WeightMg = mean,
                StdMg = (int)Math.Round(std, MidpointRounding.AwayFromZero),
                StableMs = (int)Math.Round(_holdStartMs - 0),
                PeakMg = _peak,
                MinMg = _min,
                Points = BuildPoints()
            };
        }

        if (offset >= _o.MaxMeasureMs)
        {
            _active = false;
            return BuildUnstable(offset);
        }

        return null;
    }

    private JudgeOutcome BuildUnstable(double offset)
    {
        var tail = _samples.Where(p => p.T >= offset - 200).Select(p => p.W).ToList();
        if (tail.Count == 0) tail.Add(_samples[^1].W);
        return new JudgeOutcome
        {
            Status = MeasurementStatus.Unstable,
            WeightMg = (int)Math.Round(tail.Average(), MidpointRounding.AwayFromZero),
            StdMg = (int)Math.Round(StdDev(tail), MidpointRounding.AwayFromZero),
            StableMs = null,
            PeakMg = _peak,
            MinMg = _min,
            Points = BuildPoints()
        };
    }

    private JudgeOutcome Build(MeasurementStatus status, int weight, int? std, int? stableMs) => new()
    {
        Status = status,
        WeightMg = weight,
        StdMg = std,
        StableMs = stableMs,
        PeakMg = _peak == int.MinValue ? 0 : _peak,
        MinMg = _min == int.MaxValue ? 0 : _min,
        Points = BuildPoints()
    };

    private bool TryGetStableWindow(double nowOffset, out int range, out double slope)
    {
        range = int.MaxValue;
        slope = double.MaxValue;
        var window = _samples.Where(p => p.T >= nowOffset - _o.StableWindowMs).ToList();
        if (window.Count < 5) return false;
        if (window[^1].T - window[0].T < _o.StableWindowMs * 0.8) return false;

        var min = window.Min(p => p.W);
        var max = window.Max(p => p.W);
        range = max - min;

        var n = window.Count;
        var meanT = window.Average(p => p.T);
        var meanW = window.Average(p => p.W);
        double cov = 0, varT = 0;
        foreach (var p in window)
        {
            var dt = p.T - meanT;
            cov += dt * (p.W - meanW);
            varT += dt * dt;
        }

        if (varT <= 0) return false;
        slope = cov / varT * 1000.0; // mg/s
        return true;
    }

    private List<CurvePoint> BuildPoints()
    {
        var points = new List<CurvePoint>(Math.Min(_samples.Count, _o.MaxPoints));
        var step = Math.Max(1, (int)Math.Ceiling(_samples.Count / (double)_o.MaxPoints));
        for (var i = 0; i < _samples.Count; i += step)
        {
            points.Add(new CurvePoint((int)Math.Round(_samples[i].T), _samples[i].W));
        }

        if (points.Count == 0 || points[^1].OffsetMs != (int)Math.Round(_samples[^1].T))
        {
            points.Add(new CurvePoint((int)Math.Round(_samples[^1].T), _samples[^1].W));
        }

        return points;
    }

    private static double StdDev(IEnumerable<int> values)
    {
        var list = values.ToList();
        if (list.Count < 2) return 0;
        var mean = list.Average();
        var sum = list.Sum(v => (v - mean) * (v - mean));
        return Math.Sqrt(sum / (list.Count - 1));
    }
}
