using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using showData.Models;

namespace showData.Controls;

/// <summary>轻量曲线控件：坐标轴、目标线、重量曲线。</summary>
public sealed class CurveChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<CurvePoint>?> PointsProperty =
        AvaloniaProperty.Register<CurveChart, IReadOnlyList<CurvePoint>?>(nameof(Points));

    public static readonly StyledProperty<int> TargetMgProperty =
        AvaloniaProperty.Register<CurveChart, int>(nameof(TargetMg));

    static CurveChart()
    {
        AffectsRender<CurveChart>(PointsProperty, TargetMgProperty);
    }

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

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size);
        context.DrawRectangle(Brushes.White, null, rect);

        var left = 64.0;
        var right = rect.Width - 16;
        var top = 16.0;
        var bottom = rect.Height - 34;
        if (right <= left || bottom <= top) return;

        var axisPen = new Pen(new SolidColorBrush(Color.Parse("#CBD5E1")), 1);
        context.DrawLine(axisPen, new Point(left, top), new Point(left, bottom));
        context.DrawLine(axisPen, new Point(left, bottom), new Point(right, bottom));

        var points = Points;
        if (points is null || points.Count < 2)
        {
            DrawText(context, "暂无曲线", new Point(left + 12, top + 12), 14, "#94A3B8");
            return;
        }

        var maxOffset = Math.Max(1, points[^1].OffsetMs);
        var maxWeight = Math.Max(points.Max(p => p.WeightMg), TargetMg);
        var minWeight = Math.Min(points.Min(p => p.WeightMg), TargetMg > 0 ? TargetMg : 0);
        maxWeight = Math.Max(maxWeight, 1);
        var span = Math.Max(1, maxWeight - Math.Min(0, minWeight));
        minWeight = Math.Min(0, minWeight);

        double X(int offset) => left + offset / (double)maxOffset * (right - left);
        double Y(int weight) => bottom - (weight - minWeight) / (double)span * (bottom - top);

        // 目标线
        if (TargetMg > 0)
        {
            var targetPen = new Pen(new SolidColorBrush(Color.Parse("#2E7D32")), 1.4,
                new DashStyle(new double[] { 4, 4 }, 0));
            context.DrawLine(targetPen, new Point(left, Y(TargetMg)), new Point(right, Y(TargetMg)));
            DrawText(context, $"目标 {TargetMg / 1000.0:0.000} g", new Point(left + 4, Y(TargetMg) - 18), 11, "#2E7D32");
        }

        // 曲线
        var linePen = new Pen(new SolidColorBrush(Color.Parse("#1D4ED8")), 2);
        var previous = new Point(X(points[0].OffsetMs), Y(points[0].WeightMg));
        for (var i = 1; i < points.Count; i++)
        {
            var current = new Point(X(points[i].OffsetMs), Y(points[i].WeightMg));
            context.DrawLine(linePen, previous, current);
            previous = current;
        }

        // 轴刻度
        DrawText(context, "0", new Point(left - 12, bottom - 6), 10, "#94A3B8");
        DrawText(context, $"{maxWeight / 1000.0:0.0}", new Point(6, top - 4), 10, "#94A3B8");
        DrawText(context, $"{maxOffset / 1000.0:0.0} s", new Point(right - 30, bottom + 10), 10, "#94A3B8");
    }

    private static void DrawText(DrawingContext context, string text, Point origin, double size, string color)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, size, new SolidColorBrush(Color.Parse(color)));
        context.DrawText(formatted, origin);
    }
}
