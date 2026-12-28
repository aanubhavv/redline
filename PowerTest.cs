using System.IO;
using Redline.Hardware;

namespace Redline;

/// <summary>Developer check (--power-test log.txt): compares idle and full-load behaviour in each power mode, then restores the original plan.</summary>
static class PowerTest
{
    public static async Task RunAsync(string logFile)
    {
        using var log = new StreamWriter(logFile) { AutoFlush = true };
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var settings = UserSettings.Load();
        var startMode = PowerModes.Current();
        var original = PowerModes.ReadOriginal() ?? settings.OriginalPower;
        AcerReading? acer = null;
        var client = new AcerClient();
        var connected = new TaskCompletionSource();
        var run = client.RunAsync(() => connected.TrySetResult(), r => acer = r, stop.Token);
        try
        {
            if (await Task.WhenAny(run, connected.Task) == run) { await run; return; }
            using var sensors = new Sensors();
            async Task<string> Watch(int seconds, int skip)
            {
                List<double> ghz = [], load = [], temp = [], rpm = [];
                for (int i = 0; i < seconds; i++)
                {
                    await Task.Delay(1000, stop.Token);
                    var s = await Task.Run(sensors.Read);
                    if (i < skip) continue;
                    ghz.Add(s.CpuGhz ?? 0); load.Add(s.CpuLoad ?? 0); temp.Add(acer?.CpuTemp ?? 0); rpm.Add(acer?.CpuRpm ?? 0);
                }
                return $"{ghz.Average():0.00} GHz, load {load.Average():0}%, {temp.Average():0}C average, {temp[^1]:0}C at end, {rpm[^1]:0} RPM";
            }
            foreach (var (mode, fans) in new[] { (PowerMode.Performance, FanMode.Auto), (PowerMode.Performance, FanMode.Max), (PowerMode.Default, FanMode.Auto), (PowerMode.Balanced, FanMode.Auto) })
            {
                PowerModes.Apply(mode, original);
                await client.SendAsync(new(new FanSettings { Mode = fans }));
                log.WriteLine($"{mode,-12} fans {fans,-4} light use: {await Watch(40, 28)}");
                long work = 0;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                using var end = new CancellationTokenSource();
                var threads = Enumerable.Range(0, Environment.ProcessorCount).Select(n => Task.Factory.StartNew(() =>
                {
                    Thread.CurrentThread.Priority = ThreadPriority.Lowest;   // so the readings keep their timing
                    double x = n + 1; long done = 0;
                    while (!end.IsCancellationRequested) { for (int i = 0; i < 100_000; i++) x = Math.Sqrt(x * 1.0001 + i); done++; }
                    Interlocked.Add(ref work, x > 0 ? done : 0);
                }, TaskCreationOptions.LongRunning)).ToArray();
                string full = await Watch(20, 8);
                end.Cancel();
                await Task.WhenAll(threads);
                double seconds = clock.Elapsed.TotalSeconds;
                log.WriteLine($"{mode,-12} fans {fans,-4} full load: {full}, score {work / seconds / 100:0} over {seconds:0} s");
            }
            log.WriteLine("finished");
        }
        catch (Exception e) { log.WriteLine($"stopped: {e.Message}"); }
        finally
        {
            PowerModes.Apply(startMode, original);
            stop.Cancel();
            try { await run; } catch (Exception) { /* already logged or cancelled */ }
        }
    }
}
