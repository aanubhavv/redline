using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Redline.Hardware;

namespace Redline.Views;

public partial class GamesView : UserControl
{
    readonly List<(RadioButton Button, PowerMode? Value)> _power = [];
    readonly List<(RadioButton Button, FanChoice? Value)> _fan = [];
    UserSettings _settings = new();
    Func<KeyboardSettings?> _lighting = () => null;
    GameProfile? _shown, _running;
    bool _loading;

    public event Action? Changed;

    public GamesView()
    {
        InitializeComponent();
        foreach (PowerMode? mode in new PowerMode?[] { null, PowerMode.Default, PowerMode.Eco, PowerMode.Balanced, PowerMode.Performance })
            _power.Add((Option(PowerRow, "GamePower", mode is { } m ? PowerModes.NameOf(m) : null, g => g.Power = mode), mode));
        foreach (FanChoice? fan in Enum.GetValues<FanChoice>().Select(f => (FanChoice?)f).Prepend(null))
            _fan.Add((Option(FanRow, "GameFan", fan is { } f ? FansView.NameOf(f) : null, g => g.Fan = fan), fan));
        Add.Click += (_, _) => AddGame();
        Remove.Click += (_, _) => { if (_shown is { } g) { _settings.Games.Remove(g); _shown = _settings.Games.FirstOrDefault(); Changed?.Invoke(); Rebuild(); } };
        Play.Click += (_, _) => PlayGame();
        GameName.LostFocus += (_, _) =>
        {
            if (_shown is not { } g || GameName.Text.Trim() is not { Length: > 0 } name || name == g.Name) return;
            g.Name = name;
            Changed?.Invoke();
            Rebuild();
        };
        LightKeep.Checked += (_, _) => Edit(g => g.Keyboard = null);
        LightUse.Checked += (_, _) => { if (!_loading) SaveLighting(); };
        Capture.Click += (_, _) => SaveLighting();
    }

    RadioButton Option(WrapPanel row, string group, string? name, Action<GameProfile> set)
    {
        var button = new RadioButton { Content = (name ?? "No change").ToUpperInvariant(), Style = (Style)FindResource("Segment"), GroupName = group };
        button.Checked += (_, _) => Edit(set);
        row.Children.Add(button);
        return button;
    }

    public void Load(UserSettings settings, Func<KeyboardSettings?> lighting)
    {
        (_settings, _lighting, _shown) = (settings, lighting, settings.Games.FirstOrDefault());
        Rebuild();
    }

    public void ShowRunning(GameProfile? game)
    {
        _running = game;
        Running.Text = game is not null && game == _shown ? "Running now, profile on" : "";
    }

    void Edit(Action<GameProfile> set)
    {
        if (_loading || _shown is not { } g) return;
        set(g);
        Changed?.Invoke();
        Display();
        if (g == _running) Running.Text = "Running now. Changes apply next time it starts.";
    }

    void SaveLighting()
    {
        if (_lighting() is { } now) Edit(g => g.Keyboard = now);
        else { Display(); LightNote.Text = "Turn on controls first, so Redline can read the current lighting."; }
    }

    void AddGame()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose the game's program file", Filter = "Programs (*.exe)|*.exe" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var game = _settings.Games.FirstOrDefault(g => string.Equals(g.Exe, dialog.FileName, StringComparison.OrdinalIgnoreCase));
        if (game is null)
        {
            string? name = null;
            try { name = FileVersionInfo.GetVersionInfo(dialog.FileName).ProductName?.Trim(); } catch (FileNotFoundException) { }
            game = new GameProfile { Exe = dialog.FileName, Name = string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(dialog.FileName) : name, Fan = FanChoice.Cool };
            _settings.Games.Add(game);
            Changed?.Invoke();
        }
        _shown = game;
        Rebuild();
    }

    void PlayGame()
    {
        if (_shown is not { } g) return;
        try { Process.Start(new ProcessStartInfo(g.Exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(g.Exe) })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { Running.Text = $"Could not start it: {e.Message}"; }
    }

    void Rebuild()
    {
        Tiles.Children.Clear();
        foreach (var game in _settings.Games)
        {
            var tile = new RadioButton { Content = game.Name, Tag = IconOf(game.Exe), Style = (Style)FindResource("GameTile"), GroupName = "Game", IsChecked = game == _shown };
            tile.Checked += (_, _) => { _shown = game; Display(); };
            Tiles.Children.Add(tile);
        }
        Count.Text = _settings.Games.Count == 1 ? "1 game" : $"{_settings.Games.Count} games";
        Display();
    }

    void Display()
    {
        (Empty.Visibility, Editor.Visibility) = _shown is null ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        if (_shown is not { } g) return;
        _loading = true;
        (GameName.Text, PathText.Text) = (g.Name, g.Exe);
        foreach (var (button, value) in _power) button.IsChecked = value == g.Power;
        foreach (var (button, value) in _fan) button.IsChecked = value == g.Fan;
        (LightKeep.IsChecked, LightUse.IsChecked) = (g.Keyboard is null, g.Keyboard is not null);
        LightNote.Text = g.Keyboard is { } k ? $"Saved: {LightingView.NameOf(k.Effect)} at {k.Brightness}% brightness"
            : "Set up the keyboard on the Lighting page, then save it here for this game.";
        _loading = false;
        ShowRunning(_running);
    }

    static ImageSource? IconOf(string exe)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            return icon is null ? null : Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        catch (Exception e) when (e is IOException or ArgumentException) { return null; }
    }
}
