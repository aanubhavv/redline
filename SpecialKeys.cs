using System.Runtime.InteropServices;

namespace Redline;

/// <summary>
/// Catches the Nitro key and Fn+F9/F10, which the AN515-45 sends as unnamed keys that only NitroSense understood.
/// Every other key passes straight through unseen. Runs on its own thread so a busy window can never delay typing.
/// </summary>
sealed class SpecialKeys : IDisposable
{
    const int LowLevelKeyboard = 13, Unnamed = 0xFF, NitroScan = 0x75, BrighterScan = 0x6F, DimmerScan = 0x70, KeyDown = 0x100, SystemKeyDown = 0x104, Quit = 0x12, TimerMessage = 0x113;
    delegate nint HookProc(int code, nint message, nint data);
    readonly HookProc _proc;
    readonly Thread _thread;
    uint _threadId;
    long _lastStep;

    public volatile bool NitroEnabled = true, BrightnessEnabled = true;
    public event Action? NitroPressed;
    public event Action<int>? BrightnessStepped;   // +1 or -1

    public SpecialKeys()
    {
        _proc = OnKey;
        _thread = new Thread(Run) { IsBackground = true, Name = "Special keys", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        nint hook = SetWindowsHookExW(LowLevelKeyboard, _proc, GetModuleHandleW(null), 0);
        // Windows calls the newest hook first and silently drops slow ones, so take a fresh place in line now and then.
        SetTimer(0, 0, 30_000, 0);
        while (GetMessageW(out var message, 0, 0, 0) > 0)
        {
            if (message.Id != TimerMessage) continue;
            nint fresh = SetWindowsHookExW(LowLevelKeyboard, _proc, GetModuleHandleW(null), 0);
            if (fresh == 0) continue;
            if (hook != 0) UnhookWindowsHookEx(hook);
            hook = fresh;
        }
        if (hook != 0) UnhookWindowsHookEx(hook);
    }

    nint OnKey(int code, nint message, nint data)
    {
        if (code < 0 || Marshal.ReadInt32(data) != Unnamed) return CallNextHookEx(0, code, message, data);
        int scan = Marshal.ReadInt32(data, 4);
        bool down = message is KeyDown or SystemKeyDown;
        if (scan == NitroScan && NitroEnabled)
        {
            if (down) ThreadPool.QueueUserWorkItem(_ => NitroPressed?.Invoke());
            return 1;   // handled, so NitroSense doesn't open as well
        }
        if (scan is BrighterScan or DimmerScan && BrightnessEnabled)
        {
            long now = Environment.TickCount64;
            if (down && now - _lastStep > 150)
            {
                _lastStep = now;
                ThreadPool.QueueUserWorkItem(_ => BrightnessStepped?.Invoke(scan == BrighterScan ? 1 : -1));
            }
            return 1;
        }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose() { if (_threadId != 0) PostThreadMessageW(_threadId, Quit, 0, 0); }

    [StructLayout(LayoutKind.Sequential)] struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; public uint Private; }
    [DllImport("user32.dll")] static extern nint SetWindowsHookExW(int type, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] static extern int GetMessageW(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint message, nint w, nint l);
    [DllImport("user32.dll")] static extern nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandleW(string? name);
}
