using System.Windows;
using System.Windows.Controls;
using Redline.Controls;
using Redline.Hardware;

namespace Redline.Views;

public partial class VitalsView : UserControl
{
    public event Action? FanSettingsRequested;
    public event Action<FanChoice>? FanPicked;
    public event Action<PowerMode>? PowerPicked;
    FanChoice _fan;
    bool _connected;

    public VitalsView()
    {
        InitializeComponent();
        FanModeButton.Click += (_, _) => OpenMenu(FanModeButton, Enum.GetValues<FanChoice>().Select(f => (FansView.NameOf(f), f == _fan, _connected, (Action)(() => FanPicked?.Invoke(f)))));
        PowerModeButton.Click += (_, _) =>
        {
            var now = PowerModes.Current();
            OpenMenu(PowerModeButton, Enum.GetValues<PowerMode>().Select(m => (PowerModes.NameOf(m), m == now, true, (Action)(() => { PowerPicked?.Invoke(m); ShowPower(null); }))));
        };
        ShowPower(null);
    }

    void OpenMenu(Button button, IEnumerable<(string Name, bool On, bool Enabled, Action Pick)> choices)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("Menu"), PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MinWidth = button.ActualWidth };
        foreach (var (name, on, enabled, pick) in choices.Append(("More options", false, true, () => FanSettingsRequested?.Invoke())))
        {
            var item = new MenuItem { Header = name, IsChecked = on, IsEnabled = enabled, Style = (Style)FindResource("MenuChoice") };
            item.Click += (_, _) => pick();
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Shows Redline's mode, as Performance Control does. Windows' own name for the plan is in the tooltip.</summary>
    void ShowPower(string? plan)
    {
        PowerModeButton.Content = PowerModes.NameOf(PowerModes.Current()).ToUpperInvariant();
        if (plan is not null) PowerModeButton.ToolTip = $"Windows power plan: {plan}";
    }

    public void SetNames(string cpu, string gpu) => (CpuName.Text, GpuName.Text) = (cpu.Replace("AMD ", ""), gpu.Replace("GeForce ", "").Replace(" Laptop GPU", ""));

    public void ClearGraphs() { TempGraph.Clear(); LoadGraph.Clear(); }

    public static string F(double? value, string format, string unit = "") => value is { } v ? v.ToString(format) + unit : "--";

    /// <summary>Green, amber or red, with the word as well so colour is never the only signal.</summary>
    public static void ShowTemperature(TextBlock text, double? t)
    {
        text.Text = t is { } v ? $"{v:0}°C{(v >= 90 ? " Hot" : v >= 80 ? " Warm" : "")}" : "--";
        text.Foreground = t is { } w ? Theme.ForTemperature(w) : Theme.Muted;
    }

    public void Show(Snapshot s, AcerReading? acer)
    {
        // Acer's own GPU sensor reads differently, so it only stands in when NVIDIA's is off, never mid-graph.
        double? gpuTemp = s.Gpu is { } gpu ? gpu.Temp : acer?.GpuTemp is > 0 ? acer.GpuTemp : null;
        GpuRing.Set(s.Gpu?.Load);
        ShowTemperature(GpuTemp, gpuTemp);
        if (s.GpuPaused && gpuTemp is null) GpuTemp.Text = "Resting";
        GpuPower.Text = F(s.Gpu?.Watts, "0", " W");
        GpuClock.Text = F(s.Gpu?.Mhz / 1000, "0.0", " GHz");
        CpuRing.Set(s.CpuLoad);
        ShowTemperature(CpuTemp, acer?.CpuTemp);
        CpuClock.Text = F(s.CpuGhz, "0.0", " GHz");
        TempGraph.Push(acer?.CpuTemp, gpuTemp);
        LoadGraph.Push(s.CpuLoad, s.Gpu?.Load);

        RamRing.Set(s.MemTotalGb > 0 ? 100 * s.MemUsedGb / s.MemTotalGb : null);
        Ram.Text = $"{s.MemUsedGb:0.0}GB / {s.MemTotalGb:0.0}GB";
        ShowDrives(s.Drives);
        DiskRead.Text = F(s.DiskReadMb, "0.0");
        DiskWrite.Text = F(s.DiskWriteMb, "0.0");
        NetDown.Text = F(s.NetDownMbit, "0.0");
        NetUp.Text = F(s.NetUpMbit, "0.0");
        ShowPower(s.PowerPlan);

        if (s.Battery is { } b)
        {
            Batt.Text = $"{b.Percent:0}%";
            BattBar.Value = b.Percent;
            string watts = b.Watts > 0 ? $" at {b.Watts:0} W" : "";
            BattNote.Text = b.Charging ? "Charging" + watts : b.OnAc ? "Plugged in"
                : "On battery" + watts + (b.Remaining is { } r ? $", {(int)r.TotalHours}h {r.Minutes}m left" : "");
        }
        else (Batt.Text, BattNote.Text) = ("--", "No battery found");
    }

    readonly List<(TextBlock Name, TextBlock Free, ProgressBar Bar)> _driveRows = [];

    void ShowDrives(IReadOnlyList<DriveSpace> drives)
    {
        while (_driveRows.Count > drives.Count)
        {
            _driveRows.RemoveAt(_driveRows.Count - 1);
            Drives.Children.RemoveAt(Drives.Children.Count - 1);
        }
        while (_driveRows.Count < drives.Count)
        {
            var free = new TextBlock { Style = (Style)FindResource("Dim"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Style = (Style)FindResource("Field"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 0, 8, 0) };
            var bar = new ProgressBar { Style = (Style)FindResource("Meter"), Height = 6, Margin = new(0, 5, 0, 0) };
            DockPanel.SetDock(free, Dock.Right);
            var row = new StackPanel { Margin = new(0, 5, 0, 5) };
            row.Children.Add(new DockPanel { Children = { free, name } });
            row.Children.Add(bar);
            Drives.Children.Add(row);
            _driveRows.Add((name, free, bar));
        }
        for (int i = 0; i < drives.Count; i++)
        {
            var (d, (name, free, bar)) = (drives[i], _driveRows[i]);
            bar.Value = 100 * (d.TotalGb - d.FreeGb) / d.TotalGb;
            bool full = bar.Value >= 90;
            name.Text = $"{d.Letter} {d.Label}".TrimEnd();
            free.Text = $"{d.FreeGb.ToString(d.FreeGb < 100 ? "0.0" : "0")} of {d.TotalGb:0} GB free";
            free.Foreground = (System.Windows.Media.Brush)FindResource(full ? "Amber" : "Muted");
            free.ToolTip = full ? "Almost full" : null;
            System.Windows.Automation.AutomationProperties.SetName(bar, $"{name.Text}, {bar.Value:0}% used{(full ? ", almost full" : "")}");
        }
    }

    public void ShowFans(AcerReading? acer, FanChoice mode, bool active)
    {
        (_fan, _connected) = (mode, acer is not null);
        CpuRpm.Text = F(acer?.CpuRpm, "0");
        GpuRpm.Text = F(acer?.GpuRpm, "0");
        CpuFan.Set(acer?.CpuRpm, active && IsVisible);
        GpuFan.Set(acer?.GpuRpm, active && IsVisible);
        FanModeButton.Content = FansView.NameOf(mode).ToUpperInvariant();
    }
}
