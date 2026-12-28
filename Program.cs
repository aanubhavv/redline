using Redline.Hardware;

namespace Redline;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // The helper may run as SYSTEM with arguments chosen by any program, so this branch must never fall through.
        if (args.Length > 0 && args[0] == AcerHelper.Argument)
        {
            try { return AcerHelper.RunFromArguments(args) ? 0 : 1; }
            catch (Exception e) when (e is OperationCanceledException or ArgumentException or System.IO.IOException) { return 1; }
        }
        if (args is [Installer.SetupArgument]) return Installer.RunElevated(Installer.InstallArgument) ? 0 : 1;
        try
        {
            if (args is [Installer.InstallArgument, var user]) return Installer.Install(user);
            if (args is [Installer.UninstallArgument]) return Installer.Uninstall();
        }
        catch (Exception e)
        {
            System.Windows.MessageBox.Show($"Redline's setup did not finish.\n\n{e.Message}", "Redline");
            return 1;
        }
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
