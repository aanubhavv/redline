using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Redline.Controls;

/// <summary>A thin percentage ring that sweeps clockwise from violet to magenta.</summary>
public sealed class Ring : FrameworkElement
{
    static readonly Color Start = Theme.Hex("#7A3FDE"), End = Theme.Hex("#F03CC8");
    static readonly Pen Empty = Frozen(new Pen(new SolidColorBrush(Theme.Hex("#4A3A50")), 1.5));
    static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Ring),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    double? _value = -1;

    public string Caption { get; set; } = "";

    static Pen Frozen(Pen pen) { pen.Freeze(); return pen; }

    public void Set(double? percent)
    {
        if (percent == _value) return;
        _value = percent;
        double target = Math.Clamp(percent ?? 0, 0, 100);
        if (SystemParameters.ClientAreaAnimation)
            BeginAnimation(ShownProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(300)) { EasingFunction = new QuadraticEase() });
        else SetValue(ShownProperty, target);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 4;
        if (r < 15) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, Empty, c, r, r);
        double shown = (double)GetValue(ShownProperty);
        const double piece = 6;   // degrees; short pieces stand in for a gradient that follows the ring
        for (double a = 0; a < shown * 3.6; a += piece)
        {
            double to = Math.Min(a + piece + 0.6, shown * 3.6);
            float t = (float)(a / 360);
            var colour = Color.Add(Color.Multiply(Start, 1 - t), Color.Multiply(End, t));
            colour.A = 255;
            dc.DrawLine(new Pen(new SolidColorBrush(colour), 4), On(c, r, a), On(c, r, to));
        }
        var number = Theme.Number(this, _value is >= 0 ? $"{_value:0}%" : "--", r * 0.5, _value is >= 0 ? Theme.Ink : Theme.Muted);
        dc.DrawText(number, new(c.X - number.Width / 2, c.Y - number.Height / 2 - r * 0.1));
        var label = Theme.Text(this, Caption, 11, Theme.Muted);
        dc.DrawText(label, new(c.X - label.Width / 2, c.Y + r * 0.24));
    }

    static Point On(Point c, double r, double degrees)
    {
        double a = (degrees - 90) * Math.PI / 180;
        return new(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
    }
}
