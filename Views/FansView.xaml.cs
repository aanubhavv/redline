using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Redline.Hardware;

namespace Redline.Views;

public partial class FansView : UserControl
{
    static readonly (FanChoice Choice, string Name, string Icon)[] Modes =
    [
        (FanChoice.Auto, "Auto", "\uE9F5"),
        (FanChoice.Balanced, "Balanced", "\uE9E9"),
        (FanChoice.Cool, "Cool", "\uE9CA"),
        (FanChoice.Custom, "Custom", "\uE70F"),
        (FanChoice.Fixed, "Fixed", "\uE718"),
        (FanChoice.Max, "Max", "\uE945"),
    ];

    public static string NameOf(FanChoice choice) => Modes.First(m => m.Choice == choice).Name;

    static readonly (PowerMode Mode, string Icon, string Note)[] Powers =
    [
        (PowerMode.Default, "\uE7F8", "Your laptop's original power plan"),
        (PowerMode.Eco, "\uE8BE", "Coolest. The CPU does not boost"),
        (PowerMode.Balanced, "\uE9E9", "Boosts up to 3.7 GHz and slows down when idle"),
        (PowerMode.Performance, "\uE945", "No speed limit, more heat"),
    ];

    readonly Dictionary<PowerMode, RadioButton> _powerButtons = [];
    readonly Dictionary<FanChoice, RadioButton> _buttons = [];
    readonly DispatcherTimer _sliderPause = new() { Interval = TimeSpan.FromMilliseconds(250) };
    UserSettings _settings = new();
    bool _loading = true;

    public event Action? SettingsChanged;

    public FansView()
    {
        InitializeComponent();
        foreach (var (choice, name, icon) in Modes)
        {
            var button = new RadioButton { Content = name, Tag = icon, Style = (Style)FindResource("Tile"), GroupName = "FanMode" };
            button.Checked += (_, _) => { if (!_loading) { _settings.Fan = choice; ShowChoice(); SettingsChanged?.Invoke(); } };
            _buttons[choice] = button;
            Choices.Children.Add(button);
        }
        foreach (var (mode, icon, _) in Powers)
        {
            var button = new RadioButton { Content = PowerModes.NameOf(mode), Tag = icon, Style = (Style)FindResource("Tile"), GroupName = "PowerMode" };
            button.Checked += (_, _) => { if (!_showingPower) SetPower(mode); };
            _powerButtons[mode] = button;
            PowerChoices.Children.Add(button);
        }
        IsVisibleChanged += (_, _) => ShowPower();
        ResetCurve.Click += (_, _) =>
        {
            (_settings.CpuCurve, _settings.GpuCurve) = (FanSettings.Balanced, FanSettings.Balanced);
            ShowChoice();
            SettingsChanged?.Invoke();
        };
        PickCpu.Checked += (_, _) => ShowChoice();
        PickGpu.Checked += (_, _) => ShowChoice();
        Editor.Changed += OnCurveChanged;
        CpuFixed.ValueChanged += OnSlider;
        GpuFixed.ValueChanged += OnSlider;
        _sliderPause.Tick += (_, _) => { _sliderPause.Stop(); SettingsChanged?.Invoke(); };
        Safety.Text = "At 90° both fans go to 100% until it cools to 84°. Exiting Redline returns the fans to Auto.";
    }

    public void Load(UserSettings settings)
    {
        _loading = true;
        _settings = settings;
        _buttons[settings.Fan].IsChecked = true;
        (CpuFixed.Value, GpuFixed.Value) = (settings.CpuFixed, settings.GpuFixed);
        _loading = false;
        ShowChoice();
    }

    bool _showingPower;

    /// <returns>What went wrong, or null.</returns>
    public string? SetPower(PowerMode mode)
    {
        string? error = null;
        try
        {
            // Remember the user's own plan before leaving it, and keep it on disk in case Redline is closed.
            if (PowerModes.ReadOriginal() is { } original) { _settings.OriginalPower = original; _settings.Save(); }
            PowerModes.Apply(mode, _settings.OriginalPower);
        }
        catch (InvalidOperationException e) { error = e.Message; }
        ShowPower();
        if (error is not null) PowerNote.Text = error;
        return error;
    }

    /// <summary>Shows what Windows is really using, which may have been changed elsewhere.</summary>
    void ShowPower()
    {
        var now = PowerModes.Current();
        _showingPower = true;
        _powerButtons[now].IsChecked = true;
        _showingPower = false;
        PowerNote.Text = Powers.First(p => p.Mode == now).Note + (now == PowerMode.Default ? "" : ". Stays on after you close Redline");
    }

    void ShowChoice()
    {
        if (!IsInitialized) return;
        CurvePanel.Visibility = _settings.Fan is FanChoice.Balanced or FanChoice.Cool or FanChoice.Custom ? Visibility.Visible : Visibility.Collapsed;
        FixedPanel.Visibility = _settings.Fan == FanChoice.Fixed ? Visibility.Visible : Visibility.Collapsed;
        PlainPanel.Visibility = _settings.Fan is FanChoice.Auto or FanChoice.Max ? Visibility.Visible : Visibility.Collapsed;
        (PlainTitle.Text, PlainText.Text) = _settings.Fan == FanChoice.Max
            ? ("Maximum fan speed", "Both fans run flat out. Best cooling, most noise.")
            : ("Automatic", "Your laptop chooses the fan speed. This is the quietest mode; the others run cooler.");
        ResetCurve.Visibility = _settings.Fan == FanChoice.Custom ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = _settings.Fan == FanChoice.Custom ? "Drag the points" : "Drag a point to make your own";
        (CpuFixedText.Text, GpuFixedText.Text) = ($"{CpuFixed.Value:0}%", $"{GpuFixed.Value:0}%");
        var s = _settings.ToFanSettings();
        if (PickCpu.IsChecked == true) Editor.Set(s.CpuCurve, s.GpuCurve);
        else Editor.Set(s.GpuCurve, s.CpuCurve);
    }

    void OnCurveChanged(CurvePoint[] points)
    {
        // Editing a preset starts a custom curve from it, leaving the preset as it was.
        var now = _settings.ToFanSettings();
        (_settings.CpuCurve, _settings.GpuCurve) = PickCpu.IsChecked == true ? (points, now.GpuCurve) : (now.CpuCurve, points);
        _settings.Fan = FanChoice.Custom;
        Load(_settings);
        SettingsChanged?.Invoke();
    }

    void OnSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || !IsInitialized) return;
        (_settings.CpuFixed, _settings.GpuFixed) = (Math.Round(CpuFixed.Value), Math.Round(GpuFixed.Value));
        ShowChoice();
        _sliderPause.Stop();
        _sliderPause.Start();
    }

    public void Show(AcerReading? r, bool connected, string? game)
    {
        foreach (var panel in new UIElement[] { Choices, CurvePanel, FixedPanel, PlainPanel })
        {
            panel.IsEnabled = connected;
            panel.Opacity = connected ? 1 : 0.4;
        }
        if (IsVisible && _powerButtons[PowerModes.Current()].IsChecked != true) ShowPower();   // changed outside this page
        VitalsView.ShowTemperature(CpuTemp, r?.CpuTemp);
        VitalsView.ShowTemperature(GpuTemp, r?.GpuTemp is > 0 ? r.GpuTemp : null);
        if (r is { GpuTemp: 0 }) GpuTemp.Text = "Resting";   // the graphics chip is asleep
        (CpuNow.Text, GpuNow.Text) = (VitalsView.F(r?.CpuRpm, "0", " RPM"), VitalsView.F(r?.GpuRpm, "0", " RPM"));
        bool speeds = r?.Fans is { Mode: FanMode.Fixed };
        CpuNote.Text = speeds ? $"CPU Fan, set to {r!.Fans!.Cpu}%" : "CPU Fan";
        GpuNote.Text = speeds ? $"GPU Fan, set to {r!.Fans!.Gpu}%" : "GPU Fan";
        Editor.SetTemperature(PickCpu.IsChecked == true ? r?.CpuTemp : r?.GpuTemp is > 0 ? r.GpuTemp : r?.CpuTemp);
        string? warning = r?.Fans is { Protecting: true } ? "Too hot: both fans are at 100% until it cools down."
            : r?.Fans is { SensorLost: true } ? "No temperature reading, so the laptop is controlling the fans."
            : IsVisible && NitroSenseOpen() ? "NitroSense is open and may change the fans too. Close it to avoid conflicts." : game;
        Status.Text = warning ?? "";
        Status.Foreground = (System.Windows.Media.Brush)FindResource("Amber");
    }

    public void Pick(FanChoice choice) => _buttons[choice].IsChecked = true;

    static bool NitroSenseOpen()
    {
        var found = Process.GetProcessesByName("NitroSense");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
}
