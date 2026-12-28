using System.Windows;

namespace Redline;

public partial class App : Application
{
    public const string ShowEvent = @"Local\Redline.Show", QuitEvent = @"Local\Redline.Quit";
    EventWaitHandle? _show, _quit;
    Tray? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        // Developer checks. See each class for what it does.
        Task? check = e.Args switch
        {
            ["--hardware-test", var log] => HardwareTest.RunAsync(log),
            ["--power-test", var log] => PowerTest.RunAsync(log),
            ["--key-test", var log] => KeyTest.RunAsync(log),
            _ => null
        };
        if (check is not null) { check.ContinueWith(_ => Dispatcher.Invoke(Shutdown)); return; }
        // --snapshot <file.png> <seconds> saves a picture of each page and exits. It touches no hardware.
        if (e.Args is ["--snapshot", var file, var seconds])
        {
            var picture = new MainWindow(true);
            picture.Show();
            picture.Start();
            picture.SaveSnapshotAfter(file, int.Parse(seconds));
            return;
        }

        // Two copies would fight over the fans, so a second one just brings up the first.
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent, out bool first);
        if (!first)
        {
            _show.Set();
            Shutdown();
            return;
        }
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEvent);
        var window = new MainWindow(false);
        MainWindow = window;
        _tray = new Tray(window);
        window.ExitRequested += Exit1;
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(window.BringUp), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => Dispatcher.BeginInvoke(Exit1), null, -1, true);
        if (!e.Args.Contains("--tray")) window.BringUp();
        window.Start();
    }

    async void Exit1()
    {
        _tray?.Dispose();
        await ((MainWindow)MainWindow).StopAsync();
        Shutdown();
    }
}
