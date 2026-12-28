using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using Microsoft.Win32;

namespace Redline.Hardware;

public sealed record DriveSpace(string Letter, string Label, double FreeGb, double TotalGb);

public sealed record GpuReading(double? Temp, double? Load, double? Watts, double? Mhz, double? MemUsedGb, double? MemTotalGb);

public sealed record BatteryReading(double Percent, bool OnAc, bool Charging, double Watts, TimeSpan? Remaining);

/// <summary>One second of readings. Null means the value could not be read, never zero.</summary>
public sealed record Snapshot(
    double? CpuLoad, double? CpuGhz, GpuReading? Gpu, bool GpuPaused,
    double MemUsedGb, double MemTotalGb,
    IReadOnlyList<DriveSpace> Drives, double? DiskReadMb, double? DiskWriteMb,
    double? NetDownMbit, double? NetUpMbit,
    BatteryReading? Battery, string PowerPlan);

public sealed class Sensors : IDisposable
{
    const double Gb = 1024d * 1024 * 1024;
    readonly IntPtr _query;
    readonly IntPtr _utility, _performance, _read, _write;
    readonly double _baseGhz;
    readonly NvidiaGpu _gpu = new();
    long _lastDown, _lastUp, _lastNetTick;
    string _lastAdapters = "";

    public string CpuName { get; }
    public string Model { get; }

    public Sensors()
    {
        using (var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            _baseGhz = (cpu?.GetValue("~MHz") as int? ?? 0) / 1000d;
            CpuName = (cpu?.GetValue("ProcessorNameString") as string ?? "Processor").Trim();
            int suffix = CpuName.IndexOf(" with ", StringComparison.Ordinal);
            if (suffix > 0) CpuName = CpuName[..suffix];
        }
        using (var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
            Model = $"{bios?.GetValue("SystemManufacturer")} {bios?.GetValue("SystemProductName")}".Trim();

        if (Native.PdhOpenQueryW(null, 0, out _query) == 0)
        {
            _utility = Add(@"\Processor Information(_Total)\% Processor Utility");
            _performance = Add(@"\Processor Information(_Total)\% Processor Performance");
            _read = Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
            _write = Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
            Native.PdhCollectQueryData(_query);
        }
    }

    IntPtr Add(string path) => Native.PdhAddEnglishCounterW(_query, path, 0, out var counter) == 0 ? counter : 0;

    static double? Value(IntPtr counter)
    {
        const uint formatDouble = 0x200, noCap = 0x8000;
        return counter != 0 && Native.PdhGetFormattedCounterValue(counter, formatDouble | noCap, 0, out var v) == 0 && v.Status <= 1
            ? v.Value : null;
    }

    IReadOnlyList<DriveSpace> _drives = [];
    long _drivesAt = -DriveEvery;
    const long DriveEvery = 5000;

    /// <summary>Every built-in and USB drive. Checked every few seconds, since free space changes slowly.</summary>
    IReadOnlyList<DriveSpace> Drives()
    {
        if (Environment.TickCount64 - _drivesAt < DriveEvery) return _drives;
        _drivesAt = Environment.TickCount64;
        var found = new List<DriveSpace>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady || drive.TotalSize == 0) continue;
                found.Add(new(drive.Name.TrimEnd('\\'), drive.VolumeLabel, drive.TotalFreeSpace / Gb, drive.TotalSize / Gb));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* unplugged just now, or locked */ }
        }
        return _drives = found;
    }

    /// <summary>Lets the graphics chip sleep while nobody is looking.</summary>
    public void Rest() => _gpu.Release();

    public Snapshot Read()
    {
        if (_query != 0) Native.PdhCollectQueryData(_query);
        var load = Value(_utility);
        var perf = Value(_performance);

        var mem = new Native.MemoryStatus { Length = 64 };
        Native.GlobalMemoryStatusEx(ref mem);

        var battery = ReadBattery();
        // Asking the NVIDIA chip for readings keeps it awake, which drains the battery.
        bool pauseGpu = battery is { OnAc: false };
        if (pauseGpu) _gpu.Release();


        var (down, up) = ReadNetwork();
        return new Snapshot(
            load is { } l ? Math.Clamp(l, 0, 100) : null,
            perf is { } p && _baseGhz > 0 ? _baseGhz * p / 100 : null,
            pauseGpu ? null : _gpu.Read(), pauseGpu,
            (mem.TotalPhys - mem.AvailPhys) / Gb, mem.TotalPhys / Gb,
            Drives(), Value(_read) / 1e6, Value(_write) / 1e6,
            down, up, battery, ReadPowerPlan());
    }

    (double?, double?) ReadNetwork()
    {
        try
        {
            // Only adapters with a gateway carry internet traffic; virtual ones would be counted twice.
            var adapters = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    && n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
            string ids = string.Join(",", adapters.Select(a => a.Id));
            long down = 0, up = 0, now = Environment.TickCount64;
            foreach (var a in adapters)
            {
                var s = a.GetIPStatistics();
                down += s.BytesReceived;
                up += s.BytesSent;
            }
            double seconds = (now - _lastNetTick) / 1000d;
            bool comparable = _lastNetTick != 0 && ids == _lastAdapters && seconds > 0;
            var result = comparable
                ? ((double?)Math.Max(0, (down - _lastDown) * 8 / 1e6 / seconds), (double?)Math.Max(0, (up - _lastUp) * 8 / 1e6 / seconds))
                : (null, null);
            (_lastDown, _lastUp, _lastNetTick, _lastAdapters) = (down, up, now, ids);
            return result;
        }
        catch (NetworkInformationException) { return (null, null); }
    }

    static BatteryReading? ReadBattery()
    {
        if (Native.CallNtPowerInformation(5, 0, 0, out var b, 32) != 0 || b.Present == 0 || b.MaxCapacity == 0) return null;
        bool knownRate = b.Rate != int.MinValue;
        double watts = knownRate ? Math.Abs(b.Rate) / 1000d : 0;
        TimeSpan? left = b.Discharging != 0 && b.EstimatedTime is > 0 and < 172800 ? TimeSpan.FromSeconds(b.EstimatedTime) : null;
        return new(Math.Min(100, 100d * b.RemainingCapacity / b.MaxCapacity), b.AcOnline != 0, b.Charging != 0, watts, left);
    }

    static string ReadPowerPlan()
    {
        if (Native.PowerGetActiveScheme(0, out var scheme) != 0) return "Unknown";
        try
        {
            uint size = 0;
            Native.PowerReadFriendlyName(0, scheme, 0, 0, null, ref size);
            if (size == 0) return "Unknown";
            var buffer = new byte[size];
            return Native.PowerReadFriendlyName(0, scheme, 0, 0, buffer, ref size) == 0
                ? Encoding.Unicode.GetString(buffer).TrimEnd('\0').Trim('(', ')') : "Unknown";
        }
        finally { Native.LocalFree(scheme); }
    }

    public void Dispose()
    {
        _gpu.Release();
        if (_query != 0) Native.PdhCloseQuery(_query);
    }
}

/// <summary>The driver skips a reading now and then. Keeps the last one for up to 5 seconds, then reports none.</summary>
sealed class Held
{
    double? _last;
    long _at;

    public double? Next(double? value)
    {
        long now = Environment.TickCount64;
        if (value is not null) (_last, _at) = (value, now);
        return now - _at <= 5000 ? _last : null;
    }
}

sealed class NvidiaGpu
{
    readonly Held _temp = new(), _load = new(), _watts = new(), _mhz = new();
    readonly Native.NvSample[] _samples = new Native.NvSample[256];
    IntPtr _device;
    bool _ready, _missing;

    public GpuReading? Read()
    {
        if (_missing) return null;
        try
        {
            if (!_ready)
            {
                if (Native.NvInit() != 0) return null;
                _ready = true;
                if (Native.NvDevice(0, out _device) != 0) { Release(); return null; }
            }
            bool memOk = Native.NvMemoryInfo(_device, out var mem) == 0;
            const double gb = 1024d * 1024 * 1024;
            return new(
                _temp.Next(Native.NvTemperature(_device, 0, out var t) == 0 ? t : null),
                _load.Next(ReadLoad()),
                _watts.Next(Native.NvPower(_device, out var mw) == 0 ? mw / 1000d : null),
                _mhz.Next(Native.NvClock(_device, 0, out var mhz) == 0 ? mhz : null),
                memOk ? mem.Used / gb : null, memOk ? mem.Total / gb : null);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _missing = true; return null; }
    }

    // Driver 621.24 fails nvmlDeviceGetUtilizationRates after the first call, so average its sample log instead.
    double? ReadLoad()
    {
        const int gpuUtilization = 1;
        ulong since = (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000) * 1000;
        uint count = (uint)_samples.Length;
        if (Native.NvSamples(_device, gpuUtilization, 0, out _, ref count, _samples) != 0) return null;
        var recent = _samples.Take((int)count).Where(s => s.TimeMicroseconds >= since).Select(s => (double)(uint)s.Value).ToList();
        return recent.Count > 0 ? recent.Average() : null;
    }

    public void Release()
    {
        if (!_ready) return;
        Native.NvShutdown();
        _ready = false;
    }
}
