using System.Windows;
using System.Windows.Controls;

namespace Redline.Views;

public partial class SettingsView : UserControl
{
    UserSettings _settings = new();
    bool _loading = true;

    public event Action? Changed, UninstallRequested;

    public SettingsView()
    {
        InitializeComponent();
        foreach (var box in new[] { Nitro, Bright, KeepTray })
        {
            box.Checked += (_, _) => Store();
            box.Unchecked += (_, _) => Store();
        }
        Startup.Click += (_, _) => { Installer.StartsWithWindows = Startup.IsChecked == true; Refresh(); };
        InstallButton.Click += (_, _) =>
        {
            // The installer closes this copy and opens the installed one.
            if (!Installer.RunElevated(Installer.InstallArgument)) InstallNote.Text = "Administrator access was declined, so nothing was installed.";
        };
        UninstallButton.Click += (_, _) =>
        {
            if (MessageBox.Show("Uninstall Redline from this laptop?", "Redline", MessageBoxButton.OKCancel) == MessageBoxResult.OK) UninstallRequested?.Invoke();
        };
    }

    void Store()
    {
        if (_loading) return;
        (_settings.NitroKey, _settings.BrightnessKeys, _settings.KeepInTray) = (Nitro.IsChecked == true, Bright.IsChecked == true, KeepTray.IsChecked == true);
        Changed?.Invoke();
    }

    public void Load(UserSettings settings)
    {
        _loading = true;
        _settings = settings;
        (Nitro.IsChecked, Bright.IsChecked, KeepTray.IsChecked) = (settings.NitroKey, settings.BrightnessKeys, settings.KeepInTray);
        _loading = false;
    }

    public void Refresh()
    {
        static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        bool installed = Installer.IsInstalled, here = Installer.IsThisCopyInstalled;
        Startup.Visibility = If(installed && here);
        UninstallPanel.Visibility = If(installed && here);
        InstallButton.Visibility = If(!here);
        InstallButton.Content = installed ? "UPDATE INSTALLED COPY" : "INSTALL";
        Startup.IsChecked = Installer.StartsWithWindows;
        InstallNote.Text = here ? "Opens quietly in the tray when you sign in, without asking for administrator approval."
            : installed ? "Redline is installed. Update it to use this newer copy."
            : "Install Redline to start it when you sign in and stop the administrator prompts. Windows asks once.";
    }
}
