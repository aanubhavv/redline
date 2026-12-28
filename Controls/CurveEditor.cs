using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Redline.Hardware;

namespace Redline.Controls;

/// <summary>Drag points to set fan speed by temperature. Arrow keys move the selected point, Page Up and Page Down select one.</summary>
public sealed class CurveEditor : FrameworkElement
{
    const double Left = 46, Right = 14, Top = 10, Bottom = 26, Low = FanSettings.MinTemp, High = 100;
    CurvePoint[] _points = FanSettings.Balanced, _other = FanSettings.Balanced;
    double? _temp;
    int _selected;
    bool _dragging;

    /// <summary>Raised when a change is finished, not on every pixel of a drag.</summary>
    public event Action<CurvePoint[]>? Changed;

    public CurveEditor() { Focusable = true; FocusVisualStyle = null; ClipToBounds = true; }

    public void Set(CurvePoint[] points, CurvePoint[] other)
    {
        if (_dragging) return;
        (_points, _other) = (points.ToArray(), other);
        InvalidateVisual();
    }

    public void SetTemperature(double? temp) { if (temp != _temp) { _temp = temp; InvalidateVisual(); } }

    double W => ActualWidth - Left - Right;
    double H => ActualHeight - Top - Bottom;
    double X(double t) => Left + W * (Math.Clamp(t, Low, High) - Low) / (High - Low);
    double Y(double s) => Top + H * (1 - s / 100);

    void MoveSelected(double temp, double speed)
    {
        double from = _selected > 0 ? _points[_selected - 1].Temp + 1 : Low;
        double to = _selected < _points.Length - 1 ? _points[_selected + 1].Temp - 1 : FanSettings.MaxTemp;
        speed = Math.Round(Math.Clamp(speed, FanSettings.MinSpeed, 100));
        _points[_selected] = new(Math.Round(Math.Clamp(temp, from, Math.Max(from, to))), speed);
        // Neighbours follow, so the fans never slow down as it gets hotter.
        for (int i = 0; i < _points.Length; i++)
            if (i < _selected && _points[i].Speed > speed || i > _selected && _points[i].Speed < speed)
                _points[i] = _points[i] with { Speed = speed };
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var m = e.GetPosition(this);
        var near = _points.Select((p, i) => (i, d: (new Point(X(p.Temp), Y(p.Speed)) - m).Length)).MinBy(p => p.d);
        if (near.d > 24) return;
        _selected = near.i;
        _dragging = CaptureMouse();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging) return;
        var m = e.GetPosition(this);
        MoveSelected(Low + (m.X - Left) / W * (High - Low), (1 - (m.Y - Top) / H) * 100);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Changed?.Invoke(_points.ToArray());
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var p = _points[_selected];
        switch (e.Key)
        {
            case Key.PageUp: _selected = Math.Min(_selected + 1, _points.Length - 1); InvalidateVisual(); break;
            case Key.PageDown: _selected = Math.Max(_selected - 1, 0); InvalidateVisual(); break;
            case Key.Up: MoveSelected(p.Temp, p.Speed + 1); Changed?.Invoke(_points.ToArray()); break;
            case Key.Down: MoveSelected(p.Temp, p.Speed - 1); Changed?.Invoke(_points.ToArray()); break;
            case Key.Left: MoveSelected(p.Temp - 1, p.Speed); Changed?.Invoke(_points.ToArray()); break;
            case Key.Right: MoveSelected(p.Temp + 1, p.Speed); Changed?.Invoke(_points.ToArray()); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        if (W <= 0 || H <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
        dc.DrawRectangle(Theme.Panel, null, new(Left, Top, W, H));
        double protect = X(FanController.ProtectAt);
        dc.DrawRectangle(Theme.Raised, null, new(protect, Top, Left + W - protect, H));

        var grid = new Pen(Theme.Line, 1);
        for (int s = 0; s <= 100; s += 25)
        {
            double y = Math.Round(Y(s)) + 0.5;
            dc.DrawLine(grid, new(Left, y), new(Left + W, y));
            var t = Theme.Text(this, $"{s}%", 12, Theme.Muted);
            dc.DrawText(t, new(Left - 8 - t.Width, y - t.Height / 2));
        }
        for (int d = 30; d <= 100; d += 10)
        {
            var t = Theme.Text(this, $"{d}°", 12, Theme.Muted);
            dc.DrawText(t, new(X(d) - t.Width / 2, ActualHeight - 18));
        }
        var note = Theme.Text(this, "100%", 12, Theme.Muted);
        dc.DrawText(note, new((protect + Left + W) / 2 - note.Width / 2, Top + 8));

        Draw(dc, _other, new Pen(Theme.Muted, 1.5) { DashStyle = new([2, 3], 0) }, 0.55);
        Draw(dc, _points, new Pen(Theme.Accent, 3) { LineJoin = PenLineJoin.Round }, 1);
        for (int i = 0; i < _points.Length; i++)
        {
            var c = new Point(X(_points[i].Temp), Y(_points[i].Speed));
            bool active = i == _selected && IsKeyboardFocused;
            dc.DrawEllipse(Theme.Ink, new Pen(Theme.Panel, 2), c, active ? 9 : 7, active ? 9 : 7);
            if (!active) continue;
            var t = Theme.Text(this, $"{_points[i].Temp:0}° → {_points[i].Speed:0}%", 13, Theme.Ink);
            double x = Math.Clamp(c.X - t.Width / 2 - 8, Left, Left + W - t.Width - 16), y = c.Y < Top + 48 ? c.Y + 16 : c.Y - 40;
            dc.DrawRoundedRectangle(Theme.Raised, new Pen(Theme.Line, 1), new(x, y, t.Width + 16, 25), 4, 4);
            dc.DrawText(t, new(x + 8, y + 12.5 - t.Height / 2));
        }
        if (_temp is { } now and >= Low)
        {
            dc.DrawLine(new Pen(Theme.Good, 1), new(X(now), Top), new(X(now), Top + H));
            var t = Theme.Number(this, $"Now {now:0}°C", 13, Theme.Good);
            dc.DrawText(t, new(Math.Min(X(now) + 6, Left + W - t.Width), Top + H - 20));
        }
    }

    void Draw(DrawingContext dc, CurvePoint[] points, Pen pen, double opacity)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new(Left, Y(points[0].Speed)), false, false);
            foreach (var p in points) ctx.LineTo(new(X(p.Temp), Y(p.Speed)), true, true);
            ctx.LineTo(new(X(FanController.ProtectAt), Y(points[^1].Speed)), true, true);
        }
        dc.PushOpacity(opacity);
        dc.DrawGeometry(null, pen, g);
        dc.Pop();
    }
}
