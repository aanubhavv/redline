using System.IO;
using Redline.Hardware;

namespace Redline;

/// <summary>Developer check (--hardware-test log.txt): runs the real fans through each mode and logs the result.</summary>
static class HardwareTest
{
    public static async Task RunAsync(string logFile)
    {
        using var log = new StreamWriter(logFile) { AutoFlush = true };
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var client = new AcerClient();
        string step = "connecting";
        var connected = new TaskCompletionSource();
        KeyboardSettings? keyboard = null;
        var run = client.RunAsync(() => connected.TrySetResult(), r => { keyboard ??= r.Keyboard; log.WriteLine(
            $"{DateTime.Now:HH:mm:ss} {step,-10} CPU {r.CpuTemp}C {r.CpuRpm} RPM | GPU {r.GpuTemp}C {r.GpuRpm} RPM | sent {r.Fans} | firmware 0x{r.FanBehavior:X} | kb {r.Keyboard} {r.Error}"); }, stop.Token);
        try
        {
            if (await Task.WhenAny(run, connected.Task) == run) { await run; return; }
            async Task Step(string name, FanSettings? s, int seconds)
            {
                step = name;
                if (s is not null) await client.SendAsync(new(s));
                await Task.Delay(TimeSpan.FromSeconds(seconds), stop.Token);
            }
            await Step("before", null, 4);
            step = "keyboard";   // sends back the effect already showing, so nothing visible changes
            if (keyboard is not null) await client.SendAsync(new(Keyboard: keyboard));
            await Task.Delay(2500, stop.Token);
            // Low speeds first: they decide how quiet the Quiet mode can be.
            foreach (int percent in new[] { 20, 25, 30, 35, 45 })
                await Step($"fixed {percent}", new() { Mode = FanMode.Fixed, CpuFixed = percent, GpuFixed = percent }, 9);
            await Step("max", new() { Mode = FanMode.Max }, 6);
            await Step("auto", new(), 9);
            log.WriteLine("finished");
        }
        catch (Exception e) { log.WriteLine($"stopped: {e.Message}"); }
        finally { stop.Cancel(); try { await run; } catch (Exception) { /* already logged or cancelled */ } }
    }
}
