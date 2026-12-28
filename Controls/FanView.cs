using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Redline.Controls;

/// <summary>A fan that turns faster as the real one does.</summary>
public sealed class FanView : FrameworkElement
{
    readonly DrawingVisual _blades = new();
    readonly RotateTransform _spin = new();
    double _turnsPerSecond = -1;

    public Brush Accent { get; set; } = Theme.Accent;

    public FanView()
    {
        _blades.Transform = _spin;
        _blades.CacheMode = new BitmapCache(1.5);
        AddVisualChild(_blades);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _blades;

    /// <param name="animate">False while the window is in the background, to save power.</param>
    public void Set(double? rpm, bool animate)
    {
        // About 1/40 of real speed; faster would only flicker.
        double turns = rpm is > 0 && animate && SystemParameters.ClientAreaAnimation ? Math.Round(rpm.Value / 2400, 1) : 0;
        if (turns == _turnsPerSecond) return;
        _turnsPerSecond = turns;
        double angle = _spin.Angle % 360;
        _spin.BeginAnimation(RotateTransform.AngleProperty, null);
        _spin.Angle = angle;
        if (turns <= 0) return;
        var turn = new DoubleAnimation(angle, angle + 360, TimeSpan.FromSeconds(1 / turns)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(turn, 30);
        _spin.BeginAnimation(RotateTransform.AngleProperty, turn);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 4;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        (_spin.CenterX, _spin.CenterY) = (c.X, c.Y);

        using var dc = _blades.RenderOpen();
        for (int i = 0; i < 9; i++)
        {
            var blade = new StreamGeometry();
            using (var ctx = blade.Open())
            {
                double a = i * 40 * Math.PI / 180;
                Point P(double radius, double offset) => new(c.X + radius * r * Math.Cos(a + offset), c.Y + radius * r * Math.Sin(a + offset));
                ctx.BeginFigure(P(0.26, 0), true, true);
                ctx.QuadraticBezierTo(P(0.6, 0.02), P(0.86, 0.5), true, false);
                ctx.LineTo(P(0.84, 0.82), true, false);
                ctx.QuadraticBezierTo(P(0.55, 0.42), P(0.26, 0.45), true, false);
            }
            dc.DrawGeometry(Accent, null, blade);
        }
        dc.DrawEllipse(Theme.Panel, new Pen(Accent, 3), c, r * 0.24, r * 0.24);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 4;
        if (r > 0) dc.DrawEllipse(null, new Pen(Theme.Line, 3), new(ActualWidth / 2, ActualHeight / 2), r, r);
    }
}
