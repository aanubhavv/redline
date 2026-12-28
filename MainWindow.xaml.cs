using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Redline.Controls;
using Redline.Hardware;
using Redline.Views;

namespace Redline;

public partial class MainWindow : Window
{
    readonly CancellationTokenSource _stop = new();
    readonly AcerClient _client = new();
    readonly UserSettings _settings = UserSettings.Load();
    readonly bool _picture;   // only drawing itself for a snapshot, so leave the laptop alone
    readonly OnScreenDisplay _display = new();
    SpecialKeys? _keys;
    AcerReading? _acer;
    GameProfile? _game;
    FanChoice? _gameFan;
    const string InstallHint = "Install Redline so the Nitro key and controls work after every restart, without administrator prompts.";
    string _message = InstallHint;
    bool _connecting, _switching, _exiting;
    Task _helper = Task.CompletedTask;

    public event Action? ExitRequested, HiddenToTray;
    public bool Connected => _acer is not null;
    public FanChoice FanInUse => _gameFan ?? _settings.Fan;

    public MainWindow(bool picture)
    {
        _picture = picture;
        InitializeComponent();
        Content1.Background = Theme.Metal;
        VersionText.Text = typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        Closing += OnClosing;
        Activated += (_, _) => ShowAcer();
        Deactivated += (_, _) => ShowAcer();
        // A maximised window without a system frame overhangs the screen edge slightly.
        StateChanged += (_, _) => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        SourceInitialized += (_, _) =>
        {
            int round = 2;
            _ = Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
        };
        FansPage.Load(_settings);
        FansPage.SettingsChanged += () => { _gameFan = null; Save(); SendFans(); ShowAcer(); };   // a choice made by hand beats the game's
        LightPage.KeyboardChanged += k => _ = _client.SendAsync(new(Keyboard: k));
        VitalsPage.FanPicked += PickFan;
        VitalsPage.PowerPicked += PickPower;
        VitalsPage.FanSettingsRequested += () => OpenPage("fans");
        GamesPage.Load(_settings, () => LightPage.Ready ? LightPage.Current : null);
        GamesPage.Changed += Save;
        SettingsPage.Load(_settings);
        SettingsPage.Changed += () => { Save(); ApplyKeySettings(); };
        SettingsPage.UninstallRequested += () =>
        {
            FansPage.SetPower(PowerMode.Default);
            Installer.RunElevated(Installer.UninstallArgument);
        };
        ShowAcer();
    }

    public void Start()
    {
        _ = PollAsync();
        if (_picture) return;
        _keys = new SpecialKeys();
        ApplyKeySettings();
        _keys.NitroPressed += () => Dispatcher.BeginInvoke(() => { if (IsActive) Close(); else BringUp(); });
        _keys.BrightnessStepped += step => Dispatcher.BeginInvoke(() =>
        {
            if (LightPage.StepBrightness(step) is { } percent) { if (_settings.BrightnessOverlay) _display.ShowBrightness(percent); }
            else _display.ShowMessage("Open Redline and turn on controls first");
        });
        _ = WatchGamesAsync();
        if (Installer.IsThisCopyInstalled) Connect();   // no prompt once installed
    }

    void Save() { if (!_picture) _settings.Save(); }
    void SendFans() => _ = _client.SendAsync(new(_settings.ToFanSettings(_gameFan)));
    void ApplyKeySettings() { if (_keys is { } k) (k.NitroEnabled, k.BrightnessEnabled) = (_settings.NitroKey, _settings.BrightnessKeys); }

    public void BringUp()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Activate();
    }

    public void PickFan(FanChoice choice)
    {
        if (choice != _settings.Fan) FansPage.Pick(choice);
        else if (_gameFan is not null) { _gameFan = null; SendFans(); ShowAcer(); }
    }

    public void PickPower(PowerMode mode) { if (FansPage.SetPower(mode) is { } error) _display.ShowMessage(error); }
    public void RequestExit() => ExitRequested?.Invoke();

    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting || _picture) return;
        e.Cancel = true;
        if (!_settings.KeepInTray) { RequestExit(); return; }
        Hide();
        if (_settings.TrayExplained) return;
        _settings.TrayExplained = true;
        Save();
        HiddenToTray?.Invoke();
    }

    public async Task StopAsync()
    {
        _exiting = true;
        _keys?.Dispose();
        if (_settings.BeforeGame is not null) EndGame();
        await Task.Delay(300);   // let the last lighting command through
        _stop.Cancel();
        await Task.WhenAny(_helper, Task.Delay(2000));
        _display.Close();
        Close();
    }

    async Task WatchGamesAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                var games = _settings.Games.ToList();
                var running = await Task.Run(() => GameWatcher.FindRunning(games));
                if (_exiting) return;
                if (running != _game)
                {
                    if (_game is not null) EndGame();
                    if (running is not null) BeginGame(running);
                }
                // Left over from a crash: undo it once the keyboard can be reached, if that is needed.
                else if (_game is null && _settings.BeforeGame is { } old && (old.Keyboard is null || LightPage.Ready)) EndGame();
            }
        }
        catch (OperationCanceledException) { }
    }

    void BeginGame(GameProfile game)
    {
        if (_settings.BeforeGame is not null) EndGame();
        _game = game;
        var power = PowerModes.Current();
        bool setPower = game.Power is { } p && p != power, setLight = game.Keyboard is not null && LightPage.Ready;
        // Write down what is about to change first, so a crash can't lose it.
        _settings.BeforeGame = new(setPower ? power : null, setPower ? game.Power : null, setLight ? LightPage.Current : null, setLight ? game.Keyboard : null);
        Save();
        if (setPower) FansPage.SetPower(game.Power!.Value);
        if (setLight) LightPage.Apply(game.Keyboard!);
        if (game.Fan is not null) { _gameFan = game.Fan; SendFans(); }
        ShowAcer();
        _display.ShowMessage($"{game.Name} profile on");
    }

    void EndGame()
    {
        // Anything changed by hand during the game stays as the user left it.
        if (_settings.BeforeGame is { } before)
        {
            if (before.Power is { } power && PowerModes.Current() == before.PowerSet) FansPage.SetPower(power);
            if (before.Keyboard is { } keyboard && LightPage.Ready && LightPage.Current == before.KeyboardSet?.Clean()) LightPage.Apply(keyboard);
        }
        _settings.BeforeGame = null;
        Save();
        _game = null;
        if (_gameFan is not null) { _gameFan = null; SendFans(); }
        ShowAcer();
    }

    async Task PollAsync()
    {
        try
        {
            using var sensors = await Task.Run(() => new Sensors());
            Model.Text = sensors.Model.Replace("Acer ", "").ToUpperInvariant();
            VitalsPage.SetNames(sensors.CpuName, FindNvidiaName() ?? "No NVIDIA graphics found");
            bool wasHidden = false;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                // Nothing to show, so leave the sensors and the graphics chip in peace.
                if (!IsVisible || WindowState == WindowState.Minimized) { wasHidden = true; sensors.Rest(); continue; }
                var reading = await Task.Run(sensors.Read);
                if (wasHidden) { VitalsPage.ClearGraphs(); wasHidden = false; }
                VitalsPage.Show(reading, _acer);
                ShowAcer();
            }
        }
        catch (OperationCanceledException) { }
    }

    static string? FindNvidiaName()
    {
        using var adapters = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var id in adapters?.GetSubKeyNames() ?? [])
        {
            if (!int.TryParse(id, out _)) continue;
            using var key = adapters!.OpenSubKey(id);
            if (key?.GetValue("DriverDesc") is string name && name.StartsWith("NVIDIA")) return name.Replace("NVIDIA ", "");
        }
        return null;
    }

    void ShowAcer()
    {
        bool connected = _acer is not null;
        bool here = Installer.IsThisCopyInstalled;
        AccessBar.Visibility = here && connected && _acer!.Error is null ? Visibility.Collapsed : Visibility.Visible;
        ConnectButton.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        InstallButton.Visibility = here ? Visibility.Collapsed : Visibility.Visible;
        AccessText.Text = _acer?.Error ?? (connected ? InstallHint : _message);
        VitalsPage.ShowFans(_acer, FanInUse, IsActive);
        FansPage.Show(_acer, connected, _gameFan is { } f ? $"{_game?.Name} is using {FansView.NameOf(f)}. Pick a mode to change it." : null);
        GamesPage.ShowRunning(_game);
        LightPage.Show(_acer, connected, IsActive);
    }

    public void Connect() { if (!_connecting && !_picture) _helper = ConnectAsync(); }

    async Task ConnectAsync()
    {
        _connecting = true;
        ConnectButton.IsEnabled = false;
        _message = Installer.IsThisCopyInstalled ? "Connecting…" : "Waiting for administrator approval…";
        ShowAcer();
        string ended = "Fan and lighting control stopped.";
        try
        {
            await _client.RunAsync(SendFans,
                r => { _acer = r; if (IsVisible) ShowAcer(); else LightPage.Show(r, true, false); }, _stop.Token);
            // The helper resets the fans itself unless something ended it by force.
            if (_acer?.Error is { } error) ended = error;
            else if (FanInUse != FanChoice.Auto) ended = "Fan control stopped unexpectedly. Turn it on again to be sure the fans are being looked after.";
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException) { ended = e.Message; }
        _acer = null;
        _message = ended;
        _connecting = false;
        ConnectButton.IsEnabled = true;
        ShowAcer();
        // The installed copy needs no approval, so it can bring the controls back by itself.
        if (!Installer.IsThisCopyInstalled) return;
        try { await Task.Delay(10_000, _stop.Token); } catch (OperationCanceledException) { return; }
        if (_acer is null) Connect();
    }

    void OnPage(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _switching) return;
        OpenPage(sender == FansNav || sender == FansTab ? "fans" : sender == LightNav || sender == LightTab ? "lighting"
            : sender == GamesNav ? "games" : sender == SettingsNav ? "settings" : "vitals");
    }

    public void OpenPage(string name)
    {
        // The sidebar and the tabs show the same pages, so keep both in step.
        _switching = true;
        (VitalsNav.IsChecked, FansNav.IsChecked, LightNav.IsChecked, GamesNav.IsChecked, SettingsNav.IsChecked) = (name == "vitals", name == "fans", name == "lighting", name == "games", name == "settings");
        (VitalsTab.IsChecked, FansTab.IsChecked, LightTab.IsChecked) = (name == "vitals", name == "fans", name == "lighting");
        _switching = false;
        PageTitle.Text = name switch { "games" => "MY GAMES", "settings" => "SETTINGS", _ => "" };
        Tabs.Visibility = PageTitle.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        if (name == "settings") SettingsPage.Refresh();
        foreach (var (page, id) in new (UIElement, string)[] { (VitalsPage, "vitals"), (FansPage, "fans"), (LightPage, "lighting"), (GamesPage, "games"), (SettingsPage, "settings") })
        {
            bool show = id == name, was = page.Visibility == Visibility.Visible;
            page.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && !was && SystemParameters.ClientAreaAnimation) page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }
        ShowAcer();
    }

    public async void SaveSnapshotAfter(string file, int seconds)
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        foreach (string name in new[] { "vitals", "fans", "lighting", "games", "settings" })
        {
            OpenPage(name);
            await Task.Delay(1500);
            var dpi = VisualTreeHelper.GetDpi(this);
            var image = new RenderTargetBitmap((int)(Root.ActualWidth * dpi.DpiScaleX), (int)(Root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            image.Render(Root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.ChangeExtension(file, name + ".png"));
            png.Save(stream);
        }
        Application.Current.Shutdown();
    }

    void OnInstall(object sender, RoutedEventArgs e) { if (!Installer.RunElevated(Installer.InstallArgument)) { _message = "Administrator access was declined, so nothing was installed."; ShowAcer(); } }
    void OnConnect(object sender, RoutedEventArgs e) => Connect();
    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void OnClose(object sender, RoutedEventArgs e) => Close();
}
