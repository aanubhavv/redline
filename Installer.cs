using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;

namespace Redline;

/// <summary>
/// Copies Redline to Program Files and registers two scheduled tasks: the window at sign-in with normal rights,
/// and the hardware helper on demand as SYSTEM, which is what removes the administrator prompt.
/// The helper must live where only administrators can write, or any program could replace it and gain its rights.
/// </summary>
static class Installer
{
    public const string InstallArgument = "--install", UninstallArgument = "--uninstall", SetupArgument = "--setup";
    const string WindowTask = "Redline", HelperTask = "Redline Helper";
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Redline");
    static readonly string Exe = Path.Combine(Folder, "Redline.exe");
    static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Redline.lnk");

    public static bool IsInstalled => File.Exists(Exe) && Find(HelperTask) is not null;
    public static bool IsThisCopyInstalled => string.Equals(Environment.ProcessPath, Exe, StringComparison.OrdinalIgnoreCase);

    static dynamic Root()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    static dynamic? Find(string task)
    {
        try { return Root().GetTask(task); }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool StartsWithWindows
    {
        get { try { return Find(WindowTask)?.Enabled ?? false; } catch (COMException) { return false; } }
        set { if (Find(WindowTask) is { } task) task.Enabled = value; }
    }

    /// <summary>Starts the installed helper without a prompt. False if Redline is not installed or this is another copy.</summary>
    public static bool TryStartHelper(string pipe, int parent, string user)
    {
        if (!IsThisCopyInstalled || Find(HelperTask) is not { } task) return false;
        task.Run(new[] { pipe, parent.ToString(), user });
        return true;
    }

    /// <summary>Asks Windows for administrator rights and runs one of the two actions. False if declined.</summary>
    public static bool RunElevated(string action)
    {
        string arguments = action == InstallArgument ? $"{action} {WindowsIdentity.GetCurrent().User!.Value}" : action;
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments) { UseShellExecute = true, Verb = "runas" })?.Dispose(); return true; }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return false; }
    }

    public static int Install(string user)
    {
        string sid = new SecurityIdentifier(user).Value;   // throws on anything that isn't a user id
        if (IsThisCopyInstalled) return 1;
        StopRunning();
        string from = AppContext.BaseDirectory;
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(Folder, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to, true);
        }

        // The user may switch the window's task on and off, but only start the helper's.
        const string admins = "(A;;FA;;;BA)(A;;FA;;;SY)";
        const int createOrUpdate = 6, interactive = 3, service = 5;
        var root = Root();
        root.RegisterTask(WindowTask, Xml($"<LogonTrigger><UserId>{sid}</UserId></LogonTrigger>", sid, "<LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel>", "--tray"),
            createOrUpdate, null, null, interactive, $"D:{admins}(A;;FA;;;{sid})");
        root.RegisterTask(HelperTask, Xml("", "S-1-5-18", "<RunLevel>HighestAvailable</RunLevel>", $"{Hardware.AcerHelper.Argument} $(Arg0) $(Arg1) $(Arg2)"),
            createOrUpdate, null, null, service, $"D:{admins}(A;;GRGX;;;{sid})");

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(Shortcut);
        link.TargetPath = Exe;
        link.WorkingDirectory = Folder;
        link.Save();

        root.GetTask(WindowTask).Run(null);
        // Show the installed copy once, so it's clear that it worked.
        for (int i = 0; i < 40; i++)
        {
            Thread.Sleep(250);
            if (!EventWaitHandle.TryOpenExisting(App.ShowEvent, out var show)) continue;
            using (show) show.Set();
            break;
        }
        return 0;
    }

    public static int Uninstall()
    {
        StopRunning();
        var root = Root();
        foreach (string task in new[] { WindowTask, HelperTask })
            try { root.DeleteTask(task, 0); } catch (Exception e) when (e is COMException or IOException) { /* already gone */ }
        File.Delete(Shortcut);
        // This copy is running from the folder, so Windows removes it a moment after we exit.
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{Folder}\"")
        { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory })?.Dispose();
        return 0;
    }

    /// <summary>Asks the open window to close, which also returns the fans to Auto, and waits for it.</summary>
    static void StopRunning()
    {
        if (EventWaitHandle.TryOpenExisting(App.QuitEvent, out var quit)) using (quit) quit.Set();
        for (int i = 0; i < 40; i++)
        {
            var others = Process.GetProcessesByName("Redline").Where(p => p.Id != Environment.ProcessId).ToList();
            others.ForEach(p => p.Dispose());
            if (others.Count == 0) return;
            Thread.Sleep(250);
        }
    }

    static string Xml(string trigger, string user, string rights, string arguments) => $"""
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Triggers>{trigger}</Triggers>
          <Principals><Principal id="Author"><UserId>{user}</UserId>{rights}</Principal></Principals>
          <Settings><MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>5</Priority></Settings>
          <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(Exe)}</Command><Arguments>{SecurityElement.Escape(arguments)}</Arguments></Exec></Actions>
        </Task>
        """;
}
