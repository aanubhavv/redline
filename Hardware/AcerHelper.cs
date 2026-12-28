using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace Redline.Hardware;

/// <summary>What the window may ask for. Nothing else is accepted, and values are range-checked.</summary>
public sealed record HelperCommand(FanSettings? Fans = null, KeyboardSettings? Keyboard = null);

public sealed record AcerReading
{
    public double? CpuTemp { get; init; }
    public double? CpuRpm { get; init; }
    public double? GpuTemp { get; init; }
    public double? GpuRpm { get; init; }
    public FanTarget? Fans { get; init; }              // what was last applied, null before the first command
    public ulong? FanBehavior { get; init; }           // what the firmware reports back
    public KeyboardSettings? Keyboard { get; init; }
    public string? Error { get; init; }
}

/// <summary>
/// Acer's controls need administrator rights. A second copy of the app runs elevated and does only that.
/// It answers only the window that started it and hands the fans back to the laptop when that window goes away.
/// </summary>
public static class AcerHelper
{
    public const string Argument = "--sensor-helper";
    static readonly TimeSpan Resend = TimeSpan.FromSeconds(30);

    /// <summary>Checks every argument, since the installed helper can be started by any program.</summary>
    public static bool RunFromArguments(string[] args)
    {
        if (args is not [_, var pipe, var parent, var user]) return false;
        if (!System.Text.RegularExpressions.Regex.IsMatch(pipe, @"\ARedline\.[0-9a-f]{32}\z") || !int.TryParse(parent, out int id)) return false;
        RunServer(pipe, id, new SecurityIdentifier(user).Value);
        return true;
    }

    static void RunServer(string pipeName, int parentId, string userSid)
    {
        using var parent = Process.GetProcessById(parentId);
        var security = new PipeSecurity();
        security.AddAccessRule(new(new SecurityIdentifier(userSid), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        using var pipe = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            pipe.WaitForConnectionAsync(timeout.Token).GetAwaiter().GetResult();
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint client) || client != parentId) return;

        var gate = new Lock();
        FanSettings? fans = null;
        KeyboardSettings? keyboard = null;
        bool gone = false;
        using var wake = new AutoResetEvent(false);
        var reader = new StreamReader(pipe);
        _ = Task.Run(async () =>
        {
            try
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    if (JsonSerializer.Deserialize<HelperCommand>(line) is not { } command) continue;
                    lock (gate)
                    {
                        fans = command.Fans?.Clean() ?? fans;
                        keyboard = command.Keyboard?.Clean() ?? keyboard;
                    }
                    wake.Set();
                }
            }
            catch (Exception e) when (e is IOException or JsonException or ObjectDisposedException or InvalidOperationException) { }
            Volatile.Write(ref gone, true);
            try { wake.Set(); } catch (ObjectDisposedException) { }
        });

        AcerDevice? acer = null;
        FanTarget? applied = null;
        bool changedFans = false;
        try
        {
            acer = AcerDevice.Open();
            var writer = new StreamWriter(pipe) { AutoFlush = true };
            if (acer is null)
            {
                writer.WriteLine(JsonSerializer.Serialize(new AcerReading { Error = "This laptop has no Acer gaming interface." }));
                return;
            }
            var controller = new FanController();
            long sentAt = 0, lastLoop = Environment.TickCount64, nextTick = 0;
            KeyboardSettings? shownKeyboard = acer.ReadKeyboard();
            FanSettings? decidedFor = null;
            FanTarget? target = null;
            AcerReading reading = new();

            while (!Volatile.Read(ref gone) && !parent.HasExited)
            {
                long now = Environment.TickCount64;
                bool resumed = now - lastLoop > 5000;   // the laptop was asleep, and may have reset the fans
                lastLoop = now;
                FanSettings? wanted;
                KeyboardSettings? newKeyboard;
                lock (gate) { wanted = fans; newKeyboard = keyboard; keyboard = null; }

                string? error = null;
                try
                {
                    bool tick = now >= nextTick;
                    if (tick)
                    {
                        nextTick = now + 1000;
                        var s = acer.ReadSensors();
                        reading = new() { CpuTemp = s.CpuTemp, CpuRpm = s.CpuRpm, GpuTemp = s.GpuTemp, GpuRpm = s.GpuRpm };
                    }
                    if (wanted is not null && (tick || !ReferenceEquals(wanted, decidedFor)))
                    {
                        target = controller.Decide(wanted, reading.CpuTemp, reading.GpuTemp);
                        decidedFor = wanted;
                        bool stale = resumed || now - sentAt > Resend.TotalMilliseconds;
                        if (applied is null || stale || (target.Mode, target.Cpu, target.Gpu) != (applied.Mode, applied.Cpu, applied.Gpu))
                        {
                            changedFans = true;
                            if (acer.SetFans(target)) { applied = target; sentAt = now; }
                            else { applied = null; error = "The laptop refused that fan setting, so its own control is on."; }
                        }
                        else applied = target;
                    }
                    if (newKeyboard is not null)
                    {
                        if (!acer.SetKeyboard(newKeyboard)) error = "The laptop refused that lighting setting.";
                        shownKeyboard = acer.ReadKeyboard();
                    }
                    reading = reading with { Fans = applied, FanBehavior = acer.ReadFanBehavior(), Keyboard = shownKeyboard, Error = error };
                }
                catch (Exception e) when (e is ManagementException or COMException or InvalidOperationException)
                {
                    applied = null;
                    // Readings failed, so custom speeds are no longer safe.
                    if (changedFans) TryAuto(acer);
                    reading = new() { Error = e.Message, Keyboard = shownKeyboard };
                    nextTick = now + 1000;
                }
                writer.WriteLine(JsonSerializer.Serialize(reading));
                wake.WaitOne((int)Math.Clamp(nextTick - Environment.TickCount64, 50, 1000));
            }
        }
        catch (IOException) { /* the window closed */ }
        finally
        {
            if (acer is not null && changedFans) TryAuto(acer);
            acer?.Dispose();
        }
    }

    static void TryAuto(AcerDevice acer)
    {
        for (int i = 0; i < 5; i++)
        {
            try { if (acer.SetFans(new(FanMode.Auto))) return; }
            catch (Exception e) when (e is ManagementException or COMException or InvalidOperationException) { }
            Thread.Sleep(200);
        }
    }

    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint processId);
}

/// <summary>The window's side of the connection.</summary>
public sealed class AcerClient
{
    readonly SemaphoreSlim _sending = new(1, 1);
    StreamWriter? _writer;

    public bool Connected => _writer is not null;

    public async Task RunAsync(Action onConnected, Action<AcerReading> onReading, CancellationToken stop)
    {
        string pipeName = "Redline." + Guid.NewGuid().ToString("N");
        try
        {
            string sid = WindowsIdentity.GetCurrent().User!.Value;
            if (!await Task.Run(() => Installer.TryStartHelper(pipeName, Environment.ProcessId, sid), stop))
                using (await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{AcerHelper.Argument} {pipeName} {Environment.ProcessId} {sid}")
            { UseShellExecute = true, Verb = "runas" }), stop)) { }
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Administrator access was declined, so fan control stays off.");
        }
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15000, stop);
        using var reader = new StreamReader(pipe);
        _writer = new StreamWriter(pipe) { AutoFlush = true };
        try
        {
            onConnected();
            while (await reader.ReadLineAsync(stop) is { } line)
                if (JsonSerializer.Deserialize<AcerReading>(line) is { } reading) onReading(reading);
        }
        finally { _writer = null; }
    }

    public async Task SendAsync(HelperCommand command)
    {
        await _sending.WaitAsync();
        try { if (_writer is { } w) await w.WriteLineAsync(JsonSerializer.Serialize(command)); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* RunAsync reports the disconnect */ }
        finally { _sending.Release(); }
    }
}
