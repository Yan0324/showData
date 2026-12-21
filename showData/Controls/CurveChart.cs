using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using showData.Models;

namespace showData.Controls;

/// <summary>Displays original samples with time, weight and an optional reference line.</summary>
public sealed class CurveChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<CurvePoint>?> PointsProperty =
        AvaloniaProperty.Register<CurveChart, IReadOnlyList<CurvePoint>?>(nameof(Points));
    public static readonly StyledProperty<int> TargetMgProperty =
        AvaloniaProperty.Register<CurveChart, int>(nameof(TargetMg));

    private static readonly IBrush Ink = Brush("#10233F");
    private static readonly IBrush Label = Brush("#8190A4");
    private static readonly IBrush Teal = Brush("#12A88E");
    private static readonly IBrush Gold = Brush("#BE902F");
    private static readonly Pen GridPen = new(Brush("#EAF0F5"), 1, new DashStyle(new double[] { 3, 4 }, 0));
    private static readonly Pen AxisPen = new(Brush("#D8E2EB"), 1);
    private static readonly Pen CurvePen = new(Teal, 2.3);
    private static readonly Pen ReferencePen = new(Gold, 1, new DashStyle(new double[] { 5, 5 }, 0));
    private static readonly Pen CrosshairPen = new(Brush("#AABCCB"), 1, new DashStyle(new double[] { 3, 3 }, 0));
    private Point? _pointer;

    static CurveChart() => AffectsRender<CurveChart>(PointsProperty, TargetMgProperty);

    public IReadOnlyList<CurvePoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }
    public int TargetMg
    {
        get => GetValue(TargetMgProperty);
        set => SetValue(TargetMgProperty, value);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.DrawRectangle(Brushes.White, null, bounds);
        if (bounds.Width < 100 || bounds.Height < 65) return;
        var points = Points;
        if (points is null || points.Count == 0)
        {
            var title = Format("等待采集曲线", Label, 13);
            var subtitle = Format("记录完成后在这里查看原始重量变化", Label, 10);
            var y = Math.Max(16, bounds.Height / 2 - 18);
            context.DrawText(title, new Point(Math.Max(8, (bounds.Width - title.Width) / 2), y));
            context.DrawText(subtitle, new Point(Math.Max(8, (bounds.Width - subtitle.Width) / 2), y + 24));
            return;
        }

        // Include negative readings and leave headroom above the largest sample/reference.
        var rawMin = Math.Min(0, points.Min(p => p.WeightMg));
        var rawMax = Math.Max(1, Math.Max(points.Max(p => p.WeightMg), TargetMg));
        var range = Math.Max(1.0, (double)rawMax - rawMin);
        var step = NiceStep(range / 4);
        var min = Math.Floor(rawMin / step) * step;
        var max = Math.Ceiling((rawMax + range * .08) / step) * step;
        if (max <= min) max = min + step;
        var widest = Math.Max(Format(WeightLabel(min), Label).Width, Format(WeightLabel(max), Label).Width);
        var left = Math.Clamp(widest + 14, 42, Math.Max(42, bounds.Width * .27));
        var plot = new Rect(left, 28, Math.Max(1, bounds.Width - left - 18), Math.Max(1, bounds.Height - 61));
        if (plot.Width < 30 || plot.Height < 15) return;
        var maxOffset = Math.Max(1, points.Max(p => p.OffsetMs));

        double X(double ms) => plot.Left + ms / maxOffset * plot.Width;
        double Y(double mg) => plot.Bottom - (mg - min) / (max - min) * plot.Height;

        context.DrawText(Format("重量 / g", Label, 10), new Point(plot.Left, 2));
        for (var weight = min; weight <= max + step * .001; weight += step)
        {
            var y = Y(weight);
            context.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            var label = Format(WeightLabel(weight), Label, 10);
            context.DrawText(label, new Point(plot.Left - label.Width - 9, y - label.Height / 2));
        }

        var timeStep = ChartAxis.PickTimeStepMs(maxOffset, plot.Width);
        for (double time = 0; time <= maxOffset; time += timeStep)
        {
            var x = X(time);
            if (time > 0) context.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var label = Format((time / 1000).ToString("0.##", CultureInfo.InvariantCulture), Label, 10);
            context.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, plot.Left - 3, plot.Right - label.Width), plot.Bottom + 8));
        }
        var unit = Format("时间 / s", Label, 10);
        context.DrawText(unit, new Point(plot.Right - unit.Width, bounds.Height - 14));
        context.DrawLine(AxisPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));

        using (context.PushClip(plot))
        {
            if (points.Count > 1)
            {
                var fill = new StreamGeometry();
                using (var path = fill.Open())
                {
                    path.BeginFigure(new Point(X(points[0].OffsetMs), Y(0)), true);
                    foreach (var p in points) path.LineTo(new Point(X(p.OffsetMs), Y(p.WeightMg)));
                    path.LineTo(new Point(X(points[^1].OffsetMs), Y(0)));
                    path.EndFigure(true);
                }
                var gradient = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.Parse("#2812A88E"), 0),
                        new(Color.Parse("#0212A88E"), 1)
                    }
                };
                context.DrawGeometry(gradient, null, fill);
                var line = new StreamGeometry();
                using (var path = line.Open())
                {
                    path.BeginFigure(new Point(X(points[0].OffsetMs), Y(points[0].WeightMg)), false);
                    for (var i = 1; i < points.Count; i++)
                        path.LineTo(new Point(X(points[i].OffsetMs), Y(points[i].WeightMg)));
                    path.EndFigure(false);
                }
                context.DrawGeometry(null, CurvePen, line);
            }
            else
                context.DrawEllipse(Teal, null, new Point(X(points[0].OffsetMs), Y(points[0].WeightMg)), 3, 3);

            if (TargetMg > 0)
            {
                var targetY = Y(TargetMg);
                context.DrawLine(ReferencePen, new Point(plot.Left, targetY), new Point(plot.Right, targetY));
                var label = Format($"参考 {TargetMg / 1000.0:0.000} g", Gold, 10);
                context.DrawText(label, new Point(plot.Right - label.Width - 5, Math.Max(plot.Top, targetY - label.Height - 4)));
            }
        }

        if (_pointer is { } pointer && plot.Contains(pointer))
        {
            var nearest = points[0];
            var distance = double.MaxValue;
            foreach (var p in points)
            {
                var delta = Math.Abs(X(p.OffsetMs) - pointer.X);
                if (delta < distance) { nearest = p; distance = delta; }
            }
            var position = new Point(X(nearest.OffsetMs), Y(nearest.WeightMg));
            context.DrawLine(CrosshairPen, new Point(position.X, plot.Top), new Point(position.X, plot.Bottom));
            context.DrawEllipse(Brushes.White, CurvePen, position, 4, 4);
            var text = Format($"{nearest.OffsetMs / 1000.0:0.000} s   ·   {nearest.WeightMg / 1000.0:0.000} g", Brushes.White, 11);
            var width = Math.Min(bounds.Width - 6, text.Width + 20);
            var tooltip = new Rect(Math.Clamp(position.X + 12, 3, Math.Max(3, bounds.Width - width - 3)), plot.Top + 5, width, 30);
            context.DrawRectangle(Ink, null, tooltip, 6, 6);
            context.DrawText(text, new Point(tooltip.Left + 10, tooltip.Top + 7));
        }
    }

    private static double NiceStep(double raw)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(.001, raw))));
        var normalized = raw / power;
        return (normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10) * power;
    }

    private static string WeightLabel(double mg) =>
        (mg / 1000).ToString(Math.Abs(mg) < 100 ? "0.###" : "0.##", CultureInfo.InvariantCulture);
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static FormattedText Format(string text, IBrush brush, double size = 10) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
}
