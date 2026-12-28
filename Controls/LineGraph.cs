using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Redline.Controls;

/// <summary>CPU and GPU over the last two minutes, one shared scale. Gaps mean no reading.</summary>
public sealed class LineGraph : FrameworkElement
{
    const int Length = 120;
    const double Left = 40, Bottom = 20, Top = 8, Right = 8;
    readonly List<(double? Cpu, double? Gpu)> _points = [];
    double? _hoverX;

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public string Unit { get; set; } = "%";
    public Brush CpuBrush { get; set; } = Brushes.White;
    public Brush GpuBrush { get; set; } = Brushes.Gray;

    public void Push(double? cpu, double? gpu)
    {
        _points.Add((cpu, gpu));
        if (_points.Count > Length) _points.RemoveAt(0);
        InvalidateVisual();
    }

    public void Clear() { _points.Clear(); InvalidateVisual(); }

    protected override void OnMouseMove(MouseEventArgs e) { _hoverX = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hoverX = null; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth - Left - Right, h = ActualHeight - Top - Bottom;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));   // makes the whole area hoverable

        double X(int i) => Left + w * (Length - _points.Count + i) / (Length - 1);
        double Y(double v) => Top + h * (1 - (Math.Clamp(v, Min, Max) - Min) / (Max - Min));

        var grid = new Pen(Theme.Line, 1);
        for (int i = 0; i <= 2; i++)
        {
            double v = Min + (Max - Min) * i / 2, y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(grid, new(Left, y), new(Left + w, y));
            var t = Theme.Text(this, $"{v:0}{Unit}", 12, Theme.Muted);
            dc.DrawText(t, new(Left - 8 - t.Width, y - t.Height / 2));
        }
        dc.DrawText(Theme.Text(this, "2 min ago", 12, Theme.Muted), new(Left, ActualHeight - 16));
        var now = Theme.Text(this, "Now", 12, Theme.Muted);
        dc.DrawText(now, new(Left + w - now.Width, ActualHeight - 16));

        Draw(dc, p => p.Cpu, CpuBrush, X, Y);
        Draw(dc, p => p.Gpu, GpuBrush, X, Y);

        if (_hoverX is { } hx && _points.Count > 0)
        {
            int i = Math.Clamp((int)Math.Round((hx - Left) / w * (Length - 1)) - (Length - _points.Count), 0, _points.Count - 1);
            var p = _points[i];
            dc.DrawLine(new Pen(Theme.Muted, 1), new(X(i), Top), new(X(i), Top + h));
            string F(double? v) => v is { } n ? $"{n:0}{Unit}" : "--";
            var tip = Theme.Text(this, $"CPU {F(p.Cpu)}   GPU {F(p.Gpu)}   {_points.Count - 1 - i}s ago", 12, Theme.Ink);
            double x = Math.Clamp(X(i) - tip.Width / 2 - 10, Left, Left + w - tip.Width - 20);
            dc.DrawRoundedRectangle(Theme.Raised, null, new(x, Top, tip.Width + 20, 26), 4, 4);
            dc.DrawText(tip, new(x + 10, Top + 13 - tip.Height / 2));
        }
    }

    void Draw(DrawingContext dc, Func<(double? Cpu, double? Gpu), double?> pick, Brush brush, Func<int, double> x, Func<double, double> y)
    {
        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            bool open = false;
            for (int i = 0; i < _points.Count; i++)
            {
                if (pick(_points[i]) is not { } v) { open = false; continue; }
                if (open) ctx.LineTo(new(x(i), y(v)), true, true);
                else ctx.BeginFigure(new(x(i), y(v)), false, false);
                open = true;
            }
        }
        dc.DrawGeometry(null, new Pen(brush, 2) { LineJoin = PenLineJoin.Round }, line);
        if (_points.Count > 0 && pick(_points[^1]) is { } last)
            dc.DrawEllipse(brush, new Pen(Theme.Panel, 2), new(x(_points.Count - 1), y(last)), 5, 5);
    }
}
