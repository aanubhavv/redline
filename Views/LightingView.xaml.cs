using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Redline.Hardware;

namespace Redline.Views;

public partial class LightingView : UserControl
{
    // In the firmware's own numbering, so the index is the effect sent. 6 (Meteor) and 7 (Twinkling) do nothing on the AN515-45.
    static readonly string[] Names = ["Still color", "Breathing", "Neon", "Wave", "Shifting", "Zoom"];
    public static string NameOf(int effect) => Names[Math.Clamp(effect, 0, Names.Length - 1)];

    static readonly (string Name, string Hex)[] Colours =
        [("Red", "#FF0000"), ("Orange", "#FF5000"), ("Yellow", "#FFC800"), ("Green", "#00FF00"), ("Cyan", "#00FFFF"), ("Blue", "#0000FF"), ("Purple", "#8000FF"), ("White", "#FFFFFF")];

    readonly List<RadioButton> _effects = [];
    readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(200) };
    KeyboardSettings _now = new();
    bool _loading = true, _loaded;

    public event Action<KeyboardSettings>? KeyboardChanged;

    public LightingView()
    {
        InitializeComponent();
        for (int i = 0; i < Names.Length; i++)
        {
            int effect = i;
            var button = new RadioButton { Content = Names[i], Style = (Style)FindResource("Tile"), Width = 104, Height = 44, Margin = new Thickness(0, 0, 8, 0), GroupName = "Effect" };
            button.Checked += (_, _) => Change(_now with { Effect = effect });
            _effects.Add(button);
            Effects.Children.Add(button);
        }
        foreach (var (name, hex) in Colours)
        {
            var colour = (Color)ColorConverter.ConvertFromString(hex);
            var swatch = new Button { Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(colour), ToolTip = name };
            System.Windows.Automation.AutomationProperties.SetName(swatch, name);
            swatch.Click += (_, _) => Change(_now with { R = colour.R, G = colour.G, B = colour.B });
            Swatches.Children.Add(swatch);
        }
        Hex.TextChanged += (_, _) =>
        {
            string t = Hex.Text.TrimStart('#');
            if (!_loading && t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, null, out int v))
                Change(_now with { R = (byte)(v >> 16), G = (byte)(v >> 8), B = (byte)v }, keepText: true);
        };
        Bright.ValueChanged += (_, _) => Change(_now with { Brightness = (int)Math.Round(Bright.Value) });
        Speed.ValueChanged += (_, _) => Change(_now with { Speed = (int)Math.Round(Speed.Value) });
        ToLeft.Checked += (_, _) => Change(_now with { Left = true });
        ToRight.Checked += (_, _) => Change(_now with { Left = false });
        _pause.Tick += (_, _) => { _pause.Stop(); KeyboardChanged?.Invoke(_now); };
        Display(false);
    }

    void Change(KeyboardSettings next, bool keepText = false)
    {
        if (_loading || next == _now) return;
        _now = next;
        Display(keepText);
        _pause.Stop();
        _pause.Start();
    }

    void Display(bool keepText)
    {
        _loading = true;
        _effects[_now.Effect].IsChecked = true;
        (Bright.Value, Speed.Value) = (_now.Brightness, _now.Speed);
        BrightText.Text = _now.Brightness == 0 ? "Off" : $"{_now.Brightness}%";
        SpeedText.Text = $"{_now.Speed}";
        (ToLeft.IsChecked, ToRight.IsChecked) = (_now.Left, !_now.Left);
        if (!keepText) Hex.Text = $"#{_now.R:X2}{_now.G:X2}{_now.B:X2}";
        // Neon and Wave make their own colours; only moving effects have a speed.
        ColourPanel.Visibility = _now.Effect is 2 or 3 ? Visibility.Collapsed : Visibility.Visible;
        SpeedPanel.Visibility = _now.Effect == 0 ? Visibility.Collapsed : Visibility.Visible;
        DirectionPanel.Visibility = _now.Effect is 3 or 4 ? Visibility.Visible : Visibility.Collapsed;
        Preview.Set(_now);
        _loading = false;
    }

    public bool Ready => _loaded;
    public KeyboardSettings Current => _now;

    public void Apply(KeyboardSettings k)
    {
        _pause.Stop();
        _now = k.Clean();
        Display(false);
        KeyboardChanged?.Invoke(_now);
    }

    /// <summary>Moves through off and four brightness stages, like NitroSense. Returns the new brightness, or null if the keyboard isn't connected.</summary>
    public int? StepBrightness(int direction)
    {
        if (!_loaded) return null;
        int[] stages = [0, 25, 50, 75, 100];
        int next = direction > 0 ? stages.FirstOrDefault(s => s > _now.Brightness, 100) : stages.LastOrDefault(s => s < _now.Brightness, 0);
        if (next != _now.Brightness) Apply(_now with { Brightness = next });
        return next;
    }

    public void Show(AcerReading? r, bool connected, bool active)
    {
        Controls1.IsEnabled = connected;
        Controls1.Opacity = connected ? 1 : 0.4;
        Preview.SetActive(active);
        if (!connected) _loaded = false;
        if (!_loaded && r?.Keyboard is { } k) { _loaded = true; _now = k; Display(false); }   // start from what the keyboard is doing now
    }
}
