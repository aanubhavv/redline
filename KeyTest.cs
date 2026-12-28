using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Redline.Hardware;

namespace Redline;

/// <summary>Developer check (--key-test log.txt, as administrator): finds what the laptop's special keys send.
/// Ordinary typing keys are never recorded.</summary>
static class KeyTest
{
    delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int type, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? name);

    static bool IsSpecial(int vk) => vk is >= 0x70 and <= 0x87 or >= 0xA6 and <= 0xB9 or >= 0xC1 and <= 0xDA or >= 0xE8 or 0x5F or 0x07 or 0x0A or 0x0B;

    public static async Task RunAsync(string file)
    {
        using var log = new StreamWriter(file) { AutoFlush = true };
        var gate = new Lock();
        string step = "";
        void Write(string text) { lock (gate) log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [{step}] {text}"); }

        var title = new TextBlock { FontSize = 24, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = System.Windows.Media.Brushes.White };
        var window = new Window { Title = "Redline key check", Width = 620, Height = 220, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = System.Windows.Media.Brushes.Black, Content = new Border { Padding = new(30), Child = title } };
        title.VerticalAlignment = VerticalAlignment.Center;
        window.Show();

        HookProc proc = (code, message, data) =>
        {
            if (code >= 0)
            {
                int vk = Marshal.ReadInt32(data), scan = Marshal.ReadInt32(data, 4), flags = Marshal.ReadInt32(data, 8);
                if (IsSpecial(vk)) Write($"key vk=0x{vk:X2} scan=0x{scan:X2} flags=0x{flags:X2} {(message is 0x100 or 0x104 ? "down" : "up")}");
            }
            return CallNextHookEx(0, code, message, data);
        };
        var hook = SetWindowsHookExW(13, proc, GetModuleHandleW(null), 0);
        var watchers = new List<ManagementEventWatcher>();
        foreach (string name in new[] { "APGeEvent", "SecEvent" })
        {
            try
            {
                var w = new ManagementEventWatcher(@"root\WMI", $"SELECT * FROM {name}");
                w.EventArrived += (_, e) => Write($"{name} {Convert.ToHexString(e.NewEvent["EventDetail"] as byte[] ?? [])}");
                w.Start();
                watchers.Add(w);
            }
            catch (Exception e) { Write($"{name}: {e.Message}"); }
        }
        var acer = AcerDevice.Open();
        KeyboardSettings? last = null;
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        poll.Tick += (_, _) => { try { var k = acer?.ReadKeyboard(); if (k != last) { last = k; Write($"lighting {k}"); } } catch (Exception e) { Write(e.Message); } };
        poll.Start();

        foreach (var (name, text, seconds) in new[] { ("ready", "Get ready…", 4), ("F9", "Press Fn + F9 five times, slowly", 12), ("F10", "Press Fn + F10 five times, slowly", 12),
            ("nitro", "Press the Nitro key twice, slowly", 12) })
        {
            step = name;
            for (int left = seconds; left > 0; left--)
            {
                title.Text = $"{text}\n{left}";
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("NitroSense")) using (p) Write($"NitroSense running, window {p.MainWindowHandle != 0}");
                await Task.Delay(1000);
            }
        }
        poll.Stop();
        foreach (var w in watchers) { w.Stop(); w.Dispose(); }
        UnhookWindowsHookEx(hook);
        GC.KeepAlive(proc);
        acer?.Dispose();
        Write("finished");
        window.Close();
    }
}
