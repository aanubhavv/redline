using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Redline.Hardware;

namespace Redline.Controls;

/// <summary>An approximate picture of the chosen effect. The real keyboard runs its own animation.</summary>
public sealed class KeyboardPreview : FrameworkElement
{
    // Key widths per row, in key units; every row adds up to 18.
    static readonly double[][] Rows =
    [
        [1, .5, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, .5, 1, 1, 1, 1],
        [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
        [1.5, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5, 1, 1, 1],
        [1.8, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.2, 1, 1, 1],
        [2.3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.7, 1, 1, 1, 1],
        [1.2, 1, 1, 1.2, 5.6, 1.2, 1, 1.8, 1, 1, 1, 1],
    ];
    readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(66) };
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    KeyboardSettings _k = new();
    bool _active = true;

    public KeyboardPreview()
    {
        _timer.Tick += (_, _) => InvalidateVisual();
        IsVisibleChanged += (_, _) => Update();
    }

    public void Set(KeyboardSettings k) { _k = k; Update(); InvalidateVisual(); }
    public void SetActive(bool active) { if (active != _active) { _active = active; Update(); } }
    void Update() => _timer.IsEnabled = IsVisible && _active && _k.Effect != 0 && _k.Brightness > 0 && SystemParameters.ClientAreaAnimation;

    Color Light(double x, double t)
    {
        double speed = 0.08 + _k.Speed * 0.06, dir = _k.Left ? 1 : -1;
        var own = Color.FromRgb(_k.R, _k.G, _k.B);
        double level;
        switch (_k.Effect)
        {
            case 2: return Hue(t * speed);
            case 3: return Hue(x + dir * t * speed);
            case 1: level = 0.5 + 0.5 * Math.Sin(t * speed * 6); break;
            case 4: level = Wrap(x + dir * t * speed) < 0.35 ? 1 : 0.08; break;
            case 5: level = Math.Abs(Math.Abs(x - 0.5) * 2 - Wrap(t * speed)) < 0.2 ? 1 : 0.08; break;
            default: level = 1; break;
        }
        return Color.FromRgb((byte)(own.R * level), (byte)(own.G * level), (byte)(own.B * level));
    }

    static double Wrap(double v) => v - Math.Floor(v);

    static Color Hue(double h)
    {
        byte C(double shift) => (byte)(255 * Math.Clamp(Math.Abs(Wrap(h + shift) * 6 - 3) - 1, 0, 1));
        return Color.FromRgb(C(0), C(2 / 3d), C(1 / 3d));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double unit = Math.Min((ActualWidth - 28) / 18, (ActualHeight - 28) / 6);
        if (unit < 6) return;
        double w = unit * 18, left = (ActualWidth - w) / 2, top = (ActualHeight - unit * 6) / 2, t = _clock.Elapsed.TotalSeconds;
        dc.DrawRoundedRectangle(new SolidColorBrush(Theme.Hex("#0B0B0B")), new Pen(Theme.Line, 1), new(left - 12, top - 12, w + 24, unit * 6 + 24), 8, 8);
        for (int row = 0; row < 6; row++)
        {
            double x = 0;
            foreach (double size in Rows[row])
            {
                if (size == .5) { x += size; continue; }
                var light = Light((x + size / 2) / 18, t);
                light.A = (byte)(255 * _k.Brightness / 100);
                var box = new Rect(left + x * unit + 2, top + row * unit + 2, size * unit - 4, unit - 4);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(light.A * 0.28), light.R, light.G, light.B)), new Pen(new SolidColorBrush(light), 1.6), box, 3, 3);
                x += size;
            }
        }
    }
}
