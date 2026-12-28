using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Redline.Controls;

namespace Redline;

/// <summary>The small bar that appears for Fn+F9/F10. It never takes focus from a game.</summary>
sealed class OnScreenDisplay : Window
{
    readonly Rectangle[] _steps = new Rectangle[4];
    readonly TextBlock _text = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 18, 0) };
    readonly StackPanel _bars = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(1400) };

    public OnScreenDisplay()
    {
        (WindowStyle, AllowsTransparency, Background, Topmost, ShowActivated, ShowInTaskbar, Focusable) = (WindowStyle.None, true, Brushes.Transparent, true, false, false, false);
        (SizeToContent, FontFamily, IsHitTestVisible) = (SizeToContent.WidthAndHeight, new FontFamily("Montserrat, Segoe UI"), false);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_text);
        for (int i = 0; i < 4; i++) _bars.Children.Add(_steps[i] = new Rectangle { Width = 40, Height = 8, Margin = new(0, 0, 4, 0) });
        row.Children.Add(_bars);
        Content = new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x30, 0x30, 0x30)), CornerRadius = new(5), Padding = new(20, 16, 16, 16), Child = row };
        SourceInitialized += (_, _) =>
        {
            const int extendedStyle = -20, noActivate = 0x08000000, toolWindow = 0x80, clickThrough = 0x20;
            nint handle = new WindowInteropHelper(this).Handle;
            SetWindowLongPtrW(handle, extendedStyle, GetWindowLongPtrW(handle, extendedStyle) | noActivate | toolWindow | clickThrough);
        };
        SizeChanged += (_, _) => Place();
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
    }

    void Place() => (Left, Top) = (SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - ActualWidth) / 2, SystemParameters.WorkArea.Bottom - ActualHeight - 60);

    public void ShowBrightness(int percent)
    {
        string[] colours = ["#F15798", "#EE2C40", "#F5781C", "#FFB010"];
        for (int i = 0; i < 4; i++) _steps[i].Fill = percent > i * 25 ? new SolidColorBrush(Theme.Hex(colours[i])) : new SolidColorBrush(Theme.Hex("#5C5C5C"));
        Popup(percent == 0 ? "Keyboard off" : $"Keyboard {percent}%", true);
    }

    public void ShowMessage(string text) => Popup(text, false);

    void Popup(string text, bool bars)
    {
        _text.Text = text;
        _bars.Visibility = bars ? Visibility.Visible : Visibility.Collapsed;
        Show();
        Place();
        _hide.Stop();
        _hide.Start();
    }

    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll")] static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}
